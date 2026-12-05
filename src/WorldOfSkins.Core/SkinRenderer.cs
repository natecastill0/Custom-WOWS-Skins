namespace WorldOfSkins.Core;

/// <summary>Renders a <see cref="SkinRecipe"/> to pixels.</summary>
public static class SkinRenderer
{
    /// <summary>Colour of a hull without a skin when there is no source texture: a neutral grey.</summary>
    public static readonly Rgb BareHull = new(0x8A, 0x93, 0x9B);

    /// <summary>
    /// Renders the texture of a ship without a skin: a copy of the source texture at the output size, or
    /// <see cref="BareHull"/> when there is none.
    /// </summary>
    public static PixelBuffer RenderBare(int width, int height, PixelBuffer? baseTexture = null)
    {
        if (baseTexture is not null)
        {
            if (baseTexture.Width != width || baseTexture.Height != height) return baseTexture.Resize(width, height);
            return new PixelBuffer(width, height, (byte[])baseTexture.Data.Clone());
        }
        var image = new PixelBuffer(width, height);
        var data = image.Data;
        for (int i = 0; i < data.Length; i += 4)
        {
            data[i] = BareHull.B; data[i + 1] = BareHull.G; data[i + 2] = BareHull.R; data[i + 3] = 255;
        }
        return image;
    }

    /// <summary>
    /// Renders the recipe at the given size.
    /// </summary>
    /// <param name="baseTexture">Texture to composite onto. Resampled to the output size when it differs.</param>
    /// <param name="samples">Supersampling grid size per axis, 1 to 4.</param>
    /// <param name="stampImage">Returns the prepared image of a stamp (see <see cref="Stamps.Cutout"/>), or null to skip it.</param>
    /// <param name="islands">
    /// UV islands of the ship model, used to keep stamps on one part. Without it stamps are drawn whole: the colours
    /// of a texture do not tell where a part ends (a striped deck is one part).
    /// </param>
    /// <param name="fillImage">Returns the pattern image read from a path, or null when it is not loaded.</param>
    /// <param name="surfaces">
    /// Map of the parts of the ship in the texture, for colour areas that belong to one part (see
    /// <see cref="PaintRegion.Surface"/>). Without it such areas are told apart by colour alone.
    /// </param>
    public static PixelBuffer Render(SkinRecipe recipe, int width, int height, PixelBuffer? baseTexture = null,
        int samples = 2, CancellationToken ct = default, Func<SkinStamp, PixelBuffer?>? stampImage = null,
        IslandMap? islands = null, Func<string, PixelBuffer?>? fillImage = null, SurfaceMap? surfaces = null)
    {
        samples = Math.Clamp(samples, 1, 4);
        var options = new ParallelOptions { CancellationToken = ct };
        PixelBuffer? baseTex = baseTexture?.Resize(width, height);
        bool byRegion = baseTex is not null && recipe.RegionMask && recipe.Regions.Length > 0;
        PixelBuffer output;
        if (byRegion && !recipe.Regions.Any(r => r.Paint && r.Fill == FillKind.Pattern))
        {
            // No area takes the generated pattern: start from the source texture.
            output = new PixelBuffer(width, height, (byte[])baseTex!.Data.Clone());
        }
        else
        {
            output = RenderPattern(recipe, width, height, baseTex, samples, options, surfaces);
        }
        if (baseTex is not null && (byRegion || recipe.Areas.Length > 0 || recipe.CoverStripes))
            ApplyFills(output, baseTex, recipe, fillImage, options, surfaces);

        // Stamps, then the grade over the whole texture.
        if (stampImage is not null)
        {
            foreach (var stamp in recipe.Stamps)
            {
                ct.ThrowIfCancellationRequested();
                if (stamp.Hidden || stampImage(stamp) is not { } image) continue;
                Stamps.Draw(output, image, stamp, stamp.AcrossParts ? null : Clip(stamp));
            }
        }

        // A stamp stays on the part of the model under its centre. Without a model, an outlined area does the same.
        ClipMask? Clip(SkinStamp stamp)
        {
            if (islands is not null) return islands.Around(stamp.X, stamp.Y);
            var area = recipe.Areas.FirstOrDefault(a => !a.Custom && a.Contains(stamp.X, stamp.Y));
            return area is null ? null : PaintRegions.AreaClip(area, width, height);
        }
        if (recipe.HasGrade) Grade(output, recipe.Saturation, recipe.Gamma, recipe.Contrast, options);
        return output;
    }

    /// <summary>
    /// Fills the painted colour areas that take a pattern image or a single colour, then the outlined areas and
    /// the areas added by hand in their order, then the marking stripes. A fill keeps the detail of the source
    /// texture unless it is flat: panel lines and shading show through.
    /// </summary>
    private static void ApplyFills(PixelBuffer output, PixelBuffer baseTex, SkinRecipe recipe,
        Func<string, PixelBuffer?>? fillImage, ParallelOptions options, SurfaceMap? surfaces)
    {
        static int Key(PaintRegion r) => r.Fill == FillKind.Image ? r.Image : (r.Tint.R << 16) | (r.Tint.G << 8) | r.Tint.B;

        var ct = options.CancellationToken;
        int width = output.Width, height = output.Height;
        PaintRegions.DetailField? field = null;
        PaintRegions.DetailField Field() => field ??= PaintRegions.DetailField.Build(baseTex, ct);
        var tiles = new Dictionary<int, PixelBuffer?>();

        // The pattern image at its size for this render, or null when it is not loaded.
        PixelBuffer? Tile(int index)
        {
            if (tiles.TryGetValue(index, out var ready)) return ready;
            PixelBuffer? tile = null;
            if (index >= 0 && index < recipe.Images.Length && fillImage?.Invoke(recipe.Images[index].Path) is { } image)
            {
                var spec = recipe.Images[index];
                // Scale 1 puts one image pixel on one pixel of a 4096-pixel texture.
                double k = Math.Clamp(spec.Scale, 0.02, 8) * recipe.ImageScale * Math.Max(width, height) / 4096.0;
                int tw = Math.Clamp((int)Math.Round(image.Width * k), 2, 4096);
                int th = Math.Clamp((int)Math.Round(image.Height * (double)tw / image.Width), 2, 4096);
                tile = image.Resize(tw, th);
                double mix = Math.Clamp(spec.Mix, 0, 1);
                if (mix > 0)
                {
                    tile = new PixelBuffer(tw, th, (byte[])tile.Data.Clone());
                    var d = tile.Data;
                    for (int o = 0; o < d.Length; o += 4)
                    {
                        d[o] = ToByte(d[o] + (spec.MixColor.B - d[o]) * mix);
                        d[o + 1] = ToByte(d[o + 1] + (spec.MixColor.G - d[o + 1]) * mix);
                        d[o + 2] = ToByte(d[o + 2] + (spec.MixColor.R - d[o + 2]) * mix);
                    }
                }
            }
            return tiles[index] = tile;
        }

        // A pattern image drawn once in a rectangle of the texture, with its colours premultiplied by its alpha
        // so that transparent pixels do not tint the edges when the image is reduced. The image is stretched over
        // the rectangle, or keeps its proportions and sits in the middle of it.
        (PixelBuffer Image, int Left, int Top)? Fitted(int index, (double X, double Y, double Width, double Height) bounds,
            bool keepShape)
        {
            if (index < 0 || index >= recipe.Images.Length || fillImage?.Invoke(recipe.Images[index].Path) is not { } image)
                return null;
            int left = Math.Clamp((int)Math.Round(bounds.X * width), 0, width - 1);
            int top = Math.Clamp((int)Math.Round(bounds.Y * height), 0, height - 1);
            int w = Math.Clamp((int)Math.Round((bounds.X + bounds.Width) * width) - left, 1, width - left);
            int h = Math.Clamp((int)Math.Round((bounds.Y + bounds.Height) * height) - top, 1, height - top);
            if (keepShape)
            {
                var (inner, innerHeight) = InnerSize(image.Width, image.Height, w, h);
                left += (w - inner) / 2;
                top += (h - innerHeight) / 2;
                (w, h) = (inner, innerHeight);
            }
            var spec = recipe.Images[index];
            double mix = Math.Clamp(spec.Mix, 0, 1);
            bool opaque = true;
            for (int o = 3; o < image.Data.Length && opaque; o += 4) opaque = image.Data[o] == 255;
            if (opaque && mix <= 0) return (image.Resize(w, h), left, top);
            var source = new PixelBuffer(image.Width, image.Height, (byte[])image.Data.Clone());
            var d = source.Data;
            for (int o = 0; o < d.Length; o += 4)
            {
                double a = d[o + 3] / 255.0;
                d[o] = ToByte((d[o] + (spec.MixColor.B - d[o]) * mix) * a);
                d[o + 1] = ToByte((d[o + 1] + (spec.MixColor.G - d[o + 1]) * mix) * a);
                d[o + 2] = ToByte((d[o + 2] + (spec.MixColor.R - d[o + 2]) * mix) * a);
            }
            return (source.Resize(w, h), left, top);
        }

        // Blends a fill into the output under a mask. A tile repeats over the texture and ignores its alpha; a
        // fitted image is drawn once at its place and covers the texture by its alpha.
        void Fill(float[] mask, PixelBuffer? tile, Rgb tint, bool flat, (PixelBuffer Image, int Left, int Top)? fitted = null)
        {
            var detail = flat ? null : Field();
            float mean = detail?.MeanUnder(mask) ?? 1f;
            var dst = output.Data;
            Parallel.For(0, height, options, y =>
            {
                for (int x = 0; x < width; x++)
                {
                    int i = y * width + x;
                    double m = mask[i];
                    if (m <= 0) continue;
                    double r, g, b, k = 1;
                    if (fitted is { } fit)
                    {
                        int fx = x - fit.Left, fy = y - fit.Top;
                        if (fx < 0 || fy < 0 || fx >= fit.Image.Width || fy >= fit.Image.Height) continue;
                        int t = (fy * fit.Image.Width + fx) * 4;
                        double a = fit.Image.Data[t + 3] / 255.0;
                        if (a <= 0) continue;
                        b = fit.Image.Data[t] / a; g = fit.Image.Data[t + 1] / a; r = fit.Image.Data[t + 2] / a;
                        m *= a;
                        if (detail is not null) k = detail.Paint(i, mean);
                    }
                    else if (tile is not null)
                    {
                        int t = (y % tile.Height * tile.Width + x % tile.Width) * 4;
                        b = tile.Data[t]; g = tile.Data[t + 1]; r = tile.Data[t + 2];
                        if (detail is not null) k = detail.Paint(i, mean);
                    }
                    else
                    {
                        r = tint.R; g = tint.G; b = tint.B;
                        if (detail is not null) k = detail.Shade(i, mean);
                    }
                    int o = i * 4;
                    dst[o] = ToByte(dst[o] + (b * k - dst[o]) * m);
                    dst[o + 1] = ToByte(dst[o + 1] + (g * k - dst[o + 1]) * m);
                    dst[o + 2] = ToByte(dst[o + 2] + (r * k - dst[o + 2]) * m);
                }
            });
        }

        if (recipe.RegionMask)
        {
            foreach (var (fill, key) in recipe.Regions.Where(r => r.Paint && r.Fill != FillKind.Pattern)
                         .Select(r => (r.Fill, Key: Key(r))).Distinct().ToList())
            {
                ct.ThrowIfCancellationRequested();
                var tile = fill == FillKind.Image ? Tile(key) : null;
                if (fill == FillKind.Image && tile is null) continue;
                var mask = PaintRegions.Mask(baseTex, recipe.Regions, r => r.Paint && r.Fill == fill && Key(r) == key, ct, surfaces);
                Fill(mask, tile, new Rgb((byte)(key >> 16), (byte)(key >> 8), (byte)key), flat: false);
            }
        }

        bool cover = recipe.CoverStripes && Tile(recipe.StripeImage) is not null;
        foreach (var area in recipe.Areas)
        {
            ct.ThrowIfCancellationRequested();
            if (!area.Paint || area.Fill == FillKind.Pattern) continue;
            bool image = area.Fill == FillKind.Image, fit = image && area.Fit;
            var fitted = fit ? Fitted(area.Image, area.Bounds(), area.KeepShape) : null;
            var tile = image && !fit ? Tile(area.Image) : null;
            if (image && fitted is null && tile is null) continue;
            // An area added by hand ends at its outline; the outlines of a ship profile blend over a few pixels.
            var mask = PaintRegions.PolygonMask(area.Points, width, height, ct, soft: !area.Custom);
            Fill(mask, tile, area.Tint, flat: area.Flat || (cover && area.Striped), fitted);
        }

        if (cover) Fill(PaintRegions.StripeMask(baseTex, recipe.Regions, ct), Tile(recipe.StripeImage), default, flat: true);
    }

    /// <summary>
    /// The largest size with the proportions of an image that fits inside a box, in whole pixels and at least one
    /// pixel each way.
    /// </summary>
    public static (int Width, int Height) InnerSize(int imageWidth, int imageHeight, int boxWidth, int boxHeight)
    {
        if (imageWidth <= 0 || imageHeight <= 0) return (Math.Max(1, boxWidth), Math.Max(1, boxHeight));
        double scale = Math.Min((double)boxWidth / imageWidth, (double)boxHeight / imageHeight);
        return (Math.Clamp((int)Math.Round(imageWidth * scale), 1, Math.Max(1, boxWidth)),
            Math.Clamp((int)Math.Round(imageHeight * scale), 1, Math.Max(1, boxHeight)));
    }

    /// <summary>Renders the generated pattern with its weathering, composited onto the source texture when there is one.</summary>
    private static PixelBuffer RenderPattern(SkinRecipe recipe, int width, int height, PixelBuffer? baseTex, int samples,
        ParallelOptions options, SurfaceMap? surfaces = null)
    {
        var ct = options.CancellationToken;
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
        double meanLuma = baseTex is null ? 1 : Math.Max(0.05, baseTex.MeanLuma());
        var output = new PixelBuffer(width, height);
        var dst = output.Data;
        double fade = recipe.Fade, rust = recipe.Rust, grime = recipe.Grime, plating = recipe.Plating;
        double opacity = recipe.Opacity;
        var blend = baseTex is null ? BlendMode.Replace : recipe.Blend;
        // With a region mask the pattern goes on the selected colour areas only and takes its detail from the
        // surroundings of each pixel, so decks, the waterline band, and markings keep the source pixels.
        float[]? mask = baseTex is not null && recipe.RegionMask && recipe.Regions.Length > 0
            ? PaintRegions.Mask(baseTex, recipe.Regions, r => r.Paint && r.Fill == FillKind.Pattern, ct, surfaces)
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
