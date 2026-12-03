namespace WorldOfSkins.Core;

/// <summary>One colour area of a source texture.</summary>
/// <param name="Color">Mean colour of the area.</param>
/// <param name="Paint">True when the pattern is painted on the area.</param>
/// <param name="Share">Fraction of the texture the area covers, 0 to 1.</param>
/// <param name="Fill">What a painted area is filled with.</param>
/// <param name="Image">Index into the pattern images of the recipe, for <see cref="FillKind.Image"/>.</param>
/// <param name="Tint">Colour of the area, for <see cref="FillKind.Color"/>.</param>
/// <param name="Label">Name of the part of the ship, such as "Hull sides". Areas with the same label are edited as one.</param>
public readonly record struct PaintRegion(Rgb Color, bool Paint, double Share = 0, FillKind Fill = FillKind.Pattern,
    int Image = 0, Rgb Tint = default, string? Label = null);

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
    public static float[] Mask(PixelBuffer texture, IReadOnlyList<PaintRegion> regions, CancellationToken ct = default) =>
        Mask(texture, regions, region => region.Paint, ct);

    /// <summary>
    /// Weight per pixel, 0 to 1: one where the nearest region is one that <paramref name="selects"/> accepts, with
    /// small specks removed and soft edges.
    /// </summary>
    public static float[] Mask(PixelBuffer texture, IReadOnlyList<PaintRegion> regions, Func<PaintRegion, bool> selects,
        CancellationToken ct = default)
    {
        int width = texture.Width, height = texture.Height;
        var mask = new float[width * height];
        if (regions.Count == 0)
        {
            Array.Fill(mask, 1f);
            return mask;
        }

        var painted = Lookup(regions, selects);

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
        Settle(mask);
        return mask;
    }

    /// <summary>
    /// Brightness factor per pixel that carries the texture's detail into the paint: panel lines, rivets, and
    /// weathering from the ratio of each pixel to its surroundings, and a reduced share of the broad shading.
    /// </summary>
    public static float[] Detail(PixelBuffer texture, float[] mask, CancellationToken ct = default)
    {
        var field = DetailField.Build(texture, ct);
        float mean = field.MeanUnder(mask);
        var detail = new float[mask.Length];
        Parallel.For(0, texture.Height, new ParallelOptions { CancellationToken = ct }, y =>
        {
            for (int i = y * texture.Width, end = i + texture.Width; i < end; i++) detail[i] = field.Paint(i, mean);
        });
        return detail;
    }

    /// <summary>Brightness of a texture and of each pixel against its surroundings, shared by the fills of one render.</summary>
    public sealed class DetailField
    {
        private readonly float[] _luma, _local;

        private DetailField(float[] luma, float[] local)
        {
            _luma = luma;
            _local = local;
        }

        public static DetailField Build(PixelBuffer texture, CancellationToken ct = default)
        {
            int width = texture.Width, height = texture.Height;
            var data = texture.Data;
            var luma = new float[width * height];
            var options = new ParallelOptions { CancellationToken = ct };
            Parallel.For(0, height, options, y =>
            {
                for (int i = y * width, end = i + width; i < end; i++)
                {
                    int o = i * 4;
                    luma[i] = 0.114f * data[o] + 0.587f * data[o + 1] + 0.299f * data[o + 2] + 1f;
                }
            });
            var local = (float[])luma.Clone();
            Blur(local, width, height, Math.Max(2, (int)Math.Round(10 * Math.Max(width, height) / 4096.0)), 2, options);
            Parallel.For(0, height, options, y =>
            {
                for (int i = y * width, end = i + width; i < end; i++) local[i] = Math.Clamp(luma[i] / local[i], 0.55f, 1.35f);
            });
            return new DetailField(luma, local);
        }

        /// <summary>Mean brightness of the pixels the mask covers.</summary>
        public float MeanUnder(float[] mask)
        {
            double sum = 0, weight = 0;
            for (int i = 0; i < mask.Length; i++)
            {
                if (mask[i] > 0.5f) { sum += _luma[i]; weight++; }
            }
            return weight > 0 ? (float)(sum / weight) : 128f;
        }

        /// <summary>Factor for a pattern: the fine detail in full and a reduced share of the broad shading.</summary>
        public float Paint(int index, float mean) =>
            _local[index] * MathF.Sqrt(Math.Clamp(_luma[index] / mean, 0.6f, 1.25f));

        /// <summary>Factor for a single colour: the shading of the area around its mean brightness.</summary>
        public float Shade(int index, float mean) => Math.Clamp(_luma[index] / mean, 0.5f, 2f);
    }

    /// <summary>
    /// For every 5-bit colour, whether its nearest region is one that <paramref name="selects"/> accepts, so each
    /// pixel costs one lookup. The index is red, green, blue with five bits each.
    /// </summary>
    private static bool[] Lookup(IReadOnlyList<PaintRegion> regions, Func<PaintRegion, bool> selects)
    {
        var table = new bool[32 * 32 * 32];
        if (regions.Count == 0) return table;
        var centres = regions.Select(r => ToLab(r.Color)).ToList();
        var chosen = regions.Select(selects).ToArray();
        if (!chosen.Any(c => c)) return table;
        Parallel.For(0, 32, r =>
        {
            for (int g = 0; g < 32; g++)
            {
                for (int b = 0; b < 32; b++)
                {
                    var lab = ToLab(new Rgb((byte)(r * 8 + 4), (byte)(g * 8 + 4), (byte)(b * 8 + 4)));
                    table[(r << 10) | (g << 5) | b] = chosen[Nearest(lab, centres)];
                }
            }
        });
        return table;
    }

    private static bool IsStripeRed(int r, int g, int b) => r > 130 && r - g > 70 && r - b > 70;

    // The worn or shaded red of a stripe. It counts only next to clear red.
    private static bool IsDullRed(int r, int g, int b) => r > 90 && r - g > 35 && r - b > 35;

    private static bool IsStripeWhite(int r, int g, int b) =>
        Math.Min(r, Math.Min(g, b)) > 150 && Math.Max(r, Math.Max(g, b)) - Math.Min(r, Math.Min(g, b)) < 30;

    /// <summary>
    /// Weight per pixel, 0 to 1, of an outlined area: one inside the outline, with a soft edge.
    /// </summary>
    /// <param name="points">Corners as x, y pairs in fractions of the width and height.</param>
    /// <param name="soft">True to blend the edge over a few pixels. False gives a hard edge at the pixel centres.</param>
    public static float[] PolygonMask(double[] points, int width, int height, CancellationToken ct = default, bool soft = true)
    {
        var mask = new float[width * height];
        int corners = points.Length / 2;
        if (corners < 3) return mask;
        var options = new ParallelOptions { CancellationToken = ct };
        Parallel.For(0, height, options, y =>
        {
            double py = (y + 0.5) / height;
            Span<double> crossings = stackalloc double[Math.Min(corners, 256)];
            int found = 0;
            for (int i = 0, j = corners - 1; i < corners && found < crossings.Length; j = i++)
            {
                double yi = points[i * 2 + 1], yj = points[j * 2 + 1];
                if (yi > py == yj > py) continue;
                double xi = points[i * 2], xj = points[j * 2];
                crossings[found++] = (xi + (py - yi) * (xj - xi) / (yj - yi)) * width;
            }
            crossings = crossings[..found];
            crossings.Sort();
            for (int k = 0; k + 1 < found; k += 2)
            {
                int from = Math.Clamp((int)Math.Ceiling(crossings[k] - 0.5), 0, width);
                int to = Math.Clamp((int)Math.Ceiling(crossings[k + 1] - 0.5), 0, width);
                for (int x = from; x < to; x++) mask[y * width + x] = 1f;
            }
        });
        if (!soft) return mask;
        Blur(mask, width, height, Math.Max(1, (int)Math.Round(2 * Math.Max(width, height) / 4096.0)), 1, options);
        Settle(mask);
        return mask;
    }

    /// <summary>The outline of an area as a mask for stamps, at up to 1024 pixels on the longer side.</summary>
    public static ClipMask AreaClip(PaintArea area, int width, int height)
    {
        double k = Math.Min(1.0, 1024.0 / Math.Max(width, height));
        int w = Math.Max(1, (int)Math.Round(width * k)), h = Math.Max(1, (int)Math.Round(height * k));
        var inside = new bool[w * h];
        Parallel.For(0, h, y =>
        {
            for (int x = 0; x < w; x++) inside[y * w + x] = area.Contains((x + 0.5) / w, (y + 0.5) / h);
        });
        return new ClipMask(w, h, inside);
    }

    /// <summary>
    /// Weight per pixel, 0 to 1, of red and white marking stripes: red, and white or worn red next to it, grown by
    /// a few pixels so no edge of a stripe is left. A pixel is red or white by its own colour, or when the nearest colour area
    /// of the texture is a red or a white one, which catches the worn and shaded parts of a stripe.
    /// </summary>
    public static float[] StripeMask(PixelBuffer texture, IReadOnlyList<PaintRegion> regions, CancellationToken ct = default)
    {
        int width = texture.Width, height = texture.Height, count = width * height;
        var data = texture.Data;
        var options = new ParallelOptions { CancellationToken = ct };
        double scale = Math.Max(width, height) / 4096.0;
        int Radius(double r) => Math.Max(1, (int)Math.Round(r * scale));
        var redArea = Lookup(regions, r => IsStripeRed(r.Color.R, r.Color.G, r.Color.B));
        var nearArea = Lookup(regions, r => IsStripeWhite(r.Color.R, r.Color.G, r.Color.B) || IsDullRed(r.Color.R, r.Color.G, r.Color.B));

        var red = new float[count];
        Parallel.For(0, height, options, y =>
        {
            for (int i = y * width, end = i + width; i < end; i++)
            {
                int b = data[i * 4], g = data[i * 4 + 1], r = data[i * 4 + 2];
                red[i] = IsStripeRed(r, g, b) || redArea[((r >> 3) << 10) | ((g >> 3) << 5) | (b >> 3)] ? 1f : 0f;
            }
        });
        Blur(red, width, height, Radius(2), 2, options);
        for (int i = 0; i < count; i++) red[i] = red[i] > 0.3f ? 1f : 0f;
        var near = (float[])red.Clone();
        Blur(near, width, height, Radius(30), 2, options);

        var mask = new float[count];
        Parallel.For(0, height, options, y =>
        {
            for (int i = y * width, end = i + width; i < end; i++)
            {
                if (red[i] > 0f) { mask[i] = 1f; continue; }
                if (near[i] <= 0.03f) continue;
                int b = data[i * 4], g = data[i * 4 + 1], r = data[i * 4 + 2];
                if (IsStripeWhite(r, g, b) || IsDullRed(r, g, b) || nearArea[((r >> 3) << 10) | ((g >> 3) << 5) | (b >> 3)]) mask[i] = 1f;
            }
        });
        Blur(mask, width, height, Radius(3), 2, options);
        for (int i = 0; i < count; i++) mask[i] = mask[i] > 0.04f ? 1f : 0f;
        Blur(mask, width, height, Radius(1), 2, options);
        Settle(mask);
        return mask;
    }

    // The running sums of the blur drift by a few parts in a billion; put the flat areas on exact values.
    private static void Settle(float[] mask)
    {
        for (int i = 0; i < mask.Length; i++) mask[i] = mask[i] < 1e-4f ? 0f : mask[i] > 0.9999f ? 1f : mask[i];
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
