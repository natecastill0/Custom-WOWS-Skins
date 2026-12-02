namespace WorldOfSkins.Core;

/// <summary>Deterministic hash and value noise.</summary>
internal static class Noise
{
    public static uint Hash(int x, int y, int seed)
    {
        unchecked
        {
            uint h = (uint)x * 374761393u + (uint)y * 668265263u + (uint)seed * 2246822519u;
            h = (h ^ (h >> 13)) * 1274126177u;
            h ^= h >> 16;
            h *= 2654435761u;
            return h ^ (h >> 15);
        }
    }

    public static double Hash01(int x, int y, int seed) => Hash(x, y, seed) / 4294967296.0;

    public static double Value(double x, double y, int seed)
    {
        double fx = Math.Floor(x), fy = Math.Floor(y);
        int ix = (int)fx, iy = (int)fy;
        double tx = x - fx, ty = y - fy;
        tx = tx * tx * (3 - 2 * tx);
        ty = ty * ty * (3 - 2 * ty);
        double a = Hash01(ix, iy, seed), b = Hash01(ix + 1, iy, seed);
        double c = Hash01(ix, iy + 1, seed), d = Hash01(ix + 1, iy + 1, seed);
        return a + (b - a) * tx + (c - a + (a - b - c + d) * tx) * ty;
    }

    /// <summary>Fractal value noise in 0..1.</summary>
    public static double Fbm(double x, double y, int seed, int octaves)
    {
        double sum = 0, amp = 0.5, norm = 0;
        for (int i = 0; i < octaves; i++)
        {
            sum += amp * Value(x, y, seed + i * 131);
            norm += amp;
            x = x * 2.03 + 17.1;
            y = y * 2.03 + 9.7;
            amp *= 0.5;
        }
        return sum / norm;
    }

    public static double Smooth(double a, double b, double x)
    {
        double t = Math.Clamp((x - a) / (b - a), 0, 1);
        return t * t * (3 - 2 * t);
    }
}
