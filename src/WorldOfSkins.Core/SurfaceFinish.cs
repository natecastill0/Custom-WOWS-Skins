namespace WorldOfSkins.Core;

/// <summary>
/// Changes the gloss and metal map (<c>_mg</c>) and the normal map (<c>_n</c>) of a color texture (<c>_a</c>) of
/// the game for its painted areas. The game stores gloss in the red channel of <c>_mg</c> and metal in green; blue and
/// alpha are kept. The normal map holds the X and Y of the normal in red and green; blue and alpha are kept.
/// </summary>
public static class SurfaceFinish
{
    /// <summary>Suffix of the gloss and metal map, and of the normal map, in place of <c>_a</c>.</summary>
    public const string GlossSuffix = "_mg", NormalSuffix = "_n";

    /// <summary>
    /// The path of a map of the group of a color texture: <c>X_a.dd0</c> gives <c>X_mg.dd0</c>. Null when the name
    /// does not end in <c>_a</c>.
    /// </summary>
    public static string? MapPath(string colorPath, string suffix)
    {
        // Works on file paths and on paths inside res_mods alike: the folder part is kept as it is written.
        int name = Math.Max(colorPath.LastIndexOf('/'), colorPath.LastIndexOf('\\')) + 1;
        int dot = colorPath.LastIndexOf('.');
        if (dot < name) dot = colorPath.Length;
        string stem = colorPath[name..dot];
        if (!stem.EndsWith("_a", StringComparison.OrdinalIgnoreCase)) return null;
        return colorPath[..name] + stem[..^2] + suffix + colorPath[dot..];
    }

    /// <summary>
    /// Decodes the file of a map group whose size is closest to <paramref name="side"/> pixels without going under it,
    /// or the largest file when every file is smaller.
    /// </summary>
    public static PixelBuffer LoadLevel(IReadOnlyList<string> files, int side)
    {
        if (files.Count == 0) throw new ArgumentException("No files.", nameof(files));
        string pick = files[0];
        foreach (string file in files)
        {
            var header = new byte[20];
            using (var stream = File.OpenRead(file))
            {
                if (stream.Read(header) < 20) continue;
            }
            int width = BitConverter.ToInt32(header, 16);
            if (width >= side) pick = file;
        }
        if (new FileInfo(pick).Length > GameTextureSet.MaxOriginalBytes)
            throw new InvalidDataException($"{Path.GetFileName(pick)} is larger than 256 MB.");
        return Dds.Decode(File.ReadAllBytes(pick));
    }

    /// <summary>The files of the group of a map next to a color texture, largest first.</summary>
    public static IReadOnlyList<string> MapFiles(string? colorPath, string suffix) =>
        colorPath is not null && MapPath(colorPath, suffix) is { } path ? GameTextureSet.FindSiblings(path) : [];

    public static bool ChangesFinish(IEnumerable<PaintRegion> regions) => regions.Any(r => r.ChangesFinish);

    public static bool ChangesDepth(IEnumerable<PaintRegion> regions) => regions.Any(r => r.ChangesDepth);

    /// <summary>Moves a value toward 0 (for a change below 0) or 255 (above 0) by the change times the weight.</summary>
    public static byte Shift(byte value, double change, double weight)
    {
        double k = Math.Clamp(change, -1, 1) * Math.Clamp(weight, 0, 1);
        double v = k >= 0 ? value + (255 - value) * k : value * (1 + k);
        return (byte)Math.Clamp((int)Math.Round(v), 0, 255);
    }

    /// <summary>
    /// Applies the gloss and metal of the painted areas to a level of the <c>_mg</c> map. The areas are found on
    /// <paramref name="color"/>, the original color texture, at the size of the level.
    /// </summary>
    public static PixelBuffer GlossMetal(PixelBuffer map, PixelBuffer color, IReadOnlyList<PaintRegion> regions,
        SurfaceMap? surfaces = null, CancellationToken ct = default)
    {
        var source = color.Width == map.Width && color.Height == map.Height ? color : color.Resize(map.Width, map.Height);
        foreach (var (gloss, metal) in regions.Where(r => r.ChangesFinish).Select(r => (r.Gloss, r.Metal)).Distinct().ToList())
        {
            ct.ThrowIfCancellationRequested();
            var mask = PaintRegions.Mask(source, regions, r => r.ChangesFinish && r.Gloss == gloss && r.Metal == metal, ct, surfaces);
            var d = map.Data;
            for (int i = 0; i < mask.Length; i++)
            {
                float m = mask[i];
                if (m <= 0) continue;
                d[i * 4 + 2] = Shift(d[i * 4 + 2], gloss, m);
                d[i * 4 + 1] = Shift(d[i * 4 + 1], metal, m);
            }
        }
        return map;
    }

    /// <summary>
    /// Adds the relief of the fills of the painted areas to a level of the <c>_n</c> map. The relief is the change
    /// of brightness from <paramref name="color"/>, the original color texture, to <paramref name="skin"/>, the
    /// texture with the skin: the edges of a pattern read as steps in the plating.
    /// </summary>
    public static PixelBuffer Depth(PixelBuffer map, PixelBuffer color, PixelBuffer skin, IReadOnlyList<PaintRegion> regions,
        SurfaceMap? surfaces = null, CancellationToken ct = default)
    {
        int w = map.Width, h = map.Height;
        var source = color.Width == w && color.Height == h ? color : color.Resize(w, h);
        var painted = skin.Width == w && skin.Height == h ? skin : skin.Resize(w, h);
        var height = new float[w * h];
        var strength = new float[w * h];
        foreach (double depth in regions.Where(r => r.ChangesDepth).Select(r => r.Depth).Distinct().ToList())
        {
            ct.ThrowIfCancellationRequested();
            var mask = PaintRegions.Mask(source, regions, r => r.ChangesDepth && r.Depth == depth, ct, surfaces);
            for (int i = 0; i < mask.Length; i++)
            {
                if (mask[i] <= 0) continue;
                strength[i] = Math.Max(strength[i], mask[i] * (float)Math.Clamp(depth, 0, 1));
            }
        }
        // The relief is the change of brightness the skin makes, smoothed with the pixels inside the areas only: the
        // outline of an area, where the paint meets a part that keeps its own colors, makes no step. The smoothing
        // spans the same fraction of the texture at every level of the map, and a step of the full range of
        // brightness tilts the normal by about 45 degrees at full strength.
        var inside = new float[w * h];
        for (int i = 0; i < inside.Length; i++)
        {
            if (strength[i] <= 0) continue;
            inside[i] = 1;
            height[i] = (Luma(painted.Data, i) - Luma(source.Data, i)) / 255f;
        }
        int radius = Math.Max(1, (int)Math.Round(Math.Max(w, h) / 1024.0 * 2));
        var sum = Blur(height, w, h, radius);
        var weight = Blur(inside, w, h, radius);
        for (int i = 0; i < height.Length; i++) height[i] = weight[i] > 1e-4f ? sum[i] / weight[i] : 0;
        float scale = 2 * radius + 1;
        var d = map.Data;
        Parallel.For(0, h, y =>
        {
            for (int x = 0; x < w; x++)
            {
                int i = y * w + x;
                if (strength[i] <= 0) continue;
                float dx = (height[y * w + Math.Min(x + 1, w - 1)] - height[y * w + Math.Max(x - 1, 0)]) * 0.5f;
                float dy = (height[Math.Min(y + 1, h - 1) * w + x] - height[Math.Max(y - 1, 0) * w + x]) * 0.5f;
                float k = strength[i] * scale;
                float nx = d[i * 4 + 2] / 127.5f - 1 - dx * k, ny = d[i * 4 + 1] / 127.5f - 1 - dy * k;
                float len = MathF.Sqrt(nx * nx + ny * ny);
                if (len > 0.97f) { nx *= 0.97f / len; ny *= 0.97f / len; }
                d[i * 4 + 2] = (byte)Math.Clamp((int)MathF.Round((nx + 1) * 127.5f), 0, 255);
                d[i * 4 + 1] = (byte)Math.Clamp((int)MathF.Round((ny + 1) * 127.5f), 0, 255);
            }
        });
        return map;
    }

    private static float[] Blur(float[] source, int w, int h, int radius)
    {
        var across = new float[source.Length];
        var result = new float[source.Length];
        float k = 1f / (2 * radius + 1);
        Parallel.For(0, h, y =>
        {
            for (int x = 0; x < w; x++)
            {
                float sum = 0;
                for (int t = -radius; t <= radius; t++) sum += source[y * w + Math.Clamp(x + t, 0, w - 1)];
                across[y * w + x] = sum * k;
            }
        });
        Parallel.For(0, h, y =>
        {
            for (int x = 0; x < w; x++)
            {
                float sum = 0;
                for (int t = -radius; t <= radius; t++) sum += across[Math.Clamp(y + t, 0, h - 1) * w + x];
                result[y * w + x] = sum * k;
            }
        });
        return result;
    }

    private static float Luma(byte[] d, int i) => 0.299f * d[i * 4 + 2] + 0.587f * d[i * 4 + 1] + 0.114f * d[i * 4];

    /// <summary>
    /// Writes changed copies of the files of a map group. Each file keeps the header, format, size, and mip count of
    /// its original, and the blocks that the change leaves as they were keep their bytes.
    /// </summary>
    /// <param name="files">The originals of the group, as <see cref="MapFiles"/> lists them.</param>
    /// <param name="edit">Changes one decoded level, at its own size.</param>
    /// <returns>File contents keyed by extension, in lower case with the dot.</returns>
    /// <exception cref="NotSupportedException">A file uses a format that cannot be written. Nothing is converted.</exception>
    public static Dictionary<string, byte[]> EditGroup(IReadOnlyList<string> files, Func<PixelBuffer, PixelBuffer> edit)
    {
        var result = new Dictionary<string, byte[]>(StringComparer.OrdinalIgnoreCase);
        foreach (string file in files)
        {
            if (new FileInfo(file).Length > GameTextureSet.MaxOriginalBytes)
                throw new InvalidDataException($"{Path.GetFileName(file)} is larger than 256 MB.");
            try
            {
                result[Path.GetExtension(file).ToLowerInvariant()] = Dds.EditLike(File.ReadAllBytes(file), edit);
            }
            catch (NotSupportedException ex)
            {
                throw new NotSupportedException($"{Path.GetFileName(file)}: {ex.Message} Nothing was converted.", ex);
            }
        }
        return result;
    }

    /// <summary>
    /// Converts a <c>_mg</c> map to the metal and roughness layout of glTF that the preview reads: roughness in green
    /// (255 minus gloss), metal in blue.
    /// </summary>
    public static PixelBuffer ToMetalRoughness(PixelBuffer map)
    {
        var result = new PixelBuffer(map.Width, map.Height);
        var s = map.Data;
        var d = result.Data;
        for (int i = 0; i < s.Length; i += 4)
        {
            d[i] = s[i + 1];
            d[i + 1] = (byte)(255 - s[i + 2]);
            d[i + 2] = 0;
            d[i + 3] = 255;
        }
        return result;
    }

    /// <summary>Converts a <c>_n</c> map to a normal map with Z in blue, as the preview reads it.</summary>
    public static PixelBuffer ToNormal(PixelBuffer map)
    {
        var result = new PixelBuffer(map.Width, map.Height);
        var s = map.Data;
        var d = result.Data;
        for (int i = 0; i < s.Length; i += 4)
        {
            float x = s[i + 2] / 127.5f - 1, y = s[i + 1] / 127.5f - 1;
            float z = MathF.Sqrt(Math.Max(0, 1 - x * x - y * y));
            d[i] = (byte)Math.Clamp((int)MathF.Round((z + 1) * 127.5f), 0, 255);
            d[i + 1] = s[i + 1];
            d[i + 2] = s[i + 2];
            d[i + 3] = 255;
        }
        return result;
    }
}
