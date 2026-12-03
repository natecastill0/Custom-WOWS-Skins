using System.Buffers.Binary;
using System.Numerics;
using System.Text.Json;

namespace WorldOfSkins.Core;

/// <summary>
/// Reads binary glTF 2.0 files (.glb): triangle meshes with positions, normals, and the first texture
/// coordinate set, the node hierarchy, and metallic-roughness materials with embedded images.
/// Every part keeps the name of its mesh, its node path, and its place in the file.
/// The armour model of a ship export is loaded hidden (see <see cref="IsArmor"/>).
/// </summary>
public static class GltfLoader
{
    public const long MaxFileBytes = 1024L * 1024 * 1024;
    private const uint Magic = 0x46546C67, JsonChunk = 0x4E4F534A, BinChunk = 0x004E4942;

    /// <param name="decodeImage">Decodes an embedded image file (PNG, JPEG, DDS). Returns null when it cannot.</param>
    public static ShipModel Load(string path, Func<byte[], PixelBuffer?> decodeImage)
    {
        if (new FileInfo(path).Length > MaxFileBytes) throw new InvalidDataException("The model file is larger than 1 GB.");
        return Parse(File.ReadAllBytes(path), decodeImage);
    }

    /// <summary>
    /// True for the materials of the armour model that ship exports carry next to the visible ship: see-through
    /// shells without a texture, named <c>armor_…</c>. They lie on the hull, the decks, and the superstructure,
    /// and would cover the skin in a preview.
    /// </summary>
    public static bool IsArmor(PartMaterial material) =>
        material.Blend && material.BaseColorImage is null && material.Name.StartsWith("armor_", StringComparison.OrdinalIgnoreCase);

    public static ShipModel Parse(byte[] file, Func<byte[], PixelBuffer?> decodeImage)
    {
        if (file.Length < 20 || BinaryPrimitives.ReadUInt32LittleEndian(file) != Magic)
            throw new InvalidDataException("The file is not a binary glTF (.glb) file.");
        if (BinaryPrimitives.ReadUInt32LittleEndian(file.AsSpan(4)) != 2)
            throw new InvalidDataException("Only glTF version 2 is supported.");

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

        using var document = JsonDocument.Parse(json);
        var reader = new Reader(document.RootElement, bin, decodeImage);
        return reader.Build();
    }

    private sealed class Reader(JsonElement root, ReadOnlyMemory<byte> bin, Func<byte[], PixelBuffer?> decodeImage)
    {
        private readonly Dictionary<int, PartMaterial> _materials = [];
        private readonly Dictionary<int, PixelBuffer?> _images = [];
        private Dictionary<int, string>? _unnamedImages;
        private readonly ShipModel _model = new() { HasAuthoredUvs = true };
        private int _depth;

        private static JsonElement? Get(JsonElement element, string name) =>
            element.ValueKind == JsonValueKind.Object && element.TryGetProperty(name, out var value) ? value : null;

        private static JsonElement Item(JsonElement? array, int index, string what)
        {
            if (array is not { ValueKind: JsonValueKind.Array } a || index < 0 || index >= a.GetArrayLength())
                throw new InvalidDataException($"The file refers to a missing {what}.");
            return a[index];
        }

        private static int Int(JsonElement element, string name, int fallback = 0) =>
            Get(element, name) is { ValueKind: JsonValueKind.Number } v ? v.GetInt32() : fallback;

        private static float Float(JsonElement element, string name, float fallback) =>
            Get(element, name) is { ValueKind: JsonValueKind.Number } v ? v.GetSingle() : fallback;

        public ShipModel Build()
        {
            var scenes = Get(root, "scenes");
            var nodes = scenes is not null
                ? Get(Item(scenes, Int(root, "scene"), "scene"), "nodes")
                : null;
            if (nodes is { ValueKind: JsonValueKind.Array } list)
            {
                foreach (var node in list.EnumerateArray()) Visit(node.GetInt32(), Matrix4x4.Identity, "");
            }
            else if (Get(root, "nodes") is { ValueKind: JsonValueKind.Array } all)
            {
                for (int i = 0; i < all.GetArrayLength(); i++) Visit(i, Matrix4x4.Identity, "");
            }
            if (_model.TriangleCount == 0) throw new InvalidDataException("The model contains no triangles.");
            _model.ComputeBounds();
            return _model;
        }

        private void Visit(int index, Matrix4x4 parent, string parentPath)
        {
            if (++_depth > 64) throw new InvalidDataException("The node hierarchy is too deep.");
            var node = Item(Get(root, "nodes"), index, "node");
            var world = Local(node) * parent;
            string name = Get(node, "name")?.GetString() is { Length: > 0 } given ? given : $"Node {index + 1}";
            string path = parentPath.Length == 0 ? name : parentPath + "/" + name;
            if (Get(node, "mesh") is { } mesh)
            {
                int meshIndex = mesh.GetInt32();
                AddMesh(Item(Get(root, "meshes"), meshIndex, "mesh"), world, index, meshIndex, name, path);
            }
            if (Get(node, "children") is { ValueKind: JsonValueKind.Array } children)
            {
                foreach (var child in children.EnumerateArray()) Visit(child.GetInt32(), world, path);
            }
            _depth--;
        }

        private static Matrix4x4 Local(JsonElement node)
        {
            if (Get(node, "matrix") is { ValueKind: JsonValueKind.Array } m && m.GetArrayLength() == 16)
            {
                // glTF stores column vectors in column-major order, which is the element order used here for row vectors.
                var v = m.EnumerateArray().Select(e => e.GetSingle()).ToArray();
                return new Matrix4x4(v[0], v[1], v[2], v[3], v[4], v[5], v[6], v[7], v[8], v[9], v[10], v[11], v[12], v[13], v[14], v[15]);
            }
            float[] Values(string name, float[] fallback) =>
                Get(node, name) is { ValueKind: JsonValueKind.Array } a && a.GetArrayLength() == fallback.Length
                    ? a.EnumerateArray().Select(e => e.GetSingle()).ToArray()
                    : fallback;
            float[] s = Values("scale", [1, 1, 1]), r = Values("rotation", [0, 0, 0, 1]), t = Values("translation", [0, 0, 0]);
            return Matrix4x4.CreateScale(s[0], s[1], s[2])
                   * Matrix4x4.CreateFromQuaternion(new Quaternion(r[0], r[1], r[2], r[3]))
                   * Matrix4x4.CreateTranslation(t[0], t[1], t[2]);
        }

        private void AddMesh(JsonElement mesh, Matrix4x4 world, int nodeIndex, int meshIndex, string nodeName, string path)
        {
            if (Get(mesh, "primitives") is not { ValueKind: JsonValueKind.Array } primitives) return;
            string meshName = Get(mesh, "name")?.GetString() is { Length: > 0 } given ? given : nodeName;
            int primitiveIndex = -1;
            foreach (var primitive in primitives.EnumerateArray())
            {
                primitiveIndex++;
                if (Int(primitive, "mode", 4) != 4) continue;
                if (Get(primitive, "attributes") is not { } attributes || Get(attributes, "POSITION") is not { } positionAccessor) continue;
                var material = Material(Int(primitive, "material", -1));
                var source = new MeshSource(nodeIndex, meshIndex, primitiveIndex);

                float[] positions = ReadFloats(positionAccessor.GetInt32(), 3);
                float[]? normals = Get(attributes, "NORMAL") is { } n ? ReadFloats(n.GetInt32(), 3) : null;
                float[]? uvs = Get(attributes, "TEXCOORD_0") is { } uv ? ReadFloats(uv.GetInt32(), 2) : null;
                int count = positions.Length / 3;
                if (normals is not null && normals.Length != positions.Length) normals = null;
                if (uvs is not null && uvs.Length != count * 2) uvs = null;

                var part = new MeshPart(SurfaceKind.Textured)
                {
                    Material = material, Name = meshName, NodePath = path, Source = source, Hidden = IsArmor(material),
                };
                for (int i = 0; i < count; i++)
                {
                    var p = Vector3.Transform(new Vector3(positions[i * 3], positions[i * 3 + 1], positions[i * 3 + 2]), world);
                    part.AddVertex(p.X, p.Y, p.Z, uvs?[i * 2] ?? 0, uvs?[i * 2 + 1] ?? 0);
                    if (normals is null) continue;
                    var normal = Vector3.TransformNormal(new Vector3(normals[i * 3], normals[i * 3 + 1], normals[i * 3 + 2]), world);
                    part.Normals.Add(normal.X); part.Normals.Add(normal.Y); part.Normals.Add(normal.Z);
                }

                if (Get(primitive, "indices") is { } indexAccessor)
                {
                    foreach (int index in ReadIndices(indexAccessor.GetInt32()))
                    {
                        if (index < 0 || index >= count) throw new InvalidDataException("A triangle refers to a missing vertex.");
                        part.Indices.Add(index);
                    }
                }
                else
                {
                    for (int i = 0; i < count; i++) part.Indices.Add(i);
                }
                part.Indices.RemoveRange(part.Indices.Count - part.Indices.Count % 3, part.Indices.Count % 3);
                if (part.Indices.Count > 0) _model.Parts.Add(part);
            }
        }

        private (ReadOnlyMemory<byte> Data, int Stride, int Count, int ComponentType, bool Normalized, int Components) Accessor(int index)
        {
            var accessor = Item(Get(root, "accessors"), index, "accessor");
            if (Get(accessor, "sparse") is not null) throw new NotSupportedException("Sparse accessors are not supported.");
            var view = Item(Get(root, "bufferViews"), Int(accessor, "bufferView", -1), "buffer view");
            if (Int(view, "buffer") != 0) throw new NotSupportedException("Only the embedded binary buffer is supported.");
            int components = Get(accessor, "type")?.GetString() switch
            {
                "SCALAR" => 1, "VEC2" => 2, "VEC3" => 3, "VEC4" => 4,
                _ => throw new NotSupportedException("Unsupported accessor type."),
            };
            int componentType = Int(accessor, "componentType");
            int size = componentType switch
            {
                5120 or 5121 => 1, 5122 or 5123 => 2, 5125 or 5126 => 4,
                _ => throw new NotSupportedException("Unsupported component type."),
            };
            int count = Int(accessor, "count");
            int stride = Int(view, "byteStride", size * components);
            long start = (long)Int(view, "byteOffset") + Int(accessor, "byteOffset");
            long end = start + (long)stride * Math.Max(0, count - 1) + size * components;
            if (count < 0 || start < 0 || stride < size * components || (count > 0 && end > bin.Length))
                throw new InvalidDataException("An accessor runs past the end of the binary buffer.");
            bool normalized = Get(accessor, "normalized") is { ValueKind: JsonValueKind.True };
            return (count == 0 ? default : bin.Slice((int)start, (int)(end - start)), stride, count, componentType, normalized, components);
        }

        private float[] ReadFloats(int accessor, int components)
        {
            var a = Accessor(accessor);
            if (a.Components != components) throw new InvalidDataException("A vertex attribute has the wrong number of components.");
            var result = new float[a.Count * components];
            var data = a.Data.Span;
            for (int i = 0; i < a.Count; i++)
            {
                for (int c = 0; c < components; c++)
                {
                    var item = data[(i * a.Stride)..];
                    result[i * components + c] = a.ComponentType switch
                    {
                        5126 => BinaryPrimitives.ReadSingleLittleEndian(item[(c * 4)..]),
                        5121 => a.Normalized ? item[c] / 255f : item[c],
                        5123 => a.Normalized
                            ? BinaryPrimitives.ReadUInt16LittleEndian(item[(c * 2)..]) / 65535f
                            : BinaryPrimitives.ReadUInt16LittleEndian(item[(c * 2)..]),
                        5120 => a.Normalized ? Math.Max((sbyte)item[c] / 127f, -1f) : (sbyte)item[c],
                        5122 => a.Normalized
                            ? Math.Max(BinaryPrimitives.ReadInt16LittleEndian(item[(c * 2)..]) / 32767f, -1f)
                            : BinaryPrimitives.ReadInt16LittleEndian(item[(c * 2)..]),
                        _ => throw new NotSupportedException("Unsupported vertex component type."),
                    };
                }
            }
            return result;
        }

        private int[] ReadIndices(int accessor)
        {
            var a = Accessor(accessor);
            if (a.Components != 1) throw new InvalidDataException("An index accessor is not scalar.");
            var result = new int[a.Count];
            var data = a.Data.Span;
            for (int i = 0; i < a.Count; i++)
            {
                var item = data[(i * a.Stride)..];
                result[i] = a.ComponentType switch
                {
                    5121 => item[0],
                    5123 => BinaryPrimitives.ReadUInt16LittleEndian(item),
                    5125 => checked((int)BinaryPrimitives.ReadUInt32LittleEndian(item)),
                    _ => throw new NotSupportedException("Unsupported index type."),
                };
            }
            return result;
        }

        private PartMaterial Material(int index)
        {
            if (_materials.TryGetValue(index, out var cached)) return cached;
            PartMaterial material;
            if (index < 0)
            {
                material = new PartMaterial { Name = "Default", Metallic = 0, Roughness = 0.6f };
            }
            else
            {
                var m = Item(Get(root, "materials"), index, "material");
                var pbr = Get(m, "pbrMetallicRoughness") ?? default;
                float[] factor = Get(pbr, "baseColorFactor") is { ValueKind: JsonValueKind.Array } f && f.GetArrayLength() >= 3
                    ? f.EnumerateArray().Select(e => e.GetSingle()).ToArray()
                    : [1, 1, 1, 1];
                int baseImage = ImageIndex(Get(pbr, "baseColorTexture"));
                material = new PartMaterial
                {
                    Name = MaterialName(m, index),
                    BaseColorImage = ImageName(baseImage) ?? UnnamedImageKey(baseImage),
                    BaseColor = Image(baseImage),
                    Normal = Image(ImageIndex(Get(m, "normalTexture"))),
                    MetallicRoughness = Image(ImageIndex(Get(pbr, "metallicRoughnessTexture"))),
                    BaseColorFactor = (factor[0], factor[1], factor[2]),
                    Metallic = Float(pbr, "metallicFactor", 1),
                    Roughness = Float(pbr, "roughnessFactor", 1),
                    AlphaCutoff = Get(m, "alphaMode")?.GetString() == "MASK" ? Float(m, "alphaCutoff", 0.5f) : 0,
                    Blend = Get(m, "alphaMode")?.GetString() == "BLEND",
                };
            }
            return _materials[index] = material;
        }

        private int ImageIndex(JsonElement? textureInfo)
        {
            if (textureInfo is not { } info || Get(info, "index") is not { } textureIndex) return -1;
            var texture = Item(Get(root, "textures"), textureIndex.GetInt32(), "texture");
            return Int(texture, "source", -1);
        }

        private static string MaterialName(JsonElement material, int index) =>
            Get(material, "name")?.GetString() is { Length: > 0 } name ? name : $"Material {index + 1}";

        /// <summary>
        /// Key for a base colour image without a name, as in a ship export saved by a tool that drops image names:
        /// the name of the first material that shows the image, so the materials that share an image share a key.
        /// A material name that comes first for several images gets the image number added, so each image keeps
        /// its own key.
        /// </summary>
        private string? UnnamedImageKey(int image)
        {
            if (image < 0) return null;
            if (_unnamedImages is null)
            {
                var owners = new Dictionary<int, string>();
                if (Get(root, "materials") is { ValueKind: JsonValueKind.Array } materials)
                {
                    int index = 0;
                    foreach (var material in materials.EnumerateArray())
                    {
                        int at = index++;
                        try
                        {
                            int shown = ImageIndex(Get(Get(material, "pbrMetallicRoughness") ?? default, "baseColorTexture"));
                            if (shown >= 0 && ImageName(shown) is null) owners.TryAdd(shown, MaterialName(material, at));
                        }
                        catch (InvalidDataException)
                        {
                            // A material that no mesh uses may refer to a missing texture.
                        }
                    }
                }
                var shared = owners.Values.GroupBy(name => name, StringComparer.Ordinal).Where(g => g.Count() > 1).Select(g => g.Key).ToHashSet(StringComparer.Ordinal);
                _unnamedImages = owners.ToDictionary(o => o.Key, o => shared.Contains(o.Value) ? $"{o.Value} · image {o.Key + 1}" : o.Value);
            }
            return _unnamedImages.GetValueOrDefault(image);
        }

        private string? ImageName(int index)
        {
            if (index < 0) return null;
            var image = Item(Get(root, "images"), index, "image");
            return Get(image, "name")?.GetString() ?? Get(image, "uri")?.GetString();
        }

        private PixelBuffer? Image(int index)
        {
            if (index < 0) return null;
            if (_images.TryGetValue(index, out var cached)) return cached;
            var image = Item(Get(root, "images"), index, "image");
            PixelBuffer? result = null;
            if (Get(image, "bufferView") is { } viewIndex)
            {
                var view = Item(Get(root, "bufferViews"), viewIndex.GetInt32(), "buffer view");
                long start = Int(view, "byteOffset"), length = Int(view, "byteLength");
                if (start < 0 || length < 0 || start + length > bin.Length)
                    throw new InvalidDataException("An image runs past the end of the binary buffer.");
                result = decodeImage(bin.Slice((int)start, (int)length).ToArray());
            }
            return _images[index] = result;
        }
    }
}
