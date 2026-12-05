using System.Numerics;
using System.Text;
using System.Text.Json;

namespace WorldOfSkins.Core;

/// <summary>A material of a model of the game: the name the render set gives it and its <c>.mfm</c> file.</summary>
public sealed record ModMaterial(string Identifier, string Mfm)
{
    public string FileName => Mfm[(Mfm.LastIndexOf('/') + 1)..];
}

/// <summary>A part of a model: the render sets that show one mesh at the levels of detail.</summary>
public sealed class ModPart
{
    public string Name { get; init; } = "";
    public ModMaterial Material { get; init; } = new("", "");
    public IReadOnlyList<string> RenderSets { get; init; } = [];

    /// <summary>The render set of the most detailed level.</summary>
    public string Detailed { get; init; } = "";

    /// <summary>Triangles at the most detailed level, or -1 when the geometry file has no mesh for the part.</summary>
    public int Triangles { get; init; } = -1;

    public bool Skinned { get; init; }
}

/// <summary>A <c>.visual</c> file of a ship mod with its geometry file.</summary>
public sealed class ModModel
{
    /// <summary>Path of the model from the mod folder, with forward slashes and without an extension.</summary>
    public string Key { get; init; } = "";

    public string Name => Key[(Key.LastIndexOf('/') + 1)..];

    /// <summary>
    /// Whether the model is the hull or a section of it: a model in the folder <c>ship</c> of its ship. Hull
    /// models are in the coordinates of the ship. Guns, radars, and other mounted models have their own.
    /// </summary>
    public bool IsHull => Key.Split('/') is { Length: > 2 } segments && segments[1].Equals("ship", StringComparison.OrdinalIgnoreCase);
    public string VisualPath { get; init; } = "";
    public string? GeometryPath { get; init; }
    public IReadOnlyList<ModPart> Parts { get; init; } = [];
    public (Vector3 Min, Vector3 Max)? Bounds { get; init; }

    /// <summary>The node added parts hang on, or null when the model cannot take parts.</summary>
    public string? HostNode { get; init; }

    public bool CanHost => HostNode is not null;

    /// <summary>The material added parts take unless another is chosen.</summary>
    public ModMaterial? HostMaterial { get; init; }

    /// <summary>The materials of the parts without bones.</summary>
    public IReadOnlyList<ModMaterial> Materials { get; init; } = [];

    /// <summary>Render sets the geometry file has no mesh for.</summary>
    public int MissingMeshes { get; init; }
}

public enum PartTexture
{
    /// <summary>The part is drawn with a material of the ship.</summary>
    Ship,
    /// <summary>The part is drawn with the image of its own model file.</summary>
    Own,
}

/// <summary>A model file whose meshes are added to a model of the ship.</summary>
public sealed class AddedPart
{
    public string File { get; set; } = "";

    /// <summary>Key of the model that takes the part. Empty to pick the model the part lies in.</summary>
    public string Host { get; set; } = "";

    /// <summary>The <c>.mfm</c> path of the material of the ship to use. Empty for the material of the largest part.</summary>
    public string Material { get; set; } = "";

    public PartTexture Texture { get; set; } = PartTexture.Own;
}

/// <summary>The changes to a ship mod.</summary>
public sealed class ModelModEdits
{
    /// <summary>Hidden parts, each as the key of its model, a bar, and the part name.</summary>
    public List<string> Hidden { get; set; } = [];

    public List<AddedPart> Parts { get; set; } = [];

    /// <summary>Files the last write created, as paths from the mod folder.</summary>
    public List<string> Created { get; set; } = [];

    public static string HiddenKey(string modelKey, string part) => modelKey + "|" + part;
}

/// <summary>What a write did.</summary>
public sealed class ModelModResult
{
    public List<string> Lines { get; } = [];
    public int HiddenRenderSets { get; set; }
    public int AddedMeshes { get; set; }
    public int AddedTriangles { get; set; }
    public int ChangedFiles { get; set; }
}

/// <summary>
/// A ship mod folder as the game writes it with <c>contentSdk.extractSources</c>: the mod folder holds one folder
/// per ship with the <c>.visual</c>, <c>.geometry</c>, <c>.mfm</c>, and texture files of its models. Parts of the
/// models can be hidden, and meshes of model files added. The files the game wrote are kept in the folder
/// <c>_worldofskins</c> of the mod, and every write starts from them.
/// </summary>
public sealed partial class ModelMod
{
    public const string WorkFolder = "_worldofskins";
    private const string RenderSetPrefix = "WoS_";
    private static readonly JsonSerializerOptions JsonOptions = new() { WriteIndented = true };

    private ModelMod(string root) => Root = root;

    /// <summary>The mod folder: the one that holds <c>Main.py</c> and the ship folders.</summary>
    public string Root { get; }

    /// <summary>Names of the ship folders, which are the ship IDs the mod registers.</summary>
    public IReadOnlyList<string> Ships { get; private set; } = [];

    public IReadOnlyList<ModModel> Models { get; private set; } = [];

    /// <summary>The <c>res_mods</c> folder of the game when the mod lies in its <c>PnFMods</c> folder.</summary>
    public string? ResMods
    {
        get
        {
            var parent = Directory.GetParent(Root);
            return parent is not null && parent.Name.Equals("PnFMods", StringComparison.OrdinalIgnoreCase) ? parent.Parent?.FullName : null;
        }
    }

    public bool HasMainScript => File.Exists(Path.Combine(Root, "Main.py"));
    private string WorkPath => Path.Combine(Root, WorkFolder);
    private string OriginalsPath => Path.Combine(WorkPath, "original");
    private string EditsPath => Path.Combine(WorkPath, "edits.json");

    /// <summary>
    /// Opens a mod folder, a ship folder in it, a folder of models in a ship folder, or a folder that holds one mod.
    /// </summary>
    public static ModelMod Open(string folder)
    {
        folder = Path.GetFullPath(folder);
        if (!Directory.Exists(folder)) throw new DirectoryNotFoundException("The folder does not exist.");
        var visuals = Visuals(folder).ToList();
        if (visuals.Count == 0) throw new InvalidDataException("The folder holds no .visual files. Choose the mod folder the game wrote.");
        int depth = visuals.Min(path => Path.GetRelativePath(folder, path).Split(Path.DirectorySeparatorChar).Length);
        string root = depth switch
        {
            1 => Directory.GetParent(folder)?.Parent?.FullName ?? folder,
            2 => Directory.GetParent(folder)?.FullName ?? folder,
            3 => folder,
            _ => OnlyModIn(folder, visuals),
        };
        var mod = new ModelMod(root);
        mod.Scan();
        if (mod.Models.Count == 0) throw new InvalidDataException("The folder holds no model the app can read.");
        return mod;
    }

    /// <summary>The mod folder in a folder of mods, such as <c>PnFMods</c>, when it holds one mod with models.</summary>
    private static string OnlyModIn(string folder, List<string> visuals)
    {
        var mods = visuals.Select(path => Path.GetRelativePath(folder, path).Split(Path.DirectorySeparatorChar))
            .Where(segments => segments.Length == 4).Select(segments => segments[0]).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        if (mods.Count != 1) throw new InvalidDataException("The folder holds several mods or none. Choose one mod folder inside PnFMods.");
        return Path.Combine(folder, mods[0]);
    }

    private static IEnumerable<string> Visuals(string folder)
    {
        var options = new EnumerationOptions { RecurseSubdirectories = true, MaxRecursionDepth = 4, IgnoreInaccessible = true };
        string work = Path.DirectorySeparatorChar + WorkFolder + Path.DirectorySeparatorChar;
        return Directory.EnumerateFiles(folder, "*.visual", options).Where(path => !path.Contains(work, StringComparison.OrdinalIgnoreCase));
    }

    /// <summary>The file as the game wrote it: the kept copy when a write changed the file.</summary>
    private string Original(string path)
    {
        string kept = Path.Combine(OriginalsPath, Path.GetRelativePath(Root, path));
        return File.Exists(kept) ? kept : path;
    }

    private void Scan()
    {
        var models = new List<ModModel>();
        var ships = new SortedSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (string visualPath in Visuals(Root).OrderBy(p => p, StringComparer.OrdinalIgnoreCase))
        {
            string relative = Path.GetRelativePath(Root, visualPath);
            var segments = relative.Split(Path.DirectorySeparatorChar);
            if (segments.Length < 2) continue;
            GameVisual visual;
            try { visual = GameVisual.Load(Original(visualPath)); }
            catch (Exception ex) when (ex is InvalidDataException or IOException or UnauthorizedAccessException) { continue; }
            ships.Add(segments[0]);

            string geometryPath = Path.ChangeExtension(visualPath, ".geometry");
            GameGeometry? geometry = null;
            if (File.Exists(geometryPath))
            {
                try { geometry = GameGeometry.Load(Original(geometryPath)); }
                catch (Exception ex) when (ex is InvalidDataException or IOException or UnauthorizedAccessException) { geometry = null; }
            }
            models.Add(Describe(string.Join('/', segments)[..^".visual".Length], visualPath, geometry is null ? null : geometryPath, visual, geometry));
        }
        Models = models;
        Ships = [.. ships];
    }

    private static ModModel Describe(string key, string visualPath, string? geometryPath, GameVisual visual, GameGeometry? geometry)
    {
        var sets = visual.RenderSets;
        var lods = visual.Lods;
        var first = lods.Count > 0 ? lods[0].RenderSets : [];
        bool Unskinned(VisualRenderSet set) =>
            geometry?.FindVertices(set.Name) is { } mapping && geometry.VertexBuffers[mapping.Buffer] is { Skinned: false } buffer
            && buffer.Stride == GameVertices.Stride && buffer.Format.Contains("xyznuvtb", StringComparison.Ordinal);
        int Indices(VisualRenderSet set) => (int)(geometry?.FindIndices(set.Name)?.Count ?? 0);

        var parts = new List<ModPart>();
        foreach (var group in sets.GroupBy(s => GameVisual.PartName(s.Name)))
        {
            var detailed = group.FirstOrDefault(s => first.Contains(s.Name)) ?? group.First();
            parts.Add(new ModPart
            {
                Name = group.Key,
                Material = new ModMaterial(detailed.MaterialIdentifier, detailed.Mfm),
                RenderSets = group.Select(s => s.Name).ToList(),
                Detailed = detailed.Name,
                Triangles = geometry?.FindIndices(detailed.Name) is { } mapping ? (int)(mapping.Count / 3) : -1,
                Skinned = geometry?.FindVertices(detailed.Name) is { } vertices && geometry.VertexBuffers[vertices.Buffer].Skinned,
            });
        }
        var host = sets.Where(s => first.Contains(s.Name) && s.Nodes.Count > 0 && Unskinned(s)).OrderByDescending(Indices).FirstOrDefault();
        return new ModModel
        {
            Key = key, VisualPath = visualPath, GeometryPath = geometryPath, Parts = parts, Bounds = visual.Bounds,
            HostNode = host?.Nodes[0],
            HostMaterial = host is null ? null : new ModMaterial(host.MaterialIdentifier, host.Mfm),
            Materials = sets.Where(Unskinned).Select(s => new ModMaterial(s.MaterialIdentifier, s.Mfm)).Distinct().ToList(),
            MissingMeshes = geometry is null ? 0 : sets.Count(s => geometry.FindVertices(s.Name) is null || geometry.FindIndices(s.Name) is null),
        };
    }

    /// <summary>
    /// The model a part goes on when none is chosen: the smallest hull model whose bounding box holds the point,
    /// or the nearest one. A mod without hull models gives any model that can take a part. The point is in the
    /// coordinates of the ship.
    /// </summary>
    public ModModel? HostFor(Vector3 point)
    {
        var hosts = Models.Where(m => m.CanHost && m.IsHull && m.Bounds is not null).ToList();
        static float Volume(ModModel m) { var size = m.Bounds!.Value.Max - m.Bounds.Value.Min; return size.X * size.Y * size.Z; }
        static float Distance(ModModel m, Vector3 p) => Vector3.Distance(Vector3.Clamp(p, m.Bounds!.Value.Min, m.Bounds.Value.Max), p);
        return hosts.Where(m => Distance(m, point) == 0).OrderBy(Volume).FirstOrDefault()
               ?? hosts.OrderBy(m => Distance(m, point)).FirstOrDefault()
               ?? Models.FirstOrDefault(m => m.CanHost);
    }

    /// <summary>The middle of a model file in game coordinates. Model files have the bow at -Z; the game has it at +Z.</summary>
    public static Vector3 GameCenter(ShipModel model)
    {
        model.ComputeBounds();
        return new Vector3((model.Min.X + model.Max.X) / 2, (model.Min.Y + model.Max.Y) / 2, -(model.Min.Z + model.Max.Z) / 2);
    }

    /// <summary>The changes of the last write, or none.</summary>
    public ModelModEdits LoadEdits()
    {
        try
        {
            if (File.Exists(EditsPath)) return JsonSerializer.Deserialize<ModelModEdits>(File.ReadAllText(EditsPath)) ?? new ModelModEdits();
        }
        catch (Exception ex) when (ex is JsonException or IOException or UnauthorizedAccessException) { }
        return new ModelModEdits();
    }

    /// <summary>Puts back the files the game wrote and removes the files a write created.</summary>
    public ModelModResult Restore() => Apply(new ModelModEdits(), _ => null);

    /// <summary>
    /// Writes the changes. The files the game wrote are put back first, so a write does not build on the write
    /// before it. A part file that cannot be read stops the write before any file changes; a failure after that
    /// leaves the files as the game wrote them.
    /// </summary>
    /// <param name="decodeImage">Decodes an image of a <c>.glb</c> file. Returns null when it cannot.</param>
    public ModelModResult Apply(ModelModEdits edits, Func<byte[], PixelBuffer?> decodeImage)
    {
        var result = new ModelModResult();
        // Read before anything is put back: a part file that cannot be read leaves the last write in place.
        var loaded = edits.Parts.Select(part => (Part: part, Model: LoadPart(part.File, decodeImage))).ToList();
        PutBack(LoadEdits().Created);
        Scan();
        var created = new List<string>();
        try
        {
            var hidden = edits.Hidden.ToHashSet(StringComparer.Ordinal);
            var byHost = new Dictionary<string, List<(AddedPart Part, ShipModel Model)>>(StringComparer.Ordinal);
            foreach (var (part, model) in loaded)
            {
                var host = Models.FirstOrDefault(m => m.Key == part.Host && m.CanHost) ?? HostFor(GameCenter(model))
                           ?? throw new InvalidDataException("The mod has no model that can take a part: none has a mesh without bones at its first level of detail.");
                if (!byHost.TryGetValue(host.Key, out var list)) byHost[host.Key] = list = [];
                list.Add((part, model));
            }

            foreach (var model in Models)
            {
                var hiddenParts = model.Parts.Where(p => hidden.Contains(ModelModEdits.HiddenKey(model.Key, p.Name))).Select(p => p.Name).ToHashSet();
                byHost.TryGetValue(model.Key, out var parts);
                if (hiddenParts.Count == 0 && parts is null) continue;

                var visual = GameVisual.Load(model.VisualPath);
                if (hiddenParts.Count > 0)
                {
                    int removed = visual.RemoveRenderSets(name => hiddenParts.Contains(GameVisual.PartName(name)));
                    result.HiddenRenderSets += removed;
                    result.Lines.Add($"{model.Name}: {hiddenParts.Count} part{(hiddenParts.Count == 1 ? "" : "s")} hidden ({removed} render set{(removed == 1 ? "" : "s")})");
                }
                if (parts is not null)
                {
                    var geometry = GameGeometry.Load(model.GeometryPath!);
                    AddParts(model, visual, geometry, parts, created, result);
                    Keep(model.GeometryPath!);
                    File.WriteAllBytes(model.GeometryPath!, geometry.ToArray());
                    result.ChangedFiles++;
                }
                Keep(model.VisualPath);
                File.WriteAllBytes(model.VisualPath, visual.ToArray());
                result.ChangedFiles++;
            }

            WriteScripts(result);
            edits.Created = created;
            if (edits.Hidden.Count > 0 || edits.Parts.Count > 0)
            {
                Directory.CreateDirectory(WorkPath);
                File.WriteAllText(EditsPath, JsonSerializer.Serialize(edits, JsonOptions));
            }
            if (result.ChangedFiles == 0) result.Lines.Add("The model files are as the game wrote them.");
            return result;
        }
        catch
        {
            PutBack(created);
            throw;
        }
        finally
        {
            Scan();
        }
    }

    private static ShipModel LoadPart(string file, Func<byte[], PixelBuffer?> decodeImage)
    {
        if (!File.Exists(file)) throw new FileNotFoundException($"The part file {Path.GetFileName(file)} was not found.", file);
        return Path.GetExtension(file).ToLowerInvariant() switch
        {
            ".glb" => GltfLoader.Load(file, decodeImage),
            ".obj" => ObjLoader.Load(file),
            _ => throw new InvalidDataException($"{Path.GetFileName(file)} is not a .glb or .obj file."),
        };
    }

    private void AddParts(ModModel model, GameVisual visual, GameGeometry geometry, List<(AddedPart Part, ShipModel Model)> parts,
        List<string> created, ModelModResult result)
    {
        var nodes = visual.NodeTransforms();
        var hostWorld = nodes.GetValueOrDefault(model.HostNode!, Matrix4x4.Identity);
        // A part file is in the coordinates of the model that takes it: those of the ship for a hull model.
        var toHost = Matrix4x4.Invert(hostWorld, out var inverse) ? inverse : Matrix4x4.Identity;
        var taken = visual.RenderSets.Select(r => r.Name).ToHashSet(StringComparer.Ordinal);
        var textures = new Dictionary<PartMaterial, ModMaterial>();

        foreach (var (part, shipModel) in parts)
        {
            string stem = Sanitize(Path.GetFileNameWithoutExtension(part.File));
            var shipMaterial = model.Materials.FirstOrDefault(m => m.Mfm == part.Material) ?? model.HostMaterial!;
            int meshes = 0, triangles = 0, index = 0;
            foreach (var meshPart in shipModel.Parts.Where(p => !p.Hidden && p.TriangleCount > 0))
            {
                index++;
                var material = shipMaterial;
                if (part.Texture == PartTexture.Own && meshPart.Material is { } own)
                {
                    if (!textures.TryGetValue(own, out var written))
                    {
                        written = WriteMaterial(model, shipMaterial, own, $"wos_{stem}_{textures.Count + 1}".ToLowerInvariant(), created);
                        textures[own] = written;
                    }
                    material = written;
                }
                foreach (var mesh in GameVertices.FromPart(meshPart, $"{RenderSetPrefix}{stem}_{index}", toHost))
                {
                    string name = mesh.Name + "Shape";
                    for (int n = 2; !taken.Add(name) || geometry.FindVertices(name) is not null; n++) name = $"{mesh.Name}_{n}Shape";
                    geometry.AddMesh(name, GameVertices.Encode(mesh), mesh.Positions.Length, mesh.Indices);
                    visual.AddRenderSet(name, model.HostNode!, material.Identifier, material.Mfm);
                    Vector3 min = new(float.MaxValue), max = new(float.MinValue);
                    foreach (var position in mesh.Positions)
                    {
                        var inModel = Vector3.Transform(position, hostWorld);
                        min = Vector3.Min(min, inModel); max = Vector3.Max(max, inModel);
                    }
                    visual.Include(min, max);
                    meshes++; triangles += mesh.TriangleCount;
                }
            }
            if (meshes == 0) throw new InvalidDataException($"{Path.GetFileName(part.File)} has no visible triangles.");
            result.AddedMeshes += meshes; result.AddedTriangles += triangles;
            result.Lines.Add($"{model.Name}: added {Path.GetFileName(part.File)}, {meshes} mesh{(meshes == 1 ? "" : "es")}, {triangles:N0} triangles");
        }
    }

    /// <summary>
    /// Writes a material for a part with an image of its own: a copy of a material of the ship that shows the
    /// image of the part. The normal and gloss maps are those of the part file. A part without them gets a level
    /// normal map and the gloss and metal values the ship's gloss map holds most often.
    /// </summary>
    private ModMaterial WriteMaterial(ModModel model, ModMaterial shipMaterial, PartMaterial own, string stem, List<string> created)
    {
        string folder = Path.GetDirectoryName(model.VisualPath)!;
        string shipMfm = Path.Combine(folder, shipMaterial.FileName);
        if (!File.Exists(shipMfm)) return shipMaterial;
        var document = BwXml.Load(Original(shipMfm));
        string resFolder = shipMaterial.Mfm[..(shipMaterial.Mfm.LastIndexOf('/') + 1)];

        BwElement? Property(string name) => document.Root.All("property").FirstOrDefault(p => p.Text == name)?.Child("Texture");
        PixelBuffer? ShipMap(string name)
        {
            if (Property(name) is not { } texture) return null;
            string path = Path.Combine(folder, Path.ChangeExtension(texture.Text[(texture.Text.LastIndexOf('/') + 1)..], ".dds"));
            try { return File.Exists(path) ? Dds.Decode(File.ReadAllBytes(path)) : null; }
            catch (Exception ex) when (ex is InvalidDataException or NotSupportedException or IOException or ArgumentException) { return null; }
        }
        void Point(string name, string suffix, PixelBuffer image, DdsFormat format)
        {
            if (Property(name) is not { } texture) return;
            string file = stem + suffix + ".dds";
            Create(Path.Combine(folder, file), Dds.Encode(image, format), created);
            string extension = Path.GetExtension(texture.Text) is { Length: > 0 } given ? given : ".dds";
            texture.Text = resFolder + Path.ChangeExtension(file, extension);
        }

        var image = PowerOfTwo(own.BaseColor ?? Solid(ToByte(own.BaseColorFactor.B), ToByte(own.BaseColorFactor.G), ToByte(own.BaseColorFactor.R)));
        bool alpha = false;
        for (int i = 3; i < image.Data.Length && !alpha; i += 4) alpha = image.Data[i] < 255;
        Point("diffuseMap", "_a", image, alpha ? DdsFormat.Bc3 : DdsFormat.Bc1);
        Point("ambientOcclusionMap", "_ao", Solid(255, 255, 255), DdsFormat.Bc1);
        // Red and green of a normal map hold the slope, as in a glTF file. Without a normal map of its own the
        // part gets a level one, so the relief of the ship's map does not show on it.
        Point("normalMap", "_n", own.Normal is { } slope ? PowerOfTwo(slope) : Solid(255, 128, 128), DdsFormat.Bc1);
        // Red of a gloss map holds gloss, green metal, and blue a mask. The mask is the value the ship's map
        // holds most often, and so are gloss and metal for a part without a map of its own.
        var shipGloss = ShipMap("metallicGlossMap");
        if (own.MetallicRoughness is { } rough)
        {
            Point("metallicGlossMap", "_mg", GlossMap(PowerOfTwo(rough), own, shipGloss is null ? (byte)0 : Common(shipGloss, 0)), DdsFormat.Bc1);
        }
        else if (shipGloss is not null)
        {
            Point("metallicGlossMap", "_mg", Solid(Common(shipGloss, 0), Common(shipGloss, 1), Common(shipGloss, 2)), DdsFormat.Bc1);
        }

        string mfmFile = stem + ".mfm";
        document.Root.Name = mfmFile;
        Create(Path.Combine(folder, mfmFile), document.ToArray(), created);
        return new ModMaterial(shipMaterial.Identifier, resFolder + mfmFile);

        static byte ToByte(float linear) => (byte)Math.Clamp((int)MathF.Round(MathF.Pow(Math.Clamp(linear, 0, 1), 1 / 2.2f) * 255), 0, 255);
        static int BlockSize(int side) => Math.Clamp((int)BitOperations.RoundUpToPowerOf2((uint)Math.Max(side, 4)), 4, 4096);
        static PixelBuffer PowerOfTwo(PixelBuffer source)
        {
            int width = BlockSize(source.Width), height = BlockSize(source.Height);
            return width == source.Width && height == source.Height ? source : source.Resize(width, height);
        }
        // A glTF map holds roughness in green and metal in blue, each times the factor of the material.
        static PixelBuffer GlossMap(PixelBuffer rough, PartMaterial material, byte mask)
        {
            var map = new PixelBuffer(rough.Width, rough.Height);
            for (int i = 0; i < map.Data.Length; i += 4)
            {
                map.Data[i] = mask;
                map.Data[i + 1] = (byte)Math.Clamp((int)MathF.Round(rough.Data[i] * Math.Clamp(material.Metallic, 0, 1)), 0, 255);
                map.Data[i + 2] = (byte)(255 - Math.Clamp((int)MathF.Round(rough.Data[i + 1] * Math.Clamp(material.Roughness, 0, 1)), 0, 255));
                map.Data[i + 3] = 255;
            }
            return map;
        }
        static PixelBuffer Solid(byte blue, byte green, byte red)
        {
            var buffer = new PixelBuffer(8, 8);
            for (int i = 0; i < buffer.Data.Length; i += 4)
            {
                buffer.Data[i] = blue; buffer.Data[i + 1] = green; buffer.Data[i + 2] = red; buffer.Data[i + 3] = 255;
            }
            return buffer;
        }
        // The value most pixels have, counted on a sample of the image.
        static byte Common(PixelBuffer map, int channel)
        {
            var counts = new int[256];
            int step = Math.Max(1, map.Width * map.Height / 65536) * 4;
            for (int i = channel; i < map.Data.Length; i += step) counts[map.Data[i]]++;
            return (byte)Array.IndexOf(counts, counts.Max());
        }
    }

    private void Create(string path, byte[] bytes, List<string> created)
    {
        File.WriteAllBytes(path, bytes);
        created.Add(Path.GetRelativePath(Root, path));
    }

    /// <summary>Copies a file of the game into the work folder before the first change to it.</summary>
    private void Keep(string path)
    {
        string kept = Path.Combine(OriginalsPath, Path.GetRelativePath(Root, path));
        if (File.Exists(kept)) return;
        Directory.CreateDirectory(Path.GetDirectoryName(kept)!);
        File.Copy(path, kept);
    }

    private void PutBack(IEnumerable<string> created)
    {
        if (Directory.Exists(OriginalsPath))
        {
            foreach (string kept in Directory.EnumerateFiles(OriginalsPath, "*", SearchOption.AllDirectories))
            {
                string target = Path.Combine(Root, Path.GetRelativePath(OriginalsPath, kept));
                Directory.CreateDirectory(Path.GetDirectoryName(target)!);
                File.Copy(kept, target, overwrite: true);
                File.Delete(kept);
            }
        }
        string root = Path.GetFullPath(Root) + Path.DirectorySeparatorChar;
        foreach (string relative in created)
        {
            // Only files inside the mod folder, whatever the edits file says.
            string path = Path.GetFullPath(Path.Combine(Root, relative));
            if (path.StartsWith(root, StringComparison.OrdinalIgnoreCase) && File.Exists(path)) File.Delete(path);
        }
        if (File.Exists(EditsPath)) File.Delete(EditsPath);
        if (Directory.Exists(WorkPath) && !Directory.EnumerateFiles(WorkPath, "*", SearchOption.AllDirectories).Any()) Directory.Delete(WorkPath, recursive: true);
    }

    /// <summary>
    /// Writes <c>Main.py</c>, which registers the ships of the mod, and the empty <c>PnFModsLoader.py</c> the
    /// game asks for beside the <c>PnFMods</c> folder. Files that exist are left alone.
    /// </summary>
    private void WriteScripts(ModelModResult result)
    {
        string main = Path.Combine(Root, "Main.py");
        if (!File.Exists(main) && Ships.Count > 0)
        {
            var text = new StringBuilder("API_VERSION = 'API_v1.0'\n\n");
            foreach (string ship in Ships) text.Append("contentSdk.registerShipMod('").Append(ship.Replace("'", "")).Append("')\n");
            File.WriteAllText(main, text.ToString());
            result.Lines.Add("Main.py written: it registers " + string.Join(", ", Ships));
        }
        if (ResMods is { } resMods)
        {
            string loader = Path.Combine(resMods, "PnFModsLoader.py");
            if (!File.Exists(loader))
            {
                File.WriteAllBytes(loader, []);
                result.Lines.Add("PnFModsLoader.py written beside the PnFMods folder");
            }
        }
    }

    private static string Sanitize(string name)
    {
        var text = new StringBuilder();
        foreach (char c in name) text.Append(char.IsAsciiLetterOrDigit(c) ? c : '_');
        string result = text.ToString().Trim('_');
        return result.Length == 0 ? "part" : result.Length > 40 ? result[..40] : result;
    }
}
