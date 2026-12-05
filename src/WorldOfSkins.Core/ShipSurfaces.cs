using System.Numerics;

namespace WorldOfSkins.Core;

/// <summary>The part of a ship that a piece of a texture is drawn on.</summary>
public enum ShipSurface : byte
{
    /// <summary>Not known: no model is loaded, or the area was found by its colour alone.</summary>
    None,

    /// <summary>The plating of the hull above the waterline.</summary>
    HullSides,

    /// <summary>Everything of the ship below the waterline.</summary>
    Underwater,

    /// <summary>Faces that point up: decks, platforms, and roofs.</summary>
    Decks,

    /// <summary>The other faces of the ship: walls of the superstructure, masts, funnels.</summary>
    Structures,

    /// <summary>Guns, radars, and other mounted parts, in a ship export that groups them.</summary>
    Equipment,
}

/// <summary>
/// Map of a texture that says, for each cell, which part of the ship draws it. It is worked out from the geometry
/// of the model: the hull plating is followed from below the waterline upward, across the edges its triangles
/// share, and ends where faces point up. The cells beside a piece of the texture take its surface, a few cells
/// deep. Texture space that the model does not use has no surface.
/// </summary>
public sealed class SurfaceMap
{
    /// <summary>Order in which the surfaces are listed.</summary>
    public static IReadOnlyList<ShipSurface> Order { get; } =
        [ShipSurface.HullSides, ShipSurface.Structures, ShipSurface.Decks, ShipSurface.Equipment, ShipSurface.Underwater];

    /// <summary>Upward share of a normal from which a face counts as a deck: about 32 degrees from level.</summary>
    private const float DeckNormal = 0.85f;

    /// <summary>Share of the plating below the waterline that a connected piece needs to count as the hull.</summary>
    private const double HullShare = 0.005;

    private const byte Filled = 0x80;
    private static readonly System.Runtime.CompilerServices.ConditionalWeakTable<ShipModel, Lazy<(List<MeshPart>, Dictionary<MeshPart, byte[]>, float)?>> Sorted = new();
    private readonly byte[] _cells;
    private readonly int[] _used;
    private readonly int _usedCells;

    private SurfaceMap(int size, byte[] cells, int[] used)
    {
        Size = size;
        _cells = cells;
        _used = used;
        _usedCells = used.Sum();
    }

    /// <summary>Width and height of the map in cells.</summary>
    public int Size { get; }

    /// <summary>Surface at a cell. <see cref="ShipSurface.None"/> where the model does not use the texture.</summary>
    public ShipSurface At(int x, int y) => (ShipSurface)(_cells[y * Size + x] & ~Filled);

    /// <summary>True when a triangle of the model uses the cell. False for a cell that took the surface of a neighbour.</summary>
    public bool Used(int x, int y) => _cells[y * Size + x] is not 0 and < Filled;

    /// <summary>Surface at a texture position, in fractions of the width and height.</summary>
    public ShipSurface AtUv(double u, double v) =>
        At(Math.Clamp((int)(u * Size), 0, Size - 1), Math.Clamp((int)(v * Size), 0, Size - 1));

    /// <summary>Share of the cells in use that a surface covers, 0 to 1.</summary>
    public double Share(ShipSurface surface) => _usedCells == 0 ? 0 : _used[(int)surface] / (double)_usedCells;

    /// <summary>The surfaces the texture shows, in the order of <see cref="Order"/>.</summary>
    public IReadOnlyList<ShipSurface> Surfaces => Order.Where(surface => _used[(int)surface] > 0).ToList();

    /// <summary>Name of a surface as lists show it.</summary>
    public static string Name(ShipSurface surface) => surface switch
    {
        ShipSurface.HullSides => "Hull sides",
        ShipSurface.Underwater => "Underwater hull",
        ShipSurface.Decks => "Decks",
        ShipSurface.Structures => "Superstructure",
        ShipSurface.Equipment => "Guns and equipment",
        _ => "Other",
    };

    /// <summary>
    /// Height of the waterline of a model. Built-in hulls and ship exports float at zero. Another model sits with a
    /// fifth of its height below the water.
    /// </summary>
    public static float Waterline(float minY, float maxY) => minY < 0 && maxY > 0 ? 0f : minY + (maxY - minY) * 0.2f;

    private static bool Solid(MeshPart part) =>
        part.Material is not { Blend: true } && part.Indices.Count >= 3 && part.Positions.Count >= 9;

    private static bool InHullGroup(MeshPart part) =>
        ("/" + part.NodePath + "/").Contains("/Hull/", StringComparison.OrdinalIgnoreCase);

    /// <summary>The solid parts of a model with the kind of each triangle, and the height of the waterline.</summary>
    private static (List<MeshPart> Solid, Dictionary<MeshPart, byte[]> Kinds, float Waterline)? Sort(ShipModel model, CancellationToken ct)
    {
        // A skin has several textures on one model: the triangles are sorted once for all of them.
        var sorted = Sorted.GetValue(model, _ => new Lazy<(List<MeshPart>, Dictionary<MeshPart, byte[]>, float)?>(() => SortParts(model)));
        ct.ThrowIfCancellationRequested();
        return sorted.Value;
    }

    private static (List<MeshPart> Solid, Dictionary<MeshPart, byte[]> Kinds, float Waterline)? SortParts(ShipModel model)
    {
        var ct = CancellationToken.None;
        var solid = model.Parts.Where(Solid).ToList();
        if (solid.Count == 0) return null;

        // A ship export sorts its parts into groups, the hull sections under "Hull". In a model without that
        // group every part belongs to the ship itself.
        bool grouped = solid.Any(InHullGroup);
        bool Structure(MeshPart part) => !grouped || InHullGroup(part);

        var min = new Vector3(float.MaxValue);
        var max = new Vector3(float.MinValue);
        foreach (var part in solid)
        {
            for (int i = 0; i + 2 < part.Positions.Count; i += 3)
            {
                var p = new Vector3(part.Positions[i], part.Positions[i + 1], part.Positions[i + 2]);
                if (!float.IsFinite(p.X + p.Y + p.Z)) continue;
                min = Vector3.Min(min, p);
                max = Vector3.Max(max, p);
            }
        }
        if (min.X > max.X) return null;
        float waterline = Waterline(min.Y, max.Y);
        return (solid, HullKinds(solid.Where(Structure).ToList(), min, max, waterline, ct), waterline);
    }

    /// <summary>
    /// Sorts the triangles of a model by the part of the ship they belong to. Returns one entry per triangle for
    /// each part that is not see-through. A triangle with its middle below the waterline is underwater.
    /// </summary>
    public static IReadOnlyDictionary<MeshPart, ShipSurface[]> Classify(ShipModel model, CancellationToken ct = default)
    {
        var result = new Dictionary<MeshPart, ShipSurface[]>();
        if (Sort(model, ct) is not var (solid, kinds, waterline)) return result;
        foreach (var part in solid)
        {
            var surfaces = new ShipSurface[part.Indices.Count / 3];
            byte[]? ofPart = kinds.GetValueOrDefault(part);
            for (int t = 0; t < surfaces.Length; t++)
            {
                if (ofPart is null)
                {
                    surfaces[t] = ShipSurface.Equipment;
                    continue;
                }
                int a = part.Indices[t * 3], b = part.Indices[t * 3 + 1], c = part.Indices[t * 3 + 2];
                float middle = (part.Positions[a * 3 + 1] + part.Positions[b * 3 + 1] + part.Positions[c * 3 + 1]) / 3;
                surfaces[t] = middle < waterline ? ShipSurface.Underwater : (ShipSurface)ofPart[t];
            }
            result[part] = surfaces;
        }
        return result;
    }

    /// <summary>
    /// Builds the map for the parts that show one texture. Returns null when none of them has triangles in the
    /// texture.
    /// </summary>
    /// <param name="shows">True for the parts that show the texture.</param>
    public static SurfaceMap? Build(ShipModel model, Func<MeshPart, bool> shows, int size = 2048, CancellationToken ct = default)
    {
        size = Math.Clamp(size, 16, 4096);
        if (Sort(model, ct) is not var (solid, kinds, waterline)) return null;

        // The triangles of the texture, with the height of each corner for the split at the waterline.
        var triangles = new List<(float U0, float V0, float U1, float V1, float U2, float V2, float Y0, float Y1, float Y2, float Area, byte Surface)>();
        foreach (var part in solid)
        {
            if (!shows(part) || part.Uvs.Count < part.VertexCount * 2) continue;
            byte[]? ofPart = kinds.GetValueOrDefault(part);
            for (int t = 0; t * 3 + 2 < part.Indices.Count; t++)
            {
                int a = part.Indices[t * 3], b = part.Indices[t * 3 + 1], c = part.Indices[t * 3 + 2];
                float u0 = part.Uvs[a * 2], v0 = part.Uvs[a * 2 + 1], u1 = part.Uvs[b * 2], v1 = part.Uvs[b * 2 + 1];
                float u2 = part.Uvs[c * 2], v2 = part.Uvs[c * 2 + 1];
                float y0 = part.Positions[a * 3 + 1], y1 = part.Positions[b * 3 + 1], y2 = part.Positions[c * 3 + 1];
                if (!float.IsFinite(u0 + v0 + u1 + v1 + u2 + v2 + y0 + y1 + y2)) continue;
                // Repeating coordinates are moved into the first tile.
                float shiftU = MathF.Floor((u0 + u1 + u2) / 3), shiftV = MathF.Floor((v0 + v1 + v2) / 3);
                u0 -= shiftU; u1 -= shiftU; u2 -= shiftU; v0 -= shiftV; v1 -= shiftV; v2 -= shiftV;
                float area = (u1 - u0) * (v2 - v0) - (u2 - u0) * (v1 - v0);
                if (area == 0) continue;
                // A part outside the hull group is equipment, below the waterline too.
                byte surface = ofPart is null ? (byte)ShipSurface.Equipment : ofPart[t];
                triangles.Add((u0, v0, u1, v1, u2, v2, y0, y1, y2, area, surface));
            }
        }
        if (triangles.Count == 0) return null;

        // Where triangles share texels, the largest one in the texture decides.
        triangles.Sort((left, right) => MathF.Abs(right.Area).CompareTo(MathF.Abs(left.Area)));
        var cells = new byte[size * size];
        var used = new int[Order.Count + 1];
        foreach (var t in triangles)
        {
            ct.ThrowIfCancellationRequested();
            double x0 = t.U0 * size, y0 = t.V0 * size, x1 = t.U1 * size, y1 = t.V1 * size, x2 = t.U2 * size, y2 = t.V2 * size;
            int left = Math.Max(0, (int)Math.Floor(Math.Min(x0, Math.Min(x1, x2))));
            int right = Math.Min(size - 1, (int)Math.Ceiling(Math.Max(x0, Math.Max(x1, x2))));
            int top = Math.Max(0, (int)Math.Floor(Math.Min(y0, Math.Min(y1, y2))));
            int bottom = Math.Min(size - 1, (int)Math.Ceiling(Math.Max(y0, Math.Max(y1, y2))));
            double area = (x1 - x0) * (y2 - y0) - (x2 - x0) * (y1 - y0);
            if (area == 0) continue;
            bool split = t.Surface != (byte)ShipSurface.Equipment;
            // A triangle smaller than a cell still marks the cell under its middle.
            bool small = right - left <= 1 && bottom - top <= 1;
            for (int y = top; y <= bottom; y++)
            {
                for (int x = left; x <= right; x++)
                {
                    int cell = y * size + x;
                    if (cells[cell] != 0) continue;
                    double px = x + 0.5, py = y + 0.5;
                    double w0 = ((x1 - px) * (y2 - py) - (x2 - px) * (y1 - py)) / area;
                    double w1 = ((x2 - px) * (y0 - py) - (x0 - px) * (y2 - py)) / area;
                    double w2 = 1 - w0 - w1;
                    if (w0 < 0 || w1 < 0 || w2 < 0)
                    {
                        if (!small || x != (int)((x0 + x1 + x2) / 3) || y != (int)((y0 + y1 + y2) / 3)) continue;
                        w0 = w1 = w2 = 1 / 3.0;
                    }
                    byte surface = split && w0 * t.Y0 + w1 * t.Y1 + w2 * t.Y2 < waterline ? (byte)ShipSurface.Underwater : t.Surface;
                    cells[cell] = surface;
                    used[surface]++;
                }
            }
        }
        if (used.Sum() == 0) return null;

        Spread(cells, size, ct);
        return new SurfaceMap(size, cells, used);
    }

    /// <summary>
    /// Sorts the triangles of the ship itself into hull plating, decks, and the rest. Returns one entry per
    /// triangle for each part.
    /// </summary>
    private static Dictionary<MeshPart, byte[]> HullKinds(List<MeshPart> parts, Vector3 min, Vector3 max, float waterline, CancellationToken ct)
    {
        var result = new Dictionary<MeshPart, byte[]>();
        float extent = Math.Max(1e-6f, Math.Max(max.X - min.X, Math.Max(max.Y - min.Y, max.Z - min.Z)));
        // Corners at the same place are one corner, whatever their texture coordinates and normals are.
        float weld = 1e5f / extent;
        var corners = new Dictionary<(int, int, int), int>();
        var edges = new Dictionary<long, int>();
        var parent = new List<int>();
        var below = new List<double>();
        var slots = new List<(byte[] Kinds, int Triangle, int Node)>();

        int Find(int i)
        {
            while (parent[i] != i) { parent[i] = parent[parent[i]]; i = parent[i]; }
            return i;
        }

        foreach (var part in parts)
        {
            ct.ThrowIfCancellationRequested();
            int count = part.Indices.Count / 3;
            var kinds = new byte[count];
            result[part] = kinds;
            bool normals = part.Normals.Count == part.Positions.Count;
            var ids = new int[part.VertexCount];
            Array.Fill(ids, -1);

            Vector3 Position(int index) => new(part.Positions[index * 3], part.Positions[index * 3 + 1], part.Positions[index * 3 + 2]);

            int Corner(int index, Vector3 p)
            {
                if (ids[index] >= 0) return ids[index];
                var key = ((int)MathF.Round((p.X - min.X) * weld), (int)MathF.Round((p.Y - min.Y) * weld), (int)MathF.Round((p.Z - min.Z) * weld));
                if (!corners.TryGetValue(key, out int id)) corners[key] = id = corners.Count;
                return ids[index] = id;
            }

            for (int t = 0; t < count; t++)
            {
                kinds[t] = (byte)ShipSurface.Structures;
                int a = part.Indices[t * 3], b = part.Indices[t * 3 + 1], c = part.Indices[t * 3 + 2];
                Vector3 p0 = Position(a), p1 = Position(b), p2 = Position(c);
                if (!float.IsFinite(p0.X + p0.Y + p0.Z + p1.X + p1.Y + p1.Z + p2.X + p2.Y + p2.Z)) continue;
                var normal = Vector3.Cross(p1 - p0, p2 - p0);
                float doubleArea = normal.Length();
                if (doubleArea <= 0) continue;
                normal /= doubleArea;
                if (normals)
                {
                    // The normals of the file say which side is the outside, whatever the order of the corners is.
                    var stated = new Vector3(part.Normals[a * 3] + part.Normals[b * 3] + part.Normals[c * 3],
                        part.Normals[a * 3 + 1] + part.Normals[b * 3 + 1] + part.Normals[c * 3 + 1],
                        part.Normals[a * 3 + 2] + part.Normals[b * 3 + 2] + part.Normals[c * 3 + 2]);
                    if (Vector3.Dot(stated, normal) < 0) normal = -normal;
                }
                float lowest = Math.Min(p0.Y, Math.Min(p1.Y, p2.Y));
                if (normal.Y >= DeckNormal && lowest >= waterline)
                {
                    kinds[t] = (byte)ShipSurface.Decks;
                    continue;
                }

                // The plating is followed across shared edges, through every face that is not a deck.
                int node = parent.Count;
                parent.Add(node);
                int under = (p0.Y < waterline ? 1 : 0) + (p1.Y < waterline ? 1 : 0) + (p2.Y < waterline ? 1 : 0);
                below.Add(doubleArea * under / 6.0);
                slots.Add((kinds, t, node));
                int c0 = Corner(a, p0), c1 = Corner(b, p1), c2 = Corner(c, p2);
                foreach (var (from, to) in new[] { (c0, c1), (c1, c2), (c2, c0) })
                {
                    if (from == to) continue;
                    long key = ((long)Math.Min(from, to) << 32) | (uint)Math.Max(from, to);
                    if (edges.TryGetValue(key, out int other))
                    {
                        int x = Find(other), y = Find(node);
                        if (x != y) parent[Math.Max(x, y)] = Math.Min(x, y);
                    }
                    else
                    {
                        edges[key] = node;
                    }
                }
            }
        }

        var belowOf = new Dictionary<int, double>();
        double total = 0;
        for (int i = 0; i < parent.Count; i++)
        {
            if (below[i] <= 0) continue;
            int root = Find(i);
            belowOf[root] = belowOf.GetValueOrDefault(root) + below[i];
            total += below[i];
        }
        if (total <= 0) return result;
        foreach (var (kinds, triangle, node) in slots)
        {
            if (belowOf.GetValueOrDefault(Find(node)) >= total * HullShare) kinds[triangle] = (byte)ShipSurface.HullSides;
        }
        return result;
    }

    /// <summary>
    /// Gives the cells around the cells in use the surface of the nearest one, a few cells deep: the reduced
    /// sizes of a texture mix in the pixels beside each piece.
    /// </summary>
    private static void Spread(byte[] cells, int size, CancellationToken ct)
    {
        var queue = new int[cells.Length];
        int head = 0, tail = 0;
        for (int i = 0; i < cells.Length; i++)
        {
            if (cells[i] != 0) queue[tail++] = i;
        }
        for (int ring = Math.Max(2, size / 128); ring > 0 && head < tail; ring--)
        {
            ct.ThrowIfCancellationRequested();
            for (int end = tail; head < end; head++)
            {
                int cell = queue[head], x = cell % size, y = cell / size;
                byte surface = (byte)(cells[cell] | Filled);
                if (x > 0 && cells[cell - 1] == 0) { cells[cell - 1] = surface; queue[tail++] = cell - 1; }
                if (x < size - 1 && cells[cell + 1] == 0) { cells[cell + 1] = surface; queue[tail++] = cell + 1; }
                if (y > 0 && cells[cell - size] == 0) { cells[cell - size] = surface; queue[tail++] = cell - size; }
                if (y < size - 1 && cells[cell + size] == 0) { cells[cell + size] = surface; queue[tail++] = cell + size; }
            }
        }
    }
}
