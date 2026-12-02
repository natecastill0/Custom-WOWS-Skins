using System.Globalization;

namespace WorldOfSkins.Core;

/// <summary>Reads Wavefront OBJ geometry for the 3D preview.</summary>
public static class ObjLoader
{
    public const long MaxFileBytes = 256L * 1024 * 1024;

    public static ShipModel Load(string path, bool flipV = true)
    {
        var info = new FileInfo(path);
        if (!info.Exists) throw new FileNotFoundException("Model file not found.", path);
        if (info.Length > MaxFileBytes) throw new InvalidDataException("The model file is larger than 256 MB.");
        using var reader = new StreamReader(path);
        return Parse(reader, flipV);
    }

    public static ShipModel Parse(TextReader reader, bool flipV = true)
    {
        var positions = new List<float>();
        var uvs = new List<float>();
        var model = new ShipModel { HasAuthoredUvs = true };
        var part = model.Part(SurfaceKind.Camo);
        var lookup = new Dictionary<(int, int), int>();
        var corner = new List<int>(8);
        var inv = CultureInfo.InvariantCulture;

        string? line;
        while ((line = reader.ReadLine()) is not null)
        {
            var span = line.AsSpan().Trim();
            if (span.Length < 2 || span[0] == '#') continue;
            var tokens = line.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);
            switch (tokens[0])
            {
                case "v" when tokens.Length >= 4:
                    for (int i = 1; i <= 3; i++) positions.Add(float.Parse(tokens[i], NumberStyles.Float, inv));
                    break;
                case "vt" when tokens.Length >= 3:
                    uvs.Add(float.Parse(tokens[1], NumberStyles.Float, inv));
                    uvs.Add(float.Parse(tokens[2], NumberStyles.Float, inv));
                    break;
                case "f" when tokens.Length >= 4:
                    corner.Clear();
                    for (int i = 1; i < tokens.Length; i++)
                    {
                        var refs = tokens[i].Split('/');
                        int vi = Resolve(refs[0], positions.Count / 3);
                        int ti = refs.Length > 1 && refs[1].Length > 0 ? Resolve(refs[1], uvs.Count / 2) : -1;
                        if (vi < 0) throw new InvalidDataException("The model references a vertex that does not exist.");
                        if (!lookup.TryGetValue((vi, ti), out int index))
                        {
                            double u = ti >= 0 ? uvs[ti * 2] : 0, v = ti >= 0 ? uvs[ti * 2 + 1] : 0;
                            index = part.AddVertex(positions[vi * 3], positions[vi * 3 + 1], positions[vi * 3 + 2], u, flipV ? 1 - v : v);
                            lookup[(vi, ti)] = index;
                        }
                        corner.Add(index);
                    }
                    for (int i = 1; i + 1 < corner.Count; i++)
                    {
                        part.Indices.Add(corner[0]); part.Indices.Add(corner[i]); part.Indices.Add(corner[i + 1]);
                    }
                    break;
            }
        }
        if (part.Indices.Count == 0) throw new InvalidDataException("The model contains no faces.");
        model.ComputeBounds();
        return model;

        static int Resolve(string token, int count)
        {
            if (!int.TryParse(token, NumberStyles.Integer, CultureInfo.InvariantCulture, out int i)) return -1;
            int index = i > 0 ? i - 1 : count + i;
            return index >= 0 && index < count ? index : -1;
        }
    }
}
