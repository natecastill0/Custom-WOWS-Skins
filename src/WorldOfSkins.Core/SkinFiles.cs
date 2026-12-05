using System.IO.Compression;
using System.Text.RegularExpressions;

namespace WorldOfSkins.Core;

/// <summary>What a file is used for in a skin.</summary>
public enum SkinFileKind
{
    Unknown,

    /// <summary>A colour texture of the ship (<c>_a</c>), or any other image to paint on.</summary>
    Texture,

    /// <summary>A texture of the ship that is not a colour texture: normal, metal-gloss, or ambient occlusion map.</summary>
    OtherMap,

    Model,

    /// <summary>An image that tiles over an area.</summary>
    Pattern,

    /// <summary>An image placed once, such as a character or an emblem.</summary>
    Stamp,

    Archive,
    Skin,
}

/// <summary>Sorts files by their names and reads ZIP archives of game files.</summary>
public static partial class SkinFiles
{
    public const long MaxEntryBytes = 512L * 1024 * 1024;
    public const long MaxArchiveBytes = 3L * 1024 * 1024 * 1024;
    public const int MaxEntries = 20000;

    private static readonly string[] ImageExtensions = [".png", ".jpg", ".jpeg", ".bmp", ".tif", ".tiff"];

    [GeneratedRegex(@" \(\d+\)(?=\.[^.]+$)")]
    private static partial Regex CopySuffix();

    [GeneratedRegex(@"_a_\d+(?=\.[^.]+$)")]
    private static partial Regex DownloadSuffix();

    [GeneratedRegex(@"^(.+)_camo_\d+$", RegexOptions.IgnoreCase)]
    private static partial Regex CamouflageStem();

    /// <summary>
    /// For the colour mask of a camouflage (<c>ASB017_Montana_camo_01.dds</c>), the name of the colour texture
    /// of the same part of the ship (<c>ASB017_Montana_a</c>). Null for any other file. The game reads the red,
    /// green, and blue of a mask as the places of the colours of a camouflage, so a mask is not a texture to
    /// paint a skin on.
    /// </summary>
    public static string? CamouflageMaskOf(string path)
    {
        string name = Normalize(Path.GetFileName(path));
        if (!GameTextureSet.Extensions.Contains(Path.GetExtension(name).ToLowerInvariant())) return null;
        var match = CamouflageStem().Match(Path.GetFileNameWithoutExtension(name));
        return match.Success ? match.Groups[1].Value + "_a" : null;
    }

    /// <summary>
    /// Removes what browsers add to the name of a second download: <c>name (1).png</c> and <c>name_a_1.dd0</c>.
    /// </summary>
    public static string Normalize(string fileName) => DownloadSuffix().Replace(CopySuffix().Replace(fileName, ""), "_a");

    public static SkinFileKind Classify(string path)
    {
        string name = Normalize(Path.GetFileName(path));
        string extension = Path.GetExtension(name).ToLowerInvariant();
        string stem = Path.GetFileNameWithoutExtension(name).ToLowerInvariant();
        if (extension is ".glb" or ".obj") return SkinFileKind.Model;
        if (extension == ".zip") return SkinFileKind.Archive;
        if (extension == ".wosskin") return SkinFileKind.Skin;
        if (GameTextureSet.Extensions.Contains(extension))
            return stem.EndsWith("_n") || stem.EndsWith("_mg") || stem.EndsWith("_ao") ? SkinFileKind.OtherMap : SkinFileKind.Texture;
        if (!ImageExtensions.Contains(extension)) return SkinFileKind.Unknown;
        // A game texture converted to an ordinary image keeps its suffix: _a for the colour texture.
        if (stem.EndsWith("_a")) return SkinFileKind.Texture;
        bool gameName = stem.Length > 6 && stem[..3].All(char.IsAsciiLetter) && stem[3..6].All(char.IsAsciiDigit);
        if (gameName && (stem.EndsWith("_n") || stem.EndsWith("_mg") || stem.EndsWith("_ao"))) return SkinFileKind.OtherMap;
        return stem.Contains("pattern") ? SkinFileKind.Pattern : SkinFileKind.Stamp;
    }

    /// <summary>
    /// The part of a pattern file name that says what it is for: <c>hull</c> for <c>hull_pattern.png</c>, or null.
    /// </summary>
    public static string? PatternRole(string path)
    {
        string stem = Path.GetFileNameWithoutExtension(Normalize(Path.GetFileName(path))).ToLowerInvariant();
        int at = stem.IndexOf("pattern", StringComparison.Ordinal);
        if (at <= 0) return null;
        string role = stem[..at].Trim('_', '-', ' ', '.');
        return role.Length == 0 ? null : role;
    }

    /// <summary>Index of the pattern image slot a file belongs to by its name, or -1.</summary>
    public static int PatternSlot(IReadOnlyList<PatternImage> images, string path)
    {
        if (PatternRole(path) is not { } role) return -1;
        for (int i = 0; i < images.Count; i++)
        {
            if (images[i].Name is { } name && name.StartsWith(role, StringComparison.OrdinalIgnoreCase)) return i;
        }
        return -1;
    }

    /// <summary>
    /// True when an image looks like a coloured test grid instead of a ship texture: its pixels are strongly
    /// coloured on average. Ship paint is close to grey.
    /// </summary>
    public static bool LooksLikeTestGrid(PixelBuffer image)
    {
        var data = image.Data;
        long spread = 0, count = 0;
        for (int i = 0; i + 3 < data.Length; i += 4 * 997)
        {
            int b = data[i], g = data[i + 1], r = data[i + 2];
            spread += Math.Max(r, Math.Max(g, b)) - Math.Min(r, Math.Min(g, b));
            count++;
        }
        return count > 0 && spread / (double)count > 80;
    }

    /// <summary>
    /// Copies the files of a ZIP archive that a skin can use into a folder: colour textures, models, pattern and
    /// stamp images, and skin files. Folders inside the archive are not kept. Of several files with one name, a
    /// copy outside <c>res_mods</c> wins, because files there may already be modified.
    /// </summary>
    /// <returns>Paths of the files written.</returns>
    public static IReadOnlyList<string> ExtractArchive(string archivePath, string folder)
    {
        if (new FileInfo(archivePath).Length > MaxArchiveBytes) throw new InvalidDataException("The ZIP file is larger than 3 GB.");
        using var zip = ZipFile.OpenRead(archivePath);
        if (zip.Entries.Count > MaxEntries) throw new InvalidDataException("The ZIP file holds too many files.");

        var chosen = new Dictionary<string, ZipArchiveEntry>(StringComparer.OrdinalIgnoreCase);
        foreach (var entry in zip.Entries)
        {
            string inner = entry.FullName.Replace('\\', '/');
            if (inner.EndsWith('/') || inner.Contains("__MACOSX/", StringComparison.Ordinal)) continue;
            string name = Normalize(Path.GetFileName(inner));
            if (name.Length == 0 || name.StartsWith('.') || name.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0) continue;
            if (Classify(name) is SkinFileKind.Unknown or SkinFileKind.OtherMap or SkinFileKind.Archive) continue;
            if (entry.Length > MaxEntryBytes) continue;
            bool modded = inner.Contains("res_mods/", StringComparison.OrdinalIgnoreCase);
            if (!chosen.TryGetValue(name, out var have)
                || (have.FullName.Replace('\\', '/').Contains("res_mods/", StringComparison.OrdinalIgnoreCase) && !modded))
                chosen[name] = entry;
        }

        Directory.CreateDirectory(folder);
        string root = Path.GetFullPath(folder);
        var written = new List<string>();
        long total = 0;
        foreach (var (name, entry) in chosen.OrderBy(pair => pair.Key, StringComparer.OrdinalIgnoreCase))
        {
            total += entry.Length;
            if (total > MaxArchiveBytes) throw new InvalidDataException("The files in the ZIP are larger than 3 GB together.");
            string target = Path.GetFullPath(Path.Combine(root, name));
            if (!target.StartsWith(root + Path.DirectorySeparatorChar, StringComparison.Ordinal)) continue;
            using var source = entry.Open();
            using var destination = File.Create(target);
            // The declared size can be wrong; stop at the limit whatever the entry says.
            var buffer = new byte[81920];
            long copied = 0;
            int read;
            while ((read = source.Read(buffer, 0, buffer.Length)) > 0)
            {
                copied += read;
                if (copied > MaxEntryBytes) throw new InvalidDataException($"{name} in the ZIP is larger than 512 MB.");
                destination.Write(buffer, 0, read);
            }
            written.Add(target);
        }
        return written;
    }
}
