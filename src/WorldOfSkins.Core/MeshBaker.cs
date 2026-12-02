using System.Numerics;

namespace WorldOfSkins.Core;

/// <summary>Converts a mesh part to a flat triangle list with smoothed normals.</summary>
public static class MeshBaker
{
    /// <summary>Floats per vertex: position (3), normal (3), texture coordinate (2).</summary>
    public const int Stride = 8;

    /// <summary>
    /// Returns three vertices per triangle. Normals are averaged across faces that share a position
    /// and meet at less than <paramref name="creaseDegrees"/>, so curved plating shades smoothly and edges stay sharp.
    /// </summary>
    public static float[] Bake(MeshPart part, double creaseDegrees = 50)
    {
        int triangles = part.Indices.Count / 3;
        var result = new float[triangles * 3 * Stride];
        if (triangles == 0) return result;

        Vector3 Position(int index) => new(part.Positions[index * 3], part.Positions[index * 3 + 1], part.Positions[index * 3 + 2]);

        if (part.Normals.Count == part.Positions.Count)
        {
            int w = 0;
            foreach (int index in part.Indices)
            {
                var p = Position(index);
                var n = new Vector3(part.Normals[index * 3], part.Normals[index * 3 + 1], part.Normals[index * 3 + 2]);
                float length = n.Length();
                n = length > 1e-12f ? n / length : Vector3.UnitY;
                result[w++] = p.X; result[w++] = p.Y; result[w++] = p.Z;
                result[w++] = n.X; result[w++] = n.Y; result[w++] = n.Z;
                result[w++] = part.Uvs[index * 2]; result[w++] = part.Uvs[index * 2 + 1];
            }
            return result;
        }

        var min = new Vector3(float.MaxValue);
        var max = new Vector3(float.MinValue);
        for (int i = 0; i < part.VertexCount; i++)
        {
            var p = Position(i);
            min = Vector3.Min(min, p);
            max = Vector3.Max(max, p);
        }
        float cell = Math.Max((max - min).Length() * 1e-5f, 1e-9f);
        (int, int, int) Key(Vector3 p) => ((int)MathF.Round(p.X / cell), (int)MathF.Round(p.Y / cell), (int)MathF.Round(p.Z / cell));

        var weighted = new Vector3[triangles];
        var unit = new Vector3[triangles];
        var facesAt = new Dictionary<(int, int, int), List<int>>();
        for (int f = 0; f < triangles; f++)
        {
            Vector3 a = Position(part.Indices[f * 3]), b = Position(part.Indices[f * 3 + 1]), c = Position(part.Indices[f * 3 + 2]);
            var n = Vector3.Cross(b - a, c - a);
            weighted[f] = n;
            float length = n.Length();
            unit[f] = length > 1e-20f ? n / length : Vector3.Zero;
            for (int k = 0; k < 3; k++)
            {
                var key = Key(Position(part.Indices[f * 3 + k]));
                if (!facesAt.TryGetValue(key, out var list)) facesAt[key] = list = new List<int>(6);
                if (list.Count == 0 || list[^1] != f) list.Add(f);
            }
        }

        float limit = MathF.Cos((float)(creaseDegrees * Math.PI / 180));
        int o = 0;
        for (int f = 0; f < triangles; f++)
        {
            for (int k = 0; k < 3; k++)
            {
                int index = part.Indices[f * 3 + k];
                var p = Position(index);
                var sum = Vector3.Zero;
                foreach (int g in facesAt[Key(p)])
                {
                    if (g == f || Vector3.Dot(unit[f], unit[g]) >= limit) sum += weighted[g];
                }
                float length = sum.Length();
                var n = length > 1e-20f ? sum / length : unit[f] == Vector3.Zero ? Vector3.UnitY : unit[f];
                result[o++] = p.X; result[o++] = p.Y; result[o++] = p.Z;
                result[o++] = n.X; result[o++] = n.Y; result[o++] = n.Z;
                result[o++] = part.Uvs[index * 2]; result[o++] = part.Uvs[index * 2 + 1];
            }
        }
        return result;
    }
}
