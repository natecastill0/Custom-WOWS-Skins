namespace WorldOfSkins.Core;

/// <summary>An image placed on the skin, such as an emblem or a character.</summary>
/// <param name="ImagePath">File the image is read from.</param>
/// <param name="X">Centre of the stamp across the texture, 0 at the left edge and 1 at the right.</param>
/// <param name="Y">Centre of the stamp down the texture, 0 at the top edge and 1 at the bottom.</param>
/// <param name="Size">Height of the stamp as a fraction of the texture height.</param>
/// <param name="Rotation">Clockwise rotation in degrees.</param>
/// <param name="Flip">True to mirror the image left to right.</param>
/// <param name="RemoveBackground">True to cut a white background away. Images with transparency keep it as it is.</param>
/// <param name="AcrossParts">
/// False to keep the stamp on the part of the ship under its centre. True to let it run over neighbouring parts.
/// </param>
/// <param name="Name">Label shown for the stamp, or null to show the file name.</param>
public readonly record struct SkinStamp(string ImagePath, double X = 0.5, double Y = 0.5, double Size = 0.12,
    double Rotation = 0, bool Flip = false, bool RemoveBackground = true, bool AcrossParts = false, string? Name = null);

/// <summary>Prepares stamp images and draws them on a texture.</summary>
public static class Stamps
{
    private const int EdgeWhite = 238, IslandWhite = 251;

    /// <summary>
    /// Returns the image cropped to its subject. With <paramref name="removeBackground"/>, white that touches the
    /// border of the image and large enclosed white areas become transparent. An image that already has
    /// transparent pixels is only cropped.
    /// </summary>
    public static PixelBuffer Cutout(PixelBuffer image, bool removeBackground)
    {
        int width = image.Width, height = image.Height, count = width * height;
        var data = image.Data;
        var alpha = new float[count];
        bool transparent = false;
        for (int i = 0; i < count; i++)
        {
            alpha[i] = data[i * 4 + 3] / 255f;
            if (data[i * 4 + 3] < 250) transparent = true;
        }

        if (removeBackground && !transparent)
        {
            var lowest = new byte[count];
            for (int i = 0; i < count; i++) lowest[i] = Math.Min(data[i * 4], Math.Min(data[i * 4 + 1], data[i * 4 + 2]));
            var background = new bool[count];
            var stack = new int[count];

            // Flood fill over pixels at least as white as the limit. Returns the pixels it reached.
            int Fill(int seed, int limit, bool[] marks, List<int>? reached)
            {
                int top = 0, filled = 0;
                stack[top++] = seed;
                marks[seed] = true;
                while (top > 0)
                {
                    int i = stack[--top];
                    filled++;
                    reached?.Add(i);
                    int x = i % width, y = i / width;
                    if (x > 0 && !marks[i - 1] && lowest[i - 1] >= limit) { marks[i - 1] = true; stack[top++] = i - 1; }
                    if (x < width - 1 && !marks[i + 1] && lowest[i + 1] >= limit) { marks[i + 1] = true; stack[top++] = i + 1; }
                    if (y > 0 && !marks[i - width] && lowest[i - width] >= limit) { marks[i - width] = true; stack[top++] = i - width; }
                    if (y < height - 1 && !marks[i + width] && lowest[i + width] >= limit) { marks[i + width] = true; stack[top++] = i + width; }
                }
                return filled;
            }

            void FillFromEdge(int i)
            {
                if (lowest[i] >= EdgeWhite && !background[i]) Fill(i, EdgeWhite, background, null);
            }

            for (int x = 0; x < width; x++) { FillFromEdge(x); FillFromEdge((height - 1) * width + x); }
            for (int y = 0; y < height; y++) { FillFromEdge(y * width); FillFromEdge(y * width + width - 1); }

            // Enclosed white, such as the space between an arm and the body. Small spots, such as eye highlights, stay.
            int islandSize = Math.Max(64, count / 1750);
            var seen = (bool[])background.Clone();
            var island = new List<int>();
            for (int i = 0; i < count; i++)
            {
                if (seen[i] || lowest[i] < IslandWhite) continue;
                island.Clear();
                if (Fill(i, IslandWhite, seen, island) > islandSize)
                {
                    foreach (int k in island) background[k] = true;
                }
            }

            for (int i = 0; i < count; i++) alpha[i] = background[i] ? 0f : 1f;
            Soften(alpha, width, height);
        }

        int left = width, right = -1, top2 = height, bottom = -1;
        for (int i = 0; i < count; i++)
        {
            if (alpha[i] <= 0.5f) continue;
            int x = i % width, y = i / width;
            if (x < left) left = x;
            if (x > right) right = x;
            if (y < top2) top2 = y;
            if (y > bottom) bottom = y;
        }
        if (right < left) return new PixelBuffer(1, 1);

        var cut = new PixelBuffer(right - left + 1, bottom - top2 + 1);
        for (int y = 0; y < cut.Height; y++)
        {
            for (int x = 0; x < cut.Width; x++)
            {
                int s = (top2 + y) * width + left + x, d = (y * cut.Width + x) * 4;
                cut.Data[d] = data[s * 4]; cut.Data[d + 1] = data[s * 4 + 1]; cut.Data[d + 2] = data[s * 4 + 2];
                cut.Data[d + 3] = (byte)Math.Clamp(alpha[s] * 255f + 0.5f, 0, 255);
            }
        }
        return cut;
    }

    /// <summary>
    /// True when a point of the texture, given as fractions of its width and height, lies inside the rotated
    /// rectangle of a stamp.
    /// </summary>
    /// <param name="aspect">Width of the stamp image divided by its height.</param>
    /// <param name="width">Width of the texture in pixels.</param>
    /// <param name="height">Height of the texture in pixels.</param>
    public static bool Contains(SkinStamp stamp, double aspect, double x, double y, int width, int height)
    {
        if (width < 1 || height < 1) return false;
        double stampHeight = Math.Clamp(stamp.Size, 0.005, 4) * height;
        double stampWidth = stampHeight * Math.Clamp(aspect, 0.05, 20);
        double angle = stamp.Rotation * Math.PI / 180.0;
        double cos = Math.Cos(angle), sin = Math.Sin(angle);
        // The point in the stamp's own frame, as in Draw.
        double dx = (x - stamp.X) * width, dy = (y - stamp.Y) * height;
        double u = dx * cos + dy * sin, v = -dx * sin + dy * cos;
        return Math.Abs(u) <= stampWidth / 2 && Math.Abs(v) <= stampHeight / 2;
    }

    /// <summary>
    /// Returns the index of the stamp under a point of the texture, or -1 when there is none. Where stamps
    /// overlap, the preferred one wins, then the one drawn last.
    /// </summary>
    /// <param name="aspect">Returns the width of a stamp's image divided by its height.</param>
    /// <param name="preferred">Index of the stamp that wins an overlap, or -1 for none.</param>
    public static int HitTest(IReadOnlyList<SkinStamp> stamps, Func<SkinStamp, double> aspect, double x, double y,
        int width, int height, int preferred = -1)
    {
        if (preferred >= 0 && preferred < stamps.Count && Contains(stamps[preferred], aspect(stamps[preferred]), x, y, width, height))
            return preferred;
        for (int i = stamps.Count - 1; i >= 0; i--)
        {
            if (Contains(stamps[i], aspect(stamps[i]), x, y, width, height)) return i;
        }
        return -1;
    }

    /// <summary>Draws a prepared image on the target at the stamp's position, size, and rotation.</summary>
    /// <param name="clip">Area the stamp is limited to, or null for none.</param>
    public static void Draw(PixelBuffer target, PixelBuffer cutout, SkinStamp stamp, ClipMask? clip = null)
    {
        int stampHeight = (int)Math.Round(Math.Clamp(stamp.Size, 0.005, 4) * target.Height);
        int stampWidth = (int)Math.Round(stampHeight * (double)cutout.Width / cutout.Height);
        if (stampHeight < 1 || stampWidth < 1) return;

        // Scale with premultiplied colour so transparent pixels do not bleed their colour into the edge.
        var scaled = Premultiplied(cutout).Resize(stampWidth, stampHeight);
        var source = scaled.Data;
        double angle = stamp.Rotation * Math.PI / 180.0;
        double cos = Math.Cos(angle), sin = Math.Sin(angle);
        double cx = stamp.X * target.Width, cy = stamp.Y * target.Height;
        double reach = Math.Sqrt((double)stampWidth * stampWidth + (double)stampHeight * stampHeight) / 2 + 1;
        int x0 = Math.Max(0, (int)Math.Floor(cx - reach)), x1 = Math.Min(target.Width - 1, (int)Math.Ceiling(cx + reach));
        int y0 = Math.Max(0, (int)Math.Floor(cy - reach)), y1 = Math.Min(target.Height - 1, (int)Math.Ceiling(cy + reach));
        if (x1 < x0 || y1 < y0) return;
        var destination = target.Data;
        int targetWidth = target.Width, targetHeight = target.Height;
        bool flip = stamp.Flip;

        Parallel.For(y0, y1 + 1, y =>
        {
            Span<double> texel = stackalloc double[4];
            for (int x = x0; x <= x1; x++)
            {
                // Target pixel in the stamp's own frame.
                double dx = x + 0.5 - cx, dy = y + 0.5 - cy;
                double u = dx * cos + dy * sin, v = -dx * sin + dy * cos;
                if (flip) u = -u;
                double sx = u + stampWidth / 2.0 - 0.5, sy = v + stampHeight / 2.0 - 0.5;
                if (sx <= -1 || sy <= -1 || sx >= stampWidth || sy >= stampHeight) continue;

                int ix = (int)Math.Floor(sx), iy = (int)Math.Floor(sy);
                double tx = sx - ix, ty = sy - iy;
                texel.Clear();
                for (int corner = 0; corner < 4; corner++)
                {
                    int px = ix + (corner & 1), py = iy + (corner >> 1);
                    if (px < 0 || py < 0 || px >= stampWidth || py >= stampHeight) continue;
                    double weight = ((corner & 1) == 0 ? 1 - tx : tx) * ((corner >> 1) == 0 ? 1 - ty : ty);
                    int s = (py * stampWidth + px) * 4;
                    texel[0] += source[s] * weight; texel[1] += source[s + 1] * weight;
                    texel[2] += source[s + 2] * weight; texel[3] += source[s + 3] * weight;
                }
                double cover = texel[3] / 255.0;
                if (cover <= 0.002) continue;
                double keep = clip is null ? 1 : clip.Coverage((x + 0.5) / targetWidth, (y + 0.5) / targetHeight);
                if (keep <= 0.002) continue;
                int d = (y * targetWidth + x) * 4;
                for (int c = 0; c < 3; c++)
                    destination[d + c] = (byte)Math.Clamp(destination[d + c] * (1 - cover * keep) + texel[c] * keep + 0.5, 0, 255);
            }
        });
    }

    private static PixelBuffer Premultiplied(PixelBuffer image)
    {
        var result = new PixelBuffer(image.Width, image.Height);
        var src = image.Data;
        var dst = result.Data;
        for (int i = 0; i < src.Length; i += 4)
        {
            int a = src[i + 3];
            dst[i] = (byte)((src[i] * a + 127) / 255);
            dst[i + 1] = (byte)((src[i + 1] * a + 127) / 255);
            dst[i + 2] = (byte)((src[i + 2] * a + 127) / 255);
            dst[i + 3] = (byte)a;
        }
        return result;
    }

    /// <summary>Two passes of a three-pixel box blur, to take the stair steps off a cut edge.</summary>
    private static void Soften(float[] plane, int width, int height)
    {
        var temp = new float[plane.Length];
        for (int pass = 0; pass < 2; pass++)
        {
            for (int y = 0; y < height; y++)
            {
                int row = y * width;
                for (int x = 0; x < width; x++)
                    temp[row + x] = (plane[row + Math.Max(x - 1, 0)] + plane[row + x] + plane[row + Math.Min(x + 1, width - 1)]) / 3f;
            }
            for (int y = 0; y < height; y++)
            {
                int above = Math.Max(y - 1, 0) * width, row = y * width, below = Math.Min(y + 1, height - 1) * width;
                for (int x = 0; x < width; x++) plane[row + x] = (temp[above + x] + temp[row + x] + temp[below + x]) / 3f;
            }
        }
    }
}
