using System.Buffers.Binary;

namespace WorldOfSkins.Core;

public enum DdsFormat
{
    /// <summary>BC1 / DXT1. Four bits per pixel, no alpha.</summary>
    Bc1,
    /// <summary>BC3 / DXT5. Eight bits per pixel with interpolated alpha.</summary>
    Bc3,
    /// <summary>Uncompressed 32-bit B8G8R8A8.</summary>
    Bgra8,
    /// <summary>BC7 / BPTC. Eight bits per pixel. The game stores its normal maps in it.</summary>
    Bc7,
}

/// <summary>Reads and writes DirectDraw Surface files.</summary>
public static class Dds
{
    private const uint Magic = 0x20534444;
    private const uint StreamMarker = 0x44444851; // "QHDD"
    private const uint FourCcDxt1 = 0x31545844, FourCcDxt3 = 0x33545844, FourCcDxt5 = 0x35545844, FourCcDx10 = 0x30315844;

    /// <summary>Encodes the image, with a full mip chain when <paramref name="mipmaps"/> is set.</summary>
    public static byte[] Encode(PixelBuffer image, DdsFormat format, bool mipmaps = true)
    {
        if (format == DdsFormat.Bc7) throw new NotSupportedException("BC7 is written only in place of an original file.");
        var levels = new List<PixelBuffer> { image };
        if (mipmaps)
        {
            while (levels[^1].Width > 1 || levels[^1].Height > 1) levels.Add(levels[^1].Half());
        }

        bool compressed = format != DdsFormat.Bgra8;
        int topSize = LevelSize(image.Width, image.Height, format);
        using var ms = new MemoryStream();
        Span<byte> h = stackalloc byte[128];
        h.Clear();
        BinaryPrimitives.WriteUInt32LittleEndian(h, Magic);
        BinaryPrimitives.WriteUInt32LittleEndian(h[4..], 124);
        uint flags = 0x1 | 0x2 | 0x4 | 0x1000 | (compressed ? 0x80000u : 0x8u) | (levels.Count > 1 ? 0x20000u : 0u);
        BinaryPrimitives.WriteUInt32LittleEndian(h[8..], flags);
        BinaryPrimitives.WriteInt32LittleEndian(h[12..], image.Height);
        BinaryPrimitives.WriteInt32LittleEndian(h[16..], image.Width);
        BinaryPrimitives.WriteInt32LittleEndian(h[20..], compressed ? topSize : image.Width * 4);
        BinaryPrimitives.WriteInt32LittleEndian(h[28..], levels.Count);
        BinaryPrimitives.WriteUInt32LittleEndian(h[76..], 32);
        if (compressed)
        {
            BinaryPrimitives.WriteUInt32LittleEndian(h[80..], 0x4);
            BinaryPrimitives.WriteUInt32LittleEndian(h[84..], format == DdsFormat.Bc1 ? FourCcDxt1 : FourCcDxt5);
        }
        else
        {
            BinaryPrimitives.WriteUInt32LittleEndian(h[80..], 0x40 | 0x1);
            BinaryPrimitives.WriteUInt32LittleEndian(h[88..], 32);
            BinaryPrimitives.WriteUInt32LittleEndian(h[92..], 0x00FF0000);
            BinaryPrimitives.WriteUInt32LittleEndian(h[96..], 0x0000FF00);
            BinaryPrimitives.WriteUInt32LittleEndian(h[100..], 0x000000FF);
            BinaryPrimitives.WriteUInt32LittleEndian(h[104..], 0xFF000000);
        }
        BinaryPrimitives.WriteUInt32LittleEndian(h[108..], 0x1000 | (levels.Count > 1 ? 0x8u | 0x400000u : 0u));
        ms.Write(h);

        foreach (var level in levels)
        {
            if (!compressed) { ms.Write(level.Data); continue; }
            ms.Write(EncodeBlocks(level, format));
        }
        return ms.ToArray();
    }

    /// <summary>
    /// Encodes the image as a replacement for an original game file: same size, format, and mip count,
    /// with the original header copied byte for byte. The client rejects files with other headers.
    /// </summary>
    /// <exception cref="NotSupportedException">The original uses a format this encoder cannot write.</exception>
    public static byte[] EncodeLike(PixelBuffer image, ReadOnlySpan<byte> original)
    {
        if (original.Length < 128 || BinaryPrimitives.ReadUInt32LittleEndian(original) != Magic)
            throw new InvalidDataException("The original file is not a DDS file.");
        int height = BinaryPrimitives.ReadInt32LittleEndian(original[12..]);
        int width = BinaryPrimitives.ReadInt32LittleEndian(original[16..]);
        int levels = Math.Max(1, BinaryPrimitives.ReadInt32LittleEndian(original[28..]));
        if (width <= 0 || height <= 0 || width > 16384 || height > 16384 || levels > 15)
            throw new InvalidDataException("The original DDS header is out of range.");
        var (format, headerSize) = WritableFormat(original);

        using var ms = new MemoryStream();
        ms.Write(original[..headerSize]);
        var level = image.Resize(width, height);
        for (int i = 0; i < levels; i++)
        {
            ms.Write(EncodeLevel(level, format));
            if (i + 1 < levels) level = level.Half();
        }
        if (ms.Length != original.Length)
            throw new InvalidDataException($"The encoded size ({ms.Length} bytes) differs from the original ({original.Length} bytes).");
        return ms.ToArray();
    }

    /// <summary>
    /// The format of a DDS file that can be written in its place, and the size of its header.
    /// </summary>
    /// <exception cref="NotSupportedException">The file uses a format this encoder cannot write.</exception>
    private static (DdsFormat Format, int HeaderSize) WritableFormat(ReadOnlySpan<byte> file)
    {
        uint pfFlags = BinaryPrimitives.ReadUInt32LittleEndian(file[80..]);
        uint fourCc = BinaryPrimitives.ReadUInt32LittleEndian(file[84..]);
        if ((pfFlags & 0x4) == 0)
        {
            bool bgra = BinaryPrimitives.ReadInt32LittleEndian(file[88..]) == 32 &&
                        BinaryPrimitives.ReadUInt32LittleEndian(file[92..]) == 0x00FF0000 &&
                        BinaryPrimitives.ReadUInt32LittleEndian(file[96..]) == 0x0000FF00 &&
                        BinaryPrimitives.ReadUInt32LittleEndian(file[100..]) == 0x000000FF;
            return bgra ? (DdsFormat.Bgra8, 128) : throw new NotSupportedException("The original uses an uncompressed pixel layout that cannot be written.");
        }
        if (fourCc == FourCcDxt1) return (DdsFormat.Bc1, 128);
        if (fourCc == FourCcDxt5) return (DdsFormat.Bc3, 128);
        if (fourCc == FourCcDx10)
        {
            if (file.Length < 148) throw new InvalidDataException("Truncated DDS header.");
            uint dxgi = BinaryPrimitives.ReadUInt32LittleEndian(file[128..]);
            return dxgi switch
            {
                >= 70 and <= 72 => (DdsFormat.Bc1, 148),
                >= 76 and <= 78 => (DdsFormat.Bc3, 148),
                >= 97 and <= 99 => (DdsFormat.Bc7, 148),
                87 or 91 => (DdsFormat.Bgra8, 148),
                _ => throw new NotSupportedException($"The original uses DXGI format {dxgi}, which cannot be written."),
            };
        }
        string code = System.Text.Encoding.ASCII.GetString(BitConverter.GetBytes(fourCc)).Trim('\0');
        throw new NotSupportedException($"The original uses the compression {code}, which cannot be written.");
    }

    private static byte[] EncodeLevel(PixelBuffer level, DdsFormat format) => format switch
    {
        DdsFormat.Bgra8 => level.Data,
        DdsFormat.Bc7 => Bc7.Encode(level),
        _ => EncodeBlocks(level, format),
    };

    private static PixelBuffer DecodeLevel(ReadOnlySpan<byte> data, int width, int height, DdsFormat format) => format switch
    {
        DdsFormat.Bgra8 => DecodeMasked(data, width, height, 32, 0x00FF0000, 0x0000FF00, 0x000000FF, 0xFF000000),
        DdsFormat.Bc7 => Bc7.Decode(data, width, height),
        DdsFormat.Bc1 => DecodeBlocks(data, width, height, 1),
        _ => DecodeBlocks(data, width, height, 3),
    };

    /// <summary>
    /// Writes a changed copy of an original game file: every mip level is decoded, passed to
    /// <paramref name="edit"/>, and encoded again in the format of the original. The header is copied byte for byte,
    /// and each block of 4 by 4 pixels that the edit leaves as it was keeps the bytes of the original.
    /// </summary>
    /// <param name="edit">Takes the decoded level and returns it changed, at the same size. It may change the level it is given.</param>
    /// <exception cref="NotSupportedException">The original uses a format this encoder cannot write.</exception>
    public static byte[] EditLike(ReadOnlySpan<byte> original, Func<PixelBuffer, PixelBuffer> edit)
    {
        if (original.Length < 128 || BinaryPrimitives.ReadUInt32LittleEndian(original) != Magic)
            throw new InvalidDataException("The original file is not a DDS file.");
        int height = BinaryPrimitives.ReadInt32LittleEndian(original[12..]);
        int width = BinaryPrimitives.ReadInt32LittleEndian(original[16..]);
        int levels = Math.Max(1, BinaryPrimitives.ReadInt32LittleEndian(original[28..]));
        if (width <= 0 || height <= 0 || width > 16384 || height > 16384 || levels > 15)
            throw new InvalidDataException("The original DDS header is out of range.");
        var (format, headerSize) = WritableFormat(original);

        var result = original.ToArray();
        int offset = headerSize;
        for (int i = 0; i < levels; i++)
        {
            int w = Math.Max(1, width >> i), h = Math.Max(1, height >> i);
            int size = LevelSize(w, h, format);
            if (offset + size > original.Length) throw new InvalidDataException("Truncated DDS pixel data.");
            var source = original.Slice(offset, size);
            var before = DecodeLevel(source, w, h, format);
            var after = edit(new PixelBuffer(w, h, (byte[])before.Data.Clone()));
            if (after.Width != w || after.Height != h) throw new ArgumentException("The edit changed the size of a level.", nameof(edit));
            if (format == DdsFormat.Bgra8)
            {
                after.Data.CopyTo(result, offset);
            }
            else if (format == DdsFormat.Bc7)
            {
                // Only the blocks that changed are encoded again: BC7 is slow to encode.
                int bw = Math.Max(1, (w + 3) / 4), bh = Math.Max(1, (h + 3) / 4), at = offset;
                Parallel.For(0, bh, by =>
                {
                    Span<byte> px = stackalloc byte[64];
                    for (int bx = 0; bx < bw; bx++)
                    {
                        if (SameBlock(before, after, bx, by)) continue;
                        for (int j = 0; j < 4; j++)
                        {
                            int sy = Math.Min(by * 4 + j, h - 1);
                            for (int i = 0; i < 4; i++)
                            {
                                int sx = Math.Min(bx * 4 + i, w - 1);
                                after.Data.AsSpan((sy * w + sx) * 4, 4).CopyTo(px[((j * 4 + i) * 4)..]);
                            }
                        }
                        Bc7.EncodeBlock(px, result.AsSpan(at + (by * bw + bx) * 16, 16));
                    }
                });
            }
            else
            {
                var encoded = EncodeLevel(after, format);
                int block = format == DdsFormat.Bc1 ? 8 : 16, bw = Math.Max(1, (w + 3) / 4), bh = Math.Max(1, (h + 3) / 4);
                for (int by = 0; by < bh; by++)
                {
                    for (int bx = 0; bx < bw; bx++)
                    {
                        int at = (by * bw + bx) * block;
                        var target = result.AsSpan(offset + at, block);
                        if (!SameBlock(before, after, bx, by)) encoded.AsSpan(at, block).CopyTo(target);
                    }
                }
            }
            offset += size;
        }
        return result;
    }

    private static bool SameBlock(PixelBuffer a, PixelBuffer b, int bx, int by)
    {
        for (int y = by * 4; y < Math.Min(by * 4 + 4, a.Height); y++)
        {
            int from = (y * a.Width + bx * 4) * 4, count = (Math.Min(bx * 4 + 4, a.Width) - bx * 4) * 4;
            if (!a.Data.AsSpan(from, count).SequenceEqual(b.Data.AsSpan(from, count))) return false;
        }
        return true;
    }

    /// <summary>
    /// Encodes with the header layout the game client uses for block-compressed textures.
    /// </summary>
    /// <param name="mipChain">False for a single-level streaming file (.dd0 to .dd2). True for the .dds file.</param>
    /// <param name="parts">Number of streaming files that accompany the .dds file.</param>
    public static byte[] EncodeGame(PixelBuffer image, DdsFormat format, bool mipChain, int parts)
    {
        if (format is DdsFormat.Bgra8 or DdsFormat.Bc7) throw new NotSupportedException("Color textures of the game are written in BC1 or BC3.");
        var levels = new List<PixelBuffer> { image };
        if (mipChain)
        {
            while (levels[^1].Width > 1 || levels[^1].Height > 1) levels.Add(levels[^1].Half());
        }
        using var ms = new MemoryStream();
        Span<byte> h = stackalloc byte[128];
        h.Clear();
        BinaryPrimitives.WriteUInt32LittleEndian(h, Magic);
        BinaryPrimitives.WriteUInt32LittleEndian(h[4..], 124);
        BinaryPrimitives.WriteUInt32LittleEndian(h[8..], mipChain ? 0x21007u : 0x1007u);
        BinaryPrimitives.WriteInt32LittleEndian(h[12..], image.Height);
        BinaryPrimitives.WriteInt32LittleEndian(h[16..], image.Width);
        BinaryPrimitives.WriteInt32LittleEndian(h[28..], mipChain ? levels.Count : 0);
        if (mipChain && parts > 0)
        {
            BinaryPrimitives.WriteInt32LittleEndian(h[32..], parts);
            BinaryPrimitives.WriteUInt32LittleEndian(h[36..], StreamMarker);
        }
        BinaryPrimitives.WriteUInt32LittleEndian(h[76..], 32);
        BinaryPrimitives.WriteUInt32LittleEndian(h[80..], 0x4);
        BinaryPrimitives.WriteUInt32LittleEndian(h[84..], format == DdsFormat.Bc1 ? FourCcDxt1 : FourCcDxt5);
        BinaryPrimitives.WriteUInt32LittleEndian(h[108..], mipChain ? 0x401008u : 0x1000u);
        ms.Write(h);
        foreach (var level in levels) ms.Write(EncodeBlocks(level, format));
        return ms.ToArray();
    }

    private static int LevelSize(int w, int h, DdsFormat format) => format switch
    {
        DdsFormat.Bc1 => Math.Max(1, (w + 3) / 4) * Math.Max(1, (h + 3) / 4) * 8,
        DdsFormat.Bc3 or DdsFormat.Bc7 => Math.Max(1, (w + 3) / 4) * Math.Max(1, (h + 3) / 4) * 16,
        _ => w * h * 4,
    };

    private static byte[] EncodeBlocks(PixelBuffer image, DdsFormat format)
    {
        int bw = Math.Max(1, (image.Width + 3) / 4), bh = Math.Max(1, (image.Height + 3) / 4);
        int blockSize = format == DdsFormat.Bc1 ? 8 : 16;
        var result = new byte[bw * bh * blockSize];
        Parallel.For(0, bh, by =>
        {
            Span<byte> px = stackalloc byte[64];
            for (int bx = 0; bx < bw; bx++)
            {
                for (int j = 0; j < 4; j++)
                {
                    int sy = Math.Min(by * 4 + j, image.Height - 1);
                    for (int i = 0; i < 4; i++)
                    {
                        int sx = Math.Min(bx * 4 + i, image.Width - 1);
                        image.Data.AsSpan((sy * image.Width + sx) * 4, 4).CopyTo(px[((j * 4 + i) * 4)..]);
                    }
                }
                var dst = result.AsSpan((by * bw + bx) * blockSize, blockSize);
                if (format == DdsFormat.Bc3)
                {
                    EncodeAlphaBlock(px, dst);
                    EncodeColorBlock(px, dst[8..]);
                }
                else
                {
                    EncodeColorBlock(px, dst);
                }
            }
        });
        return result;
    }

    private static void EncodeColorBlock(ReadOnlySpan<byte> px, Span<byte> dst)
    {
        // Principal axis of the block's colors by power iteration on the covariance matrix.
        double mb = 0, mg = 0, mr = 0;
        for (int i = 0; i < 16; i++) { mb += px[i * 4]; mg += px[i * 4 + 1]; mr += px[i * 4 + 2]; }
        mb /= 16; mg /= 16; mr /= 16;
        double cbb = 0, cbg = 0, cbr = 0, cgg = 0, cgr = 0, crr = 0;
        for (int i = 0; i < 16; i++)
        {
            double b = px[i * 4] - mb, g = px[i * 4 + 1] - mg, r = px[i * 4 + 2] - mr;
            cbb += b * b; cbg += b * g; cbr += b * r; cgg += g * g; cgr += g * r; crr += r * r;
        }
        double ab = 0.3, ag = 0.6, ar = 0.4;
        for (int it = 0; it < 6; it++)
        {
            double nb = cbb * ab + cbg * ag + cbr * ar;
            double ng = cbg * ab + cgg * ag + cgr * ar;
            double nr = cbr * ab + cgr * ag + crr * ar;
            double len = Math.Sqrt(nb * nb + ng * ng + nr * nr);
            if (len < 1e-9) break;
            ab = nb / len; ag = ng / len; ar = nr / len;
        }
        double lo = double.MaxValue, hi = double.MinValue;
        for (int i = 0; i < 16; i++)
        {
            double d = px[i * 4] * ab + px[i * 4 + 1] * ag + px[i * 4 + 2] * ar;
            if (d < lo) lo = d;
            if (d > hi) hi = d;
        }
        double mid = mb * ab + mg * ag + mr * ar;
        ushort c0 = To565(mr + ar * (hi - mid), mg + ag * (hi - mid), mb + ab * (hi - mid));
        ushort c1 = To565(mr + ar * (lo - mid), mg + ag * (lo - mid), mb + ab * (lo - mid));
        if (c0 < c1) (c0, c1) = (c1, c0);

        BinaryPrimitives.WriteUInt16LittleEndian(dst, c0);
        BinaryPrimitives.WriteUInt16LittleEndian(dst[2..], c1);
        if (c0 == c1) { dst[4..8].Clear(); return; }

        Span<int> pal = stackalloc int[12];
        From565(c0, pal); From565(c1, pal[3..]);
        for (int c = 0; c < 3; c++)
        {
            pal[6 + c] = (2 * pal[c] + pal[3 + c] + 1) / 3;
            pal[9 + c] = (pal[c] + 2 * pal[3 + c] + 1) / 3;
        }
        uint bits = 0;
        for (int i = 0; i < 16; i++)
        {
            int r = px[i * 4 + 2], g = px[i * 4 + 1], b = px[i * 4];
            int best = 0, bestD = int.MaxValue;
            for (int k = 0; k < 4; k++)
            {
                int dr = r - pal[k * 3], dg = g - pal[k * 3 + 1], db = b - pal[k * 3 + 2];
                int d = dr * dr + dg * dg + db * db;
                if (d < bestD) { bestD = d; best = k; }
            }
            bits |= (uint)best << (i * 2);
        }
        BinaryPrimitives.WriteUInt32LittleEndian(dst[4..], bits);
    }

    private static void EncodeAlphaBlock(ReadOnlySpan<byte> px, Span<byte> dst)
    {
        int lo = 255, hi = 0;
        for (int i = 0; i < 16; i++) { int a = px[i * 4 + 3]; lo = Math.Min(lo, a); hi = Math.Max(hi, a); }
        dst[0] = (byte)hi; dst[1] = (byte)lo;
        if (hi == lo) { dst[2..8].Clear(); return; }
        Span<int> pal = stackalloc int[8];
        pal[0] = hi; pal[1] = lo;
        for (int k = 1; k < 7; k++) pal[k + 1] = ((7 - k) * hi + k * lo + 3) / 7;
        ulong bits = 0;
        for (int i = 0; i < 16; i++)
        {
            int a = px[i * 4 + 3], best = 0, bestD = int.MaxValue;
            for (int k = 0; k < 8; k++)
            {
                int d = Math.Abs(a - pal[k]);
                if (d < bestD) { bestD = d; best = k; }
            }
            bits |= (ulong)best << (i * 3);
        }
        for (int i = 0; i < 6; i++) dst[2 + i] = (byte)(bits >> (i * 8));
    }

    private static ushort To565(double r, double g, double b)
    {
        int r5 = (int)Math.Clamp(Math.Round(r * 31 / 255), 0, 31);
        int g6 = (int)Math.Clamp(Math.Round(g * 63 / 255), 0, 63);
        int b5 = (int)Math.Clamp(Math.Round(b * 31 / 255), 0, 31);
        return (ushort)((r5 << 11) | (g6 << 5) | b5);
    }

    private static void From565(ushort c, Span<int> rgb)
    {
        int r = (c >> 11) & 31, g = (c >> 5) & 63, b = c & 31;
        rgb[0] = (r << 3) | (r >> 2); rgb[1] = (g << 2) | (g >> 4); rgb[2] = (b << 3) | (b >> 2);
    }

    /// <summary>
    /// Reads the header and reports the format of the file, when this encoder can write it. False for a file that is
    /// not a DDS file and for formats that cannot be written, such as BC3 with a DXT3 header or BC6H.
    /// </summary>
    public static bool TryGetFormat(ReadOnlySpan<byte> file, out DdsFormat format)
    {
        format = DdsFormat.Bgra8;
        if (file.Length < 128 || BinaryPrimitives.ReadUInt32LittleEndian(file) != Magic) return false;
        try
        {
            format = WritableFormat(file).Format;
            return true;
        }
        catch (Exception ex) when (ex is NotSupportedException or InvalidDataException)
        {
            return false;
        }
    }

    /// <summary>Decodes the top mip level of a DDS file.</summary>
    /// <exception cref="InvalidDataException">The data is not a DDS file.</exception>
    /// <exception cref="NotSupportedException">The pixel format is not handled.</exception>
    public static PixelBuffer Decode(ReadOnlySpan<byte> file)
    {
        if (file.Length < 128 || BinaryPrimitives.ReadUInt32LittleEndian(file) != Magic)
            throw new InvalidDataException("Not a DDS file.");
        int height = BinaryPrimitives.ReadInt32LittleEndian(file[12..]);
        int width = BinaryPrimitives.ReadInt32LittleEndian(file[16..]);
        if (width <= 0 || height <= 0 || width > 16384 || height > 16384)
            throw new InvalidDataException("DDS size is out of range.");
        uint pfFlags = BinaryPrimitives.ReadUInt32LittleEndian(file[80..]);
        uint fourCc = BinaryPrimitives.ReadUInt32LittleEndian(file[84..]);
        int offset = 128;

        int block = 0;
        if ((pfFlags & 0x4) != 0)
        {
            if (fourCc == FourCcDx10)
            {
                if (file.Length < 148) throw new InvalidDataException("Truncated DDS header.");
                uint dxgi = BinaryPrimitives.ReadUInt32LittleEndian(file[128..]);
                offset = 148;
                switch (dxgi)
                {
                    case 70: case 71: case 72: block = 1; break;
                    case 73: case 74: case 75: block = 2; break;
                    case 76: case 77: case 78: block = 3; break;
                    case 87: case 91: return DecodeMasked(file[offset..], width, height, 32, 0x00FF0000, 0x0000FF00, 0x000000FF, 0xFF000000);
                    case 88: case 93: return DecodeMasked(file[offset..], width, height, 32, 0x00FF0000, 0x0000FF00, 0x000000FF, 0);
                    case 27: case 28: case 29: return DecodeMasked(file[offset..], width, height, 32, 0x000000FF, 0x0000FF00, 0x00FF0000, 0xFF000000);
                    case 97: case 98: case 99: return Bc7.Decode(file[offset..], width, height);
                    default:
                        throw new NotSupportedException($"DXGI format {dxgi} is not supported. Convert the file to PNG or DXT5 first.");
                }
            }
            else if (fourCc == FourCcDxt1) block = 1;
            else if (fourCc == FourCcDxt3) block = 2;
            else if (fourCc == FourCcDxt5) block = 3;
            else throw new NotSupportedException("This DDS compression format is not supported. Convert the file to PNG or DXT5 first.");
            return DecodeBlocks(file[offset..], width, height, block);
        }

        int bitCount = BinaryPrimitives.ReadInt32LittleEndian(file[88..]);
        uint rMask = BinaryPrimitives.ReadUInt32LittleEndian(file[92..]);
        uint gMask = BinaryPrimitives.ReadUInt32LittleEndian(file[96..]);
        uint bMask = BinaryPrimitives.ReadUInt32LittleEndian(file[100..]);
        uint aMask = (pfFlags & 0x1) != 0 ? BinaryPrimitives.ReadUInt32LittleEndian(file[104..]) : 0;
        if (bitCount is not (24 or 32) || rMask == 0)
            throw new NotSupportedException("This DDS pixel format is not supported. Convert the file to PNG or DXT5 first.");
        return DecodeMasked(file[offset..], width, height, bitCount, rMask, gMask, bMask, aMask);
    }

    private static PixelBuffer DecodeMasked(ReadOnlySpan<byte> data, int width, int height, int bitCount,
        uint rMask, uint gMask, uint bMask, uint aMask)
    {
        int bytes = bitCount / 8;
        if (data.Length < (long)width * height * bytes) throw new InvalidDataException("Truncated DDS pixel data.");
        var image = new PixelBuffer(width, height);
        int rs = Shift(rMask), gs = Shift(gMask), bs = Shift(bMask), als = Shift(aMask);
        for (int i = 0; i < width * height; i++)
        {
            uint v = bytes == 4
                ? BinaryPrimitives.ReadUInt32LittleEndian(data[(i * 4)..])
                : (uint)(data[i * 3] | (data[i * 3 + 1] << 8) | (data[i * 3 + 2] << 16));
            image.Data[i * 4] = (byte)((v & bMask) >> bs);
            image.Data[i * 4 + 1] = (byte)((v & gMask) >> gs);
            image.Data[i * 4 + 2] = (byte)((v & rMask) >> rs);
            image.Data[i * 4 + 3] = aMask == 0 ? (byte)255 : (byte)((v & aMask) >> als);
        }
        return image;
    }

    private static int Shift(uint mask)
    {
        if (mask == 0) return 0;
        int s = 0;
        while ((mask & 1) == 0) { mask >>= 1; s++; }
        return s;
    }

    private static PixelBuffer DecodeBlocks(ReadOnlySpan<byte> data, int width, int height, int kind)
    {
        int bw = (width + 3) / 4, bh = (height + 3) / 4, blockSize = kind == 1 ? 8 : 16;
        if (data.Length < (long)bw * bh * blockSize) throw new InvalidDataException("Truncated DDS pixel data.");
        var image = new PixelBuffer(width, height);
        Span<int> pal = stackalloc int[12];
        Span<int> apal = stackalloc int[8];
        Span<byte> alpha = stackalloc byte[16];
        for (int by = 0; by < bh; by++)
        {
            for (int bx = 0; bx < bw; bx++)
            {
                var src = data.Slice((by * bw + bx) * blockSize, blockSize);
                alpha.Fill(255);
                if (kind == 2)
                {
                    for (int i = 0; i < 16; i++) alpha[i] = (byte)(((src[i / 2] >> ((i & 1) * 4)) & 0xF) * 17);
                }
                else if (kind == 3)
                {
                    apal[0] = src[0]; apal[1] = src[1];
                    if (apal[0] > apal[1])
                    {
                        for (int k = 1; k < 7; k++) apal[k + 1] = ((7 - k) * apal[0] + k * apal[1] + 3) / 7;
                    }
                    else
                    {
                        for (int k = 1; k < 5; k++) apal[k + 1] = ((5 - k) * apal[0] + k * apal[1] + 2) / 5;
                        apal[6] = 0; apal[7] = 255;
                    }
                    ulong bits = 0;
                    for (int i = 0; i < 6; i++) bits |= (ulong)src[2 + i] << (i * 8);
                    for (int i = 0; i < 16; i++) alpha[i] = (byte)apal[(int)((bits >> (i * 3)) & 7)];
                }
                var cs = kind == 1 ? src : src[8..];
                ushort c0 = BinaryPrimitives.ReadUInt16LittleEndian(cs), c1 = BinaryPrimitives.ReadUInt16LittleEndian(cs[2..]);
                uint idx = BinaryPrimitives.ReadUInt32LittleEndian(cs[4..]);
                From565(c0, pal); From565(c1, pal[3..]);
                bool fourColor = kind != 1 || c0 > c1;
                for (int c = 0; c < 3; c++)
                {
                    pal[6 + c] = fourColor ? (2 * pal[c] + pal[3 + c] + 1) / 3 : (pal[c] + pal[3 + c]) / 2;
                    pal[9 + c] = fourColor ? (pal[c] + 2 * pal[3 + c] + 1) / 3 : 0;
                }
                for (int j = 0; j < 4; j++)
                {
                    int y = by * 4 + j;
                    if (y >= height) break;
                    for (int i = 0; i < 4; i++)
                    {
                        int x = bx * 4 + i;
                        if (x >= width) continue;
                        int k = (int)((idx >> ((j * 4 + i) * 2)) & 3);
                        int o = (y * width + x) * 4;
                        image.Data[o] = (byte)pal[k * 3 + 2];
                        image.Data[o + 1] = (byte)pal[k * 3 + 1];
                        image.Data[o + 2] = (byte)pal[k * 3];
                        image.Data[o + 3] = !fourColor && k == 3 ? (byte)0 : alpha[j * 4 + i];
                    }
                }
            }
        }
        return image;
    }
}
