using System.Buffers.Binary;

namespace WorldOfSkins.Core;

/// <summary>
/// Reads and writes blocks of BC7 (BPTC), the format of the normal maps of the game. Every mode is read. Blocks are
/// written in mode 6: one set of endpoints with color and alpha, and sixteen steps between them.
/// </summary>
public static class Bc7
{
    // Subset of each pixel for the 64 shapes of two and of three subsets, two bits a pixel from pixel 0 up.
    // From the partition tables of the BC7 format (Direct3D 11 functional specification).
    private static readonly uint[] Shapes2 =
    [
        0x50505050, 0x40404040, 0x54545454, 0x54505040, 0x50404000, 0x55545450, 0x55545040, 0x54504000,
        0x50400000, 0x55555450, 0x55544000, 0x54400000, 0x55555440, 0x55550000, 0x55555500, 0x55000000,
        0x55150100, 0x00004054, 0x15010000, 0x00405054, 0x00004050, 0x15050100, 0x05010000, 0x40505054,
        0x00404050, 0x05010100, 0x14141414, 0x05141450, 0x01155440, 0x00555500, 0x15014054, 0x05414150,
        0x44444444, 0x55005500, 0x11441144, 0x05055050, 0x05500550, 0x11114444, 0x41144114, 0x44111144,
        0x15055054, 0x01055040, 0x05041050, 0x05455150, 0x14414114, 0x50050550, 0x41411414, 0x00141400,
        0x00041504, 0x00105410, 0x10541000, 0x04150400, 0x50410514, 0x41051450, 0x05415014, 0x14054150,
        0x41050514, 0x41505014, 0x40011554, 0x54150140, 0x50505500, 0x00555050, 0x15151010, 0x54540404,
    ];

    private static readonly uint[] Shapes3 =
    [
        0xAA685050, 0x6A5A5040, 0x5A5A4200, 0x5450A0A8, 0xA5A50000, 0xA0A05050, 0x5555A0A0, 0x5A5A5050,
        0xAA550000, 0xAA555500, 0xAAAA5500, 0x90909090, 0x94949494, 0xA4A4A4A4, 0xA9A59450, 0x2A0A4250,
        0xA5945040, 0x0A425054, 0xA5A5A500, 0x55A0A0A0, 0xA8A85454, 0x6A6A4040, 0xA4A45000, 0x1A1A0500,
        0x0050A4A4, 0xAAA59090, 0x14696914, 0x69691400, 0xA08585A0, 0xAA821414, 0x50A4A450, 0x6A5A0200,
        0xA9A58000, 0x5090A0A8, 0xA8A09050, 0x24242424, 0x00AA5500, 0x24924924, 0x24499224, 0x50A50A50,
        0x500AA550, 0xAAAA4444, 0x66660000, 0xA5A0A5A0, 0x50A050A0, 0x69286928, 0x44AAAA44, 0x66666600,
        0xAA444444, 0x54A854A8, 0x95809580, 0x96969600, 0xA85454A8, 0x80959580, 0xAA141414, 0x96960000,
        0xAAAA1414, 0xA05050A0, 0xA0A5A5A0, 0x96000000, 0x40804080, 0xA9A8A9A8, 0xAAAAAA44, 0x2A4A5254,
    ];

    // Pixel of the second subset, and of the third, whose index is stored with one bit less.
    private static readonly byte[] Anchor2 =
    [
        15, 15, 15, 15, 15, 15, 15, 15, 15, 15, 15, 15, 15, 15, 15, 15,
        15, 2, 8, 2, 2, 8, 8, 15, 2, 8, 2, 2, 8, 8, 2, 2,
        15, 15, 6, 8, 2, 8, 15, 15, 2, 8, 2, 2, 2, 15, 15, 6,
        6, 2, 6, 8, 15, 15, 2, 2, 15, 15, 15, 15, 15, 2, 2, 15,
    ];

    private static readonly byte[] Anchor3Second =
    [
        3, 3, 15, 15, 8, 3, 15, 15, 8, 8, 6, 6, 6, 5, 3, 3,
        3, 3, 8, 15, 3, 3, 6, 10, 5, 8, 8, 6, 8, 5, 15, 15,
        8, 15, 3, 5, 6, 10, 8, 15, 15, 3, 15, 5, 15, 15, 15, 15,
        3, 15, 5, 5, 5, 8, 5, 10, 5, 10, 8, 13, 15, 12, 3, 3,
    ];

    private static readonly byte[] Anchor3Third =
    [
        15, 8, 8, 3, 15, 15, 3, 8, 15, 15, 15, 15, 15, 15, 15, 8,
        15, 8, 15, 3, 15, 8, 15, 8, 3, 15, 6, 10, 15, 15, 10, 8,
        15, 3, 15, 10, 10, 8, 9, 10, 6, 15, 8, 15, 3, 6, 6, 8,
        15, 3, 15, 15, 15, 15, 15, 15, 15, 15, 15, 15, 3, 15, 15, 8,
    ];

    private static readonly int[] Weights2 = [0, 21, 43, 64], Weights3 = [0, 9, 18, 27, 37, 46, 55, 64],
        Weights4 = [0, 4, 9, 13, 17, 21, 26, 30, 34, 38, 43, 47, 51, 55, 60, 64];

    // Per mode: subsets, shape bits, rotation bits, index selection bits, color bits, alpha bits,
    // a p-bit per endpoint, a p-bit per subset, index bits, second index bits.
    private static readonly (int Subsets, int ShapeBits, int RotationBits, int SelectBits, int ColorBits, int AlphaBits,
        bool EndpointP, bool SharedP, int IndexBits, int Index2Bits)[] Modes =
    [
        (3, 4, 0, 0, 4, 0, true, false, 3, 0),
        (2, 6, 0, 0, 6, 0, false, true, 3, 0),
        (3, 6, 0, 0, 5, 0, false, false, 2, 0),
        (2, 6, 0, 0, 7, 0, true, false, 2, 0),
        (1, 0, 2, 1, 5, 6, false, false, 2, 3),
        (1, 0, 2, 0, 7, 8, false, false, 2, 2),
        (1, 0, 0, 0, 7, 7, true, false, 4, 0),
        (2, 6, 0, 0, 5, 5, true, false, 2, 0),
    ];

    /// <summary>Size in bytes of a mip level of the given size.</summary>
    public static int LevelSize(int width, int height) => Math.Max(1, (width + 3) / 4) * Math.Max(1, (height + 3) / 4) * 16;

    private ref struct Bits(ReadOnlySpan<byte> block)
    {
        private readonly ulong _lo = BinaryPrimitives.ReadUInt64LittleEndian(block), _hi = BinaryPrimitives.ReadUInt64LittleEndian(block[8..]);
        private int _at;

        public int Read(int count)
        {
            if (count == 0) return 0;
            ulong v = _at >= 64 ? _hi >> (_at - 64) : (_lo >> _at) | (_at == 0 ? 0 : _hi << (64 - _at));
            _at += count;
            return (int)(v & ((1UL << count) - 1));
        }
    }

    /// <summary>Decodes one block of 16 bytes into 16 pixels of B, G, R, A, in rows of four.</summary>
    public static void DecodeBlock(ReadOnlySpan<byte> block, Span<byte> pixels)
    {
        int mode = 0;
        while (mode < 8 && (block[0] & (1 << mode)) == 0) mode++;
        if (mode == 8)
        {
            // A reserved mode decodes to transparent black.
            pixels[..64].Clear();
            return;
        }
        var m = Modes[mode];
        var bits = new Bits(block);
        bits.Read(mode + 1);
        int shape = bits.Read(m.ShapeBits), rotation = bits.Read(m.RotationBits), select = bits.Read(m.SelectBits);
        int endpoints = m.Subsets * 2;
        Span<int> e = stackalloc int[6 * 4];
        for (int c = 0; c < 3; c++)
        {
            for (int i = 0; i < endpoints; i++) e[i * 4 + c] = bits.Read(m.ColorBits);
        }
        for (int i = 0; i < endpoints; i++) e[i * 4 + 3] = m.AlphaBits > 0 ? bits.Read(m.AlphaBits) : 255;
        int colorBits = m.ColorBits, alphaBits = m.AlphaBits;
        if (m.EndpointP || m.SharedP)
        {
            Span<int> p = stackalloc int[6];
            if (m.EndpointP)
            {
                for (int i = 0; i < endpoints; i++) p[i] = bits.Read(1);
            }
            else
            {
                for (int s = 0; s < m.Subsets; s++) p[s * 2] = p[s * 2 + 1] = bits.Read(1);
            }
            for (int i = 0; i < endpoints; i++)
            {
                for (int c = 0; c < 3; c++) e[i * 4 + c] = (e[i * 4 + c] << 1) | p[i];
                if (alphaBits > 0) e[i * 4 + 3] = (e[i * 4 + 3] << 1) | p[i];
            }
            colorBits++;
            if (alphaBits > 0) alphaBits++;
        }
        for (int i = 0; i < endpoints; i++)
        {
            for (int c = 0; c < 3; c++) e[i * 4 + c] = Expand(e[i * 4 + c], colorBits);
            if (alphaBits > 0) e[i * 4 + 3] = Expand(e[i * 4 + 3], alphaBits);
        }

        uint shapeBits = m.Subsets switch { 2 => Shapes2[shape], 3 => Shapes3[shape], _ => 0 };
        int anchor1 = m.Subsets switch { 2 => Anchor2[shape], 3 => Anchor3Second[shape], _ => -1 };
        int anchor2 = m.Subsets == 3 ? Anchor3Third[shape] : -1;
        Span<int> index = stackalloc int[16], index2 = stackalloc int[16];
        for (int i = 0; i < 16; i++)
        {
            bool anchor = i == 0 || i == anchor1 || i == anchor2;
            index[i] = bits.Read(anchor ? m.IndexBits - 1 : m.IndexBits);
        }
        if (m.Index2Bits > 0)
        {
            for (int i = 0; i < 16; i++) index2[i] = bits.Read(i == 0 ? m.Index2Bits - 1 : m.Index2Bits);
        }

        int[] colorWeights = WeightsFor(m.IndexBits), alphaWeights = colorWeights;
        if (m.Index2Bits > 0)
        {
            alphaWeights = WeightsFor(m.Index2Bits);
            if (select == 1)
            {
                (colorWeights, alphaWeights) = (alphaWeights, colorWeights);
            }
        }
        for (int i = 0; i < 16; i++)
        {
            int s = (int)((shapeBits >> (i * 2)) & 3);
            int ci = index[i], ai = index[i];
            if (m.Index2Bits > 0)
            {
                ci = select == 1 ? index2[i] : index[i];
                ai = select == 1 ? index[i] : index2[i];
            }
            int w = colorWeights[ci], wa = alphaWeights[ai];
            int r = Mix(e[s * 8], e[s * 8 + 4], w), g = Mix(e[s * 8 + 1], e[s * 8 + 5], w), b = Mix(e[s * 8 + 2], e[s * 8 + 6], w);
            int a = Mix(e[s * 8 + 3], e[s * 8 + 7], wa);
            switch (rotation)
            {
                case 1: (a, r) = (r, a); break;
                case 2: (a, g) = (g, a); break;
                case 3: (a, b) = (b, a); break;
            }
            pixels[i * 4] = (byte)b;
            pixels[i * 4 + 1] = (byte)g;
            pixels[i * 4 + 2] = (byte)r;
            pixels[i * 4 + 3] = (byte)a;
        }
    }

    private static int[] WeightsFor(int bits) => bits switch { 2 => Weights2, 3 => Weights3, _ => Weights4 };

    private static int Expand(int v, int bits) => bits >= 8 ? v : (v << (8 - bits)) | (v >> (2 * bits - 8));

    private static int Mix(int e0, int e1, int w) => ((64 - w) * e0 + w * e1 + 32) >> 6;

    /// <summary>Decodes a mip level of BC7 blocks.</summary>
    public static PixelBuffer Decode(ReadOnlySpan<byte> data, int width, int height)
    {
        int bw = Math.Max(1, (width + 3) / 4), bh = Math.Max(1, (height + 3) / 4);
        if (data.Length < (long)bw * bh * 16) throw new InvalidDataException("Truncated BC7 pixel data.");
        var image = new PixelBuffer(width, height);
        var source = data[..(bw * bh * 16)].ToArray();
        Parallel.For(0, bh, by =>
        {
            Span<byte> px = stackalloc byte[64];
            for (int bx = 0; bx < bw; bx++)
            {
                DecodeBlock(source.AsSpan((by * bw + bx) * 16, 16), px);
                for (int j = 0; j < 4; j++)
                {
                    int y = by * 4 + j;
                    if (y >= height) break;
                    for (int i = 0; i < 4; i++)
                    {
                        int x = bx * 4 + i;
                        if (x >= width) continue;
                        px.Slice((j * 4 + i) * 4, 4).CopyTo(image.Data.AsSpan((y * width + x) * 4, 4));
                    }
                }
            }
        });
        return image;
    }

    /// <summary>Encodes an image as BC7 blocks in mode 6.</summary>
    public static byte[] Encode(PixelBuffer image)
    {
        int bw = Math.Max(1, (image.Width + 3) / 4), bh = Math.Max(1, (image.Height + 3) / 4);
        var result = new byte[bw * bh * 16];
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
                EncodeBlock(px, result.AsSpan((by * bw + bx) * 16, 16));
            }
        });
        return result;
    }

    /// <summary>
    /// Encodes 16 pixels of B, G, R, A into one block: mode 6 (one set of endpoints with alpha), or, for an opaque
    /// block that mode 6 fits badly, mode 3 (two sets of endpoints for two subsets of pixels).
    /// </summary>
    public static void EncodeBlock(ReadOnlySpan<byte> pixels, Span<byte> block)
    {
        // Channels in the order R, G, B, A of the block.
        Span<double> p = stackalloc double[64];
        bool opaque = true;
        for (int i = 0; i < 16; i++)
        {
            p[i * 4] = pixels[i * 4 + 2]; p[i * 4 + 1] = pixels[i * 4 + 1]; p[i * 4 + 2] = pixels[i * 4]; p[i * 4 + 3] = pixels[i * 4 + 3];
            opaque &= pixels[i * 4 + 3] == 255;
        }
        Span<int> q = stackalloc int[16], pb = stackalloc int[4], idx = stackalloc int[16];
        // An opaque block keeps alpha at 255: a step off it counts as a large error.
        long single = Fit(p, 0xFFFF, opaque ? 3 : 4, 4, opaque ? 1 << 16 : 1, q, pb, idx);
        // An opaque block in mode 6 keeps alpha at 255 only with odd endpoints, so two subsets are tried for it unless
        // mode 6 is exact.
        if (!opaque || single == 0)
        {
            WriteMode6(q, pb, idx, block);
            return;
        }

        Span<int> shapes = stackalloc int[4];
        Span<double> residuals = stackalloc double[4];
        residuals.Fill(double.MaxValue);
        for (int shape = 0; shape < 64; shape++)
        {
            double r = Residual(p, Members(Shapes2[shape], 0)) + Residual(p, Members(Shapes2[shape], 1));
            for (int k = 0; k < shapes.Length; k++)
            {
                if (r >= residuals[k]) continue;
                for (int m = shapes.Length - 1; m > k; m--) { residuals[m] = residuals[m - 1]; shapes[m] = shapes[m - 1]; }
                residuals[k] = r; shapes[k] = shape;
                break;
            }
        }
        Span<int> q2 = stackalloc int[16], pb2 = stackalloc int[4], idx2 = stackalloc int[16];
        Span<int> bq = stackalloc int[16], bpb = stackalloc int[4], bidx = stackalloc int[16];
        long best = long.MaxValue;
        int bestShape = -1;
        foreach (int shape in shapes)
        {
            long err = 0;
            for (int s = 0; s < 2; s++)
            {
                err += Fit(p, Members(Shapes2[shape], s), 3, 2, 0, q2[(s * 8)..], pb2[(s * 2)..], idx2);
            }
            if (err >= best) continue;
            best = err;
            bestShape = shape;
            q2.CopyTo(bq); pb2.CopyTo(bpb);
            idx2.CopyTo(bidx);
        }
        if (bestShape < 0 || best >= single)
        {
            WriteMode6(q, pb, idx, block);
            return;
        }
        WriteMode3(bestShape, bq, bpb, bidx, block);
    }

    private static int Members(uint shape, int subset)
    {
        int mask = 0;
        for (int i = 0; i < 16; i++)
        {
            if ((int)((shape >> (i * 2)) & 3) == subset) mask |= 1 << i;
        }
        return mask;
    }

    /// <summary>Spread of the color of the pixels away from their main axis: the error of a straight line through them.</summary>
    private static double Residual(ReadOnlySpan<double> p, int members)
    {
        Span<double> mean = stackalloc double[3], axis = stackalloc double[3], cov = stackalloc double[9];
        int count = 0;
        for (int i = 0; i < 16; i++)
        {
            if ((members & (1 << i)) == 0) continue;
            count++;
            for (int c = 0; c < 3; c++) mean[c] += p[i * 4 + c];
        }
        if (count < 2) return 0;
        for (int c = 0; c < 3; c++) mean[c] /= count;
        double total = 0;
        for (int i = 0; i < 16; i++)
        {
            if ((members & (1 << i)) == 0) continue;
            for (int a = 0; a < 3; a++)
            {
                for (int b = 0; b < 3; b++) cov[a * 3 + b] += (p[i * 4 + a] - mean[a]) * (p[i * 4 + b] - mean[b]);
            }
        }
        total = cov[0] + cov[4] + cov[8];
        Principal(cov, 3, axis);
        double along = 0;
        for (int a = 0; a < 3; a++)
        {
            for (int b = 0; b < 3; b++) along += axis[a] * cov[a * 3 + b] * axis[b];
        }
        return total - along;
    }

    private static void Principal(ReadOnlySpan<double> cov, int n, Span<double> axis)
    {
        for (int a = 0; a < n; a++) axis[a] = 0.5 + 0.1 * a;
        Span<double> next = stackalloc double[4];
        for (int it = 0; it < 8; it++)
        {
            double len = 0;
            for (int a = 0; a < n; a++)
            {
                next[a] = 0;
                for (int b = 0; b < n; b++) next[a] += cov[a * n + b] * axis[b];
                len += next[a] * next[a];
            }
            len = Math.Sqrt(len);
            if (len < 1e-9) return;
            for (int a = 0; a < n; a++) axis[a] = next[a] / len;
        }
    }

    /// <summary>
    /// Fits two endpoints of 7 bits and a p-bit each to the pixels in <paramref name="members"/>, over the first
    /// <paramref name="channels"/> channels, with indices of <paramref name="indexBits"/> bits. Channels left out are
    /// taken as 255, and their error counts <paramref name="alphaWeight"/> times. Writes the endpoints as R, G, B, A of
    /// the first, then of the second, and returns the squared error.
    /// </summary>
    private static long Fit(ReadOnlySpan<double> p, int members, int channels, int indexBits, int alphaWeight, Span<int> q, Span<int> pb, Span<int> idx)
    {
        Span<double> mean = stackalloc double[4], axis = stackalloc double[4], cov = stackalloc double[16];
        int count = 0;
        for (int i = 0; i < 16; i++)
        {
            if ((members & (1 << i)) == 0) continue;
            count++;
            for (int c = 0; c < channels; c++) mean[c] += p[i * 4 + c];
        }
        for (int c = 0; c < channels; c++) mean[c] /= count;
        for (int i = 0; i < 16; i++)
        {
            if ((members & (1 << i)) == 0) continue;
            for (int a = 0; a < channels; a++)
            {
                for (int b = 0; b < channels; b++) cov[a * channels + b] += (p[i * 4 + a] - mean[a]) * (p[i * 4 + b] - mean[b]);
            }
        }
        Principal(cov, channels, axis);
        double lo = double.MaxValue, hi = double.MinValue;
        for (int i = 0; i < 16; i++)
        {
            if ((members & (1 << i)) == 0) continue;
            double d = 0;
            for (int c = 0; c < channels; c++) d += (p[i * 4 + c] - mean[c]) * axis[c];
            lo = Math.Min(lo, d);
            hi = Math.Max(hi, d);
        }
        Span<double> e0 = stackalloc double[4], e1 = stackalloc double[4];
        for (int c = 0; c < 4; c++)
        {
            e0[c] = c < channels ? Math.Clamp(mean[c] + axis[c] * lo, 0, 255) : 255;
            e1[c] = c < channels ? Math.Clamp(mean[c] + axis[c] * hi, 0, 255) : 255;
        }

        int[] weights = WeightsFor(indexBits);
        Span<int> tq = stackalloc int[8], tidx = stackalloc int[16], tpb = stackalloc int[2];
        long best = long.MaxValue;
        for (int round = 0; round < 3; round++)
        {
            for (int combo = 0; combo < 4; combo++)
            {
                tpb[0] = combo & 1; tpb[1] = combo >> 1;
                for (int c = 0; c < 4; c++)
                {
                    tq[c] = Quantize(e0[c], tpb[0]);
                    tq[4 + c] = Quantize(e1[c], tpb[1]);
                }
                long err = Assign(p, members, channels, alphaWeight, weights, tq, tpb, tidx);
                if (err >= best) continue;
                best = err;
                tq.CopyTo(q); tpb.CopyTo(pb);
                for (int i = 0; i < 16; i++)
                {
                    if ((members & (1 << i)) != 0) idx[i] = tidx[i];
                }
            }
            if (best == 0 || !Refit(p, members, channels, weights, idx, e0, e1)) break;
        }
        return best;
    }

    private static int Quantize(double value, int p) => (int)Math.Clamp(Math.Round((value - p) / 2), 0, 127);

    private static long Assign(ReadOnlySpan<double> p, int members, int channels, int alphaWeight, int[] weights, ReadOnlySpan<int> q, ReadOnlySpan<int> pb, Span<int> idx)
    {
        Span<int> pal = stackalloc int[64];
        for (int k = 0; k < weights.Length; k++)
        {
            for (int c = 0; c < 4; c++) pal[k * 4 + c] = Mix((q[c] << 1) | pb[0], (q[4 + c] << 1) | pb[1], weights[k]);
        }
        long total = 0;
        for (int i = 0; i < 16; i++)
        {
            if ((members & (1 << i)) == 0) continue;
            long best = long.MaxValue;
            for (int k = 0; k < weights.Length; k++)
            {
                long d = 0;
                for (int c = 0; c < 4; c++)
                {
                    long diff = (long)(c < channels ? p[i * 4 + c] : 255) - pal[k * 4 + c];
                    d += diff * diff * (c < channels ? 1 : alphaWeight);
                }
                if (d < best) { best = d; idx[i] = k; }
            }
            total += best;
        }
        return total;
    }

    /// <summary>Fits the endpoints by least squares to the weights of the indices. False when the fit is degenerate.</summary>
    private static bool Refit(ReadOnlySpan<double> p, int members, int channels, int[] weights, ReadOnlySpan<int> idx, Span<double> e0, Span<double> e1)
    {
        double aa = 0, ab = 0, bb = 0;
        Span<double> ax = stackalloc double[4], bx = stackalloc double[4];
        for (int i = 0; i < 16; i++)
        {
            if ((members & (1 << i)) == 0) continue;
            double t = weights[idx[i]] / 64.0, s = 1 - t;
            aa += s * s; ab += s * t; bb += t * t;
            for (int c = 0; c < channels; c++) { ax[c] += s * p[i * 4 + c]; bx[c] += t * p[i * 4 + c]; }
        }
        double det = aa * bb - ab * ab;
        if (Math.Abs(det) < 1e-9) return false;
        for (int c = 0; c < channels; c++)
        {
            e0[c] = Math.Clamp((ax[c] * bb - bx[c] * ab) / det, 0, 255);
            e1[c] = Math.Clamp((bx[c] * aa - ax[c] * ab) / det, 0, 255);
        }
        return true;
    }

    private ref struct Writer(Span<byte> block)
    {
        private readonly Span<byte> _block = block;
        private UInt128 _v;
        private int _at;

        public void Put(int value, int count)
        {
            _v |= (UInt128)(ulong)value << _at;
            _at += count;
        }

        public readonly void Flush()
        {
            BinaryPrimitives.WriteUInt64LittleEndian(_block, (ulong)_v);
            BinaryPrimitives.WriteUInt64LittleEndian(_block[8..], (ulong)(_v >> 64));
        }
    }

    private static void WriteMode6(Span<int> q, Span<int> pb, Span<int> idx, Span<byte> block)
    {
        // The index of pixel 0 is stored in three bits: its top bit must be clear.
        if (idx[0] >= 8)
        {
            for (int c = 0; c < 4; c++) (q[c], q[4 + c]) = (q[4 + c], q[c]);
            (pb[0], pb[1]) = (pb[1], pb[0]);
            for (int i = 0; i < 16; i++) idx[i] = 15 - idx[i];
        }
        var w = new Writer(block);
        w.Put(1 << 6, 7);
        for (int c = 0; c < 4; c++)
        {
            w.Put(q[c], 7);
            w.Put(q[4 + c], 7);
        }
        w.Put(pb[0], 1);
        w.Put(pb[1], 1);
        for (int i = 0; i < 16; i++) w.Put(idx[i], i == 0 ? 3 : 4);
        w.Flush();
    }

    private static void WriteMode3(int shape, Span<int> q, Span<int> pb, Span<int> idx, Span<byte> block)
    {
        uint shapeBits = Shapes2[shape];
        // The index of the first pixel of each subset is stored in one bit: its top bit must be clear.
        for (int s = 0; s < 2; s++)
        {
            int anchor = s == 0 ? 0 : Anchor2[shape];
            if (idx[anchor] < 2) continue;
            for (int c = 0; c < 4; c++) (q[s * 8 + c], q[s * 8 + 4 + c]) = (q[s * 8 + 4 + c], q[s * 8 + c]);
            (pb[s * 2], pb[s * 2 + 1]) = (pb[s * 2 + 1], pb[s * 2]);
            for (int i = 0; i < 16; i++)
            {
                if ((int)((shapeBits >> (i * 2)) & 3) == s) idx[i] = 3 - idx[i];
            }
        }
        var w = new Writer(block);
        w.Put(1 << 3, 4);
        w.Put(shape, 6);
        for (int c = 0; c < 3; c++)
        {
            for (int e = 0; e < 4; e++) w.Put(q[(e / 2) * 8 + (e % 2) * 4 + c], 7);
        }
        for (int e = 0; e < 4; e++) w.Put(pb[e], 1);
        int anchor2 = Anchor2[shape];
        for (int i = 0; i < 16; i++) w.Put(idx[i], i == 0 || i == anchor2 ? 1 : 2);
        w.Flush();
    }
}
