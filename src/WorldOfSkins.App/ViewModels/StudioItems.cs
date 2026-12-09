using System.IO;
using System.Windows.Input;
using System.Windows.Media.Imaging;
using WorldOfSkins.Core;

namespace WorldOfSkins.App.ViewModels;

/// <summary>The parts of making a skin, in the order they are done.</summary>
public enum StudioStep { Files, Look, Placement, Build }

public sealed class PatternOption(PatternKind kind, string name, string description) : ObservableObject
{
    private BitmapSource? _thumbnail;
    public PatternKind Kind { get; } = kind;
    public string Name { get; } = name;
    public string Description { get; } = description;
    public BitmapSource? Thumbnail { get => _thumbnail; set => Set(ref _thumbnail, value); }
}

public sealed record FormatOption(string Name, ExportFormat Value);

/// <summary>One texture of the skin in the Files and Build steps.</summary>
public sealed class SheetItem : ObservableObject
{
    private readonly Action<SheetItem> _targetChanged;
    private string _targetPath;

    public SheetItem(int index, string title, string fileLabel, string? warning, string modelLabel, string note, string? targetPath,
        bool isActive, Action<SheetItem> select, Action<SheetItem> replace, Action<SheetItem> remove, Action<SheetItem> targetChanged)
    {
        Index = index;
        Title = title;
        FileLabel = fileLabel;
        Warning = warning;
        ModelLabel = modelLabel;
        Note = note;
        IsActive = isActive;
        _targetPath = targetPath ?? "";
        _targetChanged = targetChanged;
        SelectCommand = new RelayCommand(() => select(this));
        ReplaceCommand = new RelayCommand(() => replace(this));
        RemoveCommand = new RelayCommand(() => remove(this));
    }

    public int Index { get; }
    public string Title { get; }
    public string FileLabel { get; }
    public string? Warning { get; }
    public bool HasWarning => !string.IsNullOrEmpty(Warning);

    /// <summary>Says whether the loaded model shows this texture.</summary>
    public string ModelLabel { get; }

    /// <summary>Says which files a build writes for this texture.</summary>
    public string Note { get; }

    public bool IsActive { get; }
    public ICommand SelectCommand { get; }
    public ICommand ReplaceCommand { get; }
    public ICommand RemoveCommand { get; }

    /// <summary>Path of the replaced texture inside res_mods.</summary>
    public string TargetPath
    {
        get => _targetPath;
        set { if (Set(ref _targetPath, value ?? "")) _targetChanged(this); }
    }

    public override string ToString() => Title;
}

/// <summary>A choice of what an area is filled with.</summary>
/// <param name="Paint">False to keep the source texture in the area.</param>
/// <param name="Image">Index of the pattern image, for <see cref="FillKind.Image"/>.</param>
public sealed record FillOption(string Name, bool Paint, FillKind Kind, int Image)
{
    public override string ToString() => Name;
}

/// <summary>
/// One row of the area list: the colour areas of the source texture that share a label, one colour area without a
/// label, or one outlined area.
/// </summary>
public sealed class AreaRow : ObservableObject
{
    private readonly Action<AreaRow> _changed;
    private FillOption _fill;
    private Rgb _tint;

    public AreaRow(string title, string detail, IReadOnlyList<Rgb> colors, IReadOnlyList<int> indices, bool isOutline,
        IReadOnlyList<FillOption> options, FillOption fill, Rgb tint, IReadOnlyList<Rgb> swatches, Action<AreaRow> changed)
    {
        Title = title;
        Detail = detail;
        Colors = colors;
        Indices = indices;
        IsOutline = isOutline;
        Options = options;
        _fill = fill;
        _tint = tint;
        Swatches = swatches;
        _changed = changed;
        PickSwatchCommand = new RelayCommand(color => { if (color is Rgb rgb) Tint = rgb; });
    }

    public string Title { get; }
    public string Detail { get; }
    public bool HasDetail => Detail.Length > 0;

    /// <summary>Colours of the source texture that belong to the row.</summary>
    public IReadOnlyList<Rgb> Colors { get; }

    /// <summary>Positions of the row's entries in the colour areas or the outlined areas of the recipe.</summary>
    public IReadOnlyList<int> Indices { get; }

    /// <summary>True for an outlined area, false for colour areas.</summary>
    public bool IsOutline { get; }

    public IReadOnlyList<FillOption> Options { get; }

    /// <summary>Colours taken from the pattern images, offered for a single-colour fill.</summary>
    public IReadOnlyList<Rgb> Swatches { get; }

    public ICommand PickSwatchCommand { get; }

    public FillOption Fill
    {
        get => _fill;
        set
        {
            // A list control reports null while its items are replaced.
            if (value is null || value == _fill) return;
            _fill = value;
            if (value.Paint && value.Kind == FillKind.Color && _tint == default)
                _tint = Colors.Count > 0 ? Colors[0] : new Rgb(128, 128, 128);
            Raise();
            Raise(nameof(Tint));
            Raise(nameof(IsColor));
            Raise(nameof(IsPainted));
            Raise(nameof(IsImage));
            Raise(nameof(ShowFinish));
            Raise(nameof(ShowDepth));
            _changed(this);
        }
    }

    public Rgb Tint
    {
        get => _tint;
        set { if (Set(ref _tint, value)) _changed(this); }
    }

    public bool IsPainted => _fill.Paint;

    // ---- Gloss, metal, and depth of a painted colour area ----

    private double _gloss, _metal, _depth;
    private bool _canFinish, _canDepth;

    /// <summary>Sets the finish of the row as the recipe holds it, without reporting a change.</summary>
    public void SetFinish(double gloss, double metal, double depth, bool canFinish, bool canDepth)
    {
        _gloss = gloss; _metal = metal; _depth = depth; _canFinish = canFinish; _canDepth = canDepth;
    }

    /// <summary>Change of gloss, -1 to 1. See <see cref="PaintRegion.Gloss"/>.</summary>
    public double Gloss
    {
        get => _gloss;
        set { if (Set(ref _gloss, Math.Clamp(Math.Round(value, 2), -1, 1))) _changed(this); }
    }

    /// <summary>Change of metal, -1 to 1. See <see cref="PaintRegion.Metal"/>.</summary>
    public double Metal
    {
        get => _metal;
        set { if (Set(ref _metal, Math.Clamp(Math.Round(value, 2), -1, 1))) _changed(this); }
    }

    /// <summary>Strength of the relief, 0 to 1. See <see cref="PaintRegion.Depth"/>.</summary>
    public double Depth
    {
        get => _depth;
        set { if (Set(ref _depth, Math.Clamp(Math.Round(value, 2), 0, 1))) _changed(this); }
    }

    /// <summary>True for a painted colour area of a texture with a gloss and metal map next to it.</summary>
    public bool ShowFinish => !IsOutline && IsPainted && _canFinish;

    /// <summary>True for a painted colour area of a texture with a normal map next to it.</summary>
    public bool ShowDepth => !IsOutline && IsPainted && _canDepth;

    public bool IsColor => _fill.Paint && _fill.Kind == FillKind.Color;
    public bool IsImage => _fill.Paint && _fill.Kind == FillKind.Image;
    public bool ShowSwatches => Swatches.Count > 0;

    // ---- An area added by hand: the whole texture or a rectangle ----

    /// <summary>Placement of an image: once over the whole area, its proportions changed to those of the area.</summary>
    public const string PlaceStretch = "Stretch over the area";

    /// <summary>Placement of an image: once, at the largest size that fits inside the area, in its middle.</summary>
    public const string PlaceInside = "Fit inside the area";

    /// <summary>Placement of an image: repeated at the size set under Pattern images.</summary>
    public const string PlaceRepeat = "Repeat";

    /// <summary>The placements of an image in an area added by hand, in the order of the list.</summary>
    public static IReadOnlyList<string> Placings { get; } = [PlaceStretch, PlaceInside, PlaceRepeat];

    private bool _fit, _keepShape, _flat;
    private double _left, _top, _width, _height;
    private int _sourceWidth = 1, _sourceHeight = 1;

    /// <summary>True for an area added by hand. It has a rectangle, placement options, and can be removed.</summary>
    public bool IsCustom { get; private set; }

    /// <summary>True when this is the area selected in the Texture view.</summary>
    public bool IsActive { get; private set; }

    public ICommand? SelectCommand { get; private set; }
    public ICommand? ChooseImageCommand { get; private set; }
    public ICommand? RedrawCommand { get; private set; }
    public ICommand? RemoveCommand { get; private set; }

    /// <summary>Turns the row into the row of an area added by hand.</summary>
    /// <param name="sourceWidth">Width of the texture in pixels of its source file, for the pixel boxes.</param>
    public AreaRow AsCustom(PaintArea area, int sourceWidth, int sourceHeight, bool active, Action<AreaRow> select,
        Action<AreaRow> chooseImage, Action<AreaRow> redraw, Action<AreaRow> remove)
    {
        IsCustom = true;
        IsActive = active;
        _fit = area.Fit;
        _keepShape = area.KeepShape;
        _flat = area.Flat;
        (_left, _top, _width, _height) = area.Bounds();
        _sourceWidth = Math.Max(1, sourceWidth);
        _sourceHeight = Math.Max(1, sourceHeight);
        SelectCommand = new RelayCommand(() => select(this));
        ChooseImageCommand = new RelayCommand(() => chooseImage(this));
        RedrawCommand = new RelayCommand(() => redraw(this));
        RemoveCommand = new RelayCommand(() => remove(this));
        return this;
    }

    /// <summary>True when the image is drawn once in the area. False when it repeats at its own size.</summary>
    public bool Fit => _fit;

    /// <summary>True when an image drawn once keeps its proportions. False when it is stretched over the area.</summary>
    public bool KeepShape => _fit && _keepShape;

    /// <summary>How the image is placed in the area: one of <see cref="Placings"/>.</summary>
    public string Placing
    {
        get => !_fit ? PlaceRepeat : _keepShape ? PlaceInside : PlaceStretch;
        set
        {
            if (value is null || value == Placing || !Placings.Contains(value)) return;
            _fit = value != PlaceRepeat;
            _keepShape = value == PlaceInside;
            Raise();
            Raise(nameof(Fit));
            Raise(nameof(KeepShape));
            Raise(nameof(PlacingHint));
            _changed(this);
        }
    }

    /// <summary>Says what the chosen placement does with the image.</summary>
    public string PlacingHint => Placing switch
    {
        PlaceInside => "The image is drawn once and keeps its proportions. The rest of the area keeps the texture.",
        PlaceRepeat => "The image repeats at the size set under Pattern images in Files.",
        _ => "The image is drawn once and takes the width and height of the area.",
    };

    /// <summary>True to let panel lines and shading of the texture show through the fill.</summary>
    public bool KeepDetail
    {
        get => !_flat;
        set
        {
            if (_flat == !value) return;
            _flat = !value;
            Raise();
            _changed(this);
        }
    }

    /// <summary>Says what the pixel boxes hold and how the area is changed in the Texture view.</summary>
    public string PlaceHint => PixelLeft == 0 && PixelTop == 0 && PixelWidth == _sourceWidth && PixelHeight == _sourceHeight
        ? "Pixels of the texture file. Other values turn the area into a rectangle."
        : "Pixels of the texture file. In the Texture view, drag the area to move it and a corner to size it.";

    /// <summary>The rectangle of the area in fractions of the texture: left, top, width, height.</summary>
    public (double X, double Y, double Width, double Height) Bounds => (_left, _top, _width, _height);

    public int PixelLeft
    {
        get => (int)Math.Round(_left * _sourceWidth);
        set => SetPixels(value, PixelTop, PixelWidth, PixelHeight);
    }

    public int PixelTop
    {
        get => (int)Math.Round(_top * _sourceHeight);
        set => SetPixels(PixelLeft, value, PixelWidth, PixelHeight);
    }

    public int PixelWidth
    {
        get => (int)Math.Round(_width * _sourceWidth);
        set => SetPixels(PixelLeft, PixelTop, value, PixelHeight);
    }

    public int PixelHeight
    {
        get => (int)Math.Round(_height * _sourceHeight);
        set => SetPixels(PixelLeft, PixelTop, PixelWidth, value);
    }

    /// <summary>Sets the rectangle in pixels of the source texture, kept inside the texture and at least one pixel in size.</summary>
    private void SetPixels(int left, int top, int width, int height)
    {
        left = Math.Clamp(left, 0, _sourceWidth - 1);
        top = Math.Clamp(top, 0, _sourceHeight - 1);
        width = Math.Clamp(width, 1, _sourceWidth - left);
        height = Math.Clamp(height, 1, _sourceHeight - top);
        bool same = left == PixelLeft && top == PixelTop && width == PixelWidth && height == PixelHeight;
        _left = (double)left / _sourceWidth; _top = (double)top / _sourceHeight;
        _width = (double)width / _sourceWidth; _height = (double)height / _sourceHeight;
        // Raised also when nothing changed, so a box that held a value out of range shows the kept one.
        foreach (string property in new[] { nameof(PixelLeft), nameof(PixelTop), nameof(PixelWidth), nameof(PixelHeight), nameof(PlaceHint) })
            Raise(property);
        if (!same) _changed(this);
    }
}

/// <summary>A rectangle drawn over the Texture view for an area added by hand, in fractions of the texture.</summary>
/// <param name="Selected">True for the selected area: it is drawn in the selection colour with corner handles.</param>
/// <param name="Band">True for the rectangle being drawn.</param>
public sealed record AreaOutline(double X, double Y, double Width, double Height, string Label, bool Selected, bool Handles, bool Band);

/// <summary>One pattern image of the skin with its size and mix controls.</summary>
public sealed class PatternImageItem : ObservableObject
{
    private readonly Action<PatternImageItem> _changed;
    private double _scale, _mix;
    private Rgb _mixColor;

    public PatternImageItem(int index, string title, string fileLabel, bool hasFile, BitmapSource? thumbnail, PatternImage image,
        Action<PatternImageItem> changed, Action<PatternImageItem> replace, Action<PatternImageItem> remove)
    {
        Index = index;
        Title = title;
        FileLabel = fileLabel;
        HasFile = hasFile;
        Thumbnail = thumbnail;
        _scale = image.Scale;
        _mix = image.Mix;
        _mixColor = image.MixColor;
        _changed = changed;
        ReplaceCommand = new RelayCommand(() => replace(this));
        RemoveCommand = new RelayCommand(() => remove(this), () => HasFile);
    }

    public int Index { get; }
    public string Title { get; }
    public string FileLabel { get; }
    public bool HasFile { get; }
    public BitmapSource? Thumbnail { get; }
    public string ReplaceLabel => HasFile ? "Replace" : "Choose image";
    public ICommand ReplaceCommand { get; }
    public ICommand RemoveCommand { get; }

    /// <summary>Size of the image on the texture. 1 draws one image pixel on one pixel of a 4096-pixel texture.</summary>
    public double Scale { get => _scale; set { if (Set(ref _scale, value)) _changed(this); } }

    /// <summary>Share of <see cref="MixColor"/> blended into the image.</summary>
    public double Mix { get => _mix; set { if (Set(ref _mix, value)) _changed(this); } }

    public Rgb MixColor { get => _mixColor; set { if (Set(ref _mixColor, value)) _changed(this); } }

    public override string ToString() => Title;
}

/// <summary>One stamp image that was read, with a command that places a stamp of it.</summary>
public sealed class StampImageItem(string path, BitmapSource? thumbnail, string detail, Action<string> place)
{
    public string Path { get; } = path;
    public string Name { get; } = System.IO.Path.GetFileName(path);
    public BitmapSource? Thumbnail { get; } = thumbnail;

    /// <summary>Says how often the image is placed on the skin.</summary>
    public string Detail { get; } = detail;

    public ICommand PlaceCommand { get; } = new RelayCommand(() => place(path));
}

/// <summary>Placement controls of one stamp.</summary>
public sealed class StampItem : ObservableObject
{
    private readonly Action<StampItem> _changed;
    private readonly Action<StampItem, int> _toSheet;
    private readonly Func<(int Width, int Height)> _sourceSize;
    private readonly Func<SkinStamp, double> _aspect;
    private readonly string _path;
    private readonly int _sheet;
    private string _name;
    private double _x, _y, _size, _rotation;
    private bool _flip, _removeBackground, _clip, _isActive, _locked, _hidden;
    private StampPreset? _preset;

    public StampItem(SkinStamp stamp, int number, int count, IReadOnlyList<StampPreset> presets, IReadOnlyList<string> sheets,
        int sheet, Func<(int Width, int Height)> sourceSize, Func<SkinStamp, double> aspect, Action<StampItem> changed,
        Action<StampItem> remove, Action<StampItem> duplicate, Action<StampItem> activate, Action<StampItem, int> move,
        Action<StampItem, int> toSheet)
    {
        _changed = changed;
        _toSheet = toSheet;
        _sourceSize = sourceSize;
        _aspect = aspect;
        _path = stamp.ImagePath;
        _name = stamp.Name ?? "";
        _sheet = sheet;
        Number = number;
        Presets = presets;
        Sheets = sheets;
        _x = stamp.X; _y = stamp.Y; _size = stamp.Size; _rotation = stamp.Rotation;
        _flip = stamp.Flip; _removeBackground = stamp.RemoveBackground; _clip = !stamp.AcrossParts;
        _locked = stamp.Locked; _hidden = stamp.Hidden;
        RemoveCommand = new RelayCommand(() => remove(this));
        DuplicateCommand = new RelayCommand(() => duplicate(this));
        ActivateCommand = new RelayCommand(() => activate(this));
        ForwardCommand = new RelayCommand(() => move(this, 1), () => Number < count);
        BackwardCommand = new RelayCommand(() => move(this, -1), () => Number > 1);
    }

    /// <summary>Number of the stamp in the list and in the grid of the Texture view, starting at 1.</summary>
    public int Number { get; }

    public string FileName => Path.GetFileName(_path);

    /// <summary>Label of the stamp. Empty shows the file name.</summary>
    public string Name
    {
        get => _name;
        set { if (Set(ref _name, value ?? "")) { Raise(nameof(Title)); _changed(this); } }
    }

    public string Title => _name.Length > 0 ? $"{Number}. {_name}" : $"{Number}. {FileName}";

    /// <summary>Placements known for the texture, such as the sides of the hull.</summary>
    public IReadOnlyList<StampPreset> Presets { get; }

    public bool HasPresets => Presets.Count > 0;

    /// <summary>Titles of the textures of the skin.</summary>
    public IReadOnlyList<string> Sheets { get; }

    public bool HasSheets => Sheets.Count > 1;

    /// <summary>Texture the stamp is on. Setting another one moves the stamp there.</summary>
    public int Sheet
    {
        get => _sheet;
        set { if (value >= 0 && value != _sheet) _toSheet(this, value); }
    }

    /// <summary>Preset applied last. Setting it moves the stamp there.</summary>
    public StampPreset? Preset
    {
        get => _preset;
        set
        {
            if (value is null || value == _preset || _locked) return;
            _preset = value;
            _x = value.X; _y = value.Y; _size = value.Size; _rotation = value.Rotation; _flip = value.Flip;
            if (_name.Length == 0 || Presets.Any(p => p.Name == _name)) _name = value.Name;
            foreach (string property in new[] { nameof(Preset), nameof(X), nameof(Y), nameof(Size), nameof(Rotation), nameof(Flip),
                         nameof(Name), nameof(Title), nameof(PixelX), nameof(PixelY), nameof(PixelHeight) }) Raise(property);
            _changed(this);
        }
    }

    public ICommand RemoveCommand { get; }
    public ICommand DuplicateCommand { get; }
    public ICommand ActivateCommand { get; }

    /// <summary>Draws the stamp one place later, over the stamp that follows it.</summary>
    public ICommand ForwardCommand { get; }

    /// <summary>Draws the stamp one place earlier, under the stamp before it.</summary>
    public ICommand BackwardCommand { get; }

    public double X { get => _x; set { if (Set(ref _x, value)) Moved(nameof(PixelX)); } }
    public double Y { get => _y; set { if (Set(ref _y, value)) Moved(nameof(PixelY)); } }
    public double Size { get => _size; set { if (Set(ref _size, value)) Moved(nameof(PixelHeight)); } }
    public double Rotation { get => _rotation; set { if (Set(ref _rotation, value)) _changed(this); } }
    public bool Flip { get => _flip; set { if (Set(ref _flip, value)) _changed(this); } }
    public bool RemoveBackground { get => _removeBackground; set { if (Set(ref _removeBackground, value)) _changed(this); } }

    /// <summary>Centre of the stamp in pixels of the source texture, from its left edge.</summary>
    public int PixelX
    {
        get => (int)Math.Round(_x * _sourceSize().Width);
        set => X = Math.Clamp(value / (double)Math.Max(1, _sourceSize().Width), 0, 1);
    }

    /// <summary>Centre of the stamp in pixels of the source texture, from its top edge.</summary>
    public int PixelY
    {
        get => (int)Math.Round(_y * _sourceSize().Height);
        set => Y = Math.Clamp(value / (double)Math.Max(1, _sourceSize().Height), 0, 1);
    }

    /// <summary>Height of the stamp in pixels of the source texture.</summary>
    public int PixelHeight
    {
        get => (int)Math.Round(_size * _sourceSize().Height);
        set => Size = Math.Clamp(value / (double)Math.Max(1, _sourceSize().Height), 0.005, 1);
    }

    /// <summary>Width of the stamp image divided by its height.</summary>
    public double Aspect => _aspect(ToStamp());

    /// <summary>True to keep the stamp on the part of the ship under its centre.</summary>
    public bool Clip { get => _clip; set { if (Set(ref _clip, value)) _changed(this); } }

    /// <summary>True to keep the pointer and the placement controls from changing the stamp.</summary>
    public bool Locked
    {
        get => _locked;
        set { if (Set(ref _locked, value)) { Raise(nameof(CanEdit)); _changed(this); } }
    }

    /// <summary>False while the stamp is locked: its placement controls are turned off.</summary>
    public bool CanEdit => !_locked;

    /// <summary>True to leave the stamp out of the texture and keep its placement.</summary>
    public bool Hidden { get => _hidden; set { if (Set(ref _hidden, value)) { Raise(nameof(Shown)); _changed(this); } } }

    public bool Shown { get => !_hidden; set => Hidden = !value; }

    /// <summary>True for the selected stamp: the one a drag in the Texture view or on the ship changes.</summary>
    public bool IsActive { get => _isActive; set => Set(ref _isActive, value); }

    private void Moved(string pixelProperty)
    {
        Raise(pixelProperty);
        if (_preset is not null)
        {
            _preset = null;
            Raise(nameof(Preset));
        }
        _changed(this);
    }

    /// <summary>Sets both coordinates and reports one change.</summary>
    public void MoveTo(double x, double y)
    {
        bool moved = Set(ref _x, x, nameof(X));
        moved |= Set(ref _y, y, nameof(Y));
        if (!moved) return;
        Raise(nameof(PixelY));
        Moved(nameof(PixelX));
    }

    public SkinStamp ToStamp() =>
        new(_path, _x, _y, _size, _rotation, _flip, _removeBackground, !_clip, _name.Length > 0 ? _name : null, _locked, _hidden);
}

/// <summary>One file a build wrote.</summary>
public sealed record BuildFileRow(string Path, string Detail);

/// <summary>Stamp images read from disk and their prepared versions. Safe to use from the render thread.</summary>
public sealed class StampLibrary
{
    private const int MaxSide = 2048;
    private readonly object _gate = new();
    private readonly Dictionary<string, PixelBuffer> _images = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<(string Path, bool Removed), PixelBuffer> _prepared = [];
    private readonly List<string> _order = [];

    /// <summary>Reads an image file, replacing an earlier copy of the same path.</summary>
    public void Load(string path)
    {
        var image = ImageIO.Load(path, out _);
        int longest = Math.Max(image.Width, image.Height);
        if (longest > MaxSide) image = image.Resize(Math.Max(1, image.Width * MaxSide / longest), Math.Max(1, image.Height * MaxSide / longest));
        lock (_gate)
        {
            if (!_images.ContainsKey(path)) _order.Add(path);
            _images[path] = image;
            foreach (var key in _prepared.Keys.Where(k => string.Equals(k.Path, path, StringComparison.OrdinalIgnoreCase)).ToList())
                _prepared.Remove(key);
        }
    }

    /// <summary>Paths of the images read so far, in the order they were first read.</summary>
    public IReadOnlyList<string> Paths
    {
        get { lock (_gate) return [.. _order]; }
    }

    /// <summary>The image of a path reduced to fit a square of the given side, or null when it was not read.</summary>
    public PixelBuffer? Thumbnail(string path, int side)
    {
        PixelBuffer? image;
        lock (_gate)
        {
            if (!_images.TryGetValue(path, out image)) return null;
        }
        int longest = Math.Max(image.Width, image.Height);
        return longest <= side ? image : image.Resize(Math.Max(1, image.Width * side / longest), Math.Max(1, image.Height * side / longest));
    }

    /// <summary>Returns the image of a stamp, cut out as the stamp asks, or null when its file was not loaded.</summary>
    public PixelBuffer? Resolve(SkinStamp stamp)
    {
        var key = (stamp.ImagePath.ToUpperInvariant(), stamp.RemoveBackground);
        PixelBuffer? image;
        lock (_gate)
        {
            if (_prepared.TryGetValue(key, out var ready)) return ready;
            if (!_images.TryGetValue(stamp.ImagePath, out image)) return null;
        }
        var cut = Stamps.Cutout(image, stamp.RemoveBackground);
        lock (_gate) _prepared[key] = cut;
        return cut;
    }

    /// <summary>
    /// Width divided by height of a stamp's image: of the cut-out version once a render has prepared it, of the
    /// file before that, and 1 when the file was not loaded.
    /// </summary>
    public double Aspect(SkinStamp stamp)
    {
        lock (_gate)
        {
            if (_prepared.TryGetValue((stamp.ImagePath.ToUpperInvariant(), stamp.RemoveBackground), out var ready))
                return ready.Width / (double)Math.Max(1, ready.Height);
            return _images.TryGetValue(stamp.ImagePath, out var image) ? image.Width / (double)Math.Max(1, image.Height) : 1;
        }
    }
}

/// <summary>Pattern images read from disk. Safe to use from the render thread.</summary>
public sealed class PatternLibrary
{
    private const int MaxSide = 4096;
    private readonly object _gate = new();
    private readonly Dictionary<string, PixelBuffer> _images = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>Reads an image file, replacing an earlier copy of the same path.</summary>
    public PixelBuffer Load(string path)
    {
        var image = ImageIO.Load(path, out _);
        int longest = Math.Max(image.Width, image.Height);
        if (longest > MaxSide) image = image.Resize(Math.Max(1, image.Width * MaxSide / longest), Math.Max(1, image.Height * MaxSide / longest));
        lock (_gate) _images[path] = image;
        return image;
    }

    /// <summary>Returns the image read from a path, or null when it was not loaded.</summary>
    public PixelBuffer? Resolve(string path)
    {
        if (string.IsNullOrEmpty(path)) return null;
        lock (_gate) return _images.TryGetValue(path, out var image) ? image : null;
    }
}

/// <summary>One mesh of the model in the mesh list of the Files step.</summary>
public sealed class MeshItem(MeshInfo info, MeshPart part, Action<MeshItem> changed) : ObservableObject
{
    public MeshInfo Info { get; } = info;
    public MeshPart Part { get; } = part;
    public string Name => Info.Name;

    /// <summary>The node path, when it says more than the name.</summary>
    public string Path => Info.NodePath == Info.Name ? "" : Info.NodePath;
    public bool HasPath => Path.Length > 0;

    public string Detail =>
        $"{Info.Triangles:N0} triangles · {(Info.Material.Length > 0 ? Info.Material : "no material")} · "
        + (Info.NoTexture ? "no texture" : $"{Info.TextureWidth} × {Info.TextureHeight}");

    public string Flags { get; } = string.Join(" · ", MeshCleanup.Flags(info));
    public bool HasFlags => Flags.Length > 0;

    /// <summary>The colour of the mesh in the preview with a colour per mesh.</summary>
    public System.Windows.Media.Brush Color { get; } = MeshBrush(info.Index);

    private static System.Windows.Media.Brush MeshBrush(int index)
    {
        var color = MeshColors.ForIndex(index);
        var brush = new System.Windows.Media.SolidColorBrush(System.Windows.Media.Color.FromRgb(color.R, color.G, color.B));
        brush.Freeze();
        return brush;
    }

    /// <summary>Text the filter of the list is compared with.</summary>
    public string SearchText { get; } = $"{info.Name} {info.NodePath} {info.Material} {string.Join(' ', MeshCleanup.Flags(info))}";

    public bool Shown
    {
        get => !Part.Hidden;
        set
        {
            if (value == !Part.Hidden) return;
            Part.Hidden = !value;
            Raise();
            changed(this);
        }
    }

    /// <summary>Reads the state again after the part was changed from outside.</summary>
    public void Refresh() => Raise(nameof(Shown));
}

/// <summary>One color texture of the loaded model in the Files step, with the texture of the skin that covers it.</summary>
public sealed class ModelTextureItem : ObservableObject
{
    private readonly Action<ModelTextureItem> _fillChanged, _ticked;
    private FillOption? _fill;
    private bool _isTicked;

    public ModelTextureItem(ModelTexture texture, int sheetIndex, IReadOnlyList<FillOption> options, FillOption? fill, bool ticked,
        Action<ModelTextureItem> fillChanged, Action<ModelTextureItem> tickedChanged)
    {
        Texture = texture;
        SheetIndex = sheetIndex;
        Options = options;
        _fill = fill;
        _isTicked = ticked && sheetIndex >= 0;
        _fillChanged = fillChanged;
        _ticked = tickedChanged;
    }

    public ModelTexture Texture { get; }
    public string Key => Texture.Key;

    /// <summary>Index of the texture of the skin that covers this texture of the model, or -1.</summary>
    public int SheetIndex { get; }

    public bool IsAdded => SheetIndex >= 0;
    public string Status => IsAdded ? "Added" : "Missing";

    public string Detail => $"{Texture.Parts.Count} mesh{(Texture.Parts.Count == 1 ? "" : "es")} · {Texture.Triangles:N0} triangles"
                            + (Texture.Shared ? " · gun or equipment" : "");

    /// <summary>Says that the game can use the texture on other ships, for gun and equipment textures that are added.</summary>
    public string SharedNote => Texture.Shared && IsAdded ? "The game may use this texture on other ships too: the skin changes it there as well." : "";
    public bool HasSharedNote => SharedNote.Length > 0;

    public IReadOnlyList<FillOption> Options { get; }

    /// <summary>What the paint of the texture is filled with. Only for an added texture.</summary>
    public FillOption? Fill
    {
        get => _fill;
        set
        {
            if (value is null || !IsAdded || !Set(ref _fill, value)) return;
            _fillChanged(this);
        }
    }

    /// <summary>True to include the texture in a fill set for several textures.</summary>
    public bool IsTicked
    {
        get => _isTicked;
        set
        {
            if (!Set(ref _isTicked, value && IsAdded)) return;
            _ticked(this);
        }
    }

    public override string ToString() => Key;
}
