namespace WorldOfSkins.Core;

/// <summary>
/// Unpacks the vertex and index buffers a geometry file stores packed. The game packs them with the vertex and
/// index codecs of meshoptimizer; both are read here in their versions 0 and 1. Every read is checked against
/// the length of the input, so damaged data raises an <see cref="InvalidDataException"/>.
/// </summary>
public static class MeshCodec
{
    /// <summary>The largest vertex the vertex codec takes, in bytes. A stride is a multiple of four.</summary>
    public const int MaxStride = 256;

    private const int VertexHeader = 0xA0, IndexHeader = 0xE0, LastVersion = 1;

    // A block holds as many vertices as fit 8192 bytes, in whole groups of 16 and at most 256.
    private const int BlockBytes = 8192, BlockVertices = 256, GroupSize = 16;

    // A group takes up to 8 bytes of bit fields and 16 bytes of values. The codec asks for this much input before
    // each group, which the padding at the end of the data always leaves in a whole buffer.
    private const int GroupReach = 24;

    private const int TailV0 = 32, TailV1 = 24, IndexTail = 16;
    private const long MaxUnpackedBytes = 1L << 30;

    private static ReadOnlySpan<byte> BitsV0 => [0, 2, 4, 8];
    private static ReadOnlySpan<byte> BitsV1 => [0, 1, 2, 4, 8];

    /// <summary>
    /// Unpacks a vertex buffer into <paramref name="count"/> vertices of <paramref name="stride"/> bytes. The
    /// packed data does not hold the count or the stride. It stores whole groups of 16 vertices, so a count a few
    /// vertices larger than the packed one can pass and gives copies of the last vertex.
    /// </summary>
    /// <param name="packed">The packed data, from its header byte to its end.</param>
    public static byte[] UnpackVertices(ReadOnlySpan<byte> packed, int count, int stride)
    {
        if (stride <= 0 || stride > MaxStride || stride % 4 != 0)
            throw new InvalidDataException($"A packed vertex buffer has vertices of {stride} bytes, which the mesh coder does not take.");
        if (count < 0) throw new InvalidDataException("A packed vertex buffer has an implausible vertex count.");
        if (packed.Length < 1) throw new InvalidDataException("A packed vertex buffer is empty.");
        if ((packed[0] & 0xF0) != VertexHeader) throw new InvalidDataException("A packed vertex buffer does not start as the mesh coder writes it.");
        int version = packed[0] & 0x0F;
        if (version > LastVersion) throw new InvalidDataException($"A packed vertex buffer has version {version}, which the app does not read.");

        // The data ends with the first vertex and, from version 1 on, one byte per four bytes of a vertex that
        // says how the four are stored. Zeros before the two fill the end up to a fixed length.
        int tail = stride + (version == 0 ? 0 : stride / 4);
        int paddedTail = Math.Max(tail, version == 0 ? TailV0 : TailV1);
        int blockSize = Math.Min(BlockBytes / stride & ~(GroupSize - 1), BlockVertices);
        long blocks = ((long)count + blockSize - 1) / blockSize;
        // A block takes at least one byte per byte of a vertex in version 0, and one per four from version 1 on.
        long least = 1 + blocks * (version == 0 ? stride : stride / 4) + paddedTail;
        if (packed.Length < least) throw new InvalidDataException("A packed vertex buffer is too short for its vertex count.");
        if ((long)count * stride > MaxUnpackedBytes) throw new InvalidDataException("A packed vertex buffer is too large.");

        Span<byte> last = stackalloc byte[MaxStride];
        packed.Slice(packed.Length - tail, stride).CopyTo(last);
        var channels = version == 0 ? default : packed.Slice(packed.Length - tail + stride, stride / 4);

        var result = new byte[count * stride];
        Span<byte> columns = stackalloc byte[BlockVertices * 4];
        int at = 1;
        for (int done = 0; done < count;)
        {
            int size = Math.Min(blockSize, count - done);
            at = UnpackBlock(packed, at, result.AsSpan(done * stride, size * stride), size, stride, last, channels, version, columns);
            done += size;
        }
        if (packed.Length - at != paddedTail) throw new InvalidDataException("The length of a packed vertex buffer does not fit its vertex count.");
        return result;
    }

    /// <summary>
    /// Unpacks an index buffer into <paramref name="count"/> indices, three per triangle. An index is not
    /// compared with a vertex count.
    /// </summary>
    /// <param name="packed">The packed data, from its header byte to its end.</param>
    public static uint[] UnpackIndices(ReadOnlySpan<byte> packed, int count)
    {
        if (count < 0 || count % 3 != 0) throw new InvalidDataException("A packed index buffer has an index count that is not a multiple of three.");
        if (packed.Length < 1) throw new InvalidDataException("A packed index buffer is empty.");
        if ((packed[0] & 0xF0) != IndexHeader) throw new InvalidDataException("A packed index buffer does not start as the mesh coder writes it.");
        int version = packed[0] & 0x0F;
        if (version > LastVersion) throw new InvalidDataException($"A packed index buffer has version {version}, which the app does not read.");
        // The data holds one code byte per triangle, then the bytes the codes ask for, then a table of 16 bytes.
        int triangles = count / 3;
        if (packed.Length < 1L + triangles + IndexTail) throw new InvalidDataException("A packed index buffer is too short for its index count.");
        if ((long)count * sizeof(uint) > MaxUnpackedBytes) throw new InvalidDataException("A packed index buffer is too large.");

        // The last 16 edges and the last 16 vertices. A code names an entry by how long ago it was added.
        Span<uint> edges = stackalloc uint[32];
        Span<uint> vertices = stackalloc uint[16];
        edges.Fill(uint.MaxValue);
        vertices.Fill(uint.MaxValue);
        int edgeAt = 0, vertexAt = 0;
        uint next = 0, last = 0;
        int oldest = version >= 1 ? 13 : 15;

        int code = 1, codeEnd = 1 + triangles, data = codeEnd;
        // A triangle takes at most 16 bytes after the codes: one byte and three indices of five bytes. A read
        // that starts at or before the table therefore ends inside the buffer.
        int dataEnd = packed.Length - IndexTail;
        var table = packed.Slice(dataEnd, IndexTail);

        var result = new uint[count];
        int written = 0;
        while (code < codeEnd)
        {
            int triangle = packed[code++];
            uint a, b, c;
            if (triangle < 0xF0)
            {
                // Two corners come from an edge of an earlier triangle.
                int edge = (edgeAt - 1 - (triangle >> 4) & 15) * 2;
                a = edges[edge];
                b = edges[edge + 1];
                int third = triangle & 15;
                if (third < oldest)
                {
                    if (third == 0)
                    {
                        c = next++;
                        vertices[vertexAt] = c;
                        vertexAt = vertexAt + 1 & 15;
                    }
                    else
                    {
                        c = vertices[vertexAt - 1 - third & 15];
                    }
                }
                else
                {
                    if (data > dataEnd) throw IndicesEndEarly();
                    // In version 1 the codes 13 and 14 stand for the index before and after the last stored one.
                    c = third != 15 ? last + (uint)(third * 2 - 27) : ReadIndex(packed, ref data, last);
                    last = c;
                    vertices[vertexAt] = c;
                    vertexAt = vertexAt + 1 & 15;
                }
                PushEdge(edges, ref edgeAt, c, b);
                PushEdge(edges, ref edgeAt, a, c);
            }
            else
            {
                if (triangle < 0xFE)
                {
                    // The first corner is new. The table says where the other two come from.
                    int corners = table[triangle & 15];
                    int second = corners >> 4, third = corners & 15;
                    a = next++;
                    b = second == 0 ? next++ : vertices[vertexAt - second & 15];
                    c = third == 0 ? next++ : vertices[vertexAt - third & 15];
                    vertices[vertexAt] = a;
                    vertexAt = vertexAt + 1 & 15;
                    if (second == 0)
                    {
                        vertices[vertexAt] = b;
                        vertexAt = vertexAt + 1 & 15;
                    }
                    if (third == 0)
                    {
                        vertices[vertexAt] = c;
                        vertexAt = vertexAt + 1 & 15;
                    }
                }
                else
                {
                    if (data > dataEnd) throw IndicesEndEarly();
                    int corners = packed[data++];
                    int first = triangle == 0xFE ? 0 : 15, second = corners >> 4, third = corners & 15;
                    // A zero byte here starts the count of new vertices again, as at the start of another mesh.
                    if (corners == 0) next = 0;
                    a = first == 0 ? next++ : 0;
                    b = second == 0 ? next++ : vertices[vertexAt - second & 15];
                    c = third == 0 ? next++ : vertices[vertexAt - third & 15];
                    if (first == 15) last = a = ReadIndex(packed, ref data, last);
                    if (second == 15) last = b = ReadIndex(packed, ref data, last);
                    if (third == 15) last = c = ReadIndex(packed, ref data, last);
                    vertices[vertexAt] = a;
                    vertexAt = vertexAt + 1 & 15;
                    vertices[vertexAt] = b;
                    if (second is 0 or 15) vertexAt = vertexAt + 1 & 15;
                    vertices[vertexAt] = c;
                    if (third is 0 or 15) vertexAt = vertexAt + 1 & 15;
                }
                PushEdge(edges, ref edgeAt, b, a);
                PushEdge(edges, ref edgeAt, c, b);
                PushEdge(edges, ref edgeAt, a, c);
            }
            result[written++] = a;
            result[written++] = b;
            result[written++] = c;
        }
        if (data != dataEnd) throw new InvalidDataException("The length of a packed index buffer does not fit its index count.");
        return result;
    }

    /// <summary>Unpacks one block of vertices and returns where the next block starts.</summary>
    private static int UnpackBlock(ReadOnlySpan<byte> packed, int at, Span<byte> block, int count, int stride,
        Span<byte> last, ReadOnlySpan<byte> channels, int version, Span<byte> columns)
    {
        int aligned = count + GroupSize - 1 & ~(GroupSize - 1);
        int control = at;
        if (version != 0)
        {
            if (packed.Length - at < stride / 4) throw VerticesEndEarly();
            at += stride / 4;
        }

        // The block is stored by column: byte 0 of every vertex, then byte 1, and so on, four columns at a time.
        for (int k = 0; k < stride; k += 4)
        {
            int modes = version == 0 ? 0 : packed[control + k / 4];
            for (int j = 0; j < 4; j++)
            {
                var column = columns[(j * count)..];
                int mode = modes >> j * 2 & 3;
                if (mode == 3)
                {
                    // Stored as it is.
                    if (packed.Length - at < count) throw VerticesEndEarly();
                    packed.Slice(at, count).CopyTo(column);
                    at += count;
                }
                else if (mode == 2)
                {
                    column[..count].Clear();
                }
                else
                {
                    at = UnpackColumn(packed, at, column[..aligned], version == 0 ? BitsV0 : BitsV1[mode..]);
                }
            }

            // A column holds the differences from one vertex to the next, starting from the last vertex of the
            // block before.
            int channel = version == 0 ? 0 : channels[k / 4];
            switch (channel & 3)
            {
                case 0:
                    for (int j = 0; j < 4; j++)
                    {
                        byte value = last[k + j];
                        var column = columns.Slice(j * count, count);
                        for (int i = 0; i < count; i++)
                        {
                            int delta = column[i];
                            value = (byte)((-(delta & 1) ^ delta >> 1) + value);
                            block[i * stride + k + j] = value;
                        }
                    }
                    break;
                case 1:
                    for (int j = 0; j < 4; j += 2)
                    {
                        ushort value = (ushort)(last[k + j] | last[k + j + 1] << 8);
                        ReadOnlySpan<byte> low = columns.Slice(j * count, count), high = columns.Slice((j + 1) * count, count);
                        for (int i = 0; i < count; i++)
                        {
                            int delta = low[i] | high[i] << 8;
                            value = (ushort)((-(delta & 1) ^ delta >> 1) + value);
                            block[i * stride + k + j] = (byte)value;
                            block[i * stride + k + j + 1] = (byte)(value >> 8);
                        }
                    }
                    break;
                case 2:
                {
                    // Four bytes as one number: each is the one before, changed by the stored bits turned right.
                    uint value = (uint)(last[k] | last[k + 1] << 8 | last[k + 2] << 16 | last[k + 3] << 24);
                    int turn = 32 - (channel >> 4) & 31;
                    for (int i = 0; i < count; i++)
                    {
                        uint stored = (uint)(columns[i] | columns[count + i] << 8 | columns[count * 2 + i] << 16 | columns[count * 3 + i] << 24);
                        value ^= uint.RotateLeft(stored, turn);
                        int to = i * stride + k;
                        block[to] = (byte)value;
                        block[to + 1] = (byte)(value >> 8);
                        block[to + 2] = (byte)(value >> 16);
                        block[to + 3] = (byte)(value >> 24);
                    }
                    break;
                }
                default:
                    throw new InvalidDataException("A packed vertex buffer stores a value in a form the app does not read.");
            }
        }
        block.Slice((count - 1) * stride, stride).CopyTo(last);
        return at;
    }

    /// <summary>
    /// Unpacks one column of a block: two bits per group of 16 bytes that choose the width of its bit fields,
    /// then the groups.
    /// </summary>
    private static int UnpackColumn(ReadOnlySpan<byte> packed, int at, Span<byte> column, ReadOnlySpan<byte> widths)
    {
        int groups = column.Length / GroupSize;
        int header = at, headerSize = (groups + 3) / 4;
        if (packed.Length - at < headerSize) throw VerticesEndEarly();
        at += headerSize;
        for (int g = 0; g < groups; g++)
        {
            if (packed.Length - at < GroupReach) throw VerticesEndEarly();
            int width = widths[packed[header + g / 4] >> g % 4 * 2 & 3];
            var group = column.Slice(g * GroupSize, GroupSize);
            switch (width)
            {
                case 0:
                    group.Clear();
                    break;
                case 8:
                    packed.Slice(at, GroupSize).CopyTo(group);
                    at += GroupSize;
                    break;
                default:
                {
                    // A bit field holds a value, or all ones for a value that follows the bit fields as a byte.
                    // The first value is in the lowest bit of a byte of 1-bit fields and in the highest bits of
                    // a byte of wider fields.
                    int fields = at, full = (1 << width) - 1, perByte = 8 / width;
                    at += GroupSize / perByte;
                    for (int i = 0; i < GroupSize; i++)
                    {
                        int bits = packed[fields + i / perByte];
                        int shift = width == 1 ? i % 8 : 8 - width - i % perByte * width;
                        int value = bits >> shift & full;
                        group[i] = value == full ? packed[at++] : (byte)value;
                    }
                    break;
                }
            }
        }
        return at;
    }

    private static void PushEdge(Span<uint> edges, ref int at, uint from, uint to)
    {
        edges[at * 2] = from;
        edges[at * 2 + 1] = to;
        at = at + 1 & 15;
    }

    /// <summary>
    /// Reads an index stored as its difference from the last stored index: the sign in the lowest bit, seven bits
    /// per byte, and at most five bytes.
    /// </summary>
    private static uint ReadIndex(ReadOnlySpan<byte> packed, ref int at, uint last)
    {
        uint value = 0;
        for (int shift = 0; shift < 35; shift += 7)
        {
            byte part = packed[at++];
            value |= (uint)(part & 127) << shift;
            if (part < 128) break;
        }
        return last + (value >> 1 ^ (uint)-(int)(value & 1));
    }

    private static InvalidDataException VerticesEndEarly() => new("A packed vertex buffer ends before its last vertex.");

    private static InvalidDataException IndicesEndEarly() => new("A packed index buffer ends before its last triangle.");
}
