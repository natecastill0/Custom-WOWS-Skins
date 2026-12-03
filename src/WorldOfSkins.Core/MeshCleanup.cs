using System.Numerics;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace WorldOfSkins.Core;

/// <summary>One mesh of a model, as listed for switching meshes off.</summary>
/// <param name="Index">Index of the mesh in <see cref="ShipModel.Parts"/>.</param>
/// <param name="Key">Identifies the mesh across loads of the same file: node path, name, and a counter for repeats.</param>
/// <param name="TextureSize">Size of the base colour image as loaded, or null without one.</param>
/// <param name="Untextured">True when the material has no base colour image.</param>
/// <param name="Lod">Level-of-detail number found in the node path or the name, or null.</param>
/// <param name="Overlaps">Index of the first other mesh with nearly the same bounding box and triangle count, or null.</param>
public sealed record MeshInfo(int Index, string Key, string Name, string NodePath, int Triangles, string Material,
    (int Width, int Height)? TextureSize, bool Untextured, int? Lod, int? Overlaps);

/// <summary>Lists the meshes of a model and finds the ones that are likely to be unwanted in a preview.</summary>
public static class MeshCleanup
{
    /// <summary>Largest difference of bounding box size and centre between overlapping meshes, as a share of the larger box diagonal.</summary>
    public const float BoxTolerance = 0.03f;

    /// <summary>Largest difference of triangle counts between overlapping meshes, as a share of the larger count.</summary>
    public const float TriangleTolerance = 0.25f;

    private static readonly Regex LodPattern = new(@"lod[ _\-]?(\d{1,3})", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant,
        TimeSpan.FromSeconds(1));

    /// <summary>Returns the level-of-detail number in a node path or mesh name (<c>lod</c> followed by a number), or null.</summary>
    public static int? LodOf(string text)
    {
        var match = LodPattern.Match(text);
        return match.Success ? int.Parse(match.Groups[1].ValueSpan) : null;
    }

    public static IReadOnlyList<MeshInfo> Describe(ShipModel model)
    {
        var parts = model.Parts;
        int count = parts.Count;
        var centres = new Vector3[count];
        var sizes = new Vector3[count];
        var triangles = new int[count];
        for (int i = 0; i < count; i++)
        {
            var part = parts[i];
            triangles[i] = part.Indices.Count / 3;
            var min = new Vector3(float.MaxValue);
            var max = new Vector3(float.MinValue);
            // Only the vertices the triangles use: the meshes of a file can share one vertex buffer.
            foreach (int index in part.Indices)
            {
                int p = index * 3;
                if (p < 0 || p + 2 >= part.Positions.Count) continue;
                var point = new Vector3(part.Positions[p], part.Positions[p + 1], part.Positions[p + 2]);
                min = Vector3.Min(min, point);
                max = Vector3.Max(max, point);
            }
            if (min.X > max.X) continue;
            centres[i] = (min + max) / 2;
            sizes[i] = max - min;
        }

        bool Similar(int a, int b)
        {
            float diagonal = Math.Max(sizes[a].Length(), sizes[b].Length());
            if (diagonal <= 0 || triangles[a] == 0 || triangles[b] == 0) return false;
            float limit = diagonal * BoxTolerance;
            return (sizes[a] - sizes[b]).Length() <= limit
                   && (centres[a] - centres[b]).Length() <= limit
                   && Math.Abs(triangles[a] - triangles[b]) <= Math.Max(triangles[a], triangles[b]) * TriangleTolerance;
        }

        var result = new List<MeshInfo>(count);
        var repeats = new Dictionary<string, int>(StringComparer.Ordinal);
        for (int i = 0; i < count; i++)
        {
            var part = parts[i];
            string name = part.Name.Length > 0 ? part.Name : $"Mesh {i + 1}";
            string stem = part.NodePath + "|" + name;
            int repeat = repeats.TryGetValue(stem, out int seen) ? seen : 0;
            repeats[stem] = repeat + 1;

            int? overlaps = null;
            for (int other = 0; other < count && overlaps is null; other++)
            {
                if (other != i && Similar(i, other)) overlaps = other;
            }
            result.Add(new MeshInfo(i, $"{stem}#{repeat}", name, part.NodePath, triangles[i], part.Material?.Name ?? "",
                part.Material?.BaseColorSize, part.Material is { BaseColorImage: null }, LodOf(part.NodePath + "/" + name), overlaps));
        }
        return result;
    }

    /// <summary>Indices of the meshes whose material has no base colour image.</summary>
    public static IReadOnlySet<int> Untextured(IReadOnlyList<MeshInfo> meshes) =>
        meshes.Where(m => m.Untextured).Select(m => m.Index).ToHashSet();

    /// <summary>
    /// Indices of the meshes with a level-of-detail number above the lowest one in the model. The lowest number is
    /// the most detailed level. Meshes without a number are not included.
    /// </summary>
    public static IReadOnlySet<int> LowerLods(IReadOnlyList<MeshInfo> meshes)
    {
        int? best = meshes.Min(m => m.Lod);
        return best is null ? new HashSet<int>() : meshes.Where(m => m.Lod > best).Select(m => m.Index).ToHashSet();
    }

    /// <summary>
    /// Indices of the meshes that repeat another mesh in the same place. Meshes that overlap form a group through the
    /// first mesh each one overlaps. Of a group, the first mesh with a texture stays, or the first mesh when none has one.
    /// </summary>
    public static IReadOnlySet<int> Duplicates(IReadOnlyList<MeshInfo> meshes)
    {
        var groups = new Dictionary<int, List<MeshInfo>>();
        for (int i = 0; i < meshes.Count; i++)
        {
            int root = i;
            while (meshes[root].Overlaps is { } first && first >= 0 && first < root) root = first;
            if (!groups.TryGetValue(root, out var group)) groups[root] = group = [];
            group.Add(meshes[i]);
        }

        var result = new HashSet<int>();
        foreach (var group in groups.Values)
        {
            if (group.Count < 2) continue;
            var kept = group.FirstOrDefault(m => !m.Untextured) ?? group[0];
            foreach (var mesh in group)
            {
                if (!ReferenceEquals(mesh, kept)) result.Add(mesh.Index);
            }
        }
        return result;
    }
}

/// <summary>Keeps the hidden meshes of each model file in one JSON file.</summary>
public static class MeshVisibilityStore
{
    private const long MaxFileBytes = 16L * 1024 * 1024;

    private static Dictionary<string, string[]> Read(string file)
    {
        var result = new Dictionary<string, string[]>(StringComparer.OrdinalIgnoreCase);
        try
        {
            if (!File.Exists(file) || new FileInfo(file).Length > MaxFileBytes) return result;
            var stored = JsonSerializer.Deserialize<Dictionary<string, string[]>>(File.ReadAllText(file));
            if (stored is null) return result;
            foreach (var (model, keys) in stored)
            {
                if (keys is not null) result[model] = keys;
            }
        }
        catch (JsonException) { }
        catch (IOException) { }
        catch (UnauthorizedAccessException) { }
        return result;
    }

    /// <summary>Returns the keys of the meshes hidden for a model file. Empty when nothing is stored or the file is not readable.</summary>
    public static IReadOnlySet<string> Load(string file, string modelPath) =>
        Read(file).TryGetValue(Path.GetFullPath(modelPath), out var keys)
            ? keys.Where(k => k is not null).ToHashSet(StringComparer.Ordinal)
            : new HashSet<string>(StringComparer.Ordinal);

    /// <summary>Stores the keys of the hidden meshes of a model file. An empty list removes the entry.</summary>
    public static void Save(string file, string modelPath, IEnumerable<string> hiddenKeys)
    {
        var all = Read(file);
        string[] keys = hiddenKeys.Distinct(StringComparer.Ordinal).Order(StringComparer.Ordinal).ToArray();
        string model = Path.GetFullPath(modelPath);
        if (keys.Length == 0)
        {
            if (!all.Remove(model)) return;
        }
        else
        {
            all[model] = keys;
        }
        if (Path.GetDirectoryName(Path.GetFullPath(file)) is { Length: > 0 } folder) Directory.CreateDirectory(folder);
        File.WriteAllText(file, JsonSerializer.Serialize(all, new JsonSerializerOptions { WriteIndented = true }));
    }
}
