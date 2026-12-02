namespace WorldOfSkins.Core;

/// <summary>
/// Builds the group of files the game client loads for one texture. The client streams color
/// textures from single-level files (.dd0 largest, then .dd1 and .dd2, each half the size of the
/// previous one) and a .dds file that holds the smallest size with a full mip chain. All files
/// of the group have to be replaced together.
/// </summary>
public static class GameTextureSet
{
    public const int BaseSize = 512;
    public const long MaxOriginalBytes = 256L * 1024 * 1024;
    public static readonly IReadOnlyList<string> Extensions = [".dd0", ".dd1", ".dd2", ".dds"];

    /// <summary>Returns the files of the group that exist next to <paramref name="texturePath"/>.</summary>
    public static IReadOnlyList<string> FindSiblings(string? texturePath)
    {
        if (string.IsNullOrWhiteSpace(texturePath)) return [];
        return Extensions.Select(ext => Path.ChangeExtension(texturePath, ext)).Where(File.Exists).ToList();
    }

    /// <summary>
    /// True when the files form a group as the client ships it: each file smaller than the one before,
    /// and a mip chain in the .dds file. Copies of one file under several extensions fail this check.
    /// </summary>
    public static bool IsConsistent(IReadOnlyList<string> files)
    {
        int previous = int.MaxValue;
        Span<byte> header = stackalloc byte[32];
        foreach (string file in files)
        {
            using var stream = File.OpenRead(file);
            if (stream.Read(header) < 32 || header[0] != 'D' || header[1] != 'D' || header[2] != 'S' || header[3] != ' ') return false;
            int width = BitConverter.ToInt32(header[16..]), mips = BitConverter.ToInt32(header[28..]);
            if (width <= 0 || width >= previous) return false;
            bool last = Path.GetExtension(file).Equals(".dds", StringComparison.OrdinalIgnoreCase);
            if (last && files.Count > 1 && mips <= 1) return false;
            previous = width;
        }
        return files.Count > 0;
    }

    /// <summary>Returns the largest file of the group next to the given file, or the file itself.</summary>
    public static string LargestSibling(string texturePath)
    {
        string ext = Path.GetExtension(texturePath).ToLowerInvariant();
        if (!Extensions.Contains(ext)) return texturePath;
        return FindSiblings(texturePath).FirstOrDefault() ?? texturePath;
    }

    /// <summary>
    /// Encodes the image once for each original file, keeping each original's header, size, and mip count.
    /// </summary>
    /// <returns>File contents keyed by extension.</returns>
    public static Dictionary<string, byte[]> BuildFromOriginals(PixelBuffer image, IReadOnlyList<string> originals)
    {
        var files = new Dictionary<string, byte[]>(StringComparer.OrdinalIgnoreCase);
        foreach (string original in originals)
        {
            if (new FileInfo(original).Length > MaxOriginalBytes)
                throw new InvalidDataException($"{Path.GetFileName(original)} is larger than 256 MB.");
            files[Path.GetExtension(original).ToLowerInvariant()] = Dds.EncodeLike(image, File.ReadAllBytes(original));
        }
        return files;
    }

    /// <summary>
    /// Encodes a group without originals: halves the image until its longer side is
    /// <see cref="BaseSize"/>, with at most three streaming files.
    /// </summary>
    public static Dictionary<string, byte[]> BuildSynthetic(PixelBuffer image, DdsFormat format)
    {
        int parts = 0;
        for (int side = Math.Max(image.Width, image.Height); side > BaseSize && parts < 3; side /= 2) parts++;
        var files = new Dictionary<string, byte[]>(StringComparer.OrdinalIgnoreCase);
        var level = image;
        for (int i = 0; i < parts; i++)
        {
            files[Extensions[i]] = Dds.EncodeGame(level, format, mipChain: false, parts: 0);
            level = level.Half();
        }
        files[".dds"] = Dds.EncodeGame(level, format, mipChain: true, parts);
        return files;
    }
}
