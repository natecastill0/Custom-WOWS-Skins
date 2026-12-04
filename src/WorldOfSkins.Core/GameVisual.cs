using System.Globalization;
using System.Numerics;
using System.Text.RegularExpressions;

namespace WorldOfSkins.Core;

/// <summary>A render set of a <c>.visual</c> file: one mesh with its node and material.</summary>
public sealed record VisualRenderSet(string Name, IReadOnlyList<string> Nodes, string MaterialIdentifier, string Mfm);

/// <summary>A level of detail of a <c>.visual</c> file: the render sets drawn up to a distance.</summary>
public sealed record VisualLod(string Extent, IReadOnlyList<string> RenderSets);

/// <summary>
/// A <c>.visual</c> file of World of Warships: the node tree of a model, its render sets, and its levels of detail.
/// The meshes are in the <c>.geometry</c> file of the same name (see <see cref="GameGeometry"/>).
/// </summary>
public sealed partial class GameVisual
{
    private readonly BwXml _document;

    private GameVisual(BwXml document) => _document = document;

    public static GameVisual Load(string path) => Parse(File.ReadAllBytes(path));

    public static GameVisual Parse(ReadOnlySpan<byte> file)
    {
        var document = BwXml.Parse(file);
        if (document.Root.Child("renderSets") is null) throw new InvalidDataException("The file has no render sets.");
        return new GameVisual(document);
    }

    public byte[] ToArray() => _document.ToArray();

    private BwElement RenderSetsElement => _document.Root.Child("renderSets")!;

    public IReadOnlyList<VisualRenderSet> RenderSets =>
        RenderSetsElement.All("renderSet").Select(element => new VisualRenderSet(
            element.ChildText("name"),
            element.Child("nodes")?.All("node").Select(n => n.Text).ToList() ?? [],
            element.Child("material")?.ChildText("identifier") ?? "",
            element.Child("material")?.ChildText("mfm") ?? "")).ToList();

    public IReadOnlyList<VisualLod> Lods =>
        _document.Root.Child("lods")?.All("lod").Select(lod => new VisualLod(
            lod.ChildText("extent"),
            lod.Child("renderSets")?.All("renderSet").Select(r => r.Text).ToList() ?? [])).ToList() ?? [];

    /// <summary>
    /// The name of the part a render set belongs to: its name without the marks for the level of detail and
    /// without <c>Shape</c>. <c>Bow_DeckHouse_lod2Shape</c> and <c>Bow_DeckHouseShape</c> are both
    /// <c>Bow_DeckHouse</c>.
    /// </summary>
    public static string PartName(string renderSet)
    {
        string name = LodSuffix().Replace(renderSet, "");
        return name.Length > 0 ? name : renderSet;
    }

    [GeneratedRegex(@"(_lod\d*Shape\d*|Shape\d*|_lod\d+)$")]
    private static partial Regex LodSuffix();

    public (Vector3 Min, Vector3 Max)? Bounds
    {
        get
        {
            var box = _document.Root.Child("boundingBox");
            if (box is null || !TryVector(box.ChildText("min"), out var min) || !TryVector(box.ChildText("max"), out var max)) return null;
            return (min, max);
        }
    }

    /// <summary>The transform of every node from its own coordinates to those of the model.</summary>
    public Dictionary<string, Matrix4x4> NodeTransforms()
    {
        var result = new Dictionary<string, Matrix4x4>(StringComparer.Ordinal);
        void Visit(BwElement node, Matrix4x4 parent, int depth)
        {
            if (depth > 256) return;
            var world = Local(node.Child("transform")) * parent;
            result.TryAdd(node.ChildText("identifier"), world);
            foreach (var child in node.All("node")) Visit(child, world, depth + 1);
        }
        foreach (var root in _document.Root.Child("skeleton")?.All("node") ?? []) Visit(root, Matrix4x4.Identity, 0);
        return result;
    }

    private static Matrix4x4 Local(BwElement? transform)
    {
        if (transform is null) return Matrix4x4.Identity;
        var rows = new Vector3[4];
        for (int i = 0; i < 4; i++)
        {
            var parts = transform.ChildText("row" + i).Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);
            if (parts.Length < 3) return Matrix4x4.Identity;
            for (int k = 0; k < 3; k++)
            {
                if (!float.TryParse(parts[k], NumberStyles.Float, CultureInfo.InvariantCulture, out float value)) return Matrix4x4.Identity;
                rows[i][k] = value;
            }
        }
        // Row vectors: three axis rows and the translation in the last row.
        return new Matrix4x4(rows[0].X, rows[0].Y, rows[0].Z, 0, rows[1].X, rows[1].Y, rows[1].Z, 0,
            rows[2].X, rows[2].Y, rows[2].Z, 0, rows[3].X, rows[3].Y, rows[3].Z, 1);
    }

    /// <summary>Takes render sets out of the model and out of its levels of detail. Returns how many were removed.</summary>
    public int RemoveRenderSets(Func<string, bool> remove)
    {
        int removed = RenderSetsElement.Children.RemoveAll(e => e.Name == "renderSet" && remove(e.ChildText("name")));
        foreach (var lod in _document.Root.Child("lods")?.All("lod") ?? [])
        {
            lod.Child("renderSets")?.Children.RemoveAll(e => e.Name == "renderSet" && remove(e.Text));
        }
        return removed;
    }

    /// <summary>Adds a render set and shows it at every level of detail.</summary>
    public void AddRenderSet(string name, string node, string materialIdentifier, string mfm)
    {
        if (RenderSets.Any(r => r.Name == name)) throw new InvalidOperationException($"The model already has a render set named {name}.");
        var element = RenderSetsElement.Add("renderSet");
        element.Add("name", name);
        element.Add("treatAsWorldSpaceObject", "false");
        element.Add("nodes").Add("node", node);
        var material = element.Add("material");
        material.Add("identifier", materialIdentifier);
        material.Add("mfm", mfm);
        foreach (var lod in _document.Root.Child("lods")?.All("lod") ?? [])
        {
            (lod.Child("renderSets") ?? lod.Add("renderSets")).Add("renderSet", name);
        }
    }

    /// <summary>Widens the bounding box so that it holds the given box.</summary>
    public void Include(Vector3 min, Vector3 max)
    {
        var box = _document.Root.Child("boundingBox");
        if (box is null || Bounds is not { } bounds) return;
        string sample = box.ChildText("min");
        int dot = sample.IndexOf('.');
        int end = dot < 0 ? -1 : sample.IndexOfAny([' ', '\t'], dot);
        int decimals = dot < 0 ? 6 : Math.Clamp((end < 0 ? sample.Length : end) - dot - 1, 1, 9);
        string Format(Vector3 v) => string.Join(' ', new[] { v.X, v.Y, v.Z }.Select(c => c.ToString("F" + decimals, CultureInfo.InvariantCulture)));
        box.Child("min")!.Text = Format(Vector3.Min(bounds.Min, min));
        box.Child("max")!.Text = Format(Vector3.Max(bounds.Max, max));
    }

    private static bool TryVector(string text, out Vector3 value)
    {
        value = default;
        var parts = text.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);
        return parts.Length >= 3
               && float.TryParse(parts[0], NumberStyles.Float, CultureInfo.InvariantCulture, out value.X)
               && float.TryParse(parts[1], NumberStyles.Float, CultureInfo.InvariantCulture, out value.Y)
               && float.TryParse(parts[2], NumberStyles.Float, CultureInfo.InvariantCulture, out value.Z);
    }
}
