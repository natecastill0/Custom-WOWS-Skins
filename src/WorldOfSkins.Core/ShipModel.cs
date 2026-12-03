namespace WorldOfSkins.Core;

/// <summary>Material slot of a mesh part.</summary>
public enum SurfaceKind { Camo, Deck, Antifoul, Dark, Textured }

/// <summary>Material of an imported model part. Textures are BGRA; a null texture means the factor is used alone.</summary>
public sealed class PartMaterial
{
    public string Name { get; init; } = "";

    /// <summary>
    /// Name of the base colour image inside the model file. An image without a name takes the name of the first
    /// material that shows it. Null without a base colour image.
    /// </summary>
    public string? BaseColorImage { get; init; }

    public PixelBuffer? BaseColor { get; set; }
    public PixelBuffer? Normal { get; set; }

    /// <summary>Roughness in green and metallic in blue, as in glTF.</summary>
    public PixelBuffer? MetallicRoughness { get; set; }

    /// <summary>Linear colour multiplier.</summary>
    public (float R, float G, float B) BaseColorFactor { get; init; } = (1, 1, 1);

    public float Metallic { get; init; } = 1;
    public float Roughness { get; init; } = 1;

    /// <summary>Alpha below this value is not drawn. Zero turns the test off.</summary>
    public float AlphaCutoff { get; init; }

    /// <summary>True for see-through materials such as glass.</summary>
    public bool Blend { get; init; }

    /// <summary>Identifies the texture a skin replaces: the base colour image, or the material name without one.</summary>
    public string TextureKey => BaseColorImage is { Length: > 0 } image ? image : Name;
}

/// <summary>Place of a part in a glTF file: the node that shows it, that node's mesh, and the primitive in the mesh.</summary>
public readonly record struct MeshSource(int Node, int Mesh, int Primitive);

/// <summary>Indexed triangle mesh with one UV set.</summary>
public sealed class MeshPart(SurfaceKind kind)
{
    public SurfaceKind Kind { get; } = kind;

    /// <summary>Name of the mesh in the model file. Empty for built-in hulls.</summary>
    public string Name { get; init; } = "";

    /// <summary>Names of the nodes from the root of the scene to the node that shows the mesh, separated by slashes.</summary>
    public string NodePath { get; init; } = "";

    /// <summary>Place of the part in the model file, for glTF files.</summary>
    public MeshSource? Source { get; init; }

    /// <summary>
    /// True to leave the part out of the preview. The geometry stays loaded. The armour model of a ship export
    /// starts hidden.
    /// </summary>
    public bool Hidden { get; set; }

    public int TriangleCount => Indices.Count / 3;
    public List<float> Positions { get; } = [];
    public List<float> Uvs { get; } = [];

    /// <summary>Authored normals, three floats per vertex, or empty to have them computed.</summary>
    public List<float> Normals { get; } = [];

    public PartMaterial? Material { get; init; }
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

    /// <summary>Distinct materials of the parts, in first-use order.</summary>
    public IReadOnlyList<PartMaterial> Materials => Parts.Select(p => p.Material).OfType<PartMaterial>().Distinct().ToList();

    public MeshPart Part(SurfaceKind kind)
    {
        var part = Parts.FirstOrDefault(p => p.Kind == kind);
        if (part is null) Parts.Add(part = new MeshPart(kind));
        return part;
    }

    public int TriangleCount => Parts.Sum(p => p.Indices.Count / 3);

    /// <summary>Triangles of the parts that are not hidden.</summary>
    public int VisibleTriangleCount => Parts.Where(p => !p.Hidden).Sum(p => p.Indices.Count / 3);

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
