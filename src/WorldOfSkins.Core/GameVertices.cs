using System.Buffers.Binary;
using System.Numerics;

namespace WorldOfSkins.Core;

/// <summary>A triangle mesh in the coordinates of the game: left-handed, Y up, the bow at +Z.</summary>
public sealed class GameMesh
{
    public string Name { get; init; } = "";
    public Vector3[] Positions { get; init; } = [];
    public Vector3[] Normals { get; init; } = [];

    /// <summary>Texture coordinates with the origin at the top left of the image.</summary>
    public Vector2[] Uvs { get; init; } = [];

    /// <summary>Three per triangle, in the winding the game stores.</summary>
    public ushort[] Indices { get; init; } = [];

    public PartMaterial? Material { get; init; }
    public int TriangleCount => Indices.Length / 3;
}

/// <summary>
/// The vertex layout the game uses for hull parts without bones: position, packed normal, texture coordinate as
/// two half floats, packed tangent, and packed binormal, 28 bytes in all.
/// </summary>
public static class GameVertices
{
    public const string Format = "set3/xyznuvtbpc";
    public const ushort Stride = 28;

    /// <summary>The most vertices and the most triangles one mesh may have. The indices are 16 bits wide.</summary>
    public const int MaxPerMesh = 65534;

    /// <summary>Packs a unit vector into three bytes, one per axis, with a zero byte after them.</summary>
    public static uint PackNormal(Vector3 normal)
    {
        static uint Channel(float value) => (uint)Math.Clamp((int)MathF.Round((value + 1) * 127.5f), 0, 255);
        return Channel(normal.X) | Channel(normal.Y) << 8 | Channel(normal.Z) << 16;
    }

    public static Vector3 UnpackNormal(uint packed) =>
        new((packed & 0xFF) / 127.5f - 1, (packed >> 8 & 0xFF) / 127.5f - 1, (packed >> 16 & 0xFF) / 127.5f - 1);

    /// <summary>Encodes the vertices of a mesh. Tangents and binormals are worked out from the texture layout.</summary>
    public static byte[] Encode(GameMesh mesh)
    {
        int count = mesh.Positions.Length;
        if (mesh.Normals.Length != count || mesh.Uvs.Length != count) throw new ArgumentException("The mesh has unequal vertex arrays.", nameof(mesh));
        var tangents = new Vector3[count];
        var binormals = new Vector3[count];
        for (int i = 0; i + 2 < mesh.Indices.Length; i += 3)
        {
            int a = mesh.Indices[i], b = mesh.Indices[i + 1], c = mesh.Indices[i + 2];
            Vector3 e1 = mesh.Positions[b] - mesh.Positions[a], e2 = mesh.Positions[c] - mesh.Positions[a];
            Vector2 d1 = mesh.Uvs[b] - mesh.Uvs[a], d2 = mesh.Uvs[c] - mesh.Uvs[a];
            float det = d1.X * d2.Y - d2.X * d1.Y;
            if (MathF.Abs(det) < 1e-12f) continue;
            // The tangent runs along rising U. The binormal runs along falling V, towards the top of the image.
            var alongU = (e1 * d2.Y - e2 * d1.Y) / det;
            var alongV = (e2 * d1.X - e1 * d2.X) / det;
            foreach (int index in (int[])[a, b, c])
            {
                tangents[index] += alongU;
                binormals[index] -= alongV;
            }
        }

        var data = new byte[count * Stride];
        for (int i = 0; i < count; i++)
        {
            var normal = SafeNormalize(mesh.Normals[i], Vector3.UnitY);
            var tangent = tangents[i] - normal * Vector3.Dot(normal, tangents[i]);
            if (tangent.LengthSquared() < 1e-12f)
            {
                var axis = MathF.Abs(normal.Y) < 0.9f ? Vector3.UnitY : Vector3.UnitX;
                tangent = Vector3.Cross(axis, normal);
            }
            tangent = Vector3.Normalize(tangent);
            var binormal = binormals[i] - normal * Vector3.Dot(normal, binormals[i]) - tangent * Vector3.Dot(tangent, binormals[i]);
            binormal = binormal.LengthSquared() < 1e-12f ? Vector3.Cross(normal, tangent) : Vector3.Normalize(binormal);

            var span = data.AsSpan(i * Stride, Stride);
            BinaryPrimitives.WriteSingleLittleEndian(span, mesh.Positions[i].X);
            BinaryPrimitives.WriteSingleLittleEndian(span[4..], mesh.Positions[i].Y);
            BinaryPrimitives.WriteSingleLittleEndian(span[8..], mesh.Positions[i].Z);
            BinaryPrimitives.WriteUInt32LittleEndian(span[12..], PackNormal(normal));
            // The game stores the coordinate less one half, which keeps the half floats near zero.
            BinaryPrimitives.WriteHalfLittleEndian(span[16..], (Half)(mesh.Uvs[i].X - 0.5f));
            BinaryPrimitives.WriteHalfLittleEndian(span[18..], (Half)(mesh.Uvs[i].Y - 0.5f));
            BinaryPrimitives.WriteUInt32LittleEndian(span[20..], PackNormal(tangent));
            BinaryPrimitives.WriteUInt32LittleEndian(span[24..], PackNormal(binormal));
        }
        return data;
    }

    /// <summary>
    /// Reads positions, normals, and texture coordinates from stored vertices. Every layout of the game starts
    /// with these three; the bytes after them are not read.
    /// </summary>
    public static bool TryDecode(ReadOnlySpan<byte> data, int stride, string format,
        out Vector3[] positions, out Vector3[] normals, out Vector2[] uvs)
    {
        positions = []; normals = []; uvs = [];
        string layout = format[(format.LastIndexOf('/') + 1)..];
        if (stride < 20 || !layout.StartsWith("xyznuv", StringComparison.Ordinal) || data.Length % stride != 0) return false;
        int count = data.Length / stride;
        positions = new Vector3[count]; normals = new Vector3[count]; uvs = new Vector2[count];
        for (int i = 0; i < count; i++)
        {
            var span = data.Slice(i * stride, stride);
            positions[i] = new Vector3(BinaryPrimitives.ReadSingleLittleEndian(span),
                BinaryPrimitives.ReadSingleLittleEndian(span[4..]), BinaryPrimitives.ReadSingleLittleEndian(span[8..]));
            normals[i] = UnpackNormal(BinaryPrimitives.ReadUInt32LittleEndian(span[12..]));
            uvs[i] = new Vector2((float)BinaryPrimitives.ReadHalfLittleEndian(span[16..]) + 0.5f,
                (float)BinaryPrimitives.ReadHalfLittleEndian(span[18..]) + 0.5f);
        }
        return true;
    }

    /// <summary>
    /// Turns a part of a model file into meshes for the game. Model files are right-handed with the bow at -Z, as
    /// ship exports are, so Z is negated and every triangle turned around. A part with more vertices or triangles
    /// than one mesh may have is cut into several.
    /// </summary>
    /// <param name="toHost">Moves ship coordinates into the coordinates of the node the mesh hangs on.</param>
    public static List<GameMesh> FromPart(MeshPart part, string name, Matrix4x4 toHost)
    {
        int count = part.VertexCount;
        var positions = new Vector3[count];
        var normals = new Vector3[count];
        var uvs = new Vector2[count];
        bool authored = part.Normals.Count == count * 3;
        for (int i = 0; i < count; i++)
        {
            positions[i] = new Vector3(part.Positions[i * 3], part.Positions[i * 3 + 1], -part.Positions[i * 3 + 2]);
            if (authored) normals[i] = new Vector3(part.Normals[i * 3], part.Normals[i * 3 + 1], -part.Normals[i * 3 + 2]);
            uvs[i] = part.Uvs.Count >= (i + 1) * 2 ? new Vector2(part.Uvs[i * 2], part.Uvs[i * 2 + 1]) : Vector2.Zero;
        }
        // Turned around: with Z negated, the second and third corner change places.
        var triangles = new List<(int A, int B, int C)>(part.Indices.Count / 3);
        for (int i = 0; i + 2 < part.Indices.Count; i += 3)
        {
            int a = part.Indices[i], b = part.Indices[i + 2], c = part.Indices[i + 1];
            if (a < 0 || b < 0 || c < 0 || a >= count || b >= count || c >= count) continue;
            triangles.Add((a, b, c));
        }
        if (!authored)
        {
            foreach (var (a, b, c) in triangles)
            {
                var face = Vector3.Cross(positions[b] - positions[a], positions[c] - positions[a]);
                normals[a] += face; normals[b] += face; normals[c] += face;
            }
        }
        bool moved = !toHost.IsIdentity;
        for (int i = 0; i < count; i++)
        {
            if (moved)
            {
                positions[i] = Vector3.Transform(positions[i], toHost);
                normals[i] = Vector3.TransformNormal(normals[i], toHost);
            }
            normals[i] = SafeNormalize(normals[i], Vector3.UnitY);
        }

        var meshes = new List<GameMesh>();
        var map = new Dictionary<int, ushort>();
        var chunkPositions = new List<Vector3>(); var chunkNormals = new List<Vector3>(); var chunkUvs = new List<Vector2>();
        var chunkIndices = new List<ushort>();
        void Flush()
        {
            if (chunkIndices.Count == 0) return;
            meshes.Add(new GameMesh
            {
                Name = meshes.Count == 0 ? name : $"{name}_{meshes.Count + 1}",
                Positions = [.. chunkPositions], Normals = [.. chunkNormals], Uvs = [.. chunkUvs], Indices = [.. chunkIndices],
                Material = part.Material,
            });
            map.Clear(); chunkPositions.Clear(); chunkNormals.Clear(); chunkUvs.Clear(); chunkIndices.Clear();
        }
        foreach (var (a, b, c) in triangles)
        {
            int fresh = (map.ContainsKey(a) ? 0 : 1) + (map.ContainsKey(b) ? 0 : 1) + (map.ContainsKey(c) ? 0 : 1);
            if (chunkPositions.Count + fresh > MaxPerMesh || chunkIndices.Count / 3 + 1 > MaxPerMesh) Flush();
            foreach (int index in (int[])[a, b, c])
            {
                if (!map.TryGetValue(index, out ushort local))
                {
                    local = (ushort)chunkPositions.Count;
                    map[index] = local;
                    chunkPositions.Add(positions[index]); chunkNormals.Add(normals[index]); chunkUvs.Add(uvs[index]);
                }
                chunkIndices.Add(local);
            }
        }
        Flush();
        return meshes;
    }

    private static Vector3 SafeNormalize(Vector3 value, Vector3 fallback)
    {
        float length = value.Length();
        return length > 1e-12f && float.IsFinite(length) ? value / length : fallback;
    }
}
