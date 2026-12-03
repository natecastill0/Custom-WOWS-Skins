using System.Numerics;
using System.Runtime.InteropServices;

namespace WorldOfSkins.Core;

/// <summary>Finds the point of a model's texture under a ray, for placing a stamp on the 3D preview.</summary>
public static class ModelPicker
{
    /// <summary>Returns the index of the nearest part that is not hidden under a ray, or -1 when the ray misses the model.</summary>
    public static int PickPart(ShipModel model, Vector3 origin, Vector3 direction)
    {
        if (direction.LengthSquared() < 1e-20f) return -1;
        float nearest = float.MaxValue;
        int hit = -1;
        for (int index = 0; index < model.Parts.Count; index++)
        {
            var part = model.Parts[index];
            if (part.Hidden) continue;
            var positions = CollectionsMarshal.AsSpan(part.Positions);
            var indices = CollectionsMarshal.AsSpan(part.Indices);
            for (int i = 0; i + 2 < indices.Length; i += 3)
            {
                int a = indices[i] * 3, b = indices[i + 1] * 3, c = indices[i + 2] * 3;
                if (a < 0 || b < 0 || c < 0 || a + 2 >= positions.Length || b + 2 >= positions.Length || c + 2 >= positions.Length) continue;
                var p0 = new Vector3(positions[a], positions[a + 1], positions[a + 2]);
                var edge1 = new Vector3(positions[b], positions[b + 1], positions[b + 2]) - p0;
                var edge2 = new Vector3(positions[c], positions[c + 1], positions[c + 2]) - p0;
                var p = Vector3.Cross(direction, edge2);
                float det = Vector3.Dot(edge1, p);
                if (MathF.Abs(det) < 1e-12f) continue;
                float inv = 1f / det;
                var s = origin - p0;
                float u = Vector3.Dot(s, p) * inv;
                if (u < 0f || u > 1f) continue;
                var q = Vector3.Cross(s, edge1);
                float v = Vector3.Dot(direction, q) * inv;
                if (v < 0f || u + v > 1f) continue;
                float t = Vector3.Dot(edge2, q) * inv;
                if (t <= 1e-6f || t >= nearest) continue;
                nearest = t;
                hit = index;
            }
        }
        return hit;
    }

    /// <summary>
    /// Returns the texture coordinate of the nearest surface the ray meets, as fractions of the texture width and
    /// height, or null when the ray misses the model or the nearest surface does not show the texture.
    /// </summary>
    /// <param name="shows">True for the parts that show the texture being edited.</param>
    /// <param name="hides">True for the parts that can cover others. See-through parts return false.</param>
    /// <param name="origin">Start of the ray in model coordinates.</param>
    /// <param name="direction">Direction of the ray in model coordinates. Any length.</param>
    public static (double U, double V)? Pick(ShipModel model, Func<MeshPart, bool> shows, Func<MeshPart, bool> hides,
        Vector3 origin, Vector3 direction)
    {
        if (direction.LengthSquared() < 1e-20f) return null;
        float nearest = float.MaxValue;
        (double U, double V)? hit = null;
        foreach (var part in model.Parts)
        {
            if (part.Hidden) continue;
            bool shown = shows(part) && part.Uvs.Count >= part.VertexCount * 2;
            if (!shown && !hides(part)) continue;
            var positions = CollectionsMarshal.AsSpan(part.Positions);
            var uvs = CollectionsMarshal.AsSpan(part.Uvs);
            var indices = CollectionsMarshal.AsSpan(part.Indices);
            for (int i = 0; i + 2 < indices.Length; i += 3)
            {
                int a = indices[i] * 3, b = indices[i + 1] * 3, c = indices[i + 2] * 3;
                if (a < 0 || b < 0 || c < 0 || a + 2 >= positions.Length || b + 2 >= positions.Length || c + 2 >= positions.Length) continue;
                var p0 = new Vector3(positions[a], positions[a + 1], positions[a + 2]);
                var edge1 = new Vector3(positions[b], positions[b + 1], positions[b + 2]) - p0;
                var edge2 = new Vector3(positions[c], positions[c + 1], positions[c + 2]) - p0;

                // Möller–Trumbore, both faces of the triangle.
                var p = Vector3.Cross(direction, edge2);
                float det = Vector3.Dot(edge1, p);
                if (MathF.Abs(det) < 1e-12f) continue;
                float inv = 1f / det;
                var s = origin - p0;
                float u = Vector3.Dot(s, p) * inv;
                if (u < 0f || u > 1f) continue;
                var q = Vector3.Cross(s, edge1);
                float v = Vector3.Dot(direction, q) * inv;
                if (v < 0f || u + v > 1f) continue;
                float t = Vector3.Dot(edge2, q) * inv;
                if (t <= 1e-6f || t >= nearest) continue;

                nearest = t;
                if (!shown)
                {
                    hit = null;
                    continue;
                }
                int ua = indices[i] * 2, ub = indices[i + 1] * 2, uc = indices[i + 2] * 2;
                double w = 1.0 - u - v;
                double tu = uvs[ua] * w + uvs[ub] * u + uvs[uc] * v;
                double tv = uvs[ua + 1] * w + uvs[ub + 1] * u + uvs[uc + 1] * v;
                if (!double.IsFinite(tu) || !double.IsFinite(tv))
                {
                    hit = null;
                    continue;
                }
                // Repeating coordinates are moved into the first tile.
                hit = (tu - Math.Floor(tu), tv - Math.Floor(tv));
            }
        }
        return hit;
    }
}
