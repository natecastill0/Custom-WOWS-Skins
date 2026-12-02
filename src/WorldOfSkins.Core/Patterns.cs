namespace WorldOfSkins.Core;

/// <summary>Maps a point to a palette index for each pattern type.</summary>
internal static class Patterns
{
    public static int Sample(PatternKind kind, double x, double y, int n, int seed, double complexity) => kind switch
    {
        PatternKind.Bands => Bands(x, y, n, seed, complexity),
        PatternKind.Dazzle => Dazzle(x, y, n, seed, complexity),
        PatternKind.Splinter => Splinter(x, y, n, seed, complexity),
        PatternKind.Disruptive => Disruptive(x, y, n, seed, complexity),
        PatternKind.Digital => Digital(x, y, n, seed, complexity),
        PatternKind.Tiger => Tiger(x, y, n, seed, complexity),
        PatternKind.Hex => Hex(x, y, n, seed, complexity),
        _ => 0,
    };

    private static int Mod(int a, int n) => ((a % n) + n) % n;

    private static int Quantize(double f, double gain, int n)
    {
        double t = Math.Clamp((f - 0.5) * gain + 0.5, 0, 0.999999);
        return (int)(t * n);
    }

    /// <summary>Returns the jittered grid site nearest to the point.</summary>
    private static (int X, int Y) NearestSite(double x, double y, int seed)
    {
        int cx = (int)Math.Floor(x), cy = (int)Math.Floor(y);
        double best = double.MaxValue;
        int bx = cx, by = cy;
        for (int j = -1; j <= 1; j++)
        {
            for (int i = -1; i <= 1; i++)
            {
                int gx = cx + i, gy = cy + j;
                double px = gx + 0.1 + 0.8 * Noise.Hash01(gx, gy, seed);
                double py = gy + 0.1 + 0.8 * Noise.Hash01(gx, gy, seed + 7919);
                double dx = px - x, dy = py - y;
                double d = dx * dx + dy * dy;
                if (d < best) { best = d; bx = gx; by = gy; }
            }
        }
        return (bx, by);
    }

    private static int Bands(double x, double y, int n, int seed, double complexity)
    {
        double wave = Math.Sin(x * 2.2 + seed % 97) * 0.55 + (Noise.Fbm(x * 1.4, y * 1.4, seed, 3) - 0.5) * 2.0;
        double yb = y * 6.0 + wave * complexity;
        int band = (int)Math.Floor(yb);
        return Mod(band + (int)(Noise.Hash(band, 0, seed) % 2u) * (n > 2 ? 1 : 0), n);
    }

    private static int Dazzle(double x, double y, int n, int seed, double complexity)
    {
        double cell = 0.62 - 0.36 * complexity;
        var (sx, sy) = NearestSite(x / cell, y / cell, seed);
        uint h = Noise.Hash(sx, sy, seed + 31);
        int c1 = (int)(h % (uint)n);
        if ((h >> 8) % 100 < 28) return c1;
        int c2 = Mod(c1 + 1 + (int)((h >> 16) % (uint)Math.Max(1, n - 1)), n);
        double angle = Noise.Hash01(sx, sy, seed + 57) * Math.PI;
        double width = 0.035 + 0.06 * Noise.Hash01(sx, sy, seed + 91);
        double s = (x * Math.Cos(angle) + y * Math.Sin(angle)) / width;
        return ((int)Math.Floor(s) & 1) == 0 ? c1 : c2;
    }

    private static int Splinter(double x, double y, int n, int seed, double complexity)
    {
        double k = 1.45 - 0.95 * complexity;
        var (sx, sy) = NearestSite(x / (0.34 * k), y / (0.13 * k), seed);
        double h = Noise.Hash01(sx, sy, seed + 13);
        int idx = h < 0.38 ? 0 : h < 0.68 ? 1 : h < 0.88 ? 2 : 3;
        return Math.Min(idx, n - 1);
    }

    private static int Disruptive(double x, double y, int n, int seed, double complexity)
    {
        int octaves = 2 + (int)Math.Round(complexity * 3);
        double f = Noise.Fbm(x * 3.2, y * 3.2, seed, octaves);
        int idx = Quantize(f, 3.0, Math.Max(2, n - 1));
        if (n >= 3 && Noise.Fbm(x * 7.5 + 31.7, y * 7.5 + 11.3, seed + 17, 2) > 0.67) idx = n - 1;
        return Math.Min(idx, n - 1);
    }

    private static int Digital(double x, double y, int n, int seed, double complexity)
    {
        double block = 0.022 * (1.7 - 1.2 * complexity);
        int bx = (int)Math.Floor(x / block), by = (int)Math.Floor(y / block);
        double f = 0.55 * Noise.Value(bx * 0.07, by * 0.07, seed)
                 + 0.30 * Noise.Value(bx * 0.23, by * 0.23, seed + 1)
                 + 0.15 * Noise.Hash01(bx, by, seed + 2);
        return Quantize(f, 3.2, n);
    }

    private static int Tiger(double x, double y, int n, int seed, double complexity)
    {
        double s = x * 7.0 + (Noise.Fbm(x * 1.3, y * 4.5, seed, 3) - 0.5) * (3.0 + 6.0 * complexity);
        int stripe = (int)Math.Floor(s);
        double t = s - stripe;
        double w = 0.28 + 0.4 * Noise.Value(stripe * 0.73 + 5.0, y * 2.2, seed + 3);
        if (t >= w) return 0;
        return 1 + (int)(Noise.Hash(stripe, 0, seed + 5) % (uint)Math.Max(1, n - 1));
    }

    private static int Hex(double x, double y, int n, int seed, double complexity)
    {
        double size = 0.05 * (1.7 - 1.2 * complexity);
        double q = (Math.Sqrt(3) / 3 * x - y / 3) / size;
        double r = 2.0 / 3 * y / size;
        double cz = -q - r;
        double rq = Math.Round(q), rr = Math.Round(r), rz = Math.Round(cz);
        double dq = Math.Abs(rq - q), dr = Math.Abs(rr - r), dz = Math.Abs(rz - cz);
        if (dq > dr && dq > dz) rq = -rr - rz;
        else if (dr > dz) rr = -rq - rz;
        int hq = (int)rq, hr = (int)rr;
        double f = 0.68 * Noise.Value(hq * 0.33 + hr * 0.165, hr * 0.29, seed) + 0.32 * Noise.Hash01(hq, hr, seed + 4);
        return Quantize(f, 2.8, n);
    }
}
