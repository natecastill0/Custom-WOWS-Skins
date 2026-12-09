namespace WorldOfSkins.Core;

/// <summary>A color texture that the parts of a model show.</summary>
/// <param name="Key">Name of the image in the model file, as <see cref="PartMaterial.TextureKey"/> gives it.</param>
/// <param name="Parts">Indices of the parts of the model that show the texture.</param>
/// <param name="Triangles">Triangles of those parts.</param>
/// <param name="Shared">
/// True for a texture of a gun, radar, or other equipment. The game can use such a texture on several ships, so a
/// skin on it changes all of them.
/// </param>
public sealed record ModelTexture(string Key, IReadOnlyList<int> Parts, int Triangles, bool Shared);

/// <summary>
/// Lists the color textures of a model and finds the unpacked game files for them. A ship export shows the hull
/// with one texture and each gun, radar, and fitting with a texture of its own.
/// </summary>
public static class ModelTextures
{
    /// <summary>Most files read in a search of a folder. An unpacked game holds a few hundred thousand.</summary>
    public const int MaxSearchFiles = 1_000_000;

    /// <summary>
    /// Returns the color textures of a model: the base color images of its parts that are not see-through. The
    /// textures of the ship come first, then those of its equipment; each group by triangle count, most first.
    /// Parts without an image, such as the armour model, are left out.
    /// </summary>
    public static IReadOnlyList<ModelTexture> List(ShipModel model)
    {
        var parts = new Dictionary<string, List<int>>(StringComparer.Ordinal);
        var triangles = new Dictionary<string, int>(StringComparer.Ordinal);
        for (int i = 0; i < model.Parts.Count; i++)
        {
            var part = model.Parts[i];
            if (part.Material is not { Blend: false, BaseColorImage: { Length: > 0 } } material) continue;
            string key = material.TextureKey;
            if (!parts.TryGetValue(key, out var list)) parts[key] = list = [];
            list.Add(i);
            triangles[key] = triangles.GetValueOrDefault(key) + part.TriangleCount;
        }
        return parts
            .Select(pair => new ModelTexture(pair.Key, pair.Value, triangles[pair.Key], IsShared(pair.Key)))
            .OrderBy(texture => texture.Shared)
            .ThenByDescending(texture => texture.Triangles)
            .ThenBy(texture => texture.Key, StringComparer.Ordinal)
            .ToList();
    }

    /// <summary>
    /// True for the name of a gun, radar, or fitting of the game. The game names the textures of a ship with the
    /// nation, S, and the class, then a number (<c>BSC010_Emerald_1943</c>), and those of its equipment with the
    /// nation and one or two other letters, then a number (<c>BGM037_6in45_MK_XII</c>, <c>BRS038_Radar_Type_79</c>,
    /// <c>BM704_Locker</c>). False for a ship and for a name that follows neither pattern.
    /// </summary>
    public static bool IsShared(string key)
    {
        string stem = Bare(key);
        int letters = 0;
        while (letters < stem.Length && char.IsAsciiLetter(stem[letters])) letters++;
        if (letters is < 2 or > 3 || stem.Length < letters + 3) return false;
        for (int i = letters; i < letters + 3; i++)
        {
            if (!char.IsAsciiDigit(stem[i])) return false;
        }
        bool ship = letters == 3 && char.ToUpperInvariant(stem[1]) == 'S' && "BCDA".Contains(char.ToUpperInvariant(stem[2]));
        return !ship;
    }

    /// <summary>
    /// The name of a texture without its color suffix, extension, and the <c>_skinned</c> that ship exports add to
    /// the names of animated parts. Two names with the same bare name are the same texture.
    /// </summary>
    public static string Bare(string name)
    {
        name = SkinFiles.Normalize(Path.GetFileName(name));
        string extension = Path.GetExtension(name).ToLowerInvariant();
        if (extension is ".png" or ".jpg" or ".jpeg" or ".tga" or ".bmp" or ".tif" or ".tiff" || GameTextureSet.Extensions.Contains(extension))
            name = name[..^extension.Length];
        if (name.EndsWith("_a", StringComparison.OrdinalIgnoreCase)) name = name[..^2];
        if (name.EndsWith("_skinned", StringComparison.OrdinalIgnoreCase)) name = name[..^8];
        return name;
    }

    /// <summary>
    /// Finds the color texture of each key in a folder of unpacked game files and its subfolders. A texture is
    /// found by its name: <c>&lt;key&gt;_a</c> with the extension of a game texture, with or without the
    /// <c>_skinned</c> of the key. Camouflage masks are not color textures and are skipped. A copy inside
    /// <c>res_mods</c> may be modified, so it is taken only when there is no other.
    /// </summary>
    /// <returns>For each key that was found, one file of its group.</returns>
    public static IReadOnlyDictionary<string, string> FindInFolder(string folder, IEnumerable<string> keys,
        int maxFiles = MaxSearchFiles, CancellationToken ct = default)
    {
        var wanted = new Dictionary<string, List<string>>(StringComparer.OrdinalIgnoreCase);
        foreach (string key in keys)
        {
            string bare = Bare(key);
            if (bare.Length == 0) continue;
            if (!wanted.TryGetValue(bare, out var list)) wanted[bare] = list = [];
            list.Add(key);
        }
        var found = new Dictionary<string, string>(StringComparer.Ordinal);
        if (wanted.Count == 0 || !Directory.Exists(folder)) return found;

        var options = new EnumerationOptions
        {
            RecurseSubdirectories = true,
            IgnoreInaccessible = true,
            AttributesToSkip = FileAttributes.Hidden | FileAttributes.System | FileAttributes.ReparsePoint,
        };
        // Per texture: the folder of the group and whether it lies in res_mods.
        var best = new Dictionary<string, (string Path, bool Modded)>(StringComparer.OrdinalIgnoreCase);
        int read = 0;
        foreach (string file in Directory.EnumerateFiles(folder, "*", options))
        {
            if (++read > maxFiles) break;
            if ((read & 1023) == 0) ct.ThrowIfCancellationRequested();
            string name = SkinFiles.Normalize(Path.GetFileName(file));
            if (!GameTextureSet.Extensions.Contains(Path.GetExtension(name).ToLowerInvariant())) continue;
            string stem = Path.GetFileNameWithoutExtension(name);
            if (!stem.EndsWith("_a", StringComparison.OrdinalIgnoreCase) || SkinFiles.CamouflageMaskOf(name) is not null) continue;
            string bare = Bare(name);
            if (!wanted.ContainsKey(bare)) continue;
            bool modded = file.Replace('\\', '/').Contains("/res_mods/", StringComparison.OrdinalIgnoreCase);
            if (best.TryGetValue(bare, out var have) && (!have.Modded || modded)) continue;
            best[bare] = (file, modded);
        }
        foreach (var (bare, hit) in best)
        {
            foreach (string key in wanted[bare]) found[key] = hit.Path;
        }
        return found;
    }
}
