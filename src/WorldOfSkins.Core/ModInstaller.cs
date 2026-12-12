using System.Text.Json;

namespace WorldOfSkins.Core;

/// <summary>Record of files written into the game's mods folder.</summary>
public sealed class InstalledSkin
{
    public string Id { get; set; } = Guid.NewGuid().ToString("N");
    public string Name { get; set; } = "";
    public string RelativePath { get; set; } = "";
    public string ModsPath { get; set; } = "";
    public string Build { get; set; } = "";
    public List<string> Files { get; set; } = [];
    public DateTime InstalledAt { get; set; } = DateTime.Now;
}

/// <summary>Copies texture files into the mods folder and tracks them in a manifest.</summary>
public sealed class ModInstaller(string manifestPath)
{
    public const string BackupSuffix = ".wosbak";
    private static readonly JsonSerializerOptions JsonOptions = new() { WriteIndented = true };

    /// <summary>
    /// Reads the manifest. A manifest that is not valid JSON is moved aside to a <c>.bad</c> file first, so the next
    /// save does not overwrite the only record of earlier installs and their backups.
    /// </summary>
    public List<InstalledSkin> Load()
    {
        try
        {
            if (!File.Exists(manifestPath)) return [];
            return JsonSerializer.Deserialize<List<InstalledSkin>>(File.ReadAllText(manifestPath), JsonOptions) ?? [];
        }
        catch (JsonException)
        {
            MoveAside();
            return [];
        }
        catch (IOException) { return []; }
    }

    private void MoveAside()
    {
        string target = manifestPath + ".bad";
        if (File.Exists(target)) target = $"{manifestPath}.{DateTime.Now:yyyyMMddHHmmss}.bad";
        try { File.Move(manifestPath, target); }
        catch (IOException) { }
        catch (UnauthorizedAccessException) { }
    }

    private void Save(List<InstalledSkin> items)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(manifestPath)!);
        File.WriteAllText(manifestPath, JsonSerializer.Serialize(items, JsonOptions));
    }

    /// <summary>
    /// Normalizes a path relative to the mods folder. Rejects rooted paths and parent traversal.
    /// </summary>
    public static string NormalizeRelative(string? relativePath)
    {
        if (string.IsNullOrWhiteSpace(relativePath)) throw new ArgumentException("Enter the texture path inside res_mods.");
        string path = relativePath.Trim().Replace('\\', '/').TrimStart('/');
        if (path.StartsWith("res_mods/", StringComparison.OrdinalIgnoreCase)) path = path["res_mods/".Length..];
        var parts = path.Split('/', StringSplitOptions.RemoveEmptyEntries);
        if (parts.Length == 0 || path.Contains(':') || parts.Any(p => p is "." or ".."))
            throw new ArgumentException("The texture path must stay inside res_mods.");
        char[] invalid = Path.GetInvalidFileNameChars();
        if (parts.Any(p => p.IndexOfAny(invalid) >= 0)) throw new ArgumentException("The texture path contains invalid characters.");
        if (!parts[^1].EndsWith(".dds", StringComparison.OrdinalIgnoreCase))
            throw new ArgumentException("The texture path must end with .dds.");
        return string.Join('/', parts);
    }

    /// <summary>
    /// Returns the part of an unpacked file path that starts at the game's <c>content</c> folder, or null.
    /// </summary>
    public static string? DeriveRelativePath(string? sourceFile)
    {
        if (string.IsNullOrWhiteSpace(sourceFile)) return null;
        var parts = sourceFile.Replace('\\', '/').Split('/', StringSplitOptions.RemoveEmptyEntries);
        int start = Array.FindLastIndex(parts, p => p.Equals("content", StringComparison.OrdinalIgnoreCase));
        if (start < 0 || start == parts.Length - 1) return null;
        string path = string.Join('/', parts[start..]);
        return Path.ChangeExtension(path, ".dds");
    }

    /// <summary>
    /// Writes the files next to each other, replacing only the extension of <paramref name="relativeDdsPath"/>.
    /// </summary>
    /// <param name="filesByExtension">File contents keyed by extension, for example ".dds" or ".dd0".</param>
    private static readonly Dictionary<char, string> Nations = new()
    {
        ['A'] = "usa", ['J'] = "japan", ['G'] = "germany", ['B'] = "uk", ['R'] = "ussr", ['F'] = "france", ['I'] = "italy",
    };

    /// <summary>
    /// Guesses the texture path from the client's file naming: nation letter, S for ship or G for gun, then the class.
    /// For example ISB007_Lepanto_1945_a is an Italian ship, battleship. Returns null when the name does not fit.
    /// </summary>
    public static string? GuessRelativePath(string fileName)
    {
        string stem = Path.GetFileNameWithoutExtension(fileName);
        if (stem.Length < 6 || !char.IsAsciiDigit(stem[3]) || !Nations.TryGetValue(char.ToUpperInvariant(stem[0]), out string? nation)) return null;
        string? folder = (char.ToUpperInvariant(stem[1]), char.ToUpperInvariant(stem[2])) switch
        {
            ('S', 'B') => "ship/battleship",
            ('S', 'C') => "ship/cruiser",
            ('S', 'D') => "ship/destroyer",
            ('S', 'A') => "ship/aircarrier",
            ('G', 'M') => "gun/main",
            ('G', 'S') => "gun/secondary",
            _ => null,
        };
        return folder is null ? null : $"content/gameplay/{nation}/{folder}/textures/{stem}.dds";
    }

    public InstalledSkin Install(GameInstall game, string name, string relativeDdsPath,
        IReadOnlyDictionary<string, byte[]> filesByExtension)
    {
        string relative = NormalizeRelative(relativeDdsPath);
        string modsRoot = Path.GetFullPath(game.ModsPath);
        string target = Path.GetFullPath(Path.Combine(modsRoot, relative.Replace('/', Path.DirectorySeparatorChar)));
        if (!target.StartsWith(modsRoot + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase))
            throw new ArgumentException("The texture path must stay inside res_mods.");

        var items = Load();
        var previous = items.FirstOrDefault(i =>
            i.RelativePath.Equals(relative, StringComparison.OrdinalIgnoreCase) &&
            i.ModsPath.Equals(modsRoot, StringComparison.OrdinalIgnoreCase));

        Directory.CreateDirectory(Path.GetDirectoryName(target)!);
        var entry = new InstalledSkin { Name = name, RelativePath = relative, ModsPath = modsRoot, Build = game.Build };
        foreach (var (extension, bytes) in filesByExtension)
        {
            string file = Path.ChangeExtension(target, extension);
            bool ownFile = previous?.Files.Contains(file, StringComparer.OrdinalIgnoreCase) == true;
            if (File.Exists(file) && !ownFile && !File.Exists(file + BackupSuffix)) File.Move(file, file + BackupSuffix);
            File.WriteAllBytes(file, bytes);
            entry.Files.Add(file);
        }

        if (previous is not null)
        {
            foreach (string stale in previous.Files.Except(entry.Files, StringComparer.OrdinalIgnoreCase))
                RemoveFile(previous.ModsPath, stale);
            items.Remove(previous);
        }
        items.Insert(0, entry);
        Save(items);
        return entry;
    }

    /// <summary>Deletes the files of an installed skin and restores any files it replaced.</summary>
    public void Remove(InstalledSkin skin)
    {
        foreach (string file in skin.Files) RemoveFile(skin.ModsPath, file);
        PruneEmptyFolders(skin);
        var items = Load();
        items.RemoveAll(i => i.Id == skin.Id);
        Save(items);
    }

    /// <summary>Deletes a file the manifest lists, only when it lies inside the mods folder of its entry.</summary>
    private static void RemoveFile(string modsPath, string file)
    {
        if (!IsInside(modsPath, file)) return;
        if (File.Exists(file)) File.Delete(file);
        if (File.Exists(file + BackupSuffix)) File.Move(file + BackupSuffix, file);
    }

    private static bool IsInside(string modsPath, string file)
    {
        if (string.IsNullOrWhiteSpace(modsPath) || string.IsNullOrWhiteSpace(file)) return false;
        string root = Path.TrimEndingDirectorySeparator(Path.GetFullPath(modsPath)) + Path.DirectorySeparatorChar;
        return Path.GetFullPath(file).StartsWith(root, StringComparison.OrdinalIgnoreCase);
    }

    private static void PruneEmptyFolders(InstalledSkin skin)
    {
        if (skin.Files.Count == 0 || string.IsNullOrEmpty(skin.ModsPath)) return;
        string root = Path.GetFullPath(skin.ModsPath);
        string? folder = Path.GetDirectoryName(skin.Files[0]);
        while (folder is not null && folder.Length > root.Length &&
               folder.StartsWith(root, StringComparison.OrdinalIgnoreCase) && Directory.Exists(folder) &&
               !Directory.EnumerateFileSystemEntries(folder).Any())
        {
            Directory.Delete(folder);
            folder = Path.GetDirectoryName(folder);
        }
    }
}
