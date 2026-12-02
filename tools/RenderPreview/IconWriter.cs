// Development tool: draws the application icon and writes a multi-size .ico file.
using System.Buffers.Binary;
using WorldOfSkins.Core;

internal static class IconWriter
{
    private static readonly (double X, double Y)[][] Shapes =
    [
        [(0.10, 0.575), (0.935, 0.575), (0.83, 0.735), (0.19, 0.735)],   // hull
        [(0.36, 0.44), (0.63, 0.44), (0.63, 0.58), (0.36, 0.58)],        // superstructure
        [(0.45, 0.30), (0.555, 0.30), (0.555, 0.45), (0.45, 0.45)],      // tower
        [(0.585, 0.36), (0.665, 0.36), (0.69, 0.45), (0.61, 0.45)],      // funnel
        [(0.20, 0.505), (0.32, 0.505), (0.32, 0.58), (0.20, 0.58)],      // aft turret
        [(0.70, 0.505), (0.82, 0.505), (0.82, 0.58), (0.70, 0.58)],      // fore turret
        [(0.495, 0.17), (0.515, 0.17), (0.515, 0.31), (0.495, 0.31)],    // mast
    ];

    public static void Write(string path)
    {
        int[] sizes = [16, 20, 24, 32, 40, 48, 64, 256];
        var images = sizes.Select(s => (Size: s, Data: s == 256 ? Png.Encode(Draw(s)) : Bitmap(Draw(s)))).ToArray();
        using var ms = new MemoryStream();
        Span<byte> b = stackalloc byte[16];
        b.Clear();
        BinaryPrimitives.WriteUInt16LittleEndian(b[2..], 1);
        BinaryPrimitives.WriteUInt16LittleEndian(b[4..], (ushort)images.Length);
        ms.Write(b[..6]);
        int offset = 6 + 16 * images.Length;
        foreach (var (size, data) in images)
        {
            b.Clear();
            b[0] = (byte)(size == 256 ? 0 : size); b[1] = b[0];
            BinaryPrimitives.WriteUInt16LittleEndian(b[4..], 1);
            BinaryPrimitives.WriteUInt16LittleEndian(b[6..], 32);
            BinaryPrimitives.WriteInt32LittleEndian(b[8..], data.Length);
            BinaryPrimitives.WriteInt32LittleEndian(b[12..], offset);
            ms.Write(b);
            offset += data.Length;
        }
        foreach (var (_, data) in images) ms.Write(data);
        File.WriteAllBytes(path, ms.ToArray());
        File.WriteAllBytes(Path.ChangeExtension(path, ".png"), Png.Encode(Draw(256)));
    }

    private static byte[] Bitmap(PixelBuffer image)
    {
        int n = image.Width, maskStride = (n + 31) / 32 * 4;
        var data = new byte[40 + n * n * 4 + maskStride * n];
        BinaryPrimitives.WriteInt32LittleEndian(data, 40);
        BinaryPrimitives.WriteInt32LittleEndian(data.AsSpan(4), n);
        BinaryPrimitives.WriteInt32LittleEndian(data.AsSpan(8), n * 2);
        BinaryPrimitives.WriteUInt16LittleEndian(data.AsSpan(12), 1);
        BinaryPrimitives.WriteUInt16LittleEndian(data.AsSpan(14), 32);
        BinaryPrimitives.WriteInt32LittleEndian(data.AsSpan(20), n * n * 4);
        for (int y = 0; y < n; y++) Array.Copy(image.Data, (n - 1 - y) * n * 4, data, 40 + y * n * 4, n * 4);
        return data;
    }

    private static PixelBuffer Draw(int size)
    {
        const int ss = 6;
        var image = new PixelBuffer(size, size);
        for (int y = 0; y < size; y++)
        {
            for (int x = 0; x < size; x++)
            {
                double r = 0, g = 0, b = 0, a = 0;
                for (int j = 0; j < ss; j++)
                {
                    for (int i = 0; i < ss; i++)
                    {
                        var (pr, pg, pb, pa) = Sample((x + (i + 0.5) / ss) / size, (y + (j + 0.5) / ss) / size);
                        r += pr * pa; g += pg * pa; b += pb * pa; a += pa;
                    }
                }
                int o = (y * size + x) * 4;
                if (a > 0)
                {
                    image.Data[o] = (byte)Math.Round(b / a); image.Data[o + 1] = (byte)Math.Round(g / a); image.Data[o + 2] = (byte)Math.Round(r / a);
                }
                image.Data[o + 3] = (byte)Math.Round(a / (ss * ss) * 255);
            }
        }
        return image;
    }

    private static (double R, double G, double B, double A) Sample(double x, double y)
    {
        // Rounded square plate.
        const double inset = 0.035, radius = 0.21;
        double dx = Math.Max(Math.Abs(x - 0.5) - (0.5 - inset - radius), 0), dy = Math.Max(Math.Abs(y - 0.5) - (0.5 - inset - radius), 0);
        if (dx * dx + dy * dy > radius * radius) return (0, 0, 0, 0);

        double t = y;
        (double R, double G, double B) color = (22 + 16 * (1 - t), 38 + 26 * (1 - t), 56 + 40 * (1 - t));

        // Sea.
        double wave = 0.765 + 0.012 * Math.Sin(x * 28);
        if (y > wave) color = y > wave + 0.035 ? (30, 92, 150) : (120, 190, 245);

        if (y <= wave && Shapes.Any(s => Inside(s, x, y)))
        {
            // Dazzle stripes across the silhouette.
            double s = (x * 0.82 + y * 0.57) / 0.085;
            int stripe = (int)Math.Floor(s) % 3;
            color = stripe switch { 0 => (244, 247, 250), 1 => (96, 180, 255), _ => (150, 164, 178) };
        }
        return (color.R, color.G, color.B, 1);
    }

    private static bool Inside((double X, double Y)[] poly, double x, double y)
    {
        bool inside = false;
        for (int i = 0, j = poly.Length - 1; i < poly.Length; j = i++)
        {
            if ((poly[i].Y > y) != (poly[j].Y > y) &&
                x < (poly[j].X - poly[i].X) * (y - poly[i].Y) / (poly[j].Y - poly[i].Y) + poly[i].X) inside = !inside;
        }
        return inside;
    }
}
