namespace WorldOfSkins.Core;

/// <summary>32-bit image stored as B, G, R, A bytes with straight alpha.</summary>
public sealed class PixelBuffer
{
    public int Width { get; }
    public int Height { get; }
    public byte[] Data { get; }

    public PixelBuffer(int width, int height) : this(width, height, new byte[checked(width * height * 4)]) { }

    public PixelBuffer(int width, int height, byte[] data)
    {
        if (width <= 0 || height <= 0) throw new ArgumentOutOfRangeException(nameof(width), "Image size must be positive.");
        if (data.Length != width * height * 4) throw new ArgumentException("Data length does not match size.", nameof(data));
        Width = width; Height = height; Data = data;
    }

    public int Stride => Width * 4;

    /// <summary>Resamples to the given size using area averaging when shrinking and bilinear when enlarging.</summary>
    public PixelBuffer Resize(int width, int height)
    {
        if (width == Width && height == Height) return this;
        var dst = new PixelBuffer(width, height);
        double sx = (double)Width / width, sy = (double)Height / height;
        var src = Data;
        Parallel.For(0, height, y =>
        {
            Span<double> acc = stackalloc double[4];
            for (int x = 0; x < width; x++)
            {
                acc.Clear();
                double weight = 0;
                if (sx > 1 || sy > 1)
                {
                    int x0 = (int)(x * sx), x1 = Math.Max(x0 + 1, Math.Min(Width, (int)Math.Ceiling((x + 1) * sx)));
                    int y0 = (int)(y * sy), y1 = Math.Max(y0 + 1, Math.Min(Height, (int)Math.Ceiling((y + 1) * sy)));
                    for (int yy = y0; yy < y1; yy++)
                    {
                        for (int xx = x0; xx < x1; xx++)
                        {
                            int i = (yy * Width + xx) * 4;
                            acc[0] += src[i]; acc[1] += src[i + 1]; acc[2] += src[i + 2]; acc[3] += src[i + 3];
                            weight++;
                        }
                    }
                }
                else
                {
                    double fx = Math.Clamp((x + 0.5) * sx - 0.5, 0, Width - 1), fy = Math.Clamp((y + 0.5) * sy - 0.5, 0, Height - 1);
                    int x0 = (int)fx, y0 = (int)fy, x1 = Math.Min(x0 + 1, Width - 1), y1 = Math.Min(y0 + 1, Height - 1);
                    double tx = fx - x0, ty = fy - y0;
                    for (int c = 0; c < 4; c++)
                    {
                        double a = src[(y0 * Width + x0) * 4 + c], b = src[(y0 * Width + x1) * 4 + c];
                        double d = src[(y1 * Width + x0) * 4 + c], e = src[(y1 * Width + x1) * 4 + c];
                        acc[c] = (a + (b - a) * tx) * (1 - ty) + (d + (e - d) * tx) * ty;
                    }
                    weight = 1;
                }
                int o = (y * width + x) * 4;
                for (int c = 0; c < 4; c++) dst.Data[o + c] = (byte)Math.Clamp(acc[c] / weight + 0.5, 0, 255);
            }
        });
        return dst;
    }

    /// <summary>Halves each dimension with a box filter. Used for mip chains.</summary>
    public PixelBuffer Half() => Resize(Math.Max(1, Width / 2), Math.Max(1, Height / 2));

    /// <summary>Mean luma (0..1) of pixels that are not fully transparent.</summary>
    public double MeanLuma()
    {
        double sum = 0; long count = 0;
        for (int i = 0; i < Data.Length; i += 4)
        {
            if (Data[i + 3] == 0) continue;
            sum += 0.0722 * Data[i] + 0.7152 * Data[i + 1] + 0.2126 * Data[i + 2];
            count++;
        }
        return count == 0 ? 0.5 : sum / count / 255.0;
    }
}
