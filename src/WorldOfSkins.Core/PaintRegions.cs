namespace WorldOfSkins.Core;

/// <summary>One colour area of a source texture.</summary>
/// <param name="Color">Mean colour of the area.</param>
/// <param name="Paint">True when the pattern is painted on the area.</param>
/// <param name="Share">Fraction of the texture the area covers, 0 to 1.</param>
public readonly record struct PaintRegion(Rgb Color, bool Paint, double Share = 0);

/// <summary>
/// Splits a source texture into colour areas so a pattern can be painted on some of them, such as the hull paint,
/// while decks, the waterline band, and markings keep the original pixels.
/// </summary>
public static class PaintRegions
{
    private const int SampleSide = 128;
    private const double MergeDistance = 6;
    private const double MinShare = 0.004;

    /// <summary>Finds the main colours of a texture, largest area first, with the likely hull paint selected.</summary>
    public static PaintRegion[] Detect(PixelBuffer texture, int count = 8)
    {
        count = Math.Clamp(count, 2, 12);
        // Single pixels on a grid, not averages: averaging would invent colours along the borders between areas.
        int longest = Math.Max(texture.Width, texture.Height);
        double step = Math.Max(1.0, longest / (double)SampleSide);
        var pixels = new List<Rgb>(SampleSide * SampleSide);
        for (double fy = step / 2; fy < texture.Height; fy += step)
        {
            for (double fx = step / 2; fx < texture.Width; fx += step)
            {
                int i = ((int)fy * texture.Width + (int)fx) * 4;
                if (texture.Data[i + 3] >= 8) pixels.Add(new Rgb(texture.Data[i + 2], texture.Data[i + 1], texture.Data[i]));
            }
        }
        if (pixels.Count == 0) return [];

        // Median cut gives the starting colours; a few rounds of clustering in Lab settle them.
        var centres = MedianCut(pixels, count).Select(ToLab).ToList();
        var labs = pixels.Select(ToLab).ToArray();
        var owner = new int[labs.Length];
        for (int round = 0; round < 8; round++)
        {
            var sum = new (double L, double A, double B, int N)[centres.Count];
            for (int i = 0; i < labs.Length; i++)
            {
                int best = Nearest(labs[i], centres);
                owner[i] = best;
                sum[best] = (sum[best].L + labs[i].L, sum[best].A + labs[i].A, sum[best].B + labs[i].B, sum[best].N + 1);
            }
            for (int k = 0; k < centres.Count; k++)
            {
                if (sum[k].N > 0) centres[k] = (sum[k].L / sum[k].N, sum[k].A / sum[k].N, sum[k].B / sum[k].N);
            }
        }

        // Mean sRGB colour and size of each cluster.
        var totals = new (long R, long G, long B, int N)[centres.Count];
        for (int i = 0; i < pixels.Count; i++)
        {
            ref var t = ref totals[owner[i]];
            t = (t.R + pixels[i].R, t.G + pixels[i].G, t.B + pixels[i].B, t.N + 1);
        }
        var found = new List<(Rgb Color, int N)>();
        foreach (var t in totals.Where(t => t.N > 0).OrderByDescending(t => t.N))
        {
            var color = new Rgb((byte)(t.R / t.N), (byte)(t.G / t.N), (byte)(t.B / t.N));
            int twin = found.FindIndex(f => Distance(ToLab(f.Color), ToLab(color)) < MergeDistance);
            if (twin >= 0) found[twin] = (found[twin].Color, found[twin].N + t.N);
            else found.Add((color, t.N));
        }

        var regions = found
            .Select(f => new PaintRegion(f.Color, false, f.N / (double)pixels.Count))
            .Where(r => r.Share >= MinShare)
            .OrderByDescending(r => r.Share)
            .ToArray();
        return SelectPaint(regions);
    }

    /// <summary>
    /// Marks the likely hull paint: the largest area of a mid-bright, weakly saturated colour, and areas close to it.
    /// Falls back to the largest area.
    /// </summary>
    public static PaintRegion[] SelectPaint(PaintRegion[] regions)
    {
        if (regions.Length == 0) return regions;
        int pick = -1;
        for (int i = 0; i < regions.Length; i++)
        {
            var c = regions[i].Color;
            int max = Math.Max(c.R, Math.Max(c.G, c.B)), min = Math.Min(c.R, Math.Min(c.G, c.B));
            double saturation = max == 0 ? 0 : (max - min) / (double)max;
            bool paintLike = c.Luma is >= 0.33 and <= 0.85 && saturation < 0.45;
            if (paintLike && (pick < 0 || regions[i].Share > regions[pick].Share)) pick = i;
        }
        if (pick < 0) pick = 0;
        var reference = ToLab(regions[pick].Color);
        return regions.Select((r, i) => r with { Paint = i == pick || Distance(ToLab(r.Color), reference) < 14 }).ToArray();
    }

    /// <summary>
    /// Paint weight per pixel, 0 to 1: one where the nearest region is painted, with small specks removed and soft edges.
    /// </summary>
    public static float[] Mask(PixelBuffer texture, IReadOnlyList<PaintRegion> regions, CancellationToken ct = default)
    {
        int width = texture.Width, height = texture.Height;
        var mask = new float[width * height];
        if (regions.Count == 0)
        {
            Array.Fill(mask, 1f);
            return mask;
        }

        // Nearest region for every 5-bit colour, so each pixel costs one lookup.
        var centres = regions.Select(r => ToLab(r.Color)).ToList();
        var painted = new bool[32 * 32 * 32];
        Parallel.For(0, 32, r =>
        {
            for (int g = 0; g < 32; g++)
            {
                for (int b = 0; b < 32; b++)
                {
                    var lab = ToLab(new Rgb((byte)(r * 8 + 4), (byte)(g * 8 + 4), (byte)(b * 8 + 4)));
                    painted[(r << 10) | (g << 5) | b] = regions[Nearest(lab, centres)].Paint;
                }
            }
        });

        var data = texture.Data;
        var options = new ParallelOptions { CancellationToken = ct };
        Parallel.For(0, height, options, y =>
        {
            for (int x = 0; x < width; x++)
            {
                int i = (y * width + x) * 4;
                mask[y * width + x] = painted[((data[i + 2] >> 3) << 10) | ((data[i + 1] >> 3) << 5) | (data[i] >> 3)] ? 1f : 0f;
            }
        });

        // Radii are given for a 4096 pixel sheet and follow the texture size.
        double scale = Math.Max(width, height) / 4096.0;
        Blur(mask, width, height, Math.Max(1, (int)Math.Round(3 * scale)), 2, options);
        for (int i = 0; i < mask.Length; i++) mask[i] = mask[i] > 0.5f ? 1f : 0f;
        Blur(mask, width, height, Math.Max(1, (int)Math.Round(scale)), 2, options);
        // The running sums of the blur drift by a few parts in a billion; settle the flat areas on exact values.
        for (int i = 0; i < mask.Length; i++) mask[i] = mask[i] < 1e-4f ? 0f : mask[i] > 0.9999f ? 1f : mask[i];
        return mask;
    }

    /// <summary>
    /// Finds the connected area of one colour around a texture position: the painted colours count as one, every
    /// other region as its own. Enclosed details such as portholes are part of the area. Used to keep a stamp on
    /// one part of the ship when no model is loaded.
    /// </summary>
    public static ClipMask? AreaAround(PixelBuffer texture, IReadOnlyList<PaintRegion> regions, double u, double v,
        CancellationToken ct = default)
    {
        if (regions.Count == 0) return null;
        const int side = 1024;
        int longest = Math.Max(texture.Width, texture.Height);
        var small = longest <= side
            ? texture
            : texture.Resize(Math.Max(1, texture.Width * side / longest), Math.Max(1, texture.Height * side / longest));
        int width = small.Width, height = small.Height, count = width * height;

        var centres = regions.Select(r => ToLab(r.Color)).ToList();
        var groups = new byte[32 * 32 * 32];
        Parallel.For(0, 32, r =>
        {
            for (int g = 0; g < 32; g++)
            {
                for (int b = 0; b < 32; b++)
                {
                    int nearest = Nearest(ToLab(new Rgb((byte)(r * 8 + 4), (byte)(g * 8 + 4), (byte)(b * 8 + 4))), centres);
                    groups[(r << 10) | (g << 5) | b] = (byte)(regions[nearest].Paint ? 0 : nearest + 1);
                }
            }
        });
        var data = small.Data;
        var group = new byte[count];
        for (int i = 0; i < count; i++)
            group[i] = groups[((data[i * 4 + 2] >> 3) << 10) | ((data[i * 4 + 1] >> 3) << 5) | (data[i * 4] >> 3)];

        // The group under the position, by majority over a small window.
        int cx = Math.Clamp((int)(u * width), 0, width - 1), cy = Math.Clamp((int)(v * height), 0, height - 1);
        var votes = new int[regions.Count + 1];
        for (int y = Math.Max(0, cy - 3); y <= Math.Min(height - 1, cy + 3); y++)
            for (int x = Math.Max(0, cx - 3); x <= Math.Min(width - 1, cx + 3); x++) votes[group[y * width + x]]++;
        int wanted = Array.IndexOf(votes, votes.Max());

        // Remove specks, then keep the piece connected to the position.
        var plane = new float[count];
        for (int i = 0; i < count; i++) plane[i] = group[i] == wanted ? 1f : 0f;
        Blur(plane, width, height, 2, 2, new ParallelOptions { CancellationToken = ct });
        var inside = new bool[count];
        var stack = new int[count];
        int seed = cy * width + cx;
        if (plane[seed] <= 0.5f) return null;

        void Flood(int start, bool[] marks, Func<int, bool> passes)
        {
            int top = 0;
            stack[top++] = start;
            marks[start] = true;
            while (top > 0)
            {
                int i = stack[--top], x = i % width, y = i / width;
                if (x > 0 && !marks[i - 1] && passes(i - 1)) { marks[i - 1] = true; stack[top++] = i - 1; }
                if (x < width - 1 && !marks[i + 1] && passes(i + 1)) { marks[i + 1] = true; stack[top++] = i + 1; }
                if (y > 0 && !marks[i - width] && passes(i - width)) { marks[i - width] = true; stack[top++] = i - width; }
                if (y < height - 1 && !marks[i + width] && passes(i + width)) { marks[i + width] = true; stack[top++] = i + width; }
            }
        }

        Flood(seed, inside, i => plane[i] > 0.5f);

        // Whatever the outside cannot reach is a hole in the area: fill it.
        var outside = new bool[count];
        bool Open(int i) => !inside[i];
        for (int x = 0; x < width; x++)
        {
            if (!inside[x] && !outside[x]) Flood(x, outside, Open);
            int last = (height - 1) * width + x;
            if (!inside[last] && !outside[last]) Flood(last, outside, Open);
        }
        for (int y = 0; y < height; y++)
        {
            int first = y * width, last = first + width - 1;
            if (!inside[first] && !outside[first]) Flood(first, outside, Open);
            if (!inside[last] && !outside[last]) Flood(last, outside, Open);
        }
        for (int i = 0; i < count; i++) inside[i] = !outside[i];
        return new ClipMask(width, height, inside);
    }

    /// <summary>
    /// Brightness factor per pixel that carries the texture's detail into the paint: panel lines, rivets, and
    /// weathering from the ratio of each pixel to its surroundings, and a reduced share of the broad shading.
    /// </summary>
    public static float[] Detail(PixelBuffer texture, float[] mask, CancellationToken ct = default)
    {
        int width = texture.Width, height = texture.Height;
        var data = texture.Data;
        var luma = new float[width * height];
        double sum = 0, weight = 0;
        for (int i = 0; i < luma.Length; i++)
        {
            int o = i * 4;
            luma[i] = 0.114f * data[o] + 0.587f * data[o + 1] + 0.299f * data[o + 2] + 1f;
            if (mask[i] > 0.5f) { sum += luma[i]; weight++; }
        }
        float mean = weight > 0 ? (float)(sum / weight) : 128f;

        var around = (float[])luma.Clone();
        var options = new ParallelOptions { CancellationToken = ct };
        Blur(around, width, height, Math.Max(2, (int)Math.Round(10 * Math.Max(width, height) / 4096.0)), 2, options);
        Parallel.For(0, height, options, y =>
        {
            for (int x = 0; x < width; x++)
            {
                int i = y * width + x;
                float local = Math.Clamp(luma[i] / (around[i] + 1f), 0.55f, 1.35f);
                float broad = MathF.Sqrt(Math.Clamp(luma[i] / mean, 0.6f, 1.25f));
                around[i] = local * broad;
            }
        });
        return around;
    }

    /// <summary>Box blur of a single-channel image, in place, with clamped edges.</summary>
    private static void Blur(float[] plane, int width, int height, int radius, int passes, ParallelOptions options)
    {
        var temp = new float[plane.Length];
        float norm = 1f / (radius * 2 + 1);
        for (int pass = 0; pass < passes; pass++)
        {
            Parallel.For(0, height, options, y =>
            {
                int row = y * width;
                float sum = 0;
                for (int i = -radius; i <= radius; i++) sum += plane[row + Math.Clamp(i, 0, width - 1)];
                for (int x = 0; x < width; x++)
                {
                    temp[row + x] = sum * norm;
                    sum += plane[row + Math.Min(x + radius + 1, width - 1)] - plane[row + Math.Max(x - radius, 0)];
                }
            });
            Parallel.For(0, width, options, x =>
            {
                float sum = 0;
                for (int i = -radius; i <= radius; i++) sum += temp[Math.Clamp(i, 0, height - 1) * width + x];
                for (int y = 0; y < height; y++)
                {
                    plane[y * width + x] = sum * norm;
                    sum += temp[Math.Min(y + radius + 1, height - 1) * width + x] - temp[Math.Max(y - radius, 0) * width + x];
                }
            });
        }
    }

    private static List<Rgb> MedianCut(List<Rgb> pixels, int count)
    {
        var boxes = new List<List<Rgb>> { pixels };
        while (boxes.Count < count)
        {
            int pick = -1, channel = 0;
            double widest = 0;
            for (int i = 0; i < boxes.Count; i++)
            {
                if (boxes[i].Count < 2) continue;
                for (int c = 0; c < 3; c++)
                {
                    int lo = 255, hi = 0;
                    foreach (var p in boxes[i])
                    {
                        int v = Channel(p, c);
                        if (v < lo) lo = v;
                        if (v > hi) hi = v;
                    }
                    double spread = (hi - lo) * Math.Sqrt(boxes[i].Count);
                    if (spread > widest) { widest = spread; pick = i; channel = c; }
                }
            }
            if (pick < 0) break;
            var sorted = boxes[pick].OrderBy(p => Channel(p, channel)).ToList();
            int half = sorted.Count / 2;
            boxes[pick] = sorted.GetRange(0, half);
            boxes.Add(sorted.GetRange(half, sorted.Count - half));
        }
        return boxes.Where(b => b.Count > 0).Select(b => new Rgb(
            (byte)b.Average(p => p.R), (byte)b.Average(p => p.G), (byte)b.Average(p => p.B))).ToList();
    }

    private static int Channel(Rgb color, int index) => index switch { 0 => color.R, 1 => color.G, _ => color.B };

    private static int Nearest((double L, double A, double B) lab, List<(double L, double A, double B)> centres)
    {
        int best = 0;
        double bestDistance = double.MaxValue;
        for (int k = 0; k < centres.Count; k++)
        {
            double d = Distance(lab, centres[k]);
            if (d < bestDistance) { bestDistance = d; best = k; }
        }
        return best;
    }

    private static double Distance((double L, double A, double B) a, (double L, double A, double B) b)
    {
        double dl = a.L - b.L, da = a.A - b.A, db = a.B - b.B;
        return Math.Sqrt(dl * dl + da * da + db * db);
    }

    /// <summary>CIE L*a*b* (D65) of an sRGB colour.</summary>
    private static (double L, double A, double B) ToLab(Rgb color)
    {
        static double Linear(byte c)
        {
            double v = c / 255.0;
            return v <= 0.04045 ? v / 12.92 : Math.Pow((v + 0.055) / 1.055, 2.4);
        }

        static double Curve(double v) => v > 0.008856 ? Math.Cbrt(v) : 7.787 * v + 16.0 / 116.0;

        double r = Linear(color.R), g = Linear(color.G), b = Linear(color.B);
        double fx = Curve((0.4124 * r + 0.3576 * g + 0.1805 * b) / 0.9505);
        double fy = Curve(0.2126 * r + 0.7152 * g + 0.0722 * b);
        double fz = Curve((0.0193 * r + 0.1192 * g + 0.9505 * b) / 1.089);
        return (116 * fy - 16, 500 * (fx - fy), 200 * (fy - fz));
    }
}
