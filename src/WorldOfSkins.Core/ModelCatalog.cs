namespace WorldOfSkins.Core;

/// <summary>A model file in the models folder.</summary>
/// <param name="Path">Full path of the file.</param>
/// <param name="Name">Path inside the models folder without the extension, as shown in lists.</param>
public sealed record ModelEntry(string Path, string Name)
{
    public override string ToString() => Name;
}

/// <summary>Lists the binary glTF files of a folder.</summary>
public static class ModelCatalog
{
    /// <summary>Largest number of files listed.</summary>
    public const int MaxEntries = 2000;

    /// <summary>Returns the .glb files of a folder and its subfolders, sorted by name. A missing folder gives an empty list.</summary>
    public static IReadOnlyList<ModelEntry> Find(string? folder)
    {
        if (string.IsNullOrWhiteSpace(folder)) return [];
        try
        {
            string root = Path.GetFullPath(folder);
            if (!Directory.Exists(root)) return [];
            var options = new EnumerationOptions
            {
                RecurseSubdirectories = true,
                MaxRecursionDepth = 4,
                IgnoreInaccessible = true,
                MatchCasing = MatchCasing.CaseInsensitive,
                AttributesToSkip = FileAttributes.Hidden | FileAttributes.System | FileAttributes.ReparsePoint,
            };
            return Directory.EnumerateFiles(root, "*.glb", options)
                .Take(MaxEntries)
                .Select(file => new ModelEntry(file, Path.ChangeExtension(Path.GetRelativePath(root, file), null)))
                .OrderBy(entry => entry.Name, StringComparer.OrdinalIgnoreCase)
                .ToList();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException
                                       or NotSupportedException or System.Security.SecurityException)
        {
            return [];
        }
    }

    /// <summary>
    /// Returns the model whose file name fits a texture file name: one contains the other once letters and digits
    /// alone are compared (<c>Lepanto.glb</c> fits <c>ISB007_Lepanto_1945_a.dd0</c>). The longest fitting name wins.
    /// </summary>
    public static ModelEntry? Match(IReadOnlyList<ModelEntry> entries, string? textureFile)
    {
        if (string.IsNullOrEmpty(textureFile)) return null;
        string stem = Path.GetFileNameWithoutExtension(textureFile);
        if (stem.EndsWith("_a", StringComparison.OrdinalIgnoreCase)) stem = stem[..^2];
        string texture = Letters(stem);
        if (texture.Length < 3) return null;

        ModelEntry? best = null;
        int bestLength = 0;
        foreach (var entry in entries)
        {
            string model = Letters(Path.GetFileNameWithoutExtension(entry.Path));
            if (model.Length < 3 || model.Length <= bestLength) continue;
            if (texture.Contains(model, StringComparison.Ordinal) || model.Contains(texture, StringComparison.Ordinal))
            {
                best = entry;
                bestLength = model.Length;
            }
        }
        return best;
    }

    /// <summary>
    /// Returns the texture of a model that a texture file replaces: the names are equal once the <c>_a</c> of the
    /// file and the <c>_skinned</c> that model exports add to gun textures are dropped.
    /// </summary>
    public static string? TextureKey(IEnumerable<string> keys, string? textureFile)
    {
        if (string.IsNullOrEmpty(textureFile)) return null;
        static string Bare(string name)
        {
            // Some exports keep the file extension in the image name.
            string extension = Path.GetExtension(name).ToLowerInvariant();
            if (extension is ".png" or ".jpg" or ".jpeg" or ".dds" or ".dd0" or ".tga") name = name[..^extension.Length];
            if (name.EndsWith("_skinned", StringComparison.OrdinalIgnoreCase)) name = name[..^8];
            return name.EndsWith("_a", StringComparison.OrdinalIgnoreCase) ? name[..^2] : name;
        }

        string wanted = Bare(Path.GetFileNameWithoutExtension(SkinFiles.Normalize(Path.GetFileName(textureFile))));
        if (wanted.Length == 0) return null;
        return keys.FirstOrDefault(key => Bare(key).Equals(wanted, StringComparison.OrdinalIgnoreCase));
    }

    private static string Letters(string text) =>
        new(text.Where(char.IsLetterOrDigit).Select(char.ToLowerInvariant).ToArray());
}
