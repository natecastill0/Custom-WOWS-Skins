namespace WorldOfSkins.Core;

/// <summary>Material slot of a mesh part.</summary>
public enum SurfaceKind { Camo, Deck, Antifoul, Dark }

/// <summary>Indexed triangle mesh with one UV set.</summary>
public sealed class MeshPart(SurfaceKind kind)
{
    public SurfaceKind Kind { get; } = kind;
    public List<float> Positions { get; } = [];
    public List<float> Uvs { get; } = [];
    public List<int> Indices { get; } = [];

    public int VertexCount => Positions.Count / 3;

    public int AddVertex(double x, double y, double z, double u, double v)
    {
        Positions.Add((float)x); Positions.Add((float)y); Positions.Add((float)z);
        Uvs.Add((float)u); Uvs.Add((float)v);
        return VertexCount - 1;
    }
}

/// <summary>Preview model. X runs stern to bow, Y is up, Z is starboard.</summary>
public sealed class ShipModel
{
    public List<MeshPart> Parts { get; } = [];
    public (float X, float Y, float Z) Min { get; private set; }
    public (float X, float Y, float Z) Max { get; private set; }

    /// <summary>True when the model has its own UV layout rather than the built-in side projection.</summary>
    public bool HasAuthoredUvs { get; init; }

    public MeshPart Part(SurfaceKind kind)
    {
        var part = Parts.FirstOrDefault(p => p.Kind == kind);
        if (part is null) Parts.Add(part = new MeshPart(kind));
        return part;
    }

    public int TriangleCount => Parts.Sum(p => p.Indices.Count / 3);

    public void ComputeBounds()
    {
        float minX = float.MaxValue, minY = float.MaxValue, minZ = float.MaxValue;
        float maxX = float.MinValue, maxY = float.MinValue, maxZ = float.MinValue;
        foreach (var part in Parts)
        {
            for (int i = 0; i < part.Positions.Count; i += 3)
            {
                minX = Math.Min(minX, part.Positions[i]); maxX = Math.Max(maxX, part.Positions[i]);
                minY = Math.Min(minY, part.Positions[i + 1]); maxY = Math.Max(maxY, part.Positions[i + 1]);
                minZ = Math.Min(minZ, part.Positions[i + 2]); maxZ = Math.Max(maxZ, part.Positions[i + 2]);
            }
        }
        if (minX > maxX) { Min = (0, 0, 0); Max = (1, 1, 1); return; }
        Min = (minX, minY, minZ); Max = (maxX, maxY, maxZ);
    }
}
