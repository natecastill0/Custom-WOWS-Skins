using System.Buffers.Binary;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;

namespace WorldOfSkins.Core;

/// <summary>What the mesh list shows for one part of a model.</summary>
/// <param name="Index">Index of the part in <see cref="ShipModel.Parts"/>.</param>
/// <param name="Key">Identifies the part in the list of hidden parts kept for a model file.</param>
/// <param name="TextureWidth">Width of the base colour image in pixels, or 0 without one.</param>
/// <param name="Lod">Level of detail read from the name. 0 is the most detailed. Null when the name carries none.</param>
/// <param name="DuplicateOf">Index of an earlier part with the same triangles in the same place, or null.</param>
/// <param name="Overlaps">True when another part takes up the same space.</param>
/// <param name="Armor">True for a part of the armour model of a ship export. See <see cref="GltfLoader.IsArmor"/>.</param>
public sealed record MeshInfo(int Index, string Key, string Name, string NodePath, int Triangles, string Material,
    int TextureWidth, int TextureHeight, int? Lod, int? DuplicateOf, bool Overlaps, bool Armor)
{
    public bool NoTexture => TextureWidth == 0;
}

/// <summary>Result of <see cref="MeshCleanup.RemoveFromGlb"/>.</summary>
/// <param name="Compacted">False when unused data stayed in the file because it uses an extension that is not understood.</param>
public sealed record CleanedGlb(byte[] File, int PrimitivesRemoved, bool Compacted);

/// <summary>
/// Describes the parts of a model for a mesh list, picks the parts that usually clutter a ship export, and
/// writes a binary glTF file without chosen parts.
/// </summary>
public static partial class MeshCleanup
{
    [GeneratedRegex(@"(?<![A-Za-z])lod[\s_\-.]?(\d{1,2})(?!\d)", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex LodPattern();

    /// <summary>Level of detail in a name such as <c>Hull_LOD1</c> or <c>lod 2/Turret</c>, or null.</summary>
    public static int? LodOf(string name) =>
        LodPattern().Match(name) is { Success: true } match ? int.Parse(match.Groups[1].ValueSpan) : null;

    /// <summary>The name with the level of detail taken out, to find the same object at other levels.</summary>
    private static string WithoutLod(string name) => LodPattern().Replace(name, "lod#").ToUpperInvariant();

    public static IReadOnlyList<MeshInfo> Describe(ShipModel model)
    {
        var parts = model.Parts;
        var bounds = new (float MinX, float MinY, float MinZ, float MaxX, float MaxY, float MaxZ, double Sum)[parts.Count];
        for (int i = 0; i < parts.Count; i++) bounds[i] = Bounds(parts[i]);

        // Same triangle count, bounds, and sum of positions, to a hundred-thousandth of the model size.
        float size = Math.Max(1e-6f, Math.Max(model.Max.X - model.Min.X, Math.Max(model.Max.Y - model.Min.Y, model.Max.Z - model.Min.Z)));
        double step = size * 1e-5;
        var firstBySignature = new Dictionary<(int, long, long, long, long, long, long, long), int>();
        var duplicateOf = new int?[parts.Count];
        for (int i = 0; i < parts.Count; i++)
        {
            if (parts[i].Indices.Count == 0) continue;
            var b = bounds[i];
            long Q(double value) => (long)Math.Round(value / step);
            var signature = (parts[i].TriangleCount, Q(b.MinX), Q(b.MinY), Q(b.MinZ), Q(b.MaxX), Q(b.MaxY), Q(b.MaxZ),
                Q(b.Sum / Math.Max(1, parts[i].Indices.Count)));
            if (firstBySignature.TryGetValue(signature, out int first)) duplicateOf[i] = first;
            else firstBySignature[signature] = i;
        }

        // Parts with nearly the same bounding box overlap: the same object twice, or at several levels of detail.
        var overlaps = new bool[parts.Count];
        var order = Enumerable.Range(0, parts.Count).Where(i => parts[i].Indices.Count > 0).OrderBy(i => bounds[i].MinX).ToArray();
        for (int a = 0; a < order.Length; a++)
        {
            var one = bounds[order[a]];
            float diagonal = MathF.Sqrt(Square(one.MaxX - one.MinX) + Square(one.MaxY - one.MinY) + Square(one.MaxZ - one.MinZ));
            float slack = Math.Max(diagonal * 0.02f, size * 1e-5f);
            for (int b = a + 1; b < order.Length; b++)
            {
                var other = bounds[order[b]];
                if (other.MinX - one.MinX > slack) break;
                if (Math.Abs(other.MaxX - one.MaxX) > slack || Math.Abs(other.MinY - one.MinY) > slack
                    || Math.Abs(other.MaxY - one.MaxY) > slack || Math.Abs(other.MinZ - one.MinZ) > slack
                    || Math.Abs(other.MaxZ - one.MaxZ) > slack) continue;
                overlaps[order[a]] = overlaps[order[b]] = true;
            }
        }

        var keys = Keys(model);
        var result = new MeshInfo[parts.Count];
        for (int i = 0; i < parts.Count; i++)
        {
            var part = parts[i];
            var image = part.Material?.BaseColor;
            result[i] = new MeshInfo(i, keys[i], DisplayName(part, i), part.NodePath, part.TriangleCount, part.Material?.Name ?? "",
                image?.Width ?? 0, image?.Height ?? 0, LodOf(part.Name) ?? LodOf(part.NodePath), duplicateOf[i], overlaps[i],
                part.Material is { } material && GltfLoader.IsArmor(material));
        }
        return result;
    }

    private static float Square(float value) => value * value;

    private static string DisplayName(MeshPart part, int index) => part.Name.Length > 0 ? part.Name : $"Part {index + 1}";

    /// <summary>
    /// One key per part, the same each time the same file is loaded: the node, the primitive, and the name.
    /// The list of hidden parts kept for a model file holds these keys.
    /// </summary>
    public static IReadOnlyList<string> Keys(ShipModel model)
    {
        var seen = new Dictionary<string, int>(StringComparer.Ordinal);
        var keys = new string[model.Parts.Count];
        for (int i = 0; i < keys.Length; i++)
        {
            var part = model.Parts[i];
            string name = DisplayName(part, i);
            string key = part.Source is { } source ? $"{source.Node}/{source.Primitive}/{name}" : $"{i}//{name}";
            // The same node and primitive cannot come twice from a valid file. Keep the keys distinct all the same.
            if (!seen.TryAdd(key, 1)) key += "#" + seen[key]++;
            keys[i] = key;
        }
        return keys;
    }

    /// <summary>
    /// Bounds and a weighted sum of the corners of the triangles. Vertices that no triangle uses do not count:
    /// the parts of a file can share one vertex list.
    /// </summary>
    private static (float, float, float, float, float, float, double) Bounds(MeshPart part)
    {
        float minX = float.MaxValue, minY = float.MaxValue, minZ = float.MaxValue;
        float maxX = float.MinValue, maxY = float.MinValue, maxZ = float.MinValue;
        double sum = 0;
        var p = part.Positions;
        foreach (int index in part.Indices)
        {
            int i = index * 3;
            if (i < 0 || i + 2 >= p.Count) continue;
            minX = Math.Min(minX, p[i]); maxX = Math.Max(maxX, p[i]);
            minY = Math.Min(minY, p[i + 1]); maxY = Math.Max(maxY, p[i + 1]);
            minZ = Math.Min(minZ, p[i + 2]); maxZ = Math.Max(maxZ, p[i + 2]);
            sum += p[i] + p[i + 1] * 3.0 + p[i + 2] * 7.0;
        }
        return (minX, minY, minZ, maxX, maxY, maxZ, sum);
    }

    /// <summary>
    /// Parts that show an object at a lower level of detail than another part does: the names are the same
    /// apart from the level. A part whose object has one level only is not returned.
    /// </summary>
    public static IReadOnlyList<int> LowerLods(IReadOnlyList<MeshInfo> meshes)
    {
        var best = new Dictionary<string, int>(StringComparer.Ordinal);
        foreach (var mesh in meshes)
        {
            if (mesh.Lod is not { } lod) continue;
            string key = LodKey(mesh);
            best[key] = best.TryGetValue(key, out int lowest) ? Math.Min(lowest, lod) : lod;
        }
        return meshes.Where(m => m.Lod is { } lod && lod > best[LodKey(m)]).Select(m => m.Index).ToList();
    }

    private static string LodKey(MeshInfo mesh) => WithoutLod(mesh.NodePath) + "|" + WithoutLod(mesh.Name) + "|" + mesh.Material;

    /// <summary>Parts with the same triangles in the same place as an earlier part.</summary>
    public static IReadOnlyList<int> Duplicates(IReadOnlyList<MeshInfo> meshes) =>
        meshes.Where(m => m.DuplicateOf is not null).Select(m => m.Index).ToList();

    /// <summary>Parts whose material has no base colour image.</summary>
    public static IReadOnlyList<int> Untextured(IReadOnlyList<MeshInfo> meshes) =>
        meshes.Where(m => m.NoTexture).Select(m => m.Index).ToList();

    /// <summary>One line per part for the text file written next to a cleaned model.</summary>
    public static string RemovedList(string modelName, IEnumerable<MeshInfo> removed)
    {
        var text = new StringBuilder();
        var lines = removed.ToList();
        text.Append("Meshes removed from ").Append(modelName).Append(": ").Append(lines.Count).Append('\n');
        text.Append("Name\tNode path\tTriangles\tMaterial\tFlags\n");
        foreach (var mesh in lines)
        {
            text.Append(Cell(mesh.Name)).Append('\t').Append(Cell(mesh.NodePath)).Append('\t').Append(mesh.Triangles).Append('\t')
                .Append(Cell(mesh.Material)).Append('\t').Append(string.Join(", ", Flags(mesh))).Append('\n');
        }
        return text.ToString();

        static string Cell(string value) => value.Replace('\t', ' ').Replace('\r', ' ').Replace('\n', ' ');
    }

    /// <summary>Short labels for what the mesh list flags on a part.</summary>
    public static IReadOnlyList<string> Flags(MeshInfo mesh)
    {
        var flags = new List<string>();
        if (mesh.Armor) flags.Add("armour");
        if (mesh.NoTexture) flags.Add("no texture");
        if (mesh.Lod is { } lod) flags.Add($"LOD {lod}");
        if (mesh.DuplicateOf is not null) flags.Add("duplicate");
        else if (mesh.Overlaps) flags.Add("overlaps");
        return flags;
    }

    // ---------------------------------------------------------------- cleaned file

    private const uint Magic = 0x46546C67, JsonChunk = 0x4E4F534A, BinChunk = 0x004E4942;

    /// <summary>
    /// Returns the binary glTF file without the given primitives. Meshes left without a primitive are removed
    /// from their nodes; the nodes stay. Materials, textures, images, accessors, and binary data that nothing
    /// uses any more are removed too, unless the file uses an extension that could refer to them.
    /// </summary>
    public static CleanedGlb RemoveFromGlb(byte[] file, IEnumerable<MeshSource> remove)
    {
        if (file.Length < 20 || BinaryPrimitives.ReadUInt32LittleEndian(file) != Magic)
            throw new InvalidDataException("The file is not a binary glTF (.glb) file.");
        ReadOnlyMemory<byte> json = default, bin = default;
        int offset = 12;
        while (offset + 8 <= file.Length)
        {
            uint length = BinaryPrimitives.ReadUInt32LittleEndian(file.AsSpan(offset));
            uint type = BinaryPrimitives.ReadUInt32LittleEndian(file.AsSpan(offset + 4));
            if (length > file.Length - offset - 8) throw new InvalidDataException("A chunk runs past the end of the file.");
            var data = file.AsMemory(offset + 8, (int)length);
            if (type == JsonChunk && json.IsEmpty) json = data;
            else if (type == BinChunk && bin.IsEmpty) bin = data;
            offset += 8 + (int)length;
        }
        if (json.IsEmpty) throw new InvalidDataException("The file has no JSON chunk.");
        if (JsonNode.Parse(json.Span) is not JsonObject root) throw new InvalidDataException("The JSON chunk is not an object.");
        if (root["nodes"] is not JsonArray nodes || root["meshes"] is not JsonArray meshes)
            throw new InvalidDataException("The model has no meshes.");

        int removed = RemovePrimitives(root, nodes, meshes, remove);
        if (root["meshes"] is not JsonArray { Count: > 0 }) throw new InvalidOperationException("No mesh is left to save.");

        bool compact = CanCompact(root);
        byte[] binary = compact ? Compact(root, bin) : bin.ToArray();
        return new CleanedGlb(Write(root, binary), removed, compact);
    }

    private static int? Index(JsonNode? node) =>
        node is JsonValue value && value.TryGetValue(out int index) && index >= 0 ? index : null;

    /// <summary>Removes the primitives per node. A mesh shown by several nodes is copied when the nodes differ.</summary>
    private static int RemovePrimitives(JsonObject root, JsonArray nodes, JsonArray meshes, IEnumerable<MeshSource> remove)
    {
        var byNode = remove.GroupBy(r => r.Node).ToDictionary(g => g.Key, g => g.Select(r => r.Primitive).ToHashSet());
        var users = new Dictionary<int, List<int>>();
        for (int n = 0; n < nodes.Count; n++)
        {
            if (nodes[n] is JsonObject node && Index(node["mesh"]) is { } mesh && mesh < meshes.Count)
            {
                if (!users.TryGetValue(mesh, out var list)) users[mesh] = list = [];
                list.Add(n);
            }
        }

        int removed = 0;
        var kept = new List<JsonNode?>();
        for (int m = 0; m < meshes.Count; m++)
        {
            if (!users.TryGetValue(m, out var shownBy))
            {
                kept.Add(meshes[m]?.DeepClone());
                continue;
            }
            var variants = new Dictionary<string, int>(StringComparer.Ordinal);
            foreach (int n in shownBy)
            {
                var gone = byNode.GetValueOrDefault(n) ?? [];
                string signature = string.Join(',', gone.Order());
                if (!variants.TryGetValue(signature, out int index))
                {
                    var copy = meshes[m]!.DeepClone().AsObject();
                    if (copy["primitives"] is JsonArray primitives)
                    {
                        for (int p = primitives.Count - 1; p >= 0; p--)
                        {
                            if (!gone.Contains(p)) continue;
                            primitives.RemoveAt(p);
                            removed++;
                        }
                    }
                    if (copy["primitives"] is JsonArray { Count: > 0 })
                    {
                        kept.Add(copy);
                        index = kept.Count - 1;
                    }
                    else
                    {
                        index = -1;
                    }
                    variants[signature] = index;
                }
                var node = nodes[n]!.AsObject();
                if (index < 0)
                {
                    node.Remove("mesh");
                    // Morph target weights belong to the mesh.
                    node.Remove("weights");
                }
                else
                {
                    node["mesh"] = index;
                }
            }
        }
        root["meshes"] = new JsonArray(kept.ToArray());
        return removed;
    }

    /// <summary>
    /// True when every reference to materials, textures, images, accessors, and buffer views is in a place this
    /// class reads: the core format, material extensions, and the texture transform.
    /// </summary>
    private static bool CanCompact(JsonObject root)
    {
        if (root["buffers"] is not JsonArray { Count: 1 } buffers || buffers[0] is not JsonObject buffer || buffer["uri"] is not null)
            return false;
        if (root["bufferViews"] is JsonArray views && views.Any(v => (Index(v?["buffer"]) ?? 0) != 0)) return false;
        foreach (var extension in (root["extensionsUsed"] as JsonArray ?? []).Concat(root["extensionsRequired"] as JsonArray ?? []))
        {
            string name = extension?.GetValue<string>() ?? "";
            bool known = name is "KHR_texture_transform" or "KHR_mesh_quantization" or "KHR_lights_punctual"
                || (name.StartsWith("KHR_materials_", StringComparison.Ordinal) && name != "KHR_materials_variants");
            if (!known) return false;
        }
        return true;
    }

    /// <summary>Drops what the remaining primitives do not use and returns the binary chunk that is left.</summary>
    private static byte[] Compact(JsonObject root, ReadOnlyMemory<byte> bin)
    {
        var primitives = (root["meshes"] as JsonArray ?? [])
            .SelectMany(m => m?["primitives"] as JsonArray ?? [])
            .OfType<JsonObject>()
            .ToList();

        // Materials of the primitives.
        var materials = Renumber(root, "materials", primitives.Select(p => Index(p["material"])));
        foreach (var primitive in primitives) Point(primitive, "material", materials);

        // Textures of the materials: every "…Texture" object with an index, in the material or its extensions.
        var textureInfos = new List<JsonObject>();
        foreach (var material in root["materials"] as JsonArray ?? []) CollectTextureInfos(material, textureInfos);
        var textures = Renumber(root, "textures", textureInfos.Select(t => Index(t["index"])));
        foreach (var info in textureInfos) Point(info, "index", textures);

        // Images of the textures, also where an extension names another source.
        var sources = new List<JsonObject>();
        foreach (var texture in (root["textures"] as JsonArray ?? []).OfType<JsonObject>())
        {
            sources.Add(texture);
            sources.AddRange((texture["extensions"] as JsonObject ?? []).Select(e => e.Value).OfType<JsonObject>());
        }
        var images = Renumber(root, "images", sources.Select(s => Index(s["source"])));
        foreach (var source in sources) Point(source, "source", images);

        // Accessors of the primitives, skins, and animations.
        var accessorRefs = new List<(JsonObject Owner, string Name)>();
        foreach (var primitive in primitives)
        {
            if (primitive["indices"] is not null) accessorRefs.Add((primitive, "indices"));
            if (primitive["attributes"] is JsonObject attributes) accessorRefs.AddRange(attributes.Select(a => (attributes, a.Key)).ToList());
            foreach (var target in (primitive["targets"] as JsonArray ?? []).OfType<JsonObject>())
                accessorRefs.AddRange(target.Select(a => (target, a.Key)).ToList());
        }
        foreach (var skin in (root["skins"] as JsonArray ?? []).OfType<JsonObject>())
            if (skin["inverseBindMatrices"] is not null) accessorRefs.Add((skin, "inverseBindMatrices"));
        foreach (var animation in (root["animations"] as JsonArray ?? []).OfType<JsonObject>())
        {
            foreach (var sampler in (animation["samplers"] as JsonArray ?? []).OfType<JsonObject>())
            {
                if (sampler["input"] is not null) accessorRefs.Add((sampler, "input"));
                if (sampler["output"] is not null) accessorRefs.Add((sampler, "output"));
            }
        }
        var accessors = Renumber(root, "accessors", accessorRefs.Select(r => Index(r.Owner[r.Name])));
        foreach (var (owner, name) in accessorRefs) Point(owner, name, accessors);

        // Buffer views of the accessors and the images.
        var viewRefs = new List<JsonObject>();
        foreach (var accessor in (root["accessors"] as JsonArray ?? []).OfType<JsonObject>())
        {
            viewRefs.Add(accessor);
            if (accessor["sparse"] is JsonObject sparse) viewRefs.AddRange(new[] { sparse["indices"], sparse["values"] }.OfType<JsonObject>());
        }
        viewRefs.AddRange((root["images"] as JsonArray ?? []).OfType<JsonObject>());
        var views = Renumber(root, "bufferViews", viewRefs.Select(v => Index(v["bufferView"])));
        foreach (var owner in viewRefs) Point(owner, "bufferView", views);

        // The binary chunk with the remaining views only, each on a four-byte boundary.
        using var packed = new MemoryStream();
        foreach (var view in (root["bufferViews"] as JsonArray ?? []).OfType<JsonObject>())
        {
            long start = Index(view["byteOffset"]) ?? 0, length = Index(view["byteLength"]) ?? 0;
            if (start + length > bin.Length) throw new InvalidDataException("A buffer view runs past the end of the binary buffer.");
            while (packed.Length % 4 != 0) packed.WriteByte(0);
            view["byteOffset"] = (int)packed.Length;
            packed.Write(bin.Span.Slice((int)start, (int)length));
        }
        root["buffers"]![0]!["byteLength"] = (int)packed.Length;
        return packed.ToArray();
    }

    private static void CollectTextureInfos(JsonNode? node, List<JsonObject> found)
    {
        if (node is JsonArray array)
        {
            foreach (var item in array) CollectTextureInfos(item, found);
        }
        else if (node is JsonObject item)
        {
            foreach (var (name, value) in item)
            {
                if (value is JsonObject info && name.EndsWith("Texture", StringComparison.OrdinalIgnoreCase) && Index(info["index"]) is not null)
                    found.Add(info);
                CollectTextureInfos(value, found);
            }
        }
    }

    /// <summary>
    /// Keeps the used items of a top-level array, in their order, and returns the new index of each old one.
    /// An array left empty is removed: the format does not allow empty arrays.
    /// </summary>
    private static Dictionary<int, int> Renumber(JsonObject root, string name, IEnumerable<int?> used)
    {
        var map = new Dictionary<int, int>();
        if (root[name] is not JsonArray array) return map;
        var keep = used.OfType<int>().Where(i => i < array.Count).Distinct().Order().ToList();
        var items = array.ToList();
        array.Clear();
        foreach (int old in keep)
        {
            map[old] = array.Count;
            array.Add(items[old]);
        }
        if (array.Count == 0) root.Remove(name);
        return map;
    }

    private static void Point(JsonObject owner, string name, Dictionary<int, int> map)
    {
        if (Index(owner[name]) is not { } old) return;
        if (map.TryGetValue(old, out int index)) owner[name] = index;
        else owner.Remove(name);
    }

    private static byte[] Write(JsonObject root, byte[] bin)
    {
        byte[] json = JsonSerializer.SerializeToUtf8Bytes(root);
        int jsonLength = (json.Length + 3) & ~3, binLength = (bin.Length + 3) & ~3;
        long total = 12L + 8 + jsonLength + (bin.Length > 0 ? 8 + binLength : 0);
        if (total > int.MaxValue) throw new InvalidDataException("The cleaned model is larger than 2 GB.");
        var file = new byte[total];
        BinaryPrimitives.WriteUInt32LittleEndian(file, Magic);
        BinaryPrimitives.WriteUInt32LittleEndian(file.AsSpan(4), 2);
        BinaryPrimitives.WriteUInt32LittleEndian(file.AsSpan(8), (uint)total);
        BinaryPrimitives.WriteUInt32LittleEndian(file.AsSpan(12), (uint)jsonLength);
        BinaryPrimitives.WriteUInt32LittleEndian(file.AsSpan(16), JsonChunk);
        json.CopyTo(file, 20);
        file.AsSpan(20 + json.Length, jsonLength - json.Length).Fill((byte)' ');
        if (bin.Length > 0)
        {
            int start = 20 + jsonLength;
            BinaryPrimitives.WriteUInt32LittleEndian(file.AsSpan(start), (uint)binLength);
            BinaryPrimitives.WriteUInt32LittleEndian(file.AsSpan(start + 4), BinChunk);
            bin.CopyTo(file, start + 8);
        }
        return file;
    }
}
