using System.Buffers.Binary;
using System.Text;

namespace WorldOfSkins.Core;

/// <summary>MurmurHash3, 32-bit x86 variant. The game names the meshes in a geometry file by this hash.</summary>
public static class Murmur3
{
    public static uint Hash32(ReadOnlySpan<byte> data, uint seed = 0)
    {
        const uint c1 = 0xcc9e2d51, c2 = 0x1b873593;
        uint h = seed;
        int blocks = data.Length / 4;
        for (int i = 0; i < blocks; i++)
        {
            uint k = BinaryPrimitives.ReadUInt32LittleEndian(data[(i * 4)..]);
            k *= c1; k = uint.RotateLeft(k, 15); k *= c2;
            h ^= k; h = uint.RotateLeft(h, 13); h = h * 5 + 0xe6546b64;
        }
        var tail = data[(blocks * 4)..];
        uint t = 0;
        if (tail.Length >= 3) t ^= (uint)tail[2] << 16;
        if (tail.Length >= 2) t ^= (uint)tail[1] << 8;
        if (tail.Length >= 1)
        {
            t ^= tail[0];
            t *= c1; t = uint.RotateLeft(t, 15); t *= c2;
            h ^= t;
        }
        h ^= (uint)data.Length;
        h ^= h >> 16; h *= 0x85ebca6b; h ^= h >> 13; h *= 0xc2b2ae35; h ^= h >> 16;
        return h;
    }

    public static uint Hash32(string text) => Hash32(Encoding.UTF8.GetBytes(text));
}

/// <summary>Names a slice of a vertex or index buffer of a geometry file.</summary>
public sealed class GeometryMapping
{
    /// <summary>Hash of the render set name with <c>.vertices</c> or <c>.indices</c> appended.</summary>
    public uint Id { get; set; }

    public ushort Buffer { get; set; }
    public ushort TexelDensity { get; set; }

    /// <summary>First item of the slice, in vertices or indices.</summary>
    public uint Offset { get; set; }

    public uint Count { get; set; }
}

/// <summary>A vertex buffer of a geometry file. The data is kept as stored.</summary>
public sealed class GeometryVertexBuffer
{
    private byte[]? _packed, _unpacked;
    private ushort _unpackedStride;
    private string? _failure;

    public byte[] Data { get; set; } = [];

    /// <summary>Layout name, such as <c>set3/xyznuvtbpc</c>.</summary>
    public string Format { get; set; } = "";

    public ushort Stride { get; set; }
    public bool Skinned { get; set; }
    public bool Bumped { get; set; }

    /// <summary>
    /// True when the data is packed with the game's mesh coder: a header of eight bytes, then the vertices as the
    /// vertex codec of meshoptimizer stores them. <see cref="Unpack"/> gives the vertices.
    /// </summary>
    public bool Encoded => GameGeometry.IsEncoded(Data);

    /// <summary>
    /// The vertices, <see cref="Stride"/> bytes each: <see cref="Data"/> itself, or what it holds when it is
    /// packed. The result is kept until the data or the stride changes, and so is a failure. Do not write to it.
    /// </summary>
    /// <exception cref="InvalidDataException">The data is packed and is damaged or in a form the app does not read.</exception>
    public byte[] Unpack()
    {
        if (!Encoded) return Data;
        if (!ReferenceEquals(_packed, Data) || _unpackedStride != Stride)
        {
            (_packed, _unpackedStride, _unpacked, _failure) = (Data, Stride, null, null);
            try
            {
                _unpacked = MeshCodec.UnpackVertices(Data.AsSpan(GameGeometry.EncodedHeadSize), GameGeometry.EncodedCount(Data), Stride);
            }
            catch (InvalidDataException ex)
            {
                _failure = ex.Message;
            }
        }
        return _unpacked ?? throw new InvalidDataException(_failure);
    }
}

/// <summary>An index buffer of a geometry file. The data is kept as stored.</summary>
public sealed class GeometryIndexBuffer
{
    private byte[]? _packed, _unpacked;
    private ushort _unpackedSize;
    private string? _failure;

    public byte[] Data { get; set; } = [];
    public ushort Reserved { get; set; }

    /// <summary>Bytes per index: 2 or 4.</summary>
    public ushort IndexSize { get; set; } = 2;

    /// <summary>
    /// True when the data is packed with the game's mesh coder: a header of eight bytes, then the indices as the
    /// index codec of meshoptimizer stores them. <see cref="Unpack"/> gives the indices.
    /// </summary>
    public bool Encoded => GameGeometry.IsEncoded(Data);

    /// <summary>
    /// The indices, <see cref="IndexSize"/> bytes each: <see cref="Data"/> itself, or what it holds when it is
    /// packed. The result is kept until the data or the index size changes, and so is a failure. Do not write to it.
    /// </summary>
    /// <exception cref="InvalidDataException">The data is packed and is damaged or in a form the app does not read.</exception>
    public byte[] Unpack()
    {
        if (!Encoded) return Data;
        if (!ReferenceEquals(_packed, Data) || _unpackedSize != IndexSize)
        {
            (_packed, _unpackedSize, _unpacked, _failure) = (Data, IndexSize, null, null);
            try
            {
                if (IndexSize is not (2 or 4)) throw new InvalidDataException($"A packed index buffer has indices of {IndexSize} bytes, which the app does not read.");
                var indices = MeshCodec.UnpackIndices(Data.AsSpan(GameGeometry.EncodedHeadSize), GameGeometry.EncodedCount(Data));
                var bytes = new byte[(long)indices.Length * IndexSize];
                for (int i = 0; i < indices.Length; i++)
                {
                    // An index wider than the index size loses its high bits.
                    if (IndexSize == 2) BinaryPrimitives.WriteUInt16LittleEndian(bytes.AsSpan(i * 2), (ushort)indices[i]);
                    else BinaryPrimitives.WriteUInt32LittleEndian(bytes.AsSpan(i * 4), indices[i]);
                }
                _unpacked = bytes;
            }
            catch (InvalidDataException ex)
            {
                _failure = ex.Message;
            }
        }
        return _unpacked ?? throw new InvalidDataException(_failure);
    }
}

/// <summary>A named block of a geometry file that is kept as stored: a collision model or an armour model.</summary>
public sealed class GeometryBlock
{
    public string Name { get; set; } = "";
    public byte[] Data { get; set; } = [];
}

/// <summary>
/// Reads and writes the <c>.geometry</c> files of World of Warships: merged vertex and index buffers, the slices
/// the render sets of a <c>.visual</c> file use, and the collision and armour models. Buffers and models are kept
/// byte for byte, so a file can be read, given another mesh, and written back. A packed buffer is unpacked for a
/// read only and is written as it was stored.
/// </summary>
public sealed class GameGeometry
{
    private const int HeaderSize = 0x48, MappingSize = 0x10, VertexHeadSize = 0x20, IndexHeadSize = 0x10, BlockHeadSize = 0x20;
    private const uint EncodedMagic = 0x44434E45; // "ENCD"

    public List<GeometryMapping> VertexMappings { get; } = [];
    public List<GeometryMapping> IndexMappings { get; } = [];
    public List<GeometryVertexBuffer> VertexBuffers { get; } = [];
    public List<GeometryIndexBuffer> IndexBuffers { get; } = [];
    public List<GeometryBlock> CollisionModels { get; } = [];
    public List<GeometryBlock> ArmorModels { get; } = [];

    /// <summary>True when the armour models are stored before the collision models.</summary>
    public bool ArmorFirst { get; set; }

    /// <summary>Bytes before the packed data of a packed buffer: the magic and the number of vertices or indices.</summary>
    internal const int EncodedHeadSize = 8;

    public static bool IsEncoded(ReadOnlySpan<byte> data) =>
        data.Length >= EncodedHeadSize && BinaryPrimitives.ReadUInt32LittleEndian(data) == EncodedMagic;

    /// <summary>The number of vertices or indices a packed buffer states.</summary>
    internal static int EncodedCount(ReadOnlySpan<byte> data)
    {
        uint count = BinaryPrimitives.ReadUInt32LittleEndian(data[4..]);
        if (count > int.MaxValue) throw new InvalidDataException("A packed buffer of the geometry file has an implausible item count.");
        return (int)count;
    }

    /// <summary>The ID of the vertices of a render set.</summary>
    public static uint VerticesId(string renderSet) => Murmur3.Hash32(renderSet + ".vertices");

    /// <summary>The ID of the indices of a render set.</summary>
    public static uint IndicesId(string renderSet) => Murmur3.Hash32(renderSet + ".indices");

    public GeometryMapping? FindVertices(string renderSet)
    {
        uint id = VerticesId(renderSet);
        return VertexMappings.FirstOrDefault(m => m.Id == id);
    }

    public GeometryMapping? FindIndices(string renderSet)
    {
        uint id = IndicesId(renderSet);
        return IndexMappings.FirstOrDefault(m => m.Id == id);
    }

    public static GameGeometry Load(string path) => Parse(File.ReadAllBytes(path));

    public static GameGeometry Parse(ReadOnlySpan<byte> file)
    {
        if (file.Length < HeaderSize) throw new InvalidDataException("The geometry file is too short.");
        var geometry = new GameGeometry();
        uint vertexBuffers = U32(file, 0x00), indexBuffers = U32(file, 0x04);
        uint vertexMappings = U32(file, 0x08), indexMappings = U32(file, 0x0C);
        uint collisionModels = U32(file, 0x10), armorModels = U32(file, 0x14);
        long vertexMappingsAt = I64(file, 0x18), indexMappingsAt = I64(file, 0x20);
        long vertexBuffersAt = I64(file, 0x28), indexBuffersAt = I64(file, 0x30);
        long collisionAt = I64(file, 0x38), armorAt = I64(file, 0x40);
        const uint limit = 1 << 20;
        if (vertexBuffers > limit || indexBuffers > limit || vertexMappings > limit || indexMappings > limit
            || collisionModels > limit || armorModels > limit)
            throw new InvalidDataException("The geometry file has an implausible item count.");

        ReadMappings(file, vertexMappingsAt, vertexMappings, geometry.VertexMappings);
        ReadMappings(file, indexMappingsAt, indexMappings, geometry.IndexMappings);

        for (int i = 0; i < vertexBuffers; i++)
        {
            long at = vertexBuffersAt + (long)i * VertexHeadSize;
            Need(file, at, VertexHeadSize);
            uint size = U32(file, at + 0x18);
            geometry.VertexBuffers.Add(new GeometryVertexBuffer
            {
                Data = Slice(file, at + I64(file, at), size),
                Format = PackedString(file, at + 0x08),
                Stride = U16(file, at + 0x1C),
                Skinned = file[(int)at + 0x1E] != 0,
                Bumped = file[(int)at + 0x1F] != 0,
            });
        }
        for (int i = 0; i < indexBuffers; i++)
        {
            long at = indexBuffersAt + (long)i * IndexHeadSize;
            Need(file, at, IndexHeadSize);
            geometry.IndexBuffers.Add(new GeometryIndexBuffer
            {
                Data = Slice(file, at + I64(file, at), U32(file, at + 0x08)),
                Reserved = U16(file, at + 0x0C),
                IndexSize = U16(file, at + 0x0E),
            });
        }
        ReadBlocks(file, collisionAt, collisionModels, geometry.CollisionModels);
        ReadBlocks(file, armorAt, armorModels, geometry.ArmorModels);
        geometry.ArmorFirst = armorModels > 0 && collisionModels > 0 && armorAt < collisionAt;

        foreach (var mapping in geometry.VertexMappings)
        {
            if (mapping.Buffer >= geometry.VertexBuffers.Count) throw new InvalidDataException("A mesh names a vertex buffer the file does not have.");
        }
        foreach (var mapping in geometry.IndexMappings)
        {
            if (mapping.Buffer >= geometry.IndexBuffers.Count) throw new InvalidDataException("A mesh names an index buffer the file does not have.");
        }
        return geometry;
    }

    /// <summary>Writes the file in the layout the game's own files have.</summary>
    public byte[] ToArray()
    {
        using var stream = new MemoryStream();
        using var writer = new BinaryWriter(stream, Encoding.Latin1, leaveOpen: true);
        writer.Write(new byte[HeaderSize]);

        long vertexMappingsAt = WriteMappings(writer, VertexMappings);
        long indexMappingsAt = WriteMappings(writer, IndexMappings);

        long vertexBuffersAt = VertexBuffers.Count > 0 ? stream.Position : 0;
        long heads = stream.Position;
        writer.Write(new byte[VertexBuffers.Count * VertexHeadSize]);
        var vertexHeads = new List<(long Data, long Name)>();
        foreach (var buffer in VertexBuffers)
        {
            long data = stream.Position;
            writer.Write(buffer.Data);
            long name = stream.Position;
            writer.Write(Encoding.Latin1.GetBytes(buffer.Format)); writer.Write((byte)0);
            vertexHeads.Add((data, name));
        }

        long indexBuffersAt = IndexBuffers.Count > 0 ? stream.Position : 0;
        long indexHeads = stream.Position;
        writer.Write(new byte[IndexBuffers.Count * IndexHeadSize]);
        var indexData = new List<long>();
        foreach (var buffer in IndexBuffers)
        {
            indexData.Add(stream.Position);
            writer.Write(buffer.Data);
        }

        long collisionAt = 0, armorAt = 0;
        if (ArmorFirst)
        {
            armorAt = WriteBlocks(writer, ArmorModels);
            collisionAt = WriteBlocks(writer, CollisionModels);
        }
        else
        {
            collisionAt = WriteBlocks(writer, CollisionModels);
            armorAt = WriteBlocks(writer, ArmorModels);
        }

        for (int i = 0; i < VertexBuffers.Count; i++)
        {
            var buffer = VertexBuffers[i];
            long at = heads + (long)i * VertexHeadSize;
            stream.Position = at;
            writer.Write(vertexHeads[i].Data - at);
            writer.Write((uint)(buffer.Format.Length + 1));
            writer.Write(0u);
            writer.Write(vertexHeads[i].Name - (at + 0x08));
            writer.Write((uint)buffer.Data.Length);
            writer.Write(buffer.Stride);
            writer.Write((byte)(buffer.Skinned ? 1 : 0));
            writer.Write((byte)(buffer.Bumped ? 1 : 0));
        }
        for (int i = 0; i < IndexBuffers.Count; i++)
        {
            var buffer = IndexBuffers[i];
            long at = indexHeads + (long)i * IndexHeadSize;
            stream.Position = at;
            writer.Write(indexData[i] - at);
            writer.Write((uint)buffer.Data.Length);
            writer.Write(buffer.Reserved);
            writer.Write(buffer.IndexSize);
        }

        stream.Position = 0;
        writer.Write((uint)VertexBuffers.Count); writer.Write((uint)IndexBuffers.Count);
        writer.Write((uint)VertexMappings.Count); writer.Write((uint)IndexMappings.Count);
        writer.Write((uint)CollisionModels.Count); writer.Write((uint)ArmorModels.Count);
        writer.Write(vertexMappingsAt); writer.Write(indexMappingsAt);
        writer.Write(vertexBuffersAt); writer.Write(indexBuffersAt);
        writer.Write(collisionAt); writer.Write(armorAt);
        writer.Flush();
        return stream.ToArray();
    }

    /// <summary>
    /// Adds a mesh in buffers of its own and names it for the render set. The vertices are in the layout
    /// <see cref="GameVertices.Format"/>; the indices count from the first vertex of the mesh.
    /// </summary>
    public void AddMesh(string renderSet, byte[] vertices, int vertexCount, ushort[] indices)
    {
        if (FindVertices(renderSet) is not null || FindIndices(renderSet) is not null)
            throw new InvalidOperationException($"The geometry file already has a mesh named {renderSet}.");
        if (VertexBuffers.Count >= ushort.MaxValue || IndexBuffers.Count >= ushort.MaxValue)
            throw new InvalidOperationException("The geometry file has no room for another buffer.");
        if (vertices.Length != vertexCount * GameVertices.Stride) throw new ArgumentException("The vertex data does not fit the vertex count.", nameof(vertices));

        var indexBytes = new byte[indices.Length * 2];
        for (int i = 0; i < indices.Length; i++) BinaryPrimitives.WriteUInt16LittleEndian(indexBytes.AsSpan(i * 2), indices[i]);

        VertexBuffers.Add(new GeometryVertexBuffer
        {
            Data = vertices, Format = GameVertices.Format, Stride = GameVertices.Stride, Skinned = false, Bumped = true,
        });
        IndexBuffers.Add(new GeometryIndexBuffer { Data = indexBytes, IndexSize = 2 });
        VertexMappings.Add(new GeometryMapping
        {
            Id = VerticesId(renderSet), Buffer = (ushort)(VertexBuffers.Count - 1), Offset = 0, Count = (uint)vertexCount,
        });
        IndexMappings.Add(new GeometryMapping
        {
            Id = IndicesId(renderSet), Buffer = (ushort)(IndexBuffers.Count - 1), Offset = 0, Count = (uint)indices.Length,
        });
    }

    /// <summary>
    /// The indices of a render set, or null when the file has none for it. A packed buffer is unpacked.
    /// </summary>
    /// <exception cref="InvalidDataException">The indices are packed and are damaged or in a form the app does not read.</exception>
    public int[]? ReadIndices(string renderSet)
    {
        if (FindIndices(renderSet) is not { } mapping) return null;
        var buffer = IndexBuffers[mapping.Buffer];
        if (buffer.IndexSize is not (2 or 4)) return null;
        byte[] unpacked = buffer.Unpack();
        long start = (long)mapping.Offset * buffer.IndexSize, length = (long)mapping.Count * buffer.IndexSize;
        if (start + length > unpacked.Length) return null;
        var result = new int[mapping.Count];
        var data = unpacked.AsSpan((int)start, (int)length);
        for (int i = 0; i < result.Length; i++)
        {
            result[i] = buffer.IndexSize == 2
                ? BinaryPrimitives.ReadUInt16LittleEndian(data[(i * 2)..])
                : (int)BinaryPrimitives.ReadUInt32LittleEndian(data[(i * 4)..]);
        }
        return result;
    }

    /// <summary>
    /// The bytes of the vertices of a render set with their stride and layout name, or null when the file has
    /// none for it. A packed buffer is unpacked.
    /// </summary>
    /// <exception cref="InvalidDataException">The vertices are packed and are damaged or in a form the app does not read.</exception>
    public (byte[] Data, int Stride, string Format)? ReadVertices(string renderSet)
    {
        if (FindVertices(renderSet) is not { } mapping) return null;
        var buffer = VertexBuffers[mapping.Buffer];
        if (buffer.Stride == 0) return null;
        byte[] unpacked = buffer.Unpack();
        long start = (long)mapping.Offset * buffer.Stride, length = (long)mapping.Count * buffer.Stride;
        if (start + length > unpacked.Length) return null;
        return (unpacked.AsSpan((int)start, (int)length).ToArray(), buffer.Stride, buffer.Format);
    }

    private static void ReadMappings(ReadOnlySpan<byte> file, long at, uint count, List<GeometryMapping> into)
    {
        if (count == 0) return;
        Need(file, at, (long)count * MappingSize);
        for (int i = 0; i < count; i++)
        {
            long entry = at + (long)i * MappingSize;
            into.Add(new GeometryMapping
            {
                Id = U32(file, entry), Buffer = U16(file, entry + 4), TexelDensity = U16(file, entry + 6),
                Offset = U32(file, entry + 8), Count = U32(file, entry + 12),
            });
        }
    }

    private static long WriteMappings(BinaryWriter writer, List<GeometryMapping> mappings)
    {
        if (mappings.Count == 0) return 0;
        long at = writer.BaseStream.Position;
        foreach (var mapping in mappings)
        {
            writer.Write(mapping.Id); writer.Write(mapping.Buffer); writer.Write(mapping.TexelDensity);
            writer.Write(mapping.Offset); writer.Write(mapping.Count);
        }
        return at;
    }

    private static void ReadBlocks(ReadOnlySpan<byte> file, long at, uint count, List<GeometryBlock> into)
    {
        for (int i = 0; i < count; i++)
        {
            long head = at + (long)i * BlockHeadSize;
            Need(file, head, BlockHeadSize);
            ulong size = BinaryPrimitives.ReadUInt64LittleEndian(file[(int)head..]);
            if (size > int.MaxValue) throw new InvalidDataException("A model block of the geometry file is too large.");
            into.Add(new GeometryBlock
            {
                Name = PackedString(file, head + 0x08),
                Data = Slice(file, head + I64(file, head + 0x18), (uint)size),
            });
        }
    }

    private static long WriteBlocks(BinaryWriter writer, List<GeometryBlock> blocks)
    {
        if (blocks.Count == 0) return 0;
        var stream = writer.BaseStream;
        long at = stream.Position;
        writer.Write(new byte[blocks.Count * BlockHeadSize]);
        var placed = new List<(long Data, long Name)>();
        foreach (var block in blocks)
        {
            long data = stream.Position;
            writer.Write(block.Data);
            long name = stream.Position;
            writer.Write(Encoding.Latin1.GetBytes(block.Name)); writer.Write((byte)0);
            placed.Add((data, name));
        }
        long end = stream.Position;
        for (int i = 0; i < blocks.Count; i++)
        {
            long head = at + (long)i * BlockHeadSize;
            stream.Position = head;
            writer.Write((ulong)blocks[i].Data.Length);
            writer.Write((uint)(blocks[i].Name.Length + 1));
            writer.Write(0u);
            writer.Write(placed[i].Name - (head + 0x08));
            writer.Write(placed[i].Data - head);
        }
        stream.Position = end;
        return at;
    }

    private static string PackedString(ReadOnlySpan<byte> file, long at)
    {
        Need(file, at, 0x10);
        uint count = U32(file, at);
        if (count == 0) return "";
        long text = at + I64(file, at + 0x08);
        Need(file, text, count);
        var bytes = file.Slice((int)text, (int)count);
        int end = bytes.IndexOf((byte)0);
        return Encoding.Latin1.GetString(end >= 0 ? bytes[..end] : bytes);
    }

    private static byte[] Slice(ReadOnlySpan<byte> file, long at, uint size)
    {
        Need(file, at, size);
        return file.Slice((int)at, (int)size).ToArray();
    }

    private static void Need(ReadOnlySpan<byte> file, long at, long size)
    {
        if (at < 0 || size < 0 || at + size > file.Length) throw new InvalidDataException("The geometry file points past its end.");
    }

    private static uint U32(ReadOnlySpan<byte> file, long at) { Need(file, at, 4); return BinaryPrimitives.ReadUInt32LittleEndian(file[(int)at..]); }
    private static ushort U16(ReadOnlySpan<byte> file, long at) { Need(file, at, 2); return BinaryPrimitives.ReadUInt16LittleEndian(file[(int)at..]); }
    private static long I64(ReadOnlySpan<byte> file, long at) { Need(file, at, 8); return BinaryPrimitives.ReadInt64LittleEndian(file[(int)at..]); }
}
