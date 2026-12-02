using System.IO.Compression;

namespace WorldOfSkins.Core;

/// <summary>One file of a built skin.</summary>
/// <param name="RelativePath">Path inside the game's <c>res_mods</c> folder, with forward slashes.</param>
public sealed record PackageFile(string RelativePath, byte[] Data);

/// <summary>Writes the files of a built skin in the folder layout of the game's <c>res_mods</c> folder.</summary>
public static class SkinPackage
{
    /// <summary>Folder at the top of a package. Its content is merged into the game's folder of the same name.</summary>
    public const string Root = "res_mods";

    /// <summary>
    /// Lists the files of one texture: the contents keyed by extension, next to each other at the texture path.
    /// The largest file comes first.
    /// </summary>
    public static IReadOnlyList<PackageFile> Files(string relativeDdsPath, IReadOnlyDictionary<string, byte[]> filesByExtension)
    {
        string relative = ModInstaller.NormalizeRelative(relativeDdsPath);
        string stem = relative[..^4];
        static int Order(string extension)
        {
            int at = GameTextureSet.Extensions.ToList().FindIndex(e => e.Equals(extension, StringComparison.OrdinalIgnoreCase));
            return at < 0 ? int.MaxValue : at;
        }

        var files = new List<PackageFile>();
        foreach (var (extension, data) in filesByExtension.OrderBy(pair => Order(pair.Key)).ThenBy(pair => pair.Key, StringComparer.OrdinalIgnoreCase))
        {
            if (extension.Length < 2 || extension[0] != '.' || !extension.Skip(1).All(char.IsAsciiLetterOrDigit))
                throw new ArgumentException($"\"{extension}\" is not a file extension.");
            files.Add(new PackageFile(stem + extension.ToLowerInvariant(), data));
        }
        return files;
    }

    /// <summary>Writes a ZIP file whose entries start at <c>res_mods/</c>.</summary>
    public static void WriteZip(string zipPath, IEnumerable<PackageFile> files)
    {
        using var stream = File.Create(zipPath);
        using var zip = new ZipArchive(stream, ZipArchiveMode.Create);
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var file in files)
        {
            string name = Root + "/" + Checked(file.RelativePath);
            if (!seen.Add(name)) throw new ArgumentException($"Two textures of the skin are written to {name}.");
            // Compressed textures shrink little; favour speed.
            var entry = zip.CreateEntry(name, CompressionLevel.Fastest);
            using var target = entry.Open();
            target.Write(file.Data);
        }
    }

    /// <summary>Writes the files below <c>res_mods</c> in the given folder and returns their paths.</summary>
    public static IReadOnlyList<string> WriteFolder(string folder, IEnumerable<PackageFile> files)
    {
        string root = Path.GetFullPath(Path.Combine(folder, Root));
        var written = new List<string>();
        foreach (var file in files)
        {
            string target = Path.GetFullPath(Path.Combine(root, Checked(file.RelativePath).Replace('/', Path.DirectorySeparatorChar)));
            if (!target.StartsWith(root + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase))
                throw new ArgumentException("The texture path must stay inside res_mods.");
            if (written.Contains(target, StringComparer.OrdinalIgnoreCase))
                throw new ArgumentException($"Two textures of the skin are written to {file.RelativePath}.");
            Directory.CreateDirectory(Path.GetDirectoryName(target)!);
            File.WriteAllBytes(target, file.Data);
            written.Add(target);
        }
        return written;
    }

    private static string Checked(string relativePath)
    {
        string path = relativePath.Replace('\\', '/').TrimStart('/');
        var parts = path.Split('/', StringSplitOptions.RemoveEmptyEntries);
        char[] invalid = Path.GetInvalidFileNameChars();
        if (parts.Length == 0 || path.Contains(':') || parts.Any(p => p is "." or ".." || p.IndexOfAny(invalid) >= 0))
            throw new ArgumentException("The texture path must stay inside res_mods.");
        return string.Join('/', parts);
    }
}
