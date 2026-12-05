using System.Numerics;
using System.Text.Json;

namespace WorldOfSkins.Core;

/// <summary>A mesh of a preview and where it comes from: a part of a model of the ship, or a part file.</summary>
/// <param name="Mesh">The mesh in the preview model.</param>
/// <param name="ModelKey">Key of the model of the ship the mesh belongs to or is added to.</param>
/// <param name="Part">Name of the part of the ship. Null for a mesh of a part file.</param>
/// <param name="File">The part file. Null for a part of the ship.</param>
public sealed record PreviewPart(MeshPart Mesh, string ModelKey, string? Part, string? File)
{
    public bool Added => File is not null;
}

/// <summary>A ship mod with a set of changes, as a model for the 3D preview.</summary>
public sealed class ModPreview
{
    /// <summary>The model, with the bow at -Z as in a ship export. Hidden parts are in it and marked hidden.</summary>
    public ShipModel Model { get; } = new() { HasAuthoredUvs = true };

    /// <summary>One entry per part of <see cref="Model"/>, in the same order.</summary>
    public List<PreviewPart> Parts { get; } = [];

    /// <summary>Keys of the models of the ship the preview shows.</summary>
    public List<string> Models { get; } = [];

    /// <summary>What the preview could not draw, one line each.</summary>
    public List<string> Notes { get; } = [];

    /// <summary>The mesh of a part of the ship, or null when the preview does not draw it.</summary>
    public MeshPart? Find(string modelKey, string part) =>
        Parts.FirstOrDefault(p => !p.Added && p.ModelKey == modelKey && p.Part == part)?.Mesh;
}

/// <summary>
/// The materials of the ship between two previews of one mod, so their images are read once. A material the
/// last preview did not use is dropped.
/// </summary>
public sealed class ModPreviewCache
{
    internal Dictionary<string, PartMaterial> Materials { get; } = new(StringComparer.OrdinalIgnoreCase);
}

public sealed partial class ModelMod
{
    /// <summary>The longer side of an image of a ship material in the preview.</summary>
    private const int PreviewImageSide = 2048;

    /// <summary>
    /// The models the preview shows for a model: every hull model of its ship for a hull model, which share the
    /// coordinates of the ship, and the model alone for a gun, a radar, or another mounted model. The mod folder
    /// does not hold the places of mounted models on the ship.
    /// </summary>
    public IReadOnlyList<ModModel> PreviewModels(string modelKey)
    {
        var selected = Models.FirstOrDefault(m => m.Key == modelKey);
        if (selected is null) return [];
        if (!selected.IsHull) return [selected];
        string ship = selected.Key[..(selected.Key.IndexOf('/') + 1)];
        return Models.Where(m => m.IsHull && m.Key.StartsWith(ship, StringComparison.Ordinal)).ToList();
    }

    /// <summary>
    /// Builds the model the preview draws: the parts of the ship from the files the game wrote, at their most
    /// detailed level, and the meshes of the part files as a write would add them. A mesh the game stores packed
    /// is unpacked. Nothing is written. A part file or a model that cannot be read is left out and named in the
    /// notes.
    /// </summary>
    /// <param name="modelKey">The model to show, see <see cref="PreviewModels"/>.</param>
    /// <param name="decodeImage">Decodes an image of a <c>.glb</c> file. Returns null when it cannot.</param>
    public ModPreview Preview(string modelKey, ModelModEdits edits, Func<byte[], PixelBuffer?> decodeImage, ModPreviewCache? cache = null)
    {
        cache ??= new ModPreviewCache();
        var preview = new ModPreview();
        var used = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var hidden = edits.Hidden.ToHashSet(StringComparer.Ordinal);
        var hostWorlds = new Dictionary<string, Matrix4x4>(StringComparer.Ordinal);
        int packed = 0, unread = 0;
        string? packedReason = null;

        foreach (var model in PreviewModels(modelKey))
        {
            preview.Models.Add(model.Key);
            GameVisual visual;
            GameGeometry geometry;
            try
            {
                if (model.GeometryPath is null) throw new InvalidDataException("no geometry file the app can read");
                visual = GameVisual.Load(Original(model.VisualPath));
                geometry = GameGeometry.Load(Original(model.GeometryPath));
            }
            catch (Exception ex) when (ex is InvalidDataException or IOException or UnauthorizedAccessException)
            {
                preview.Notes.Add($"{model.Name} is not drawn: {ex.Message}.");
                continue;
            }
            var nodes = visual.NodeTransforms();
            if (model.HostNode is { } hostNode) hostWorlds[model.Key] = nodes.GetValueOrDefault(hostNode, Matrix4x4.Identity);
            var sets = new Dictionary<string, VisualRenderSet>(StringComparer.Ordinal);
            foreach (var set in visual.RenderSets) sets.TryAdd(set.Name, set);

            foreach (var part in model.Parts)
            {
                if (!sets.TryGetValue(part.Detailed, out var set)) continue;
                var vertexMapping = geometry.FindVertices(set.Name);
                var indexMapping = geometry.FindIndices(set.Name);
                if (vertexMapping is null || indexMapping is null) { unread++; continue; }
                (byte[] Data, int Stride, string Format)? vertices;
                int[]? indices;
                try
                {
                    // A packed buffer is unpacked here, once for all the parts that share it.
                    vertices = geometry.ReadVertices(set.Name);
                    indices = geometry.ReadIndices(set.Name);
                }
                catch (InvalidDataException ex)
                {
                    packed++;
                    packedReason ??= ex.Message;
                    continue;
                }
                if (vertices is not { } stored || indices is null
                    || !GameVertices.TryDecode(stored.Data, stored.Stride, stored.Format, out var positions, out var normals, out var uvs))
                {
                    unread++;
                    continue;
                }

                // A mesh without bones is stored in the coordinates of its node. A mesh with bones is stored in
                // those of the model, and mirrored when its first bone mirrors it at rest.
                var world = set.Nodes.Count > 0 ? nodes.GetValueOrDefault(set.Nodes[0], Matrix4x4.Identity) : Matrix4x4.Identity;
                bool mirrored = false;
                if (part.Skinned)
                {
                    mirrored = Determinant(world) < 0;
                    world = Matrix4x4.Identity;
                }
                var mesh = PreviewMesh(part.Name, model.Name, ShipMaterial(model, part.Material, cache, used),
                    positions, normals, uvs, indices, world, mirrored);
                mesh.Hidden = hidden.Contains(ModelModEdits.HiddenKey(model.Key, part.Name));
                preview.Model.Parts.Add(mesh);
                preview.Parts.Add(new PreviewPart(mesh, model.Key, part.Name, null));
            }
        }
        // The reason is that of the first part: parts of one file mostly share their buffers.
        if (packed > 0) preview.Notes.Add($"{packed} part{(packed == 1 ? " is" : "s are")} not drawn: the geometry file stores {(packed == 1 ? "its mesh" : "their meshes")} packed. {packedReason}");
        if (unread > 0) preview.Notes.Add($"{unread} part{(unread == 1 ? " is" : "s are")} not drawn: the geometry file has no mesh the app can read for {(unread == 1 ? "it" : "them")}.");

        foreach (var added in edits.Parts)
        {
            string fileName = Path.GetFileName(added.File);
            ShipModel file;
            try
            {
                file = LoadPart(added.File, decodeImage);
            }
            catch (Exception ex) when (ex is IOException or InvalidDataException or FormatException or NotSupportedException
                                           or UnauthorizedAccessException or OverflowException or InvalidOperationException
                                           or JsonException or ArgumentException)
            {
                preview.Notes.Add($"{fileName} is not drawn: {ex.Message}");
                continue;
            }
            var host = Models.FirstOrDefault(m => m.Key == added.Host && m.CanHost) ?? HostFor(GameCenter(file));
            if (host is null)
            {
                preview.Notes.Add($"{fileName} is not drawn: the mod has no model that can take a part.");
                continue;
            }
            if (!hostWorlds.TryGetValue(host.Key, out var hostWorld))
            {
                preview.Notes.Add($"{fileName} is not drawn: it goes on {host.Name}, which this view does not show.");
                continue;
            }
            // The same steps as a write: into the coordinates of the node, and from there into those of the model.
            var toHost = Matrix4x4.Invert(hostWorld, out var inverse) ? inverse : Matrix4x4.Identity;
            var shipMaterial = host.Materials.FirstOrDefault(m => m.Mfm == added.Material) ?? host.HostMaterial!;
            string stem = Path.GetFileNameWithoutExtension(added.File);
            int index = 0;
            foreach (var meshPart in file.Parts.Where(p => !p.Hidden && p.TriangleCount > 0))
            {
                index++;
                var material = added.Texture == PartTexture.Own && meshPart.Material is { } own ? own : ShipMaterial(host, shipMaterial, cache, used);
                foreach (var mesh in GameVertices.FromPart(meshPart, $"{stem} {index}", toHost))
                {
                    var drawn = PreviewMesh(mesh.Name, host.Name, material, mesh.Positions, mesh.Normals, mesh.Uvs,
                        Array.ConvertAll(mesh.Indices, i => (int)i), hostWorld, mirrored: false);
                    preview.Model.Parts.Add(drawn);
                    preview.Parts.Add(new PreviewPart(drawn, host.Key, null, added.File));
                }
            }
            if (index == 0) preview.Notes.Add($"{fileName} is not drawn: it has no visible triangles.");
        }

        foreach (string unused in cache.Materials.Keys.Where(key => !used.Contains(key)).ToList()) cache.Materials.Remove(unused);
        preview.Model.ComputeBounds();
        return preview;
    }

    /// <summary>
    /// A mesh of the game as a part of a model file: moved into the coordinates of its model, Z negated, and
    /// every triangle turned around, which is the reverse of <see cref="GameVertices.FromPart"/>.
    /// </summary>
    private static MeshPart PreviewMesh(string name, string model, PartMaterial material, Vector3[] positions, Vector3[] normals,
        Vector2[] uvs, int[] indices, Matrix4x4 world, bool mirrored)
    {
        var part = new MeshPart(SurfaceKind.Textured) { Name = name, NodePath = model, Material = material };
        bool moved = !world.IsIdentity;
        // Normals take the transpose of the inverse, which keeps them upright under a scale.
        var normalMatrix = moved && Matrix4x4.Invert(world, out var inverse) ? Matrix4x4.Transpose(inverse) : world;
        float z = mirrored ? 1 : -1;
        for (int i = 0; i < positions.Length; i++)
        {
            Vector3 position = positions[i], normal = normals[i];
            if (moved)
            {
                position = Vector3.Transform(position, world);
                normal = Vector3.TransformNormal(normal, normalMatrix);
            }
            float length = normal.Length();
            normal = length > 1e-12f && float.IsFinite(length) ? normal / length : Vector3.UnitY;
            part.Positions.Add(position.X); part.Positions.Add(position.Y); part.Positions.Add(z * position.Z);
            part.Normals.Add(normal.X); part.Normals.Add(normal.Y); part.Normals.Add(z * normal.Z);
            part.Uvs.Add(uvs[i].X); part.Uvs.Add(uvs[i].Y);
        }
        for (int i = 0; i + 2 < indices.Length; i += 3)
        {
            int a = indices[i], b = indices[i + 2], c = indices[i + 1];
            if (a < 0 || b < 0 || c < 0 || a >= positions.Length || b >= positions.Length || c >= positions.Length) continue;
            part.Indices.Add(a); part.Indices.Add(b); part.Indices.Add(c);
        }
        return part;
    }

    private static float Determinant(Matrix4x4 m) =>
        m.M11 * (m.M22 * m.M33 - m.M23 * m.M32) - m.M12 * (m.M21 * m.M33 - m.M23 * m.M31) + m.M13 * (m.M21 * m.M32 - m.M22 * m.M31);

    /// <summary>
    /// A material of the ship for the preview, with the colour, normal, and gloss maps its <c>.mfm</c> file
    /// names. A map that is missing or cannot be read is left out; without a colour map the part is drawn grey.
    /// </summary>
    private PartMaterial ShipMaterial(ModModel model, ModMaterial material, ModPreviewCache cache, HashSet<string> used)
    {
        string folder = Path.GetDirectoryName(model.VisualPath)!;
        string mfm = Path.Combine(folder, material.FileName);
        used.Add(mfm);
        if (cache.Materials.TryGetValue(mfm, out var known)) return known;

        string? colorName = null;
        PixelBuffer? color = null, normal = null, gloss = null;
        try
        {
            if (material.FileName.Length > 0 && File.Exists(mfm))
            {
                var document = BwXml.Load(Original(mfm));
                (string? Name, PixelBuffer? Image) Map(string property)
                {
                    string text = document.Root.All("property").FirstOrDefault(p => p.Text == property)?.Child("Texture")?.Text ?? "";
                    if (text.Length == 0) return (null, null);
                    string file = Path.ChangeExtension(text[(text.LastIndexOf('/') + 1)..], ".dds");
                    string path = Path.Combine(folder, file);
                    try
                    {
                        if (!File.Exists(path)) return (file, null);
                        var image = Dds.Decode(File.ReadAllBytes(Original(path)));
                        int longer = Math.Max(image.Width, image.Height);
                        if (longer > PreviewImageSide)
                        {
                            image = image.Resize(Math.Max(1, image.Width * PreviewImageSide / longer), Math.Max(1, image.Height * PreviewImageSide / longer));
                        }
                        return (file, image);
                    }
                    catch (Exception ex) when (ex is InvalidDataException or NotSupportedException or IOException or ArgumentException
                                                   or UnauthorizedAccessException or OverflowException)
                    {
                        return (file, null);
                    }
                }
                (colorName, color) = Map("diffuseMap");
                normal = Map("normalMap").Image;
                gloss = Map("metallicGlossMap").Image;
            }
        }
        catch (Exception ex) when (ex is InvalidDataException or IOException or UnauthorizedAccessException) { }

        if (color is not null)
        {
            // The alpha of a colour map of the game is not a cut-out.
            for (int i = 3; i < color.Data.Length; i += 4) color.Data[i] = 255;
        }
        if (normal is not null)
        {
            // Red and green hold the slope. Blue holds something else and is worked out from the two.
            for (int i = 0; i < normal.Data.Length; i += 4)
            {
                float x = normal.Data[i + 2] / 127.5f - 1, y = normal.Data[i + 1] / 127.5f - 1;
                float up = MathF.Sqrt(Math.Max(0, 1 - x * x - y * y));
                normal.Data[i] = (byte)Math.Clamp((int)MathF.Round((up + 1) * 127.5f), 0, 255);
                normal.Data[i + 3] = 255;
            }
        }
        if (gloss is not null)
        {
            // Red of a gloss map of the game holds gloss and green metal. The preview reads roughness from green
            // and metal from blue, as in a glTF file.
            for (int i = 0; i < gloss.Data.Length; i += 4)
            {
                byte shine = gloss.Data[i + 2], metal = gloss.Data[i + 1];
                gloss.Data[i] = metal;
                gloss.Data[i + 1] = (byte)(255 - shine);
                gloss.Data[i + 2] = 255;
                gloss.Data[i + 3] = 255;
            }
        }

        var result = new PartMaterial
        {
            Name = Path.GetFileNameWithoutExtension(material.FileName),
            BaseColorImage = colorName,
            BaseColor = color,
            Normal = normal,
            MetallicRoughness = gloss,
            BaseColorFactor = color is null ? (0.30f, 0.32f, 0.35f) : (1f, 1f, 1f),
        };
        cache.Materials[mfm] = result;
        return result;
    }
}
