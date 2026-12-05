using System.Buffers.Binary;
using System.Numerics;
using WorldOfSkins.Core;

namespace WorldOfSkins.Core.Tests;

/// <summary>
/// Packs buffers in the layout <see cref="MeshCodec"/> reads, for the tests. The app itself never packs. The
/// output is valid and not the smallest the layout allows.
/// </summary>
internal static class MeshPacker
{
    private static readonly int[] WidthsV0 = [0, 2, 4, 8], WidthsV1 = [0, 1, 2, 4, 8];

    /// <summary>A packed buffer as a geometry file holds it: the magic, the item count, and the packed data.</summary>
    public static byte[] Encoded(byte[] packed, int count)
    {
        var data = new byte[8 + packed.Length];
        "ENCD"u8.CopyTo(data);
        BinaryPrimitives.WriteUInt32LittleEndian(data.AsSpan(4), (uint)count);
        packed.CopyTo(data, 8);
        return data;
    }

    /// <param name="channels">
    /// For version 1, one byte per four bytes of a vertex: 0 stores bytes, 1 stores 16-bit numbers, and 2 stores a
    /// 32-bit number with the changed bits turned left by the upper four bits of the byte.
    /// </param>
    public static byte[] Vertices(ReadOnlySpan<byte> data, int stride, int version = 0, byte[]? channels = null)
    {
        int count = data.Length / stride;
        channels ??= new byte[stride / 4];
        var packed = new List<byte> { (byte)(0xA0 | version) };
        var first = new byte[stride];
        if (count > 0) data[..stride].CopyTo(first);
        var last = (byte[])first.Clone();
        int blockSize = Math.Min(8192 / stride & ~15, 256);

        for (int start = 0; start < count; start += blockSize)
        {
            int n = Math.Min(blockSize, count - start), aligned = n + 15 & ~15;
            int control = packed.Count;
            if (version != 0) packed.AddRange(new byte[stride / 4]);
            for (int k = 0; k < stride; k += 4)
            {
                var columns = new byte[4][];
                for (int j = 0; j < 4; j++) columns[j] = new byte[aligned];
                int channel = version == 0 ? 0 : channels[k / 4];
                uint before = BinaryPrimitives.ReadUInt32LittleEndian(last.AsSpan(k));
                for (int i = 0; i < n; i++)
                {
                    uint value = BinaryPrimitives.ReadUInt32LittleEndian(data[((start + i) * stride + k)..]);
                    uint stored = 0;
                    switch (channel & 3)
                    {
                        case 0:
                            for (int j = 0; j < 4; j++)
                            {
                                byte delta = (byte)((value >> j * 8) - (before >> j * 8));
                                stored |= (uint)(byte)(delta << 1 ^ -(delta >> 7)) << j * 8;
                            }
                            break;
                        case 1:
                            for (int j = 0; j < 4; j += 2)
                            {
                                ushort delta = (ushort)((value >> j * 8) - (before >> j * 8));
                                stored |= (uint)(ushort)(delta << 1 ^ -(delta >> 15)) << j * 8;
                            }
                            break;
                        default:
                            stored = uint.RotateLeft(value ^ before, channel >> 4);
                            break;
                    }
                    for (int j = 0; j < 4; j++) columns[j][i] = (byte)(stored >> j * 8);
                    before = value;
                }

                for (int j = 0; j < 4; j++)
                {
                    if (version == 0)
                    {
                        packed.AddRange(Column(columns[j], WidthsV0));
                        continue;
                    }
                    // The shortest of: all zero, narrow bit fields, wide bit fields, and the bytes as they are.
                    byte[] narrow = Column(columns[j], WidthsV1.AsSpan(0, 4)), wide = Column(columns[j], WidthsV1.AsSpan(1, 4));
                    int mode = columns[j].All(b => b == 0) ? 2 : n <= Math.Min(narrow.Length, wide.Length) ? 3 : narrow.Length <= wide.Length ? 0 : 1;
                    packed[control + k / 4] |= (byte)(mode << j * 2);
                    if (mode == 3) packed.AddRange(columns[j].AsSpan(0, n));
                    else if (mode != 2) packed.AddRange(mode == 0 ? narrow : wide);
                }
            }
            data.Slice((start + n - 1) * stride, stride).CopyTo(last);
        }

        int tail = stride + (version == 0 ? 0 : stride / 4);
        packed.AddRange(new byte[Math.Max(tail, version == 0 ? 32 : 24) - tail]);
        packed.AddRange(first);
        if (version != 0) packed.AddRange(channels);
        return [.. packed];
    }

    private static byte[] Column(byte[] column, ReadOnlySpan<int> widths)
    {
        int groups = column.Length / 16;
        var header = new byte[(groups + 3) / 4];
        var body = new List<byte>();
        for (int g = 0; g < groups; g++)
        {
            var group = column.AsSpan(g * 16, 16);
            int best = -1, bestSize = int.MaxValue;
            for (int w = 0; w < 4; w++)
            {
                int width = widths[w], full = (1 << width) - 1, extra = 0;
                foreach (byte value in group) if (value >= full) extra++;
                if (width == 0 && extra > 0) continue;
                int size = width == 8 ? 16 : width * 2 + extra;
                if (size < bestSize) (best, bestSize) = (w, size);
            }
            header[g / 4] |= (byte)(best << g % 4 * 2);
            int chosen = widths[best];
            if (chosen == 0) continue;
            if (chosen == 8)
            {
                body.AddRange(group);
                continue;
            }
            int sentinel = (1 << chosen) - 1, perByte = 8 / chosen;
            var fields = new byte[16 / perByte];
            for (int i = 0; i < 16; i++)
            {
                int shift = chosen == 1 ? i % 8 : 8 - chosen - i % perByte * chosen;
                fields[i / perByte] |= (byte)(Math.Min(group[i], sentinel) << shift);
            }
            body.AddRange(fields);
            foreach (byte value in group) if (value >= sentinel) body.Add(value);
        }
        return [.. header, .. body];
    }

    public static byte[] Indices(uint[] indices, int version = 1)
    {
        ReadOnlySpan<byte> table = [0x00, 0x76, 0x87, 0x56, 0x67, 0x78, 0xa9, 0x86, 0x65, 0x89, 0x68, 0x98, 0x01, 0x69, 0, 0];
        var codes = new List<byte>();
        var data = new List<byte>();
        var edges = new (uint From, uint To)[16];
        var vertices = new uint[16];
        Array.Fill(edges, (uint.MaxValue, uint.MaxValue));
        Array.Fill(vertices, uint.MaxValue);
        int edgeAt = 0, vertexAt = 0;
        uint next = 0, last = 0;
        int oldest = version >= 1 ? 13 : 15;

        int Vertex(uint v)
        {
            for (int i = 0; i < 16; i++) if (vertices[vertexAt - 1 - i & 15] == v) return i;
            return -1;
        }
        void PushVertex(uint v) { vertices[vertexAt] = v; vertexAt = vertexAt + 1 & 15; }
        void PushEdge(uint from, uint to) { edges[edgeAt] = (from, to); edgeAt = edgeAt + 1 & 15; }
        void Index(uint v)
        {
            uint delta = v - last, value = delta << 1 ^ (uint)((int)delta >> 31);
            do
            {
                data.Add((byte)(value & 127 | (value > 127 ? 128u : 0u)));
                value >>= 7;
            }
            while (value != 0);
            last = v;
        }

        for (int t = 0; t < indices.Length; t += 3)
        {
            uint[] corner = [indices[t], indices[t + 1], indices[t + 2]];
            int found = -1;
            for (int i = 0; i < 16 && found < 0; i++)
            {
                var edge = edges[edgeAt - 1 - i & 15];
                for (int r = 0; r < 3 && found < 0; r++) if (edge == (corner[r], corner[(r + 1) % 3])) found = i << 2 | r;
            }
            if (found >= 0 && found >> 2 < 15)
            {
                int turn = found & 3;
                uint a = corner[turn], b = corner[(turn + 1) % 3], c = corner[(turn + 2) % 3];
                int seen = Vertex(c);
                int third = seen >= 1 && seen < oldest ? seen : c == next ? 0 : 15;
                if (third == 0) next++;
                if (third == 15 && version >= 1)
                {
                    if (c + 1 == last) (third, last) = (13, c);
                    if (c == last + 1) (third, last) = (14, c);
                }
                codes.Add((byte)(found >> 2 << 4 | third));
                if (third == 15) Index(c);
                if (third == 0 || third >= oldest) PushVertex(c);
                PushEdge(c, b);
                PushEdge(a, c);
            }
            else
            {
                int turn = corner[1] == next ? 1 : corner[2] == next ? 2 : 0;
                uint a = corner[turn], b = corner[(turn + 1) % 3], c = corner[(turn + 2) % 3];
                bool reset = a == 0 && b == 1 && c == 2 && next > 0 && version >= 1;
                if (reset)
                {
                    next = 0;
                    Array.Fill(vertices, uint.MaxValue);
                }
                int seenB = Vertex(b), seenC = Vertex(c);
                int first = a == next ? 0 : 15;
                if (first == 0) next++;
                int second = seenB >= 0 && seenB < 14 ? seenB + 1 : b == next ? 0 : 15;
                if (second == 0) next++;
                int third = seenC >= 0 && seenC < 14 ? seenC + 1 : c == next ? 0 : 15;
                if (third == 0) next++;
                byte corners = (byte)(second << 4 | third);
                int entry = table.IndexOf(corners);
                if (first == 0 && entry >= 0 && entry < 14 && !reset)
                {
                    codes.Add((byte)(0xF0 | entry));
                }
                else
                {
                    codes.Add((byte)(0xFE | first));
                    data.Add(corners);
                }
                if (first == 15) Index(a);
                if (second == 15) Index(b);
                if (third == 15) Index(c);
                PushVertex(a);
                if (second is 0 or 15) PushVertex(b);
                if (third is 0 or 15) PushVertex(c);
                PushEdge(b, a);
                PushEdge(c, b);
                PushEdge(a, c);
            }
        }
        return [(byte)(0xE0 | version), .. codes, .. data, .. table];
    }
}

public class MeshCodecTests
{
    /// <summary>Vertices of generated content: smooth numbers, counters, any bits, zeros, and small numbers.</summary>
    internal static byte[] Vertices(int count, int stride, int seed)
    {
        var random = new Random(seed);
        var data = new byte[count * stride];
        for (int i = 0; i < count; i++)
        {
            for (int k = 0; k < stride; k += 4)
            {
                uint word = ((seed + k / 4) % 5) switch
                {
                    0 => BitConverter.SingleToUInt32Bits(MathF.Sin(i * 0.01f + k) * 100),
                    1 => (uint)(i * 3 + k),
                    2 => (uint)random.NextInt64(1L << 32),
                    3 => 0,
                    _ => (uint)(random.Next(4) | i << 16),
                };
                BinaryPrimitives.WriteUInt32LittleEndian(data.AsSpan(i * stride + k), word);
            }
        }
        return data;
    }

    /// <summary>The triangles of a grid of squares, as a mesh of a ship has them.</summary>
    internal static uint[] Grid(int width, int height)
    {
        var indices = new List<uint>();
        for (int y = 0; y + 1 < height; y++)
        {
            for (int x = 0; x + 1 < width; x++)
            {
                uint a = (uint)(y * width + x), b = a + 1, c = a + (uint)width, d = c + 1;
                indices.AddRange([a, b, c, c, b, d]);
            }
        }
        return [.. indices];
    }

    /// <summary>
    /// The index codec keeps the order of the triangles and may start a triangle at another of its corners.
    /// </summary>
    internal static void AssertSameTriangles(IReadOnlyList<uint> expected, IReadOnlyList<uint> actual)
    {
        Assert.Equal(expected.Count, actual.Count);
        for (int i = 0; i < expected.Count; i += 3)
        {
            (uint a, uint b, uint c) = (expected[i], expected[i + 1], expected[i + 2]);
            var triangle = (actual[i], actual[i + 1], actual[i + 2]);
            Assert.True(triangle == (a, b, c) || triangle == (b, c, a) || triangle == (c, a, b), $"Triangle {i / 3} differs.");
        }
    }

    [Fact]
    public void Vertices_unpack_as_they_were_packed()
    {
        int seed = 0;
        foreach (int stride in new[] { 4, 12, 20, 28, 36, 64, 256 })
        {
            foreach (int count in new[] { 0, 1, 15, 16, 17, 255, 256, 257, 300, 1000 })
            {
                var data = Vertices(count, stride, seed++);
                for (int version = 0; version <= 1; version++)
                {
                    var packed = MeshPacker.Vertices(data, stride, version);
                    Assert.True(data.AsSpan().SequenceEqual(MeshCodec.UnpackVertices(packed, count, stride)),
                        $"{count} vertices of {stride} bytes, version {version}");
                }
            }
        }
    }

    [Fact]
    public void Vertices_stored_as_wider_numbers_unpack()
    {
        // Version 1 stores four bytes of a vertex as bytes, as two 16-bit numbers, or as one 32-bit number.
        const int stride = 28, count = 700;
        var data = Vertices(count, stride, 3);
        byte[] channels = [0, 1, 2, 2 | 5 << 4, 1, 2 | 15 << 4, 2 | 1 << 4];
        var packed = MeshPacker.Vertices(data, stride, 1, channels);
        Assert.Equal(data, MeshCodec.UnpackVertices(packed, count, stride));

        // A way to store a value that the layout does not define.
        packed[^1] = 3;
        Assert.Throws<InvalidDataException>(() => MeshCodec.UnpackVertices(packed, count, stride));
    }

    [Fact]
    public void Indices_unpack_as_they_were_packed()
    {
        var random = new Random(5);
        var lists = new List<uint[]>
        {
            Array.Empty<uint>(),
            new uint[] { 0, 1, 2 },
            Grid(2, 2),
            Grid(40, 30),
            // Several meshes in one buffer, each counting from zero.
            new[] { Grid(5, 9), Grid(8, 9), Grid(3, 3), Grid(11, 4) }.SelectMany(g => g).ToArray(),
            // A strip walked forwards and backwards.
            Enumerable.Range(0, 300).SelectMany(i => new[] { (uint)i * 2, (uint)i * 2 + 1, (uint)i * 2 + 2 })
                .Concat(Enumerable.Range(0, 300).SelectMany(i => new[] { 605u - (uint)i * 2, 603u - (uint)i * 2, 604u - (uint)i * 2 })).ToArray(),
            Enumerable.Range(0, 900).Select(_ => (uint)random.Next(20)).ToArray(),
            Enumerable.Range(0, 900).Select(_ => (uint)random.Next(70000)).ToArray(),
            Enumerable.Range(0, 900).Select(_ => (uint)random.NextInt64(1L << 32)).ToArray(),
        };
        // The triangles of a grid in any order.
        var shuffled = Grid(30, 30).Chunk(3).ToArray();
        random.Shuffle(shuffled);
        lists.Add(shuffled.SelectMany(t => t).ToArray());

        foreach (var indices in lists)
        {
            for (int version = 0; version <= 1; version++)
            {
                var packed = MeshPacker.Indices(indices, version);
                AssertSameTriangles(indices, MeshCodec.UnpackIndices(packed, indices.Length));
            }
        }
    }

    /// <summary>
    /// Buffers packed by the encoders of meshoptimizer 1.3 from generated numbers, and what its decoders give for
    /// them.
    /// </summary>
    [Fact]
    public void Buffers_packed_by_meshoptimizer_unpack()
    {
        const int count = 20, stride = 12;
        var vertices = new byte[count * stride];
        for (uint i = 0; i < count; i++)
        {
            var vertex = vertices.AsSpan((int)i * stride);
            BinaryPrimitives.WriteUInt32LittleEndian(vertex, 1000 + i * i * 7);
            BinaryPrimitives.WriteUInt32LittleEndian(vertex[4..], 0x3F000000u + i * 0x00010203u);
            BinaryPrimitives.WriteUInt32LittleEndian(vertex[8..], i % 3 == 0 ? 0u : 0xFF00FF00u);
        }
        var vertexV0 = Convert.FromHexString(
            "A007000E2A46627E9AB6D2EEF5D9BDA18569FF0000004D311506050802222A2A00000000000A066666666666666666660000000000000A04"
            + "444444444444444444000000000000052AAAAAAAAA0000000000051249249249000000000512492492490000000000000000000000000000"
            + "000000000000000000E80300000000003F00000000");
        var vertexV1 = Convert.FromHexString(
            "A1A79566000E2A46627E9AB6D2EEF5D9BDA185694D311506050802222A2A0000000206666666666666660F00060606060204444444444444"
            + "440F0004040404052AAAAAAAAA000000051249249249000000051249249249000000000000000000000000E80300000000003F0000000000"
            + "0000");
        Assert.Equal(vertices, MeshCodec.UnpackVertices(vertexV0, count, stride));
        Assert.Equal(vertices, MeshCodec.UnpackVertices(vertexV1, count, stride));

        // Two squares by two, a second mesh that counts from zero again, and indices beyond 16 bits.
        var indexV0 = Convert.FromHexString("E0FE1F100F4F1F120FFF17FEFF0F060202020202850FF3127FAE9A0CDFD403007687566778A9866589689801690000");
        var indexV1 = Convert.FromHexString("E1FE1E100E4E1E120EFE10FFFF0F06001F0104FFAE9A0CB59A0CD6C508007687566778A9866589689801690000");
        Assert.Equal(
            [0u, 1, 3, 3, 1, 4, 4, 1, 2, 4, 2, 5, 3, 4, 6, 6, 4, 7, 7, 4, 5, 7, 5, 8, 0, 1, 2, 2, 1, 3, 3, 9, 7, 100000, 5, 70000],
            MeshCodec.UnpackIndices(indexV0, 36));
        Assert.Equal(
            [0u, 1, 3, 3, 1, 4, 4, 1, 2, 4, 2, 5, 3, 4, 6, 6, 4, 7, 7, 4, 5, 7, 5, 8, 0, 1, 2, 2, 1, 3, 7, 3, 9, 100000, 5, 70000],
            MeshCodec.UnpackIndices(indexV1, 36));

        // The packer of the tests writes these triangles as meshoptimizer does.
        uint[] indices = [0, 1, 3, 3, 1, 4, 1, 2, 4, 4, 2, 5, 3, 4, 6, 6, 4, 7, 4, 5, 7, 7, 5, 8, 0, 1, 2, 2, 1, 3, 7, 3, 9, 100000, 5, 70000];
        Assert.Equal(indexV0, MeshPacker.Indices(indices, 0));
        Assert.Equal(indexV1, MeshPacker.Indices(indices, 1));
    }

    [Fact]
    public void A_buffer_cut_short_is_refused()
    {
        var data = Vertices(300, 28, 1);
        foreach (int version in new[] { 0, 1 })
        {
            var packed = MeshPacker.Vertices(data, 28, version);
            for (int length = 0; length < packed.Length; length++)
            {
                Assert.Throws<InvalidDataException>(() => MeshCodec.UnpackVertices(packed.AsSpan(0, length), 300, 28));
            }
            // Bytes after the end are refused as well.
            Assert.Throws<InvalidDataException>(() => MeshCodec.UnpackVertices([.. packed, 0], 300, 28));
        }

        var random = new Random(2);
        var indices = Enumerable.Range(0, 600).Select(_ => (uint)random.Next(70000)).ToArray();
        foreach (int version in new[] { 0, 1 })
        {
            var packed = MeshPacker.Indices(indices, version);
            for (int length = 0; length < packed.Length; length++)
            {
                Assert.Throws<InvalidDataException>(() => MeshCodec.UnpackIndices(packed.AsSpan(0, length), indices.Length));
            }
            Assert.Throws<InvalidDataException>(() => MeshCodec.UnpackIndices([.. packed, 0], indices.Length));
        }
    }

    [Fact]
    public void A_count_that_does_not_fit_the_data_is_refused()
    {
        // The layout does not hold the count. It stores whole groups of 16 vertices under a header for four
        // groups, so a count a few vertices too large can pass; these counts cannot.
        var data = Vertices(300, 28, 1);
        foreach (int version in new[] { 0, 1 })
        {
            var packed = MeshPacker.Vertices(data, 28, version);
            foreach (int count in new[] { -1, 0, 1, 255, 256, 288, 600, 100_000, int.MaxValue })
            {
                Assert.True(Record.Exception(() => MeshCodec.UnpackVertices(packed, count, 28)) is InvalidDataException, $"{count} vertices, version {version}");
            }
            foreach (int stride in new[] { 24, 32 })
            {
                Assert.Throws<InvalidDataException>(() => MeshCodec.UnpackVertices(packed, 300, stride));
            }
        }

        var indices = Grid(20, 20);
        foreach (int version in new[] { 0, 1 })
        {
            var packed = MeshPacker.Indices(indices, version);
            foreach (int count in new[] { -3, 0, 3, indices.Length - 3, indices.Length - 1, indices.Length + 1, indices.Length + 3, indices.Length * 2, int.MaxValue - 1 })
            {
                Assert.True(Record.Exception(() => MeshCodec.UnpackIndices(packed, count)) is InvalidDataException, $"{count} indices, version {version}");
            }
        }
    }

    [Theory]
    [InlineData(-4)]
    [InlineData(0)]
    [InlineData(2)]
    [InlineData(30)]
    [InlineData(260)]
    public void A_stride_the_layout_does_not_allow_is_refused(int stride)
    {
        var packed = MeshPacker.Vertices(Vertices(16, 28, 0), 28);
        Assert.Throws<InvalidDataException>(() => MeshCodec.UnpackVertices(packed, 16, stride));
    }

    [Fact]
    public void Data_of_another_kind_or_version_is_refused()
    {
        var vertices = MeshPacker.Vertices(Vertices(16, 28, 0), 28);
        var indices = MeshPacker.Indices(Grid(3, 3));
        Assert.Throws<InvalidDataException>(() => MeshCodec.UnpackVertices(indices, 16, 28));
        Assert.Throws<InvalidDataException>(() => MeshCodec.UnpackIndices(vertices, 24));
        vertices[0] = 0xA2;
        indices[0] = 0xE2;
        Assert.Contains("version 2", Assert.Throws<InvalidDataException>(() => MeshCodec.UnpackVertices(vertices, 16, 28)).Message);
        Assert.Contains("version 2", Assert.Throws<InvalidDataException>(() => MeshCodec.UnpackIndices(indices, 24)).Message);
    }

    [Fact]
    public void Damaged_data_unpacks_or_is_refused()
    {
        // Any other error, such as a read past the end of the data, fails the test.
        var random = new Random(11);
        var data = Vertices(600, 28, 2);
        var indices = Grid(25, 25).Concat(Enumerable.Range(0, 300).Select(_ => (uint)random.Next(100000))).ToArray();
        var sources = new (byte[] Packed, bool IsVertices)[]
        {
            (MeshPacker.Vertices(data, 28, 0), true),
            (MeshPacker.Vertices(data, 28, 1, [0, 1, 2, 2 | 3 << 4, 0, 1, 2]), true),
            (MeshPacker.Indices(indices, 0), false),
            (MeshPacker.Indices(indices, 1), false),
        };
        int refused = 0;
        foreach (var (packed, isVertices) in sources)
        {
            for (int round = 0; round < 3000; round++)
            {
                var copy = (byte[])packed.Clone();
                for (int change = 0; change <= round % 4; change++)
                {
                    int at = random.Next(copy.Length);
                    copy[at] = round % 2 == 0 ? (byte)random.Next(256) : (byte)(copy[at] ^ 1 << random.Next(8));
                }
                if (round % 5 == 0) copy = copy[..random.Next(copy.Length)];
                try
                {
                    if (isVertices) MeshCodec.UnpackVertices(copy, 600, 28);
                    else MeshCodec.UnpackIndices(copy, indices.Length);
                }
                catch (InvalidDataException)
                {
                    refused++;
                }
            }
        }
        Assert.True(refused > 0);
    }
}

public class PackedGeometryTests
{
    /// <summary>
    /// A file with two meshes in one vertex buffer and one index buffer, as the game merges them, and the same
    /// file with both buffers packed.
    /// </summary>
    private static (GameGeometry Plain, GameGeometry Packed) Merged(ushort indexSize = 2, int version = 1)
    {
        GameMesh hull = GameGeometryTests.Quad("HullShape"), house = GameGeometryTests.Quad("HouseShape", 3);
        byte[] vertices = [.. GameVertices.Encode(hull), .. GameVertices.Encode(house)];
        // Each mesh counts its indices from its own first vertex.
        uint[] indices = [.. hull.Indices, .. house.Indices, .. house.Indices];
        var indexBytes = new byte[indices.Length * indexSize];
        for (int i = 0; i < indices.Length; i++)
        {
            if (indexSize == 2) BinaryPrimitives.WriteUInt16LittleEndian(indexBytes.AsSpan(i * 2), (ushort)indices[i]);
            else BinaryPrimitives.WriteUInt32LittleEndian(indexBytes.AsSpan(i * 4), indices[i]);
        }

        GameGeometry Build(byte[] vertexData, byte[] indexData)
        {
            var geometry = new GameGeometry();
            geometry.VertexBuffers.Add(new GeometryVertexBuffer { Data = vertexData, Format = GameVertices.Format, Stride = GameVertices.Stride, Bumped = true });
            geometry.IndexBuffers.Add(new GeometryIndexBuffer { Data = indexData, IndexSize = indexSize });
            geometry.VertexMappings.Add(new GeometryMapping { Id = GameGeometry.VerticesId("HullShape"), Offset = 0, Count = 4 });
            geometry.VertexMappings.Add(new GeometryMapping { Id = GameGeometry.VerticesId("HouseShape"), Offset = 4, Count = 4 });
            geometry.IndexMappings.Add(new GeometryMapping { Id = GameGeometry.IndicesId("HullShape"), Offset = 0, Count = 6 });
            geometry.IndexMappings.Add(new GeometryMapping { Id = GameGeometry.IndicesId("HouseShape"), Offset = 6, Count = 12 });
            return geometry;
        }
        return (Build(vertices, indexBytes), Build(
            MeshPacker.Encoded(MeshPacker.Vertices(vertices, GameVertices.Stride, version), 8),
            MeshPacker.Encoded(MeshPacker.Indices(indices, version), indices.Length)));
    }

    [Theory]
    [InlineData(2, 0)]
    [InlineData(2, 1)]
    [InlineData(4, 1)]
    public void A_packed_file_reads_as_the_file_it_was_packed_from(ushort indexSize, int version)
    {
        var (plain, packed) = Merged(indexSize, version);
        var read = GameGeometry.Parse(packed.ToArray());
        Assert.True(read.VertexBuffers[0].Encoded);
        Assert.True(read.IndexBuffers[0].Encoded);
        foreach (string name in new[] { "HullShape", "HouseShape" })
        {
            var expected = plain.ReadVertices(name)!.Value;
            var actual = read.ReadVertices(name)!.Value;
            Assert.Equal(expected.Data, actual.Data);
            Assert.Equal(expected.Stride, actual.Stride);
            Assert.Equal(expected.Format, actual.Format);
            MeshCodecTests.AssertSameTriangles(
                Array.ConvertAll(plain.ReadIndices(name)!, i => (uint)i), Array.ConvertAll(read.ReadIndices(name)!, i => (uint)i));
        }
        Assert.Equal(new Vector3(1, 1, 3), new Vector3(
            BitConverter.ToSingle(read.ReadVertices("HouseShape")!.Value.Data, 2 * GameVertices.Stride),
            BitConverter.ToSingle(read.ReadVertices("HouseShape")!.Value.Data, 2 * GameVertices.Stride + 4),
            BitConverter.ToSingle(read.ReadVertices("HouseShape")!.Value.Data, 2 * GameVertices.Stride + 8)));
        Assert.Null(read.ReadVertices("Missing"));
    }

    [Fact]
    public void A_packed_buffer_is_written_as_it_was_stored()
    {
        var bytes = Merged().Packed.ToArray();
        var read = GameGeometry.Parse(bytes);
        var stored = read.VertexBuffers[0].Data;
        Assert.NotNull(read.ReadVertices("HullShape"));
        Assert.NotNull(read.ReadIndices("HullShape"));
        Assert.Same(stored, read.VertexBuffers[0].Data);
        Assert.Equal(bytes, read.ToArray());

        // A mesh is added in buffers of its own, and the packed buffers stay.
        var quad = GameGeometryTests.Quad("WoS_plate_1Shape", 5);
        read.AddMesh(quad.Name, GameVertices.Encode(quad), 4, quad.Indices);
        var again = GameGeometry.Parse(read.ToArray());
        Assert.Equal(stored, again.VertexBuffers[0].Data);
        Assert.False(again.VertexBuffers[1].Encoded);
        Assert.Equal([0, 1, 2, 0, 2, 3], again.ReadIndices("WoS_plate_1Shape")!);
        Assert.NotNull(again.ReadVertices("HouseShape"));
    }

    [Fact]
    public void A_damaged_packed_buffer_is_refused_on_a_read()
    {
        var packed = Merged().Packed;
        var vertexData = packed.VertexBuffers[0].Data;
        var indexData = packed.IndexBuffers[0].Data;

        // Cut short.
        packed.VertexBuffers[0].Data = vertexData[..^5];
        packed.IndexBuffers[0].Data = indexData[..^5];
        Assert.Throws<InvalidDataException>(() => packed.ReadVertices("HullShape"));
        Assert.Throws<InvalidDataException>(() => packed.ReadIndices("HullShape"));
        // The same answer for the next mesh of the buffer.
        Assert.Throws<InvalidDataException>(() => packed.ReadVertices("HouseShape"));

        // A count in the header that the data does not hold.
        var miscounted = (byte[])vertexData.Clone();
        BinaryPrimitives.WriteUInt32LittleEndian(miscounted.AsSpan(4), 4000);
        packed.VertexBuffers[0].Data = miscounted;
        Assert.Throws<InvalidDataException>(() => packed.ReadVertices("HullShape"));
        BinaryPrimitives.WriteUInt32LittleEndian(miscounted.AsSpan(4), uint.MaxValue);
        packed.VertexBuffers[0].Data = (byte[])miscounted.Clone();
        Assert.Throws<InvalidDataException>(() => packed.ReadVertices("HullShape"));
        var odd = (byte[])indexData.Clone();
        BinaryPrimitives.WriteUInt32LittleEndian(odd.AsSpan(4), 17);
        packed.IndexBuffers[0].Data = odd;
        Assert.Throws<InvalidDataException>(() => packed.ReadIndices("HullShape"));

        // A stride or an index size the packed data cannot have.
        packed.VertexBuffers[0].Data = vertexData;
        packed.VertexBuffers[0].Stride = 30;
        Assert.Throws<InvalidDataException>(() => packed.ReadVertices("HullShape"));
        packed.IndexBuffers[0].Data = indexData;
        packed.IndexBuffers[0].IndexSize = 3;
        Assert.Null(packed.ReadIndices("HullShape"));
        Assert.Throws<InvalidDataException>(() => packed.IndexBuffers[0].Unpack());

        // Whole again, the buffers read.
        packed.VertexBuffers[0].Stride = GameVertices.Stride;
        packed.IndexBuffers[0].IndexSize = 2;
        Assert.NotNull(packed.ReadVertices("HouseShape"));
        Assert.NotNull(packed.ReadIndices("HouseShape"));
    }

    [Fact]
    public void A_mesh_that_reaches_past_the_unpacked_buffer_is_not_read()
    {
        var packed = Merged().Packed;
        packed.VertexMappings[1].Count = 5;
        packed.IndexMappings[1].Offset = 12;
        Assert.Null(packed.ReadVertices("HouseShape"));
        Assert.Null(packed.ReadIndices("HouseShape"));
        Assert.NotNull(packed.ReadVertices("HullShape"));
    }

    /// <summary>
    /// Runs on files of the game when the variable WOS_MODEL_SAMPLES names a folder with <c>.geometry</c> files.
    /// Such files are not part of the repository.
    /// </summary>
    [Fact]
    public void Packed_buffers_of_files_of_the_game_unpack()
    {
        string? folder = Environment.GetEnvironmentVariable("WOS_MODEL_SAMPLES");
        if (string.IsNullOrEmpty(folder) || !Directory.Exists(folder)) return;
        foreach (string path in Directory.EnumerateFiles(folder, "*.geometry"))
        {
            var geometry = GameGeometry.Load(path);
            foreach (var mapping in geometry.VertexMappings)
            {
                var buffer = geometry.VertexBuffers[mapping.Buffer];
                Assert.True(((long)mapping.Offset + mapping.Count) * buffer.Stride <= buffer.Unpack().Length, path);
            }
            foreach (var mapping in geometry.IndexMappings)
            {
                var buffer = geometry.IndexBuffers[mapping.Buffer];
                Assert.True(((long)mapping.Offset + mapping.Count) * buffer.IndexSize <= buffer.Unpack().Length, path);
            }
        }
    }
}
