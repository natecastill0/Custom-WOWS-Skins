using System.Text.Json;
using System.Text.Json.Serialization;

namespace WorldOfSkins.Core;

public enum PatternKind { Solid, Bands, Dazzle, Splinter, Disruptive, Digital, Tiger, Hex }

public enum BlendMode { Replace, Tint, Multiply, Overlay }

public enum HullClass { Destroyer, Cruiser, Battleship, Carrier }

/// <summary>What a painted colour area of a source texture is filled with.</summary>
public enum FillKind
{
    /// <summary>The generated pattern with its weathering.</summary>
    Pattern,

    /// <summary>A pattern image, tiled.</summary>
    Image,

    /// <summary>One colour.</summary>
    Color,
}

/// <summary>An image that tiles over colour areas, such as a fabric or a drawn pattern.</summary>
/// <param name="Path">File the image is read from.</param>
/// <param name="Scale">Size of the image on the texture: 1 draws one image pixel on one pixel of a 4096-pixel texture.</param>
/// <param name="Mix">Share of <paramref name="MixColor"/> blended into the image, 0 to 1.</param>
/// <param name="MixColor">Colour the image is blended toward, for example ivory to lighten it.</param>
/// <param name="Name">What the image is for, such as "Hull pattern", or null to show the file name.</param>
public readonly record struct PatternImage(string Path, double Scale = 0.4, double Mix = 0, Rgb MixColor = default,
    string? Name = null);

/// <summary>
/// An outlined area of a texture that is filled whatever its colours are, such as a deck. The outline also keeps a
/// stamp placed inside it from running over its edge when no ship model is loaded.
/// </summary>
public sealed record PaintArea
{
    public string Name { get; init; } = "";

    /// <summary>Corners of the outline as x, y pairs in fractions of the texture width and height.</summary>
    public double[] Points { get; init; } = [];

    /// <summary>True to fill the area. False keeps it as an outline for stamps only.</summary>
    public bool Paint { get; init; } = true;

    public FillKind Fill { get; init; } = FillKind.Image;

    /// <summary>Index into the pattern images of the recipe, for <see cref="FillKind.Image"/>.</summary>
    public int Image { get; init; }

    /// <summary>Colour of the area, for <see cref="FillKind.Color"/>.</summary>
    public Rgb Tint { get; init; }

    /// <summary>
    /// True when the area carries marking stripes. With the stripe cover of the sheet on, it is filled without the
    /// detail of the source texture, so no ghost of the stripes shows through.
    /// </summary>
    public bool Striped { get; init; }

    /// <summary>
    /// True for an area added by hand: the whole texture or a rectangle. It has hard edges, can be changed and
    /// removed, and does not hold a stamp inside it.
    /// </summary>
    public bool Custom { get; init; }

    /// <summary>
    /// True to draw the pattern image once, stretched over the bounds of the area. False repeats the image at its
    /// own size. Transparent parts of a fitted image leave the texture as it is.
    /// </summary>
    public bool Fit { get; init; }

    /// <summary>
    /// True to keep the proportions of an image that is drawn once: it gets the largest size that fits inside the
    /// bounds of the area and is centred there. The rest of the area keeps the texture. False stretches the image
    /// over the bounds.
    /// </summary>
    public bool KeepShape { get; init; }

    /// <summary>True to replace the texture in the area. False lets its panel lines and shading show through.</summary>
    public bool Flat { get; init; }

    /// <summary>An area added by hand that covers a rectangle, in fractions of the texture width and height.</summary>
    public static PaintArea Rectangle(double x, double y, double width, double height, string name = "")
    {
        double left = Math.Clamp(Math.Min(x, x + width), 0, 1), right = Math.Clamp(Math.Max(x, x + width), 0, 1);
        double top = Math.Clamp(Math.Min(y, y + height), 0, 1), bottom = Math.Clamp(Math.Max(y, y + height), 0, 1);
        return new PaintArea
        {
            Name = name, Custom = true, Fit = true, Flat = true, Paint = false,
            Points = [left, top, right, top, right, bottom, left, bottom],
        };
    }

    /// <summary>An area added by hand that covers the whole texture.</summary>
    public static PaintArea Whole(string name = "") => Rectangle(0, 0, 1, 1, name);

    /// <summary>The smallest rectangle around the outline, in fractions of the texture size.</summary>
    public (double X, double Y, double Width, double Height) Bounds()
    {
        if (Points.Length < 2) return (0, 0, 0, 0);
        double left = double.MaxValue, top = double.MaxValue, right = double.MinValue, bottom = double.MinValue;
        for (int i = 0; i + 1 < Points.Length; i += 2)
        {
            left = Math.Min(left, Points[i]); right = Math.Max(right, Points[i]);
            top = Math.Min(top, Points[i + 1]); bottom = Math.Max(bottom, Points[i + 1]);
        }
        return (left, top, right - left, bottom - top);
    }

    /// <summary>True when the outline covers the whole texture.</summary>
    public bool CoversAll()
    {
        var (x, y, width, height) = Bounds();
        return Points.Length == 8 && x <= 0 && y <= 0 && x + width >= 1 && y + height >= 1;
    }

    /// <summary>True when the point, in fractions of the texture size, lies inside the outline.</summary>
    public bool Contains(double x, double y)
    {
        bool inside = false;
        for (int i = 0, j = Points.Length / 2 - 1; i < Points.Length / 2; j = i++)
        {
            double xi = Points[i * 2], yi = Points[i * 2 + 1], xj = Points[j * 2], yj = Points[j * 2 + 1];
            if (yi > y != yj > y && x < (xj - xi) * (y - yi) / (yj - yi) + xi) inside = !inside;
        }
        return inside;
    }
}

/// <summary>One texture of a skin: its source file, where it is installed, its colour areas, and its stamps.</summary>
public sealed class SkinSheet
{
    /// <summary>Source texture the skin is composited onto.</summary>
    public string? BaseTexturePath { get; set; }

    /// <summary>Path of the replaced texture relative to the game's res_mods folder.</summary>
    public string? TargetPath { get; set; }

    public bool RegionMask { get; set; }
    public PaintRegion[] Regions { get; set; } = [];
    public SkinStamp[] Stamps { get; set; } = [];

    /// <summary>Multiplier for the size of pattern images on this texture.</summary>
    public double ImageScale { get; set; } = 1;

    /// <summary>Outlined areas that are filled after the colour areas.</summary>
    public PaintArea[] Areas { get; set; } = [];

    /// <summary>True to paint over red and white marking stripes with the pattern image <see cref="StripeImage"/>.</summary>
    public bool CoverStripes { get; set; }

    public int StripeImage { get; set; }

    public SkinSheet Copy() => new()
    {
        BaseTexturePath = BaseTexturePath, TargetPath = TargetPath, RegionMask = RegionMask,
        Regions = [.. Regions], Stamps = [.. Stamps], ImageScale = ImageScale,
        Areas = [.. Areas], CoverStripes = CoverStripes, StripeImage = StripeImage,
    };
}

/// <summary>
/// All parameters that define a skin. Serialized as the .wosskin project file.
/// A skin covers one texture or several. The texture being edited is the active sheet: its source file, target
/// path, colour areas, and stamps are the properties of this class, and <see cref="Sheets"/> keeps the values of
/// every sheet. The pattern, the colours, the pattern images, and the grade are shared by all sheets.
/// </summary>
public sealed class SkinRecipe : ObservableObject
{
    private string _name = "Untitled skin";
    private PatternKind _pattern = PatternKind.Dazzle;
    private int _colorCount = 4;
    private Rgb _color1 = Rgb.FromHex("#2F3E4E");
    private Rgb _color2 = Rgb.FromHex("#8E9AA3");
    private Rgb _color3 = Rgb.FromHex("#D9DDDC");
    private Rgb _color4 = Rgb.FromHex("#15191E");
    private double _scale = 1.0;
    private double _rotation;
    private double _distortion = 0.1;
    private double _softness;
    private double _complexity = 0.5;
    private int _seed = 1942;
    private double _fade = 0.15;
    private double _rust = 0.1;
    private double _grime = 0.2;
    private double _plating = 0.35;
    private BlendMode _blend = BlendMode.Tint;
    private double _opacity = 1.0;
    private HullClass _hull = HullClass.Cruiser;
    private bool _paintDecks;
    private Rgb _deckColor = Rgb.FromHex("#7A6248");
    private string? _baseTexturePath;
    private string? _modelPath;
    private bool _flipModelV = true;
    private string? _targetPath;
    private bool _regionMask;
    private PaintRegion[] _regions = [];
    private SkinStamp[] _stamps = [];
    private double _saturation = 1, _gamma = 1, _contrast = 1;
    private PatternImage[] _images = [];
    private SkinSheet[] _sheets = [];
    private int _activeSheet;
    private double _imageScale = 1;
    private PaintArea[] _areas = [];
    private bool _coverStripes;
    private int _stripeImage;

    public string Name { get => _name; set => Set(ref _name, value ?? ""); }
    public PatternKind Pattern { get => _pattern; set => Set(ref _pattern, value); }
    public int ColorCount { get => _colorCount; set => Set(ref _colorCount, Math.Clamp(value, 2, 4)); }
    public Rgb Color1 { get => _color1; set => Set(ref _color1, value); }
    public Rgb Color2 { get => _color2; set => Set(ref _color2, value); }
    public Rgb Color3 { get => _color3; set => Set(ref _color3, value); }
    public Rgb Color4 { get => _color4; set => Set(ref _color4, value); }

    /// <summary>Feature size multiplier, 0.2 to 5.</summary>
    public double Scale { get => _scale; set => Set(ref _scale, Math.Clamp(value, 0.2, 5)); }

    /// <summary>Pattern rotation in degrees.</summary>
    public double Rotation { get => _rotation; set => Set(ref _rotation, Math.Clamp(value, -180, 180)); }

    public double Distortion { get => _distortion; set => Set(ref _distortion, Clamp01(value)); }
    public double Softness { get => _softness; set => Set(ref _softness, Clamp01(value)); }
    public double Complexity { get => _complexity; set => Set(ref _complexity, Clamp01(value)); }
    public int Seed { get => _seed; set => Set(ref _seed, value); }
    public double Fade { get => _fade; set => Set(ref _fade, Clamp01(value)); }
    public double Rust { get => _rust; set => Set(ref _rust, Clamp01(value)); }
    public double Grime { get => _grime; set => Set(ref _grime, Clamp01(value)); }
    public double Plating { get => _plating; set => Set(ref _plating, Clamp01(value)); }
    public BlendMode Blend { get => _blend; set => Set(ref _blend, value); }
    public double Opacity { get => _opacity; set => Set(ref _opacity, Clamp01(value)); }
    public HullClass Hull { get => _hull; set => Set(ref _hull, value); }
    public bool PaintDecks { get => _paintDecks; set => Set(ref _paintDecks, value); }
    public Rgb DeckColor { get => _deckColor; set => Set(ref _deckColor, value); }

    /// <summary>Source texture the pattern is composited onto, or null for a standalone pattern.</summary>
    public string? BaseTexturePath { get => _baseTexturePath; set => Set(ref _baseTexturePath, value); }

    /// <summary>Wavefront OBJ model used for the 3D preview, or null for the built-in hull.</summary>
    public string? ModelPath { get => _modelPath; set => Set(ref _modelPath, value); }

    public bool FlipModelV { get => _flipModelV; set => Set(ref _flipModelV, value); }

    /// <summary>Path of the replaced texture relative to the game's res_mods folder.</summary>
    public string? TargetPath { get => _targetPath; set => Set(ref _targetPath, value); }

    /// <summary>True to paint the pattern only on the regions marked for paint and keep the rest of the source texture.</summary>
    public bool RegionMask { get => _regionMask; set => Set(ref _regionMask, value); }

    /// <summary>Colour areas of the source texture and which of them take the pattern.</summary>
    public PaintRegion[] Regions { get => _regions; set => Set(ref _regions, value ?? []); }

    /// <summary>Images placed on the skin, drawn in order.</summary>
    public SkinStamp[] Stamps { get => _stamps; set => Set(ref _stamps, value ?? []); }

    /// <summary>Colour strength of the finished texture. 1 leaves it unchanged, 0 gives grey.</summary>
    public double Saturation { get => _saturation; set => Set(ref _saturation, Range(value, 0, 2)); }

    /// <summary>Exponent applied to the brightness of the finished texture. Values below 1 brighten it.</summary>
    public double Gamma { get => _gamma; set => Set(ref _gamma, Range(value, 0.4, 2)); }

    /// <summary>Contrast of the finished texture around middle brightness. 1 leaves it unchanged.</summary>
    public double Contrast { get => _contrast; set => Set(ref _contrast, Range(value, 0.5, 1.6)); }

    /// <summary>Pattern images that colour areas can be filled with. Shared by all sheets.</summary>
    public PatternImage[] Images { get => _images; set => Set(ref _images, value ?? []); }

    /// <summary>Multiplier for the size of pattern images on the active sheet.</summary>
    public double ImageScale { get => _imageScale; set => Set(ref _imageScale, double.IsNaN(value) || value <= 0 ? 1 : Math.Clamp(value, 0.05, 20)); }

    /// <summary>Outlined areas of the active sheet that are filled after the colour areas.</summary>
    public PaintArea[] Areas { get => _areas; set => Set(ref _areas, value ?? []); }

    /// <summary>True to paint over red and white marking stripes of the active sheet with the pattern image <see cref="StripeImage"/>.</summary>
    public bool CoverStripes { get => _coverStripes; set => Set(ref _coverStripes, value); }

    public int StripeImage { get => _stripeImage; set => Set(ref _stripeImage, Math.Max(0, value)); }

    /// <summary>
    /// The sheets of a skin with several textures, the active one included. Empty for a skin with one texture.
    /// </summary>
    public SkinSheet[] Sheets { get => _sheets; set => Set(ref _sheets, value ?? []); }

    /// <summary>Index of the sheet whose values the sheet properties of this class hold.</summary>
    public int ActiveSheet { get => _activeSheet; set => Set(ref _activeSheet, Math.Max(0, value)); }

    /// <summary>Number of textures the skin covers, at least one.</summary>
    [JsonIgnore]
    public int SheetCount => Math.Max(1, _sheets.Length);

    private int ActiveIndex => Math.Clamp(_activeSheet, 0, SheetCount - 1);

    private SkinSheet CurrentSheet() => new()
    {
        BaseTexturePath = BaseTexturePath, TargetPath = TargetPath, RegionMask = RegionMask,
        Regions = [.. Regions], Stamps = [.. Stamps], ImageScale = ImageScale,
        Areas = [.. Areas], CoverStripes = CoverStripes, StripeImage = StripeImage,
    };

    private void LoadSheet(SkinSheet sheet)
    {
        BaseTexturePath = sheet.BaseTexturePath; TargetPath = sheet.TargetPath;
        Regions = [.. sheet.Regions]; RegionMask = sheet.RegionMask;
        Stamps = [.. sheet.Stamps]; ImageScale = sheet.ImageScale;
        Areas = [.. sheet.Areas]; CoverStripes = sheet.CoverStripes; StripeImage = sheet.StripeImage;
    }

    /// <summary>Copies the values of the active sheet into <see cref="Sheets"/>. Does nothing for a skin with one texture.</summary>
    public void StoreSheet()
    {
        if (_sheets.Length > 0) _sheets[ActiveIndex] = CurrentSheet();
    }

    /// <summary>Returns the values of a sheet. The active sheet is read from the properties of this class.</summary>
    public SkinSheet SheetAt(int index) =>
        index == ActiveIndex || _sheets.Length == 0 ? CurrentSheet() : _sheets[Math.Clamp(index, 0, _sheets.Length - 1)].Copy();

    /// <summary>Makes another sheet the active one.</summary>
    public void SelectSheet(int index)
    {
        if (_sheets.Length == 0) return;
        index = Math.Clamp(index, 0, _sheets.Length - 1);
        if (index == ActiveIndex) return;
        StoreSheet();
        ActiveSheet = index;
        LoadSheet(_sheets[index]);
    }

    /// <summary>Adds a sheet after the existing ones and returns its index. The active sheet stays active.</summary>
    public int AddSheet(SkinSheet sheet)
    {
        if (_sheets.Length == 0) _sheets = [CurrentSheet()];
        else StoreSheet();
        _activeSheet = ActiveIndex;
        Sheets = [.. _sheets, sheet.Copy()];
        return _sheets.Length - 1;
    }

    /// <summary>Replaces the values of a sheet.</summary>
    public void SetSheet(int index, SkinSheet sheet)
    {
        if (index == ActiveIndex || _sheets.Length == 0) LoadSheet(sheet);
        else _sheets[Math.Clamp(index, 0, _sheets.Length - 1)] = sheet.Copy();
    }

    /// <summary>Removes a sheet. The last sheet is emptied instead.</summary>
    public void RemoveSheet(int index)
    {
        if (_sheets.Length <= 1)
        {
            _sheets = [];
            ActiveSheet = 0;
            LoadSheet(new SkinSheet());
            Raise(nameof(Sheets));
            return;
        }
        index = Math.Clamp(index, 0, _sheets.Length - 1);
        StoreSheet();
        int active = ActiveIndex;
        var rest = _sheets.Where((_, i) => i != index).ToArray();
        int next = index < active ? active - 1 : Math.Min(active, rest.Length - 1);
        _sheets = rest;
        ActiveSheet = next;
        LoadSheet(rest[next]);
        if (rest.Length == 1) _sheets = [];
        if (_sheets.Length == 0) ActiveSheet = 0;
        Raise(nameof(Sheets));
    }

    /// <summary>Returns a copy of the recipe with the given sheet active, for rendering that sheet.</summary>
    public SkinRecipe ForSheet(int index)
    {
        var copy = Clone();
        copy.SelectSheet(index);
        return copy;
    }

    /// <summary>True when the grade changes the texture.</summary>
    [JsonIgnore]
    public bool HasGrade => Saturation != 1 || Gamma != 1 || Contrast != 1;

    [JsonIgnore]
    public Rgb[] Colors => [Color1, Color2, Color3, Color4];

    private static double Clamp01(double v) => double.IsNaN(v) ? 0 : Math.Clamp(v, 0, 1);

    private static double Range(double v, double min, double max) => double.IsNaN(v) ? 1 : Math.Clamp(v, min, max);

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true,
        Converters = { new JsonStringEnumConverter() },
    };

    public string ToJson()
    {
        StoreSheet();
        return JsonSerializer.Serialize(this, JsonOptions);
    }

    public static SkinRecipe FromJson(string json)
    {
        var recipe = JsonSerializer.Deserialize<SkinRecipe>(json, JsonOptions) ?? new SkinRecipe();
        // The sheet list is the authority for a skin with several textures.
        if (recipe._sheets.Length == 1) recipe._sheets = [];
        recipe._activeSheet = recipe.ActiveIndex;
        if (recipe._sheets.Length > 0) recipe.LoadSheet(recipe._sheets[recipe._activeSheet]);
        return recipe;
    }

    public SkinRecipe Clone() => FromJson(ToJson());

    /// <summary>Copies every value from <paramref name="other"/>, raising change notifications.</summary>
    public void CopyFrom(SkinRecipe other)
    {
        Name = other.Name; Pattern = other.Pattern; ColorCount = other.ColorCount;
        Color1 = other.Color1; Color2 = other.Color2; Color3 = other.Color3; Color4 = other.Color4;
        Scale = other.Scale; Rotation = other.Rotation; Distortion = other.Distortion;
        Softness = other.Softness; Complexity = other.Complexity; Seed = other.Seed;
        Fade = other.Fade; Rust = other.Rust; Grime = other.Grime; Plating = other.Plating;
        Blend = other.Blend; Opacity = other.Opacity; Hull = other.Hull;
        PaintDecks = other.PaintDecks; DeckColor = other.DeckColor;
        BaseTexturePath = other.BaseTexturePath; ModelPath = other.ModelPath;
        FlipModelV = other.FlipModelV; TargetPath = other.TargetPath;
        RegionMask = other.RegionMask; Regions = [.. other.Regions];
        Stamps = [.. other.Stamps];
        Saturation = other.Saturation; Gamma = other.Gamma; Contrast = other.Contrast;
        Images = [.. other.Images]; ImageScale = other.ImageScale;
        Areas = [.. other.Areas]; CoverStripes = other.CoverStripes; StripeImage = other.StripeImage;
        other.StoreSheet();
        ActiveSheet = other.ActiveSheet;
        Sheets = other.Sheets.Select(sheet => sheet.Copy()).ToArray();
    }
}
