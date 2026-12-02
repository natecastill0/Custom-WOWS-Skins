namespace WorldOfSkins.Core;

/// <summary>Renders a <see cref="SkinRecipe"/> to pixels.</summary>
public static class SkinRenderer
{
    /// <summary>
    /// Renders the recipe at the given size.
    /// </summary>
    /// <param name="baseTexture">Texture to composite onto. Resampled to the output size when it differs.</param>
    /// <param name="samples">Supersampling grid size per axis, 1 to 4.</param>
    /// <param name="stampImage">Returns the prepared image of a stamp (see <see cref="Stamps.Cutout"/>), or null to skip it.</param>
    /// <param name="islands">
    /// UV islands of the ship model, used to keep stamps on one part. Without it the colour areas of the base texture
    /// are used; without those, stamps are not clipped.
    /// </param>
    public static PixelBuffer Render(SkinRecipe recipe, int width, int height, PixelBuffer? baseTexture = null,
        int samples = 2, CancellationToken ct = default, Func<SkinStamp, PixelBuffer?>? stampImage = null,
        IslandMap? islands = null)
    {
        samples = Math.Clamp(samples, 1, 4);
        var options = new ParallelOptions { CancellationToken = ct };
        double unit = Math.Min(width, height);
        var colors = recipe.Colors;
        int n = recipe.Pattern == PatternKind.Solid ? 1 : recipe.ColorCount;
        int seed = recipe.Seed;
        double rad = recipe.Rotation * Math.PI / 180.0;
        double cos = Math.Cos(rad), sin = Math.Sin(rad);
        double invScale = 1.0 / recipe.Scale;
        double cx = width / unit * 0.5, cy = height / unit * 0.5;
        double warp = recipe.Distortion * 0.3;
        double ox = Noise.Hash01(seed, 1, 77) * 64, oy = Noise.Hash01(seed, 2, 77) * 64;
        var kind = recipe.Pattern;
        double complexity = recipe.Complexity;

        // Pass 1: pattern colors.
        var layer = new float[width * height * 3];
        double step = 1.0 / samples;
        Parallel.For(0, height, options, y =>
        {
            for (int x = 0; x < width; x++)
            {
                double px = (x + 0.5) / unit, py = (y + 0.5) / unit;
                double wx = 0, wy = 0;
                if (warp > 0)
                {
                    wx = (Noise.Fbm(px * 2.3 + 7.1, py * 2.3 + 3.3, seed + 101, 3) - 0.5) * warp;
                    wy = (Noise.Fbm(px * 2.3 + 1.9, py * 2.3 + 8.4, seed + 211, 3) - 0.5) * warp;
                }
                double r = 0, g = 0, b = 0;
                for (int sj = 0; sj < samples; sj++)
                {
                    for (int si = 0; si < samples; si++)
                    {
                        double ux = (x + (si + 0.5) * step) / unit - cx + wx;
                        double uy = (y + (sj + 0.5) * step) / unit - cy + wy;
                        double qx = (ux * cos + uy * sin) * invScale + ox;
                        double qy = (-ux * sin + uy * cos) * invScale + oy;
                        var c = colors[Patterns.Sample(kind, qx, qy, n, seed, complexity)];
                        r += c.R; g += c.G; b += c.B;
                    }
                }
                double inv = 1.0 / (samples * samples);
                int o = (y * width + x) * 3;
                layer[o] = (float)(r * inv); layer[o + 1] = (float)(g * inv); layer[o + 2] = (float)(b * inv);
            }
        });

        // Pass 2: edge softening.
        int radius = (int)Math.Round(recipe.Softness * 0.02 * unit);
        if (radius >= 1 && kind != PatternKind.Solid)
        {
            var tmp = new float[layer.Length];
            for (int pass = 0; pass < 2; pass++)
            {
                ct.ThrowIfCancellationRequested();
                BoxBlur(layer, tmp, width, height, radius, horizontal: true, options);
                BoxBlur(tmp, layer, width, height, radius, horizontal: false, options);
            }
        }

        // Pass 3: weathering and compositing.
        PixelBuffer? baseTex = baseTexture?.Resize(width, height);
        double meanLuma = baseTex is null ? 1 : Math.Max(0.05, baseTex.MeanLuma());
        var output = new PixelBuffer(width, height);
        var dst = output.Data;
        double fade = recipe.Fade, rust = recipe.Rust, grime = recipe.Grime, plating = recipe.Plating;
        double opacity = recipe.Opacity;
        var blend = baseTex is null ? BlendMode.Replace : recipe.Blend;
        // With a region mask the pattern goes on the selected colour areas only and takes its detail from the
        // surroundings of each pixel, so decks, the waterline band, and markings keep the source pixels.
        float[]? mask = baseTex is not null && recipe.RegionMask && recipe.Regions.Length > 0
            ? PaintRegions.Mask(baseTex, recipe.Regions, ct)
            : null;
        float[]? localDetail = mask is not null && blend == BlendMode.Tint ? PaintRegions.Detail(baseTex!, mask, ct) : null;
        const double plateW = 0.11, plateH = 0.03;
        double lineWidth = Math.Max(1.3 / unit, 0.0009);

        Parallel.For(0, height, options, y =>
        {
            for (int x = 0; x < width; x++)
            {
                int o = (y * width + x) * 3;
                double r = layer[o], g = layer[o + 1], b = layer[o + 2];
                double u = (x + 0.5) / unit, v = (y + 0.5) / unit;

                if (plating > 0)
                {
                    int row = (int)Math.Floor(v / plateH);
                    double xo = u + ((row & 1) == 0 ? 0 : plateW / 2);
                    int col = (int)Math.Floor(xo / plateW);
                    double fx = xo - col * plateW, fy = v - row * plateH;
                    double edge = Math.Min(Math.Min(fx, plateW - fx), Math.Min(fy, plateH - fy));
                    double line = 1 - Noise.Smooth(0, lineWidth, edge);
                    double k = (1 + (Noise.Hash01(col, row, seed + 900) - 0.5) * 0.09 * plating) * (1 - 0.34 * plating * line);
                    r *= k; g *= k; b *= k;
                }

                if (grime > 0)
                {
                    double gr = Noise.Value(u * 180, v * 3.5, seed + 300) * Noise.Value(u * 23, v * 2.0, seed + 301);
                    double k = 1 - grime * 0.85 * Math.Pow(gr, 0.9);
                    r *= k; g *= k; b *= k;
                }

                if (rust > 0)
                {
                    double streak = Math.Pow(Noise.Value(u * 210, v * 4, seed + 400), 5) * 2.4 * Noise.Fbm(u * 5, v * 5, seed + 401, 3);
                    double blotch = Noise.Smooth(0.6, 0.78, Noise.Fbm(u * 9, v * 18, seed + 402, 4)) * 0.8;
                    double k = Math.Clamp((streak + blotch) * rust * 1.7, 0, 0.88);
                    double tone = 0.8 + 0.4 * Noise.Value(u * 60, v * 60, seed + 403);
                    r += (126 * tone - r) * k; g += (64 * tone - g) * k; b += (34 * tone - b) * k;
                }

                if (fade > 0)
                {
                    double luma = 0.2126 * r + 0.7152 * g + 0.0722 * b;
                    double target = luma + (255 - luma) * 0.35;
                    double k = fade * 0.6 * (0.6 + 0.4 * Noise.Fbm(u * 4, v * 4, seed + 500, 2));
                    r += (target - r) * k; g += (target - g) * k; b += (target - b) * k;
                }

                double grain = 1 + (Noise.Hash01(x, y, seed + 600) - 0.5) * 0.025;
                r *= grain; g *= grain; b *= grain;

                int di = (y * width + x) * 4;
                byte alpha = 255;
                if (baseTex is not null)
                {
                    double bb = baseTex.Data[di], bg = baseTex.Data[di + 1], br = baseTex.Data[di + 2];
                    alpha = baseTex.Data[di + 3];
                    switch (blend)
                    {
                        case BlendMode.Tint:
                            double detail = localDetail is not null
                                ? localDetail[y * width + x]
                                : Math.Min(2.4, (0.2126 * br + 0.7152 * bg + 0.0722 * bb) / 255.0 / meanLuma);
                            r *= detail; g *= detail; b *= detail;
                            break;
                        case BlendMode.Multiply:
                            r = r * br / 255; g = g * bg / 255; b = b * bb / 255;
                            break;
                        case BlendMode.Overlay:
                            r = Overlay(br, r); g = Overlay(bg, g); b = Overlay(bb, b);
                            break;
                    }
                    double amount = mask is null ? opacity : opacity * mask[y * width + x];
                    r = br + (r - br) * amount; g = bg + (g - bg) * amount; b = bb + (b - bb) * amount;
                }

                dst[di] = ToByte(b); dst[di + 1] = ToByte(g); dst[di + 2] = ToByte(r); dst[di + 3] = alpha;
            }
        });

        // Pass 4: stamps, then the grade over the whole texture.
        if (stampImage is not null)
        {
            foreach (var stamp in recipe.Stamps)
            {
                ct.ThrowIfCancellationRequested();
                if (stampImage(stamp) is not { } image) continue;
                ClipMask? clip = null;
                if (!stamp.AcrossParts)
                {
                    clip = islands is not null ? islands.Around(stamp.X, stamp.Y)
                        : baseTex is not null ? PaintRegions.AreaAround(baseTex, recipe.Regions, stamp.X, stamp.Y, ct)
                        : null;
                }
                Stamps.Draw(output, image, stamp, clip);
            }
        }
        if (recipe.HasGrade) Grade(output, recipe.Saturation, recipe.Gamma, recipe.Contrast, options);
        return output;
    }

    /// <summary>
    /// Adjusts saturation, brightness curve, and contrast in place. Each pixel keeps its hue; the brightest channel
    /// sets the brightness.
    /// </summary>
    public static void Grade(PixelBuffer image, double saturation, double gamma, double contrast, ParallelOptions? options = null)
    {
        var curve = new double[256];
        for (int i = 0; i < 256; i++) curve[i] = Math.Clamp((Math.Pow(i / 255.0, gamma) - 0.5) * contrast + 0.5, 0, 1) * 255;
        var data = image.Data;
        int width = image.Width;
        Parallel.For(0, image.Height, options ?? new ParallelOptions(), y =>
        {
            for (int o = y * width * 4, end = o + width * 4; o < end; o += 4)
            {
                int b = data[o], g = data[o + 1], r = data[o + 2];
                int max = Math.Max(r, Math.Max(g, b)), min = Math.Min(r, Math.Min(g, b));
                if (max == 0) continue;
                double value = curve[max], spread = max - min;
                double strength = Math.Min(1, spread / max * saturation);
                data[o] = ToByte(value * (1 - strength * (spread > 0 ? (max - b) / spread : 0)));
                data[o + 1] = ToByte(value * (1 - strength * (spread > 0 ? (max - g) / spread : 0)));
                data[o + 2] = ToByte(value * (1 - strength * (spread > 0 ? (max - r) / spread : 0)));
            }
        });
    }

    private static byte ToByte(double v) => (byte)Math.Clamp(v + 0.5, 0, 255);

    private static double Overlay(double baseValue, double top)
    {
        double a = baseValue / 255, b = top / 255;
        return (a < 0.5 ? 2 * a * b : 1 - 2 * (1 - a) * (1 - b)) * 255;
    }

    private static void BoxBlur(float[] src, float[] dst, int width, int height, int radius, bool horizontal, ParallelOptions options)
    {
        int lines = horizontal ? height : width, length = horizontal ? width : height;
        int stride = horizontal ? 3 : width * 3;
        float norm = 1f / (radius * 2 + 1);
        Parallel.For(0, lines, options, line =>
        {
            int start = horizontal ? line * width * 3 : line * 3;
            for (int c = 0; c < 3; c++)
            {
                float sum = 0;
                for (int i = -radius; i <= radius; i++) sum += src[start + Math.Clamp(i, 0, length - 1) * stride + c];
                for (int i = 0; i < length; i++)
                {
                    dst[start + i * stride + c] = sum * norm;
                    int add = Math.Min(i + radius + 1, length - 1), sub = Math.Max(i - radius, 0);
                    sum += src[start + add * stride + c] - src[start + sub * stride + c];
                }
            }
        });
    }
}
