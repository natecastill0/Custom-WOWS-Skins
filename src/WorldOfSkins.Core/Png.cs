using System.Buffers.Binary;
using System.IO.Compression;

namespace WorldOfSkins.Core;

/// <summary>PNG encoder for 8-bit RGBA output.</summary>
public static class Png
{
    private static readonly uint[] CrcTable = BuildCrcTable();

    public static byte[] Encode(PixelBuffer image)
    {
        using var ms = new MemoryStream();
        ms.Write([0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A]);

        Span<byte> header = stackalloc byte[13];
        BinaryPrimitives.WriteInt32BigEndian(header, image.Width);
        BinaryPrimitives.WriteInt32BigEndian(header[4..], image.Height);
        header[8] = 8; header[9] = 6; header[10] = 0; header[11] = 0; header[12] = 0;
        WriteChunk(ms, "IHDR", header);

        using (var body = new MemoryStream())
        {
            using (var z = new ZLibStream(body, CompressionLevel.Fastest, leaveOpen: true))
            {
                var row = new byte[image.Width * 4 + 1];
                for (int y = 0; y < image.Height; y++)
                {
                    int s = y * image.Stride;
                    for (int x = 0; x < image.Width; x++)
                    {
                        row[1 + x * 4] = image.Data[s + x * 4 + 2];
                        row[2 + x * 4] = image.Data[s + x * 4 + 1];
                        row[3 + x * 4] = image.Data[s + x * 4];
                        row[4 + x * 4] = image.Data[s + x * 4 + 3];
                    }
                    z.Write(row);
                }
            }
            WriteChunk(ms, "IDAT", body.GetBuffer().AsSpan(0, (int)body.Length));
        }

        WriteChunk(ms, "IEND", []);
        return ms.ToArray();
    }

    private static void WriteChunk(Stream stream, string type, ReadOnlySpan<byte> data)
    {
        Span<byte> buf = stackalloc byte[4];
        BinaryPrimitives.WriteInt32BigEndian(buf, data.Length);
        stream.Write(buf);
        Span<byte> tag = [(byte)type[0], (byte)type[1], (byte)type[2], (byte)type[3]];
        stream.Write(tag);
        stream.Write(data);
        uint crc = Crc(Crc(0xFFFFFFFF, tag), data) ^ 0xFFFFFFFF;
        BinaryPrimitives.WriteUInt32BigEndian(buf, crc);
        stream.Write(buf);
    }

    private static uint Crc(uint crc, ReadOnlySpan<byte> data)
    {
        foreach (byte b in data) crc = CrcTable[(crc ^ b) & 0xFF] ^ (crc >> 8);
        return crc;
    }

    private static uint[] BuildCrcTable()
    {
        var table = new uint[256];
        for (uint i = 0; i < 256; i++)
        {
            uint c = i;
            for (int k = 0; k < 8; k++) c = (c & 1) != 0 ? 0xEDB88320 ^ (c >> 1) : c >> 1;
            table[i] = c;
        }
        return table;
    }
}
