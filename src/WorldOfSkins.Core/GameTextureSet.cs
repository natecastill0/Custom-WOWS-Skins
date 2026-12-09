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

    /// <summary>One file of a group to write.</summary>
    /// <param name="Extension">Extension with its dot, lower case.</param>
    /// <param name="MipChain">True for the .dds file, which holds every smaller size.</param>
    /// <param name="Parts">Number of streaming files that accompany the .dds file.</param>
    /// <param name="Original">Original file whose header and size are copied, or null to write a generated header.</param>
    public sealed record GroupFile(string Extension, int Width, int Height, bool MipChain, int Parts, string? Original);

    /// <summary>
    /// True when the files are a whole group: consistent, with the .dds file, and each file half the size of the
    /// one before. A group with a file missing in the middle or at the end fails.
    /// </summary>
    public static bool IsComplete(IReadOnlyList<string> files)
    {
        if (files.Count == 0 || !IsConsistent(files)) return false;
        if (!Path.GetExtension(files[^1]).Equals(".dds", StringComparison.OrdinalIgnoreCase)) return false;
        int previous = 0;
        foreach (string file in files)
        {
            if (ReadHeader(file) is not { } header) return false;
            if (previous != 0 && header.Width * 2 != previous) return false;
            previous = header.Width;
        }
        return true;
    }

    /// <summary>
    /// Lists the files to write for a texture of the given size. A whole group of originals is copied as it is.
    /// Otherwise the group follows the client's layout (halved until 512 pixels, at most three streaming files),
    /// and each file takes the header of the original that fits it, when there is one. The client needs every
    /// file of the group replaced, so the files without an original are written too.
    /// </summary>
    public static IReadOnlyList<GroupFile> Plan(int width, int height, IReadOnlyList<string> siblings)
    {
        var plan = new List<GroupFile>();
        if (IsComplete(siblings))
        {
            foreach (string file in siblings)
            {
                var header = ReadHeader(file)!.Value;
                plan.Add(new GroupFile(Path.GetExtension(file).ToLowerInvariant(), header.Width, header.Height, header.Mips > 1, header.Parts, file));
            }
            return plan;
        }

        int parts = 0;
        for (int side = Math.Max(width, height); side > BaseSize && parts < 3; side /= 2) parts++;
        for (int i = 0; i <= parts; i++)
        {
            bool last = i == parts;
            string extension = last ? ".dds" : Extensions[i];
            int w = Math.Max(1, width >> i), h = Math.Max(1, height >> i);
            string? original = siblings.FirstOrDefault(f => Path.GetExtension(f).Equals(extension, StringComparison.OrdinalIgnoreCase));
            if (original is not null && !(ReadHeader(original) is { } header && header.Width == w && header.Height == h && header.Mips > 1 == last))
                original = null;
            plan.Add(new GroupFile(extension, w, h, last, last ? parts : 0, original));
        }
        return plan;
    }

    /// <summary>
    /// Returns the compression of the first compressed original in the plan, or null when the plan has no original
    /// or only uncompressed ones.
    /// </summary>
    /// <exception cref="NotSupportedException">An original uses a format that cannot be written.</exception>
    public static DdsFormat? FormatOf(IReadOnlyList<GroupFile> plan)
    {
        Span<byte> header = stackalloc byte[148];
        DdsFormat? found = null;
        foreach (var file in plan)
        {
            if (file.Original is null) continue;
            int read;
            using (var stream = File.OpenRead(file.Original)) read = stream.Read(header);
            if (!Dds.TryGetFormat(header[..read], out var format))
                throw new NotSupportedException($"{Path.GetFileName(file.Original)} uses a format that cannot be written. Nothing was converted.");
            if (format != DdsFormat.Bgra8) found ??= format;
        }
        return found;
    }

    /// <summary>Encodes the image once for each file of the plan.</summary>
    /// <param name="format">Compression to use when the plan has no original. With originals, every file takes theirs.</param>
    /// <returns>File contents keyed by extension.</returns>
    public static Dictionary<string, byte[]> Build(PixelBuffer image, IReadOnlyList<GroupFile> plan, DdsFormat format)
    {
        format = FormatOf(plan) ?? format;
        var files = new Dictionary<string, byte[]>(StringComparer.OrdinalIgnoreCase);
        foreach (var file in plan)
        {
            if (file.Original is not null)
            {
                if (new FileInfo(file.Original).Length > MaxOriginalBytes)
                    throw new InvalidDataException($"{Path.GetFileName(file.Original)} is larger than 256 MB.");
                files[file.Extension] = Dds.EncodeLike(image, File.ReadAllBytes(file.Original));
            }
            else
            {
                var level = image.Width == file.Width && image.Height == file.Height ? image : image.Resize(file.Width, file.Height);
                files[file.Extension] = Dds.EncodeGame(level, format, file.MipChain, file.Parts);
            }
        }
        return files;
    }

    private static (int Width, int Height, int Mips, int Parts)? ReadHeader(string file)
    {
        Span<byte> header = stackalloc byte[36];
        try
        {
            using var stream = File.OpenRead(file);
            if (stream.Read(header) < 36 || header[0] != 'D' || header[1] != 'D' || header[2] != 'S' || header[3] != ' ') return null;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return null;
        }
        int height = BitConverter.ToInt32(header[12..]), width = BitConverter.ToInt32(header[16..]);
        if (width <= 0 || height <= 0) return null;
        return (width, height, BitConverter.ToInt32(header[28..]), BitConverter.ToInt32(header[32..]));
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
