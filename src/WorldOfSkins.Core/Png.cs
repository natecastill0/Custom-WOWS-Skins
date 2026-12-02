using System.Buffers.Binary;
using System.IO.Compression;

namespace WorldOfSkins.Core;

/// <summary>PNG encoder for 8-bit RGBA output.</summary>
public static class Png
{
    private static readonly uint[] CrcTable = BuildCrcTable();

    /// <summary>
    /// Decodes a PNG file: 8 or 16 bits per channel, greyscale, RGB, palette, with or without alpha. Interlaced files are not supported.
    /// </summary>
    public static PixelBuffer Decode(ReadOnlySpan<byte> file)
    {
        ReadOnlySpan<byte> signature = [0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A];
        if (file.Length < 33 || !file[..8].SequenceEqual(signature)) throw new InvalidDataException("The data is not a PNG file.");
        int width = 0, height = 0, depth = 0, colorType = 0;
        byte[]? palette = null, paletteAlpha = null;
        using var packed = new MemoryStream();
        int offset = 8;
        while (offset + 12 <= file.Length)
        {
            uint length = BinaryPrimitives.ReadUInt32BigEndian(file[offset..]);
            if (length > file.Length - offset - 12) throw new InvalidDataException("A PNG chunk runs past the end of the data.");
            var type = file.Slice(offset + 4, 4);
            var data = file.Slice(offset + 8, (int)length);
            if (type.SequenceEqual("IHDR"u8))
            {
                if (length < 13) throw new InvalidDataException("The PNG header is too short.");
                width = BinaryPrimitives.ReadInt32BigEndian(data);
                height = BinaryPrimitives.ReadInt32BigEndian(data[4..]);
                depth = data[8];
                colorType = data[9];
                if (data[12] != 0) throw new NotSupportedException("Interlaced PNG files are not supported.");
            }
            else if (type.SequenceEqual("PLTE"u8)) palette = data.ToArray();
            else if (type.SequenceEqual("tRNS"u8)) paletteAlpha = data.ToArray();
            else if (type.SequenceEqual("IDAT"u8)) packed.Write(data);
            else if (type.SequenceEqual("IEND"u8)) break;
            offset += 12 + (int)length;
        }

        int channels = colorType switch
        {
            0 => 1, 2 => 3, 3 => 1, 4 => 2, 6 => 4,
            _ => throw new InvalidDataException("The PNG colour type is not valid."),
        };
        if (width <= 0 || height <= 0 || width > 16384 || height > 16384) throw new InvalidDataException("The PNG size is out of range.");
        if (depth != 8 && depth != 16) throw new NotSupportedException("Only 8 and 16 bit PNG files are supported.");
        if (colorType == 3 && (depth != 8 || palette is null)) throw new InvalidDataException("The PNG palette is missing.");

        int bytesPerPixel = channels * depth / 8, rowBytes = width * bytesPerPixel;
        var raw = new byte[(rowBytes + 1) * height];
        packed.Position = 0;
        using (var inflate = new System.IO.Compression.ZLibStream(packed, System.IO.Compression.CompressionMode.Decompress))
        {
            int read = 0;
            while (read < raw.Length)
            {
                int n = inflate.Read(raw, read, raw.Length - read);
                if (n == 0) throw new InvalidDataException("The PNG image data is incomplete.");
                read += n;
            }
        }

        var image = new PixelBuffer(width, height);
        var previous = new byte[rowBytes];
        var current = new byte[rowBytes];
        int step = depth / 8;
        for (int y = 0; y < height; y++)
        {
            int filter = raw[y * (rowBytes + 1)];
            raw.AsSpan(y * (rowBytes + 1) + 1, rowBytes).CopyTo(current);
            for (int i = 0; i < rowBytes; i++)
            {
                int left = i >= bytesPerPixel ? current[i - bytesPerPixel] : 0, up = previous[i];
                int upLeft = i >= bytesPerPixel ? previous[i - bytesPerPixel] : 0;
                int predicted = filter switch
                {
                    0 => 0,
                    1 => left,
                    2 => up,
                    3 => (left + up) / 2,
                    4 => Paeth(left, up, upLeft),
                    _ => throw new InvalidDataException("The PNG filter type is not valid."),
                };
                current[i] = (byte)(current[i] + predicted);
            }

            int o = y * image.Stride;
            for (int x = 0; x < width; x++, o += 4)
            {
                int p = x * bytesPerPixel;
                byte r, g, b, a = 255;
                switch (colorType)
                {
                    case 0: r = g = b = current[p]; break;
                    case 2: r = current[p]; g = current[p + step]; b = current[p + 2 * step]; break;
                    case 3:
                        int index = current[p] * 3;
                        if (index + 2 >= palette!.Length) throw new InvalidDataException("A PNG pixel refers to a missing palette entry.");
                        r = palette[index]; g = palette[index + 1]; b = palette[index + 2];
                        if (paletteAlpha is not null && current[p] < paletteAlpha.Length) a = paletteAlpha[current[p]];
                        break;
                    case 4: r = g = b = current[p]; a = current[p + step]; break;
                    default: r = current[p]; g = current[p + step]; b = current[p + 2 * step]; a = current[p + 3 * step]; break;
                }
                image.Data[o] = b; image.Data[o + 1] = g; image.Data[o + 2] = r; image.Data[o + 3] = a;
            }
            (previous, current) = (current, previous);
        }
        return image;
    }

    private static int Paeth(int a, int b, int c)
    {
        int p = a + b - c, pa = Math.Abs(p - a), pb = Math.Abs(p - b), pc = Math.Abs(p - c);
        return pa <= pb && pa <= pc ? a : pb <= pc ? b : c;
    }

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
