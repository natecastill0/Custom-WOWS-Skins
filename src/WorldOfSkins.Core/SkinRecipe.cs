using System.Text.Json;
using System.Text.Json.Serialization;

namespace WorldOfSkins.Core;

public enum PatternKind { Solid, Bands, Dazzle, Splinter, Disruptive, Digital, Tiger, Hex }

public enum BlendMode { Replace, Tint, Multiply, Overlay }

public enum HullClass { Destroyer, Cruiser, Battleship, Carrier }

/// <summary>All parameters that define a skin. Serialized as the .wosskin project file.</summary>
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

    public string ToJson() => JsonSerializer.Serialize(this, JsonOptions);

    public static SkinRecipe FromJson(string json) =>
        JsonSerializer.Deserialize<SkinRecipe>(json, JsonOptions) ?? new SkinRecipe();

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
    }
}
