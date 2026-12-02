namespace WorldOfSkins.Core;

/// <summary>Area of a texture that a stamp may cover.</summary>
public sealed class ClipMask(int width, int height, bool[] inside)
{
    public int Width { get; } = width;
    public int Height { get; } = height;

    /// <summary>Share of the area around a texture position that lies inside, 0 to 1. Coordinates run 0 to 1.</summary>
    public double Coverage(double u, double v)
    {
        double fx = u * Width - 0.5, fy = v * Height - 0.5;
        int x0 = (int)Math.Floor(fx), y0 = (int)Math.Floor(fy);
        double tx = fx - x0, ty = fy - y0;
        return (At(x0, y0) * (1 - tx) + At(x0 + 1, y0) * tx) * (1 - ty) + (At(x0, y0 + 1) * (1 - tx) + At(x0 + 1, y0 + 1) * tx) * ty;
    }

    private double At(int x, int y) =>
        inside[Math.Clamp(y, 0, Height - 1) * Width + Math.Clamp(x, 0, Width - 1)] ? 1 : 0;
}

/// <summary>
/// Map of the UV islands of a model: the pieces of the texture that belong to one connected part of the ship.
/// Triangles that share a corner (same position and texture coordinate), or that overlap in the texture, form one
/// island.
/// </summary>
public sealed class IslandMap
{
    private readonly int[] _ids;

    private IslandMap(int size, int[] ids, int count)
    {
        Size = size;
        _ids = ids;
        Count = count;
    }

    /// <summary>Width and height of the map in cells.</summary>
    public int Size { get; }

    /// <summary>Number of islands.</summary>
    public int Count { get; }

    /// <summary>Island number at a cell, starting at 1, or 0 where no triangle uses the texture.</summary>
    public int IdAt(int x, int y) => _ids[y * Size + x];

    /// <summary>Builds the map from the parts that show the texture.</summary>
    public static IslandMap Build(ShipModel model, Func<MeshPart, bool> shows, int size = 1024, CancellationToken ct = default)
    {
        size = Math.Clamp(size, 16, 4096);
        var parent = new List<int>();
        var vertexAt = new Dictionary<(int, int, int, int, int), int>();

        int Find(int i)
        {
            while (parent[i] != i) { parent[i] = parent[parent[i]]; i = parent[i]; }
            return i;
        }

        void Union(int a, int b)
        {
            a = Find(a); b = Find(b);
            if (a != b) parent[Math.Max(a, b)] = Math.Min(a, b);
        }

        int Vertex(MeshPart part, int index, float u, float v)
        {
            // Position is part of the key, so islands that only touch in the texture stay apart.
            const float grid = 4096f;
            var key = ((int)MathF.Round(part.Positions[index * 3] * grid), (int)MathF.Round(part.Positions[index * 3 + 1] * grid),
                (int)MathF.Round(part.Positions[index * 3 + 2] * grid), (int)MathF.Round(u * 16384f), (int)MathF.Round(v * 16384f));
            if (!vertexAt.TryGetValue(key, out int id))
            {
                id = parent.Count;
                parent.Add(id);
                vertexAt[key] = id;
            }
            return id;
        }

        // Pass 1: join the corners of every triangle.
        var triangles = new List<(float U0, float V0, float U1, float V1, float U2, float V2, int Vertex)>();
        foreach (var part in model.Parts)
        {
            if (!shows(part) || part.Uvs.Count < part.VertexCount * 2) continue;
            for (int i = 0; i + 2 < part.Indices.Count; i += 3)
            {
                int a = part.Indices[i], b = part.Indices[i + 1], c = part.Indices[i + 2];
                float u0 = part.Uvs[a * 2], v0 = part.Uvs[a * 2 + 1], u1 = part.Uvs[b * 2], v1 = part.Uvs[b * 2 + 1];
                float u2 = part.Uvs[c * 2], v2 = part.Uvs[c * 2 + 1];
                if (!float.IsFinite(u0 + v0 + u1 + v1 + u2 + v2)) continue;
                // Repeating coordinates are moved into the first tile.
                float shiftU = MathF.Floor((u0 + u1 + u2) / 3), shiftV = MathF.Floor((v0 + v1 + v2) / 3);
                u0 -= shiftU; u1 -= shiftU; u2 -= shiftU; v0 -= shiftV; v1 -= shiftV; v2 -= shiftV;
                int first = Vertex(part, a, u0, v0);
                Union(first, Vertex(part, b, u1, v1));
                Union(first, Vertex(part, c, u2, v2));
                triangles.Add((u0, v0, u1, v1, u2, v2, first));
            }
        }

        // Pass 2: draw the triangles. Two islands that cover the same cell centre share texels, so they are joined.
        // Pass 3: draw again with three quarters of a cell of slack, into free cells only, to close seams and to
        // reach just past the border of each island.
        var owner = new int[size * size];
        Array.Fill(owner, -1);
        for (int pass = 0; pass < 2; pass++)
        {
            double slack = pass == 0 ? 0 : 0.75;
            foreach (var t in triangles)
            {
                ct.ThrowIfCancellationRequested();
                double x0 = t.U0 * size, y0 = t.V0 * size, x1 = t.U1 * size, y1 = t.V1 * size, x2 = t.U2 * size, y2 = t.V2 * size;
                int left = Math.Max(0, (int)Math.Floor(Math.Min(x0, Math.Min(x1, x2)) - 1));
                int right = Math.Min(size - 1, (int)Math.Ceiling(Math.Max(x0, Math.Max(x1, x2)) + 1));
                int top = Math.Max(0, (int)Math.Floor(Math.Min(y0, Math.Min(y1, y2)) - 1));
                int bottom = Math.Min(size - 1, (int)Math.Ceiling(Math.Max(y0, Math.Max(y1, y2)) + 1));
                double area = (x1 - x0) * (y2 - y0) - (x2 - x0) * (y1 - y0);
                double sign = area < 0 ? -1 : 1;
                double l0 = Math.Sqrt((x1 - x0) * (x1 - x0) + (y1 - y0) * (y1 - y0)) * slack;
                double l1 = Math.Sqrt((x2 - x1) * (x2 - x1) + (y2 - y1) * (y2 - y1)) * slack;
                double l2 = Math.Sqrt((x0 - x2) * (x0 - x2) + (y0 - y2) * (y0 - y2)) * slack;
                for (int y = top; y <= bottom; y++)
                {
                    for (int x = left; x <= right; x++)
                    {
                        int cell = y * size + x;
                        if (pass == 1 && owner[cell] >= 0) continue;
                        double px = x + 0.5, py = y + 0.5;
                        // Signed distance to each edge, times the length of the edge.
                        double e0 = ((x1 - x0) * (py - y0) - (y1 - y0) * (px - x0)) * sign;
                        double e1 = ((x2 - x1) * (py - y1) - (y2 - y1) * (px - x1)) * sign;
                        double e2 = ((x0 - x2) * (py - y2) - (y0 - y2) * (px - x2)) * sign;
                        if (e0 < -l0 || e1 < -l1 || e2 < -l2) continue;
                        if (owner[cell] >= 0) Union(owner[cell], t.Vertex);
                        else owner[cell] = t.Vertex;
                    }
                }
            }
        }

        var number = new Dictionary<int, int>();
        var ids = new int[owner.Length];
        for (int i = 0; i < owner.Length; i++)
        {
            if (owner[i] < 0) continue;
            int root = Find(owner[i]);
            if (!number.TryGetValue(root, out int id)) number[root] = id = number.Count + 1;
            ids[i] = id;
        }
        return new IslandMap(size, ids, number.Count);
    }

    /// <summary>
    /// Returns the island under a texture position, or the nearest one within two percent of the texture size.
    /// Returns null where no island is near.
    /// </summary>
    public ClipMask? Around(double u, double v)
    {
        int cx = Math.Clamp((int)(u * Size), 0, Size - 1), cy = Math.Clamp((int)(v * Size), 0, Size - 1);
        int id = _ids[cy * Size + cx];
        if (id == 0)
        {
            int reach = Math.Max(2, Size / 50), best = int.MaxValue;
            for (int y = Math.Max(0, cy - reach); y <= Math.Min(Size - 1, cy + reach); y++)
            {
                for (int x = Math.Max(0, cx - reach); x <= Math.Min(Size - 1, cx + reach); x++)
                {
                    int d = (x - cx) * (x - cx) + (y - cy) * (y - cy);
                    if (_ids[y * Size + x] != 0 && d < best) { best = d; id = _ids[y * Size + x]; }
                }
            }
        }
        if (id == 0) return null;
        var inside = new bool[_ids.Length];
        for (int i = 0; i < inside.Length; i++) inside[i] = _ids[i] == id;
        return new ClipMask(Size, Size, inside);
    }
}
