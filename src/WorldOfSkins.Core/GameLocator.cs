using System.Text.RegularExpressions;

namespace WorldOfSkins.Core;

/// <summary>A World of Warships installation.</summary>
/// <param name="Root">Folder that contains the <c>bin</c> folder.</param>
/// <param name="Build">Name of the newest numbered build folder under <c>bin</c>.</param>
/// <param name="ModsPath">Folder that mod files are copied into.</param>
public sealed record GameInstall(string Root, string Build, string ModsPath, bool IsSteam);

/// <summary>Finds the game through Steam library metadata or a chosen folder.</summary>
public static partial class GameLocator
{
    public const int SteamAppId = 552990;
    public const string DefaultFolderName = "World of Warships";

    [GeneratedRegex("\"path\"\\s+\"((?:[^\"\\\\]|\\\\.)*)\"", RegexOptions.IgnoreCase)]
    private static partial Regex PathEntry();

    [GeneratedRegex("^\\s*\"\\d+\"\\s+\"((?:[^\"\\\\]|\\\\.)*)\"", RegexOptions.Multiline)]
    private static partial Regex LegacyEntry();

    [GeneratedRegex("\"installdir\"\\s+\"((?:[^\"\\\\]|\\\\.)*)\"", RegexOptions.IgnoreCase)]
    private static partial Regex InstallDirEntry();

    [GeneratedRegex(@"^\d+(\.\d+){1,3}$")]
    private static partial Regex VersionName();

    /// <summary>Extracts library folders from the text of <c>libraryfolders.vdf</c>.</summary>
    public static IReadOnlyList<string> ParseLibraryFolders(string vdf)
    {
        var result = new List<string>();
        foreach (Match m in PathEntry().Matches(vdf)) Add(m.Groups[1].Value);
        if (result.Count == 0)
        {
            foreach (Match m in LegacyEntry().Matches(vdf))
            {
                string value = m.Groups[1].Value;
                if (value.Contains('\\') || value.Contains('/')) Add(value);
            }
        }
        return result;

        void Add(string raw)
        {
            string path = raw.Replace("\\\\", "\\");
            if (path.Length > 0 && !result.Contains(path, StringComparer.OrdinalIgnoreCase)) result.Add(path);
        }
    }

    /// <summary>Extracts the install folder name from the text of an <c>appmanifest</c> file.</summary>
    public static string? ParseInstallDir(string acf)
    {
        var m = InstallDirEntry().Match(acf);
        return m.Success ? m.Groups[1].Value.Replace("\\\\", "\\") : null;
    }

    /// <summary>Searches every library of the Steam installation at <paramref name="steamRoot"/>.</summary>
    public static GameInstall? FindInSteam(string steamRoot)
    {
        var libraries = new List<string> { steamRoot };
        try
        {
            string vdf = Path.Combine(steamRoot, "steamapps", "libraryfolders.vdf");
            if (File.Exists(vdf)) libraries.AddRange(ParseLibraryFolders(File.ReadAllText(vdf)));
        }
        catch (IOException) { }
        catch (UnauthorizedAccessException) { }

        foreach (string library in libraries.Distinct(StringComparer.OrdinalIgnoreCase))
        {
            try
            {
                string apps = Path.Combine(library, "steamapps");
                string manifest = Path.Combine(apps, $"appmanifest_{SteamAppId}.acf");
                string folder = DefaultFolderName;
                if (File.Exists(manifest)) folder = ParseInstallDir(File.ReadAllText(manifest)) ?? folder;
                var install = Inspect(Path.Combine(apps, "common", folder), isSteam: true);
                if (install is not null) return install;
            }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
        }
        return null;
    }

    /// <summary>Validates a game folder and resolves its newest build and mods folder.</summary>
    public static GameInstall? Inspect(string gameRoot, bool isSteam = false)
    {
        if (string.IsNullOrWhiteSpace(gameRoot)) return null;
        string bin = Path.Combine(gameRoot, "bin");
        if (!Directory.Exists(bin)) return null;

        string? build = Directory.EnumerateDirectories(bin)
            .Select(Path.GetFileName)
            .Where(name => long.TryParse(name, out _))
            .OrderByDescending(name => long.Parse(name!))
            .FirstOrDefault();
        if (build is null) return null;

        string mods = Path.Combine(bin, build, "res_mods");
        if (Directory.Exists(mods))
        {
            // Older clients keep mods in a folder named after the game version.
            string? version = Directory.EnumerateDirectories(mods)
                .Select(Path.GetFileName)
                .Where(name => name is not null && VersionName().IsMatch(name))
                .OrderByDescending(name => Version.TryParse(name, out var v) ? v : new Version(0, 0))
                .FirstOrDefault();
            if (version is not null) mods = Path.Combine(mods, version);
        }
        return new GameInstall(Path.GetFullPath(gameRoot), build, mods, isSteam);
    }
}
