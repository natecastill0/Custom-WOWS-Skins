namespace WorldOfSkins.Core;

/// <summary>
/// Generates generic hull models for the 3D preview. Camo surfaces use a side projection:
/// u runs stern to bow across the texture width, v covers a quarter of the ship length
/// with the waterline at v = 0.8. A 4:1 texture therefore has square texels on the hull.
/// </summary>
public static class ShipBuilder
{
    /// <summary>Width to height ratio of the texture layout used by the built-in hulls.</summary>
    public const int TextureAspect = 4;

    private sealed record HullSpec(double L, double B, double Draft, double Freeboard, double BowSheer,
        double ForecastleAt, double ForecastleRise, double Transom, double SternEnd, double BowStart,
        double BowPower, double Rake);

    public static ShipModel Build(HullClass hull)
    {
        var b = hull switch
        {
            HullClass.Destroyer => Destroyer(),
            HullClass.Battleship => Battleship(),
            HullClass.Carrier => Carrier(),
            _ => Cruiser(),
        };
        b.Model.ComputeBounds();
        return b.Model;
    }

    private static Builder Destroyer()
    {
        var b = new Builder(new HullSpec(118, 11.2, 3.6, 3.1, 1.4, 0.60, 2.3, 0.55, 0.22, 0.52, 1.75, 0.035));
        b.Hull();
        b.Turret(0.86, 0, 3.4, 2, +1, 0.6);
        b.Turret(0.205, 0, 3.4, 2, -1, 2.6);
        b.Turret(0.12, 0, 3.4, 2, -1, 0.6);
        b.DeckBox(0.735, 10, 7.2, 5.2);
        b.Box(b.X(0.735) - 3.2, b.X(0.735) + 3.4, b.DeckY(0.735) + 5.2, b.DeckY(0.735) + 7.8, -2.8, 2.8, taper: 0.3);
        b.EllCyl(SurfaceKind.Dark, b.X(0.74), 0, b.DeckY(0.735) + 7.8, b.DeckY(0.735) + 9.3, 1.3, 1.3);
        b.Mast(0.70, 17);
        b.Funnel(0.56, 0, 8.8, 2.9, 1.7, 1.6);
        b.Funnel(0.44, 0, 8.2, 2.6, 1.6, 1.5);
        b.Launcher(0.50);
        b.Launcher(0.365);
        b.DeckBox(0.275, 9, 5.6, 2.4);
        b.Mast(0.30, 11);
        return b;
    }

    private static Builder Cruiser()
    {
        var b = new Builder(new HullSpec(192, 19.6, 6.0, 5.0, 2.6, 0, 0, 0.5, 0.22, 0.5, 1.9, 0.04));
        b.Hull();
        b.Turret(0.845, 0, 6.8, 3, +1, 0.9);
        b.Turret(0.775, 0, 6.8, 3, +1, 4.2);
        b.Turret(0.225, 0, 6.8, 3, -1, 4.2);
        b.Turret(0.155, 0, 6.8, 3, -1, 0.9);
        b.DeckBox(0.49, 40, 12.5, 3.2);
        double y = b.DeckY(0.67);
        b.DeckBox(0.67, 21, 13.5, 5.2);
        b.Box(b.X(0.675) - 5.5, b.X(0.675) + 5.5, y + 5.2, y + 13.5, -4.6, 4.6, taper: 0.5);
        b.Box(b.X(0.68) - 3.2, b.X(0.68) + 3.4, y + 13.5, y + 17.2, -3.2, 3.2, taper: 0.4);
        b.EllCyl(SurfaceKind.Dark, b.X(0.68), 0, y + 17.2, y + 19.4, 2.0, 2.0);
        b.Box(b.X(0.68) - 0.6, b.X(0.68) + 0.6, y + 18.0, y + 19.0, -5.2, 5.2, SurfaceKind.Dark, SurfaceKind.Dark);
        b.Mast(0.655, 30);
        b.Funnel(0.545, 3.2, 12.5, 4.6, 2.8, 2.6);
        b.Funnel(0.455, 3.2, 11.5, 4.2, 2.6, 2.4);
        b.DeckBox(0.325, 16, 10.5, 6.0);
        b.Box(b.X(0.32) - 3.6, b.X(0.32) + 3.6, b.DeckY(0.325) + 6.0, b.DeckY(0.325) + 9.6, -3.0, 3.0, taper: 0.4);
        b.Mast(0.345, 22);
        foreach (double t in new[] { 0.60, 0.50, 0.40 })
        {
            b.Turret(t, 7.4, 2.5, 2, t > 0.5 ? +1 : -1, 0.8);
            b.Turret(t, -7.4, 2.5, 2, t > 0.5 ? +1 : -1, 0.8);
        }
        return b;
    }

    private static Builder Battleship()
    {
        var b = new Builder(new HullSpec(252, 35.5, 10.2, 7.2, 3.4, 0, 0, 0.42, 0.26, 0.48, 2.0, 0.035));
        b.Hull();
        b.Turret(0.80, 0, 12.5, 3, +1, 1.2);
        b.Turret(0.715, 0, 12.5, 3, +1, 7.2);
        b.Turret(0.215, 0, 12.5, 3, -1, 1.2);
        b.DeckBox(0.475, 88, 23, 4.6);
        b.Turret(0.652, 0, 5.6, 3, +1, 11.5);
        b.Turret(0.285, 0, 5.6, 3, -1, 7.6);
        double y = b.DeckY(0.59) + 4.6;
        b.Box(b.X(0.59) - 9, b.X(0.59) + 9, y, y + 9, -7.5, 7.5, taper: 0.6);
        b.Box(b.X(0.592) - 6, b.X(0.592) + 6, y + 9, y + 21, -5.2, 5.2, taper: 0.6);
        b.Box(b.X(0.594) - 4.4, b.X(0.594) + 4.6, y + 21, y + 28, -4.2, 4.2, taper: 0.5);
        b.EllCyl(SurfaceKind.Dark, b.X(0.594), 0, y + 28, y + 31, 3.0, 3.0);
        b.Box(b.X(0.594) - 1.0, b.X(0.594) + 1.0, y + 29, y + 30.6, -8.5, 8.5, SurfaceKind.Dark, SurfaceKind.Dark);
        b.Mast(0.575, 44);
        b.Funnel(0.485, 4.6, 17, 7.2, 4.6, 5.5);
        b.Box(b.X(0.385) - 5, b.X(0.385) + 5, y, y + 12, -4.4, 4.4, taper: 0.6);
        b.EllCyl(SurfaceKind.Dark, b.X(0.385), 0, y + 12, y + 14.2, 2.2, 2.2);
        b.Mast(0.40, 36);
        foreach (double t in new[] { 0.56, 0.50, 0.44 })
        {
            b.Turret(t, 13.6, 3.8, 2, t > 0.5 ? +1 : -1, 1.4);
            b.Turret(t, -13.6, 3.8, 2, t > 0.5 ? +1 : -1, 1.4);
        }
        return b;
    }

    private static Builder Carrier()
    {
        var b = new Builder(new HullSpec(262, 31, 8.8, 6.8, 1.2, 0, 0, 0.5, 0.24, 0.5, 2.0, 0.03));
        b.Hull();
        double y = b.DeckY(0.5);
        b.Box(b.X(0.085), b.X(0.90), y - 0.5, y + 10.5, -13.4, 13.4, topKind: null);
        b.Box(b.X(0.02), b.X(0.975), y + 10.5, y + 11.8, -18.5, 18.5);
        foreach (double t in new[] { 0.04, 0.955 })
        {
            b.EllCyl(SurfaceKind.Dark, b.X(t), 5, b.DeckY(t), y + 10.5, 0.5, 0.5, segs: 8);
            b.EllCyl(SurfaceKind.Dark, b.X(t), -5, b.DeckY(t), y + 10.5, 0.5, 0.5, segs: 8);
        }
        double top = y + 11.8;
        b.Box(b.X(0.60) - 12, b.X(0.60) + 12, top, top + 7, 12.6, 18.2, taper: 0.3);
        b.Box(b.X(0.615) - 6, b.X(0.615) + 6, top + 7, top + 12, 13.2, 17.6, taper: 0.3);
        b.EllCyl(SurfaceKind.Camo, b.X(0.565), 15.4, top + 7, top + 15, 4.0, 1.9, topDx: -2.0, capKind: SurfaceKind.Dark);
        b.EllCyl(SurfaceKind.Dark, b.X(0.615), 15.4, top + 12, top + 26, 0.4, 0.4, segs: 8, topScale: 0.5);
        b.Box(b.X(0.615) - 0.2, b.X(0.615) + 0.2, top + 21, top + 21.4, 11.5, 19.3, SurfaceKind.Dark, SurfaceKind.Dark);
        foreach (double t in new[] { 0.30, 0.42, 0.74, 0.82 })
        {
            b.Turret(t, 17.4, 2.6, 2, t > 0.5 ? +1 : -1, 0.2, y + 7.2);
            b.Turret(t, -17.4, 2.6, 2, t > 0.5 ? +1 : -1, 0.2, y + 7.2);
        }
        return b;
    }

    private sealed class Builder(HullSpec s)
    {
        public ShipModel Model { get; } = new();

        public double X(double t) => t * s.L;

        public double HalfBeam(double t)
        {
            double f;
            if (t < s.SternEnd) f = s.Transom + (1 - s.Transom) * Noise.Smooth(0, 1, t / s.SternEnd);
            else if (t < s.BowStart) f = 1;
            else f = 1 - Math.Pow((t - s.BowStart) / (1 - s.BowStart), s.BowPower);
            return s.B / 2 * Math.Max(0, f);
        }

        public double DeckY(double t)
        {
            double sheer = s.BowSheer * Math.Pow(Math.Max(0, (t - 0.5) / 0.5), 2);
            double step = s.ForecastleAt > 0 ? s.ForecastleRise * Noise.Smooth(s.ForecastleAt - 0.008, s.ForecastleAt + 0.008, t) : 0;
            return s.Freeboard + sheer + step;
        }

        private double KeelY(double t) =>
            -s.Draft * (0.3 + 0.7 * Noise.Smooth(0, 0.12, t)) * (1 - 0.55 * Noise.Smooth(0.9, 1, t));

        private int Vertex(MeshPart part, double x, double y, double z)
        {
            double u = x / s.L;
            double v = part.Kind == SurfaceKind.Deck ? 0.4 + z / (0.25 * s.L) : 0.8 - y / (0.25 * s.L);
            return part.AddVertex(x, y, z, u, v);
        }

        private void Quad(SurfaceKind kind, (double X, double Y, double Z) a, (double X, double Y, double Z) b,
            (double X, double Y, double Z) c, (double X, double Y, double Z) d)
        {
            var part = Model.Part(kind);
            int i0 = Vertex(part, a.X, a.Y, a.Z), i1 = Vertex(part, b.X, b.Y, b.Z);
            int i2 = Vertex(part, c.X, c.Y, c.Z), i3 = Vertex(part, d.X, d.Y, d.Z);
            part.Indices.AddRange([i0, i1, i2, i0, i2, i3]);
        }

        public void Hull()
        {
            const int stations = 72, below = 4, above = 3;
            var camo = Model.Part(SurfaceKind.Camo);
            var anti = Model.Part(SurfaceKind.Antifoul);
            var deck = Model.Part(SurfaceKind.Deck);
            var deckRow = new (int Port, int Starboard)[stations + 1];

            foreach (int side in new[] { 1, -1 })
            {
                var lower = new int[stations + 1, below + 1];
                var upper = new int[stations + 1, above + 1];
                for (int i = 0; i <= stations; i++)
                {
                    double t = (double)i / stations;
                    double half = HalfBeam(t), keel = KeelY(t), top = DeckY(t);
                    double waterline = -keel / (top - keel);
                    double exponent = 0.45 + 1.05 * Noise.Smooth(0.6, 1, t) + 0.2 * (1 - Noise.Smooth(0, 0.15, t));
                    (double X, double Y, double Z) Point(double sv)
                    {
                        double x = s.L * t + s.Rake * s.L * (sv - waterline) * Math.Pow(t, 12)
                                   - 0.012 * s.L * (sv - waterline) * Math.Pow(1 - t, 12);
                        double z = half * Math.Pow(Math.Sin(sv * Math.PI / 2), exponent);
                        return (x, keel + (top - keel) * sv, side * z);
                    }
                    for (int j = 0; j <= below; j++)
                    {
                        var p = Point(waterline * j / below);
                        lower[i, j] = Vertex(anti, p.X, p.Y, p.Z);
                    }
                    for (int j = 0; j <= above; j++)
                    {
                        var p = Point(waterline + (1 - waterline) * j / above);
                        upper[i, j] = Vertex(camo, p.X, p.Y, p.Z);
                        if (j == above)
                        {
                            int dv = Vertex(deck, p.X, p.Y, p.Z);
                            if (side > 0) deckRow[i].Starboard = dv; else deckRow[i].Port = dv;
                        }
                    }
                }
                Grid(anti, lower, stations, below, side < 0);
                Grid(camo, upper, stations, above, side < 0);
            }

            for (int i = 0; i < stations; i++)
            {
                deck.Indices.AddRange([deckRow[i].Starboard, deckRow[i + 1].Starboard, deckRow[i + 1].Port]);
                deck.Indices.AddRange([deckRow[i].Starboard, deckRow[i + 1].Port, deckRow[i].Port]);
            }

            // Transom.
            {
                double half = HalfBeam(0), keel = KeelY(0), top = DeckY(0), waterline = -keel / (top - keel);
                (double X, double Y, double Z) Point(double sv, int side) =>
                    (-0.012 * s.L * (sv - waterline), keel + (top - keel) * sv, side * half * Math.Pow(Math.Sin(sv * Math.PI / 2), 0.65));
                const int rings = 6;
                for (int j = 0; j < rings; j++)
                {
                    double s0 = (double)j / rings, s1 = (double)(j + 1) / rings;
                    var kind = (s0 + s1) / 2 < waterline ? SurfaceKind.Antifoul : SurfaceKind.Camo;
                    Quad(kind, Point(s0, 1), Point(s0, -1), Point(s1, -1), Point(s1, 1));
                }
            }
        }

        private static void Grid(MeshPart part, int[,] v, int rows, int cols, bool flip)
        {
            for (int i = 0; i < rows; i++)
            {
                for (int j = 0; j < cols; j++)
                {
                    int a = v[i, j], b = v[i + 1, j], c = v[i + 1, j + 1], d = v[i, j + 1];
                    if (flip) part.Indices.AddRange([a, c, b, a, d, c]);
                    else part.Indices.AddRange([a, b, c, a, c, d]);
                }
            }
        }

        /// <summary>Adds a box with open bottom. The top face is inset by <paramref name="taper"/>.</summary>
        public void Box(double x0, double x1, double y0, double y1, double z0, double z1,
            SurfaceKind sideKind = SurfaceKind.Camo, SurfaceKind? topKind = SurfaceKind.Deck, double taper = 0)
        {
            double tx0 = x0 + taper, tx1 = x1 - taper, tz0 = z0 + taper, tz1 = z1 - taper;
            Quad(sideKind, (x0, y0, z1), (x1, y0, z1), (tx1, y1, tz1), (tx0, y1, tz1));
            Quad(sideKind, (x1, y0, z0), (x0, y0, z0), (tx0, y1, tz0), (tx1, y1, tz0));
            Quad(sideKind, (x1, y0, z1), (x1, y0, z0), (tx1, y1, tz0), (tx1, y1, tz1));
            Quad(sideKind, (x0, y0, z0), (x0, y0, z1), (tx0, y1, tz1), (tx0, y1, tz0));
            if (topKind is { } top) Quad(top, (tx0, y1, tz1), (tx1, y1, tz1), (tx1, y1, tz0), (tx0, y1, tz0));
        }

        /// <summary>Adds a centered deckhouse at station <paramref name="t"/>.</summary>
        public void DeckBox(double t, double length, double width, double height) =>
            Box(X(t) - length / 2, X(t) + length / 2, DeckY(t) - 0.4, DeckY(t) + height, -width / 2, width / 2, taper: 0.25);

        /// <summary>Adds an upright elliptical cylinder. The top ring can be offset and scaled.</summary>
        public void EllCyl(SurfaceKind kind, double cx, double cz, double y0, double y1, double rx, double rz,
            double topDx = 0, double topScale = 1, SurfaceKind? capKind = null, int segs = 20)
        {
            var part = Model.Part(kind);
            int start = part.VertexCount;
            for (int i = 0; i <= segs; i++)
            {
                double a = i * Math.PI * 2 / segs, c = Math.Cos(a), sn = Math.Sin(a);
                Vertex(part, cx + rx * c, y0, cz + rz * sn);
                Vertex(part, cx + topDx + rx * topScale * c, y1, cz + rz * topScale * sn);
            }
            for (int i = 0; i < segs; i++)
            {
                int a = start + i * 2, b = a + 1, c = a + 2, d = a + 3;
                part.Indices.AddRange([a, b, d, a, d, c]);
            }
            var cap = Model.Part(capKind ?? kind);
            int center = Vertex(cap, cx + topDx, y1, cz);
            int ring = cap.VertexCount;
            for (int i = 0; i <= segs; i++)
            {
                double a = i * Math.PI * 2 / segs;
                Vertex(cap, cx + topDx + rx * topScale * Math.Cos(a), y1, cz + rz * topScale * Math.Sin(a));
            }
            for (int i = 0; i < segs; i++) cap.Indices.AddRange([center, ring + i + 1, ring + i]);
        }

        /// <summary>Adds a round tube between two points.</summary>
        public void Tube(SurfaceKind kind, (double X, double Y, double Z) p0, (double X, double Y, double Z) p1, double radius, int segs = 10)
        {
            double ax = p1.X - p0.X, ay = p1.Y - p0.Y, az = p1.Z - p0.Z;
            double len = Math.Sqrt(ax * ax + ay * ay + az * az);
            if (len < 1e-6) return;
            ax /= len; ay /= len; az /= len;
            // Basis perpendicular to the axis.
            double ux = -az, uy = 0, uz = ax;
            double ul = Math.Sqrt(ux * ux + uz * uz);
            if (ul < 1e-6) { ux = 1; uz = 0; ul = 1; }
            ux /= ul; uz /= ul;
            double vx = ay * uz - az * uy, vy = az * ux - ax * uz, vz = ax * uy - ay * ux;
            var part = Model.Part(kind);
            int start = part.VertexCount;
            for (int i = 0; i <= segs; i++)
            {
                double a = i * Math.PI * 2 / segs, c = Math.Cos(a) * radius, sn = Math.Sin(a) * radius;
                double ox = ux * c + vx * sn, oy = uy * c + vy * sn, oz = uz * c + vz * sn;
                Vertex(part, p0.X + ox, p0.Y + oy, p0.Z + oz);
                Vertex(part, p1.X + ox, p1.Y + oy, p1.Z + oz);
            }
            for (int i = 0; i < segs; i++)
            {
                int a = start + i * 2, b = a + 1, c = a + 2, d = a + 3;
                part.Indices.AddRange([a, b, d, a, d, c]);
            }
            int center = Vertex(part, p1.X, p1.Y, p1.Z);
            for (int i = 0; i < segs; i++) part.Indices.AddRange([center, start + i * 2 + 1, start + i * 2 + 3]);
        }

        /// <summary>Adds a gun turret with barbette, gunhouse, and barrels.</summary>
        /// <param name="direction">+1 to face the bow, -1 to face the stern.</param>
        public void Turret(double t, double zc, double size, int barrels, int direction, double barbette, double? baseY = null)
        {
            double xc = X(t), y0 = baseY ?? DeckY(t);
            if (barbette > 0) EllCyl(SurfaceKind.Camo, xc, zc, y0 - 0.3, y0 + barbette, size * 0.52, size * 0.52);
            double y = y0 + barbette, h = size * 0.42, xh = xc - direction * size * 0.12;
            Box(xh - size * 0.8, xh + size * 0.8, y, y + h, zc - size * 0.6, zc + size * 0.6, SurfaceKind.Camo, SurfaceKind.Camo, size * 0.12);
            double length = size * 1.9;
            for (int i = 0; i < barrels; i++)
            {
                double z = zc + (i - (barrels - 1) / 2.0) * size * 0.36;
                Tube(SurfaceKind.Dark, (xh + direction * size * 0.7, y + h * 0.5, z),
                    (xh + direction * (size * 0.7 + length), y + h * 0.5 + length * 0.06, z), size * 0.055);
            }
        }

        public void Funnel(double t, double baseHeight, double height, double rx, double rz, double rake)
        {
            double xc = X(t), y0 = DeckY(t) + baseHeight - 0.3, split = 0.86;
            EllCyl(SurfaceKind.Camo, xc, 0, y0, y0 + height * split, rx, rz, -rake * split, 0.93);
            EllCyl(SurfaceKind.Dark, xc - rake * split, 0, y0 + height * split, y0 + height, rx * 0.93, rz * 0.93, -rake * (1 - split), 0.98);
        }

        public void Mast(double t, double height)
        {
            double xc = X(t), y0 = DeckY(t);
            EllCyl(SurfaceKind.Dark, xc, 0, y0, y0 + height, 0.38, 0.38, topScale: 0.45, segs: 8);
            double span = height * 0.2, y = y0 + height * 0.78;
            Box(xc - 0.16, xc + 0.16, y, y + 0.32, -span, span, SurfaceKind.Dark, SurfaceKind.Dark);
        }

        public void Launcher(double t)
        {
            double xc = X(t), y0 = DeckY(t);
            EllCyl(SurfaceKind.Dark, xc, 0, y0, y0 + 0.9, 1.5, 1.5, segs: 12);
            Box(xc - 3.8, xc + 3.8, y0 + 0.9, y0 + 2.1, -1.7, 1.7, SurfaceKind.Camo, SurfaceKind.Camo, 0.15);
        }
    }
}
