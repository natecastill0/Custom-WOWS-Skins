using System.Collections.ObjectModel;
using System.Diagnostics;
using System.IO;
using System.Windows.Input;
using System.Windows.Media.Imaging;
using Microsoft.Win32;
using WorldOfSkins.Core;

namespace WorldOfSkins.App.ViewModels;

public sealed class PatternOption(PatternKind kind, string name, string description) : ObservableObject
{
    private BitmapSource? _thumbnail;
    public PatternKind Kind { get; } = kind;
    public string Name { get; } = name;
    public string Description { get; } = description;
    public BitmapSource? Thumbnail { get => _thumbnail; set => Set(ref _thumbnail, value); }
}

public sealed record FormatOption(string Name, ExportFormat Value);

public sealed class StudioViewModel : ObservableObject
{
    private const int PreviewLongSide = 2048;
    private readonly MainViewModel _main;
    private readonly Random _random = new();
    private CancellationTokenSource? _renderCts;
    private CancellationTokenSource? _thumbCts;
    private PixelBuffer? _baseTexture;
    private string? _skinTarget;
    private PixelBuffer? _basePreview;
    private PixelBuffer? _baseDraft;
    private BitmapSource? _texture;
    private ShipModel _model;
    private Palette? _selectedPalette;
    private bool _show3D = true;
    private bool _autoRotate;
    private bool _isBusy;
    private bool _loading;
    private bool _syncingRegions;
    private bool _sourceExpanded;
    private IReadOnlyList<RegionToggle> _regionItems = [];
    private readonly StampLibrary _stampImages = new();
    private IReadOnlyList<StampItem> _stampItems = [];
    private StampItem? _activeStamp;
    private bool _syncingStamps;
    private bool _stampsExpanded;
    private IslandMap? _islands;
    private CancellationTokenSource? _islandsCts;
    private IReadOnlyList<ModelEntry> _modelFiles = [];
    private ModelEntry? _selectedModelFile;
    private string? _modelsFolderOverride;

    public StudioViewModel(MainViewModel main)
    {
        _main = main;
        _model = ShipBuilder.Build(Recipe.Hull);
        Patterns =
        [
            new(PatternKind.Dazzle, "Dazzle", "Striped polygons"),
            new(PatternKind.Splinter, "Splinter", "Angular shards"),
            new(PatternKind.Disruptive, "Disruptive", "Organic patches"),
            new(PatternKind.Bands, "Bands", "Graded horizontal bands"),
            new(PatternKind.Tiger, "Tiger", "Broken stripes"),
            new(PatternKind.Digital, "Digital", "Pixel blocks"),
            new(PatternKind.Hex, "Hex", "Hexagon clusters"),
            new(PatternKind.Solid, "Solid", "Single color"),
        ];

        RandomizeCommand = new RelayCommand(Randomize);
        NewSeedCommand = new RelayCommand(() => Recipe.Seed = _random.Next(1, 100000));
        NewCommand = new RelayCommand(NewSkin);
        SaveCommand = new RelayCommand(Save);
        ImportTextureCommand = new RelayCommand(ImportTexture);
        ClearTextureCommand = new RelayCommand(ClearTexture, () => HasBaseTexture);
        ImportModelCommand = new RelayCommand(ImportModel);
        AddStampCommand = new RelayCommand(AddStamp);
        ResetGradeCommand = new RelayCommand(() => { Recipe.Saturation = 1; Recipe.Gamma = 1; Recipe.Contrast = 1; }, () => Recipe.HasGrade);
        ClearModelCommand = new RelayCommand(ClearModel, () => HasCustomModel);
        ChooseModelsFolderCommand = new RelayCommand(ChooseModelsFolder);
        OpenModelsFolderCommand = new RelayCommand(OpenModelsFolder);
        ExportCommand = new RelayCommand(Export, () => !IsBusy);
        InstallCommand = new RelayCommand(InstallToGame, () => !IsBusy);

        Recipe.PropertyChanged += (_, e) => OnRecipeChanged(e.PropertyName);
        Recipe.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(SkinRecipe.Regions) && !_syncingRegions) RebuildRegionItems();
            if (e.PropertyName == nameof(SkinRecipe.Stamps) && !_syncingStamps) RebuildStampItems();
        };
        ScheduleRender();
        ScheduleThumbnails();
        _ = RefreshModelFilesAsync();
    }

    public SkinRecipe Recipe { get; } = new();
    public ObservableCollection<PatternOption> Patterns { get; }
    public IReadOnlyList<Palette> PaletteList => Palettes.All;
    public IReadOnlyList<HullClass> Hulls { get; } = Enum.GetValues<HullClass>();
    public IReadOnlyList<BlendMode> Blends { get; } = Enum.GetValues<BlendMode>();
    public IReadOnlyList<int> Sizes { get; } = [1024, 2048, 4096];
    public IReadOnlyList<FormatOption> Formats { get; } =
    [
        new("DDS · BC3 / DXT5 (with alpha)", ExportFormat.Bc3),
        new("DDS · BC1 / DXT1 (no alpha)", ExportFormat.Bc1),
        new("DDS · uncompressed BGRA", ExportFormat.Bgra8),
        new("PNG", ExportFormat.Png),
    ];

    public MainViewModel Main => _main;
    public ICommand RandomizeCommand { get; }
    public ICommand NewSeedCommand { get; }
    public ICommand NewCommand { get; }
    public ICommand SaveCommand { get; }
    public ICommand ImportTextureCommand { get; }
    public ICommand ClearTextureCommand { get; }
    public ICommand ImportModelCommand { get; }
    public ICommand AddStampCommand { get; }
    public ICommand ResetGradeCommand { get; }
    public ICommand ClearModelCommand { get; }
    public ICommand ChooseModelsFolderCommand { get; }
    public ICommand OpenModelsFolderCommand { get; }
    public ICommand ExportCommand { get; }
    public ICommand InstallCommand { get; }

    /// <summary>Raised when the preview camera should return to its default position.</summary>
    public event EventHandler? ViewResetRequested;

    public BitmapSource? Texture { get => _texture; private set => Set(ref _texture, value); }
    public ShipModel Model
    {
        get => _model;
        private set
        {
            if (!Set(ref _model, value)) return;
            SkinTargets = value.Materials.Where(m => !m.Blend).Select(m => m.TextureKey).Distinct().ToList();
            Raise(nameof(SkinTargets));
            Raise(nameof(HasSkinTargets));
            SkinTarget = PickSkinTarget();
            RebuildIslands();
            SyncSelectedModelFile();
            RaiseSourceState();
        }
    }

    /// <summary>
    /// Textures of an imported model, named after their base colour image. The selected one shows the skin;
    /// the rest keep the images stored in the model.
    /// </summary>
    public IReadOnlyList<string> SkinTargets { get; private set; } = [];
    public bool HasSkinTargets => SkinTargets.Count > 0;
    public string? SkinTarget { get => _skinTarget; set { if (Set(ref _skinTarget, value)) RebuildIslands(); } }

    /// <summary>Number of separate parts found in the texture layout of the imported model. Stamps are kept on one of them.</summary>
    public int IslandCount => _islands?.Count ?? 0;

    /// <summary>
    /// Maps the parts of the imported model that show the skin, so stamps can be kept on one of them.
    /// The built-in hulls project the texture from the side and have no separate parts.
    /// </summary>
    private async void RebuildIslands()
    {
        _islandsCts?.Cancel();
        var cts = _islandsCts = new CancellationTokenSource();
        var token = cts.Token;
        bool hadMap = _islands is not null;
        _islands = null;
        var model = _model;
        string? target = _skinTarget;
        bool byTexture = SkinTargets.Count > 0;
        try
        {
            if (model.HasAuthoredUvs && (!byTexture || target is not null))
            {
                var map = await Task.Run(() => IslandMap.Build(model,
                    part => !byTexture || (part.Material is { Blend: false } material && material.TextureKey == target), 1024, token), token);
                if (token.IsCancellationRequested) return;
                _islands = map.Count > 0 ? map : null;
            }
        }
        catch (OperationCanceledException)
        {
            return;
        }
        catch (Exception ex) when (ex is ArgumentException or InvalidOperationException or OutOfMemoryException or IndexOutOfRangeException)
        {
            AppPaths.Log(ex);
        }
        Raise(nameof(IslandCount));
        if ((hadMap || _islands is not null) && Recipe.Stamps.Length > 0) ScheduleRender();
    }

    /// <summary>Folder whose .glb files are offered as ship models.</summary>
    public string ModelsFolder => _modelsFolderOverride
        ?? (string.IsNullOrWhiteSpace(_main.Settings.ModelsFolder) ? AppPaths.ModelsFolder : _main.Settings.ModelsFolder);

    /// <summary>The .glb files of the models folder.</summary>
    public IReadOnlyList<ModelEntry> ModelFiles => _modelFiles;

    public bool HasModelFiles => _modelFiles.Count > 0;

    public string ModelFilesLabel => _modelFiles.Count switch
    {
        0 => $"No .glb files in {ModelsFolder}",
        1 => $"1 model in {ModelsFolder}",
        _ => $"{_modelFiles.Count} models in {ModelsFolder}",
    };

    /// <summary>Model of the models folder that is loaded. Setting it loads the file.</summary>
    public ModelEntry? SelectedModelFile
    {
        get => _selectedModelFile;
        set
        {
            // The list control reports null while its items are replaced; that does not unload a model.
            if (value is null || value == _selectedModelFile) return;
            _selectedModelFile = value;
            Raise();
            _ = SelectModelFileAsync(value);
        }
    }

    /// <summary>Loads a model of the models folder, as picking it from the list does.</summary>
    public async Task<bool> SelectModelFileAsync(ModelEntry entry)
    {
        if (await LoadModelAsync(entry.Path))
        {
            Show3D = true;
            ViewResetRequested?.Invoke(this, EventArgs.Empty);
            return true;
        }
        SyncSelectedModelFile();
        return false;
    }

    /// <summary>Reads the list of .glb files again. Called on start, when the folder changes, and when the list opens.</summary>
    public async Task RefreshModelFilesAsync()
    {
        string folder = ModelsFolder;
        var files = await Task.Run(() => ModelCatalog.Find(folder));
        if (folder != ModelsFolder) return;
        if (!files.SequenceEqual(_modelFiles))
        {
            _modelFiles = files;
            Raise(nameof(ModelFiles));
            Raise(nameof(HasModelFiles));
        }
        Raise(nameof(ModelFilesLabel));
        SyncSelectedModelFile();
    }

    private void SyncSelectedModelFile()
    {
        string? path = HasCustomModel ? Recipe.ModelPath : null;
        var entry = path is null ? null : _modelFiles.FirstOrDefault(e => string.Equals(e.Path, path, StringComparison.OrdinalIgnoreCase));
        _selectedModelFile = entry;
        Raise(nameof(SelectedModelFile));
    }

    /// <summary>Changes the models folder and reads its files.</summary>
    /// <param name="remember">False to use the folder for this run only.</param>
    public Task SetModelsFolderAsync(string folder, bool remember = true)
    {
        if (remember)
        {
            _modelsFolderOverride = null;
            _main.Settings.ModelsFolder = folder;
            _main.Settings.Save();
        }
        else
        {
            _modelsFolderOverride = folder;
        }
        Raise(nameof(ModelsFolder));
        return RefreshModelFilesAsync();
    }

    private async void ChooseModelsFolder()
    {
        var dialog = new OpenFolderDialog { Title = "Choose the folder with ship models (.glb)" };
        if (Directory.Exists(ModelsFolder)) dialog.InitialDirectory = ModelsFolder;
        if (dialog.ShowDialog() == true) await SetModelsFolderAsync(dialog.FolderName);
    }

    private async void OpenModelsFolder()
    {
        try
        {
            Directory.CreateDirectory(ModelsFolder);
            Process.Start(new ProcessStartInfo { FileName = ModelsFolder, UseShellExecute = true });
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.ComponentModel.Win32Exception
                                       or ArgumentException or NotSupportedException)
        {
            _main.ReportError("Could not open the models folder", ex);
        }
        await RefreshModelFilesAsync();
    }

    private string? PickSkinTarget()
    {
        if (SkinTargets.Count == 0) return null;
        // Game files end in _a for the colour texture; model exports name the same image without the suffix.
        string? stem = Recipe.BaseTexturePath is { } source ? Path.GetFileNameWithoutExtension(source) : null;
        if (!string.IsNullOrEmpty(stem))
        {
            string bare = stem.EndsWith("_a", StringComparison.OrdinalIgnoreCase) ? stem[..^2] : stem;
            foreach (string key in SkinTargets)
            {
                string name = Path.GetFileNameWithoutExtension(key);
                if (name.Equals(stem, StringComparison.OrdinalIgnoreCase) || name.Equals(bare, StringComparison.OrdinalIgnoreCase)) return key;
            }
        }
        // The hull comes first in ship exports.
        return SkinTargets[0];
    }
    public bool IsBusy { get => _isBusy; private set { if (Set(ref _isBusy, value)) CommandManager.InvalidateRequerySuggested(); } }
    public bool AutoRotate { get => _autoRotate; set => Set(ref _autoRotate, value); }

    public bool Show3D
    {
        get => _show3D;
        set { if (Set(ref _show3D, value)) Raise(nameof(ShowFlat)); }
    }

    public bool ShowFlat { get => !_show3D; set => Show3D = !value; }

    public Palette? SelectedPalette
    {
        get => _selectedPalette;
        set
        {
            if (!Set(ref _selectedPalette, value) || value is null) return;
            Recipe.Color1 = value.A; Recipe.Color2 = value.B; Recipe.Color3 = value.C; Recipe.Color4 = value.D;
        }
    }

    public bool HasBaseTexture => _baseTexture is not null;

    /// <summary>Colour areas of the source texture, each with a switch for painting it.</summary>
    public IReadOnlyList<RegionToggle> RegionItems { get => _regionItems; private set { _regionItems = value; Raise(); Raise(nameof(HasRegions)); } }

    public bool HasRegions => _regionItems.Count > 0;

    /// <summary>True while the Source files section is open.</summary>
    public bool SourceExpanded { get => _sourceExpanded; set => Set(ref _sourceExpanded, value); }

    private void RebuildRegionItems() =>
        RegionItems = Recipe.Regions.Select(r => new RegionToggle(r.Color, r.Paint, r.Share, OnRegionToggled)).ToList();

    private void OnRegionToggled()
    {
        _syncingRegions = true;
        Recipe.Regions = _regionItems.Select(i => new PaintRegion(i.Color, i.Paint, i.Share)).ToArray();
        _syncingRegions = false;
    }

    /// <summary>True while the Stamps section is open.</summary>
    public bool StampsExpanded { get => _stampsExpanded; set => Set(ref _stampsExpanded, value); }

    /// <summary>Stamps of the skin, each with its placement controls.</summary>
    public IReadOnlyList<StampItem> StampItems { get => _stampItems; private set { _stampItems = value; Raise(); } }

    private void RebuildStampItems()
    {
        StampItems = Recipe.Stamps.Select(s => new StampItem(s, OnStampChanged, RemoveStamp)).ToList();
        SetActiveStamp(_stampItems.LastOrDefault());
    }

    private void SetActiveStamp(StampItem? item)
    {
        if (ReferenceEquals(_activeStamp, item)) return;
        if (_activeStamp is not null) _activeStamp.IsActive = false;
        _activeStamp = item;
        if (item is not null) item.IsActive = true;
    }

    private void OnStampChanged(StampItem item)
    {
        SetActiveStamp(item);
        _syncingStamps = true;
        Recipe.Stamps = _stampItems.Select(i => i.ToStamp()).ToArray();
        _syncingStamps = false;
    }

    private void RemoveStamp(StampItem item) => Recipe.Stamps = _stampItems.Where(i => !ReferenceEquals(i, item)).Select(i => i.ToStamp()).ToArray();

    /// <summary>Moves the stamp edited last to a point of the texture, given as fractions of its width and height.</summary>
    public void MoveActiveStamp(double x, double y) => _activeStamp?.MoveTo(Math.Clamp(x, 0, 1), Math.Clamp(y, 0, 1));

    private async void AddStamp()
    {
        var dialog = new OpenFileDialog
        {
            Title = "Add stamp image",
            Filter = "Images|*.png;*.jpg;*.jpeg;*.bmp;*.tif;*.tiff;*.dds|All files|*.*",
        };
        if (dialog.ShowDialog() == true) await AddStampFileAsync(dialog.FileName);
    }

    /// <summary>Adds a stamp from an image file at the centre of the texture.</summary>
    public async Task<bool> AddStampFileAsync(string path)
    {
        if (!await LoadStampImageAsync(path)) return false;
        Recipe.Stamps = [.. Recipe.Stamps, new SkinStamp(path, Size: 0.16)];
        StampsExpanded = true;
        return true;
    }

    private async Task<bool> LoadStampImageAsync(string path)
    {
        try
        {
            await Task.Run(() => _stampImages.Load(path));
            return true;
        }
        catch (Exception ex) when (ex is IOException or InvalidDataException or NotSupportedException
                                       or UnauthorizedAccessException or System.Runtime.InteropServices.COMException
                                       or FileFormatException or ArgumentException)
        {
            _main.ReportError("Could not read the stamp image", ex);
            return false;
        }
    }

    /// <summary>Loads a source texture from a file, as the Import texture button does after the file dialog.</summary>
    public async Task<bool> ImportTextureFileAsync(string path)
    {
        if (!await LoadTextureAsync(path, adjustRecipe: true)) return false;
        await LoadMatchingModelAsync();
        ScheduleRender();
        return true;
    }

    /// <summary>
    /// After a texture import without a model: loads the model of the models folder whose name fits the texture.
    /// </summary>
    private async Task LoadMatchingModelAsync()
    {
        if (HasCustomModel) return;
        await RefreshModelFilesAsync();
        if (ModelCatalog.Match(_modelFiles, Recipe.BaseTexturePath) is not { } match) return;
        if (!await LoadModelAsync(match.Path)) return;
        Show3D = true;
        ViewResetRequested?.Invoke(this, EventArgs.Empty);
        _main.Notify(NoticeKind.Info, "Model loaded from the models folder", match.Name);
    }
    public bool HasCustomModel => _model.HasAuthoredUvs;
    public bool UsesBuiltInHull => !HasCustomModel;
    public bool ShowUvHint => HasBaseTexture && !HasCustomModel;

    public string BaseTextureLabel => _baseTexture is null
        ? "None. The pattern is generated on its own."
        : $"{Path.GetFileName(Recipe.BaseTexturePath)} · {_baseTexture.Width} × {_baseTexture.Height}";

    public string ModelLabel => HasCustomModel
        ? $"{Path.GetFileName(Recipe.ModelPath)} · {_model.TriangleCount:N0} triangles"
        : "Built-in hull";

    public string ExportSizeLabel => _baseTexture is null ? "" : $"Matches the source texture: {_baseTexture.Width} × {_baseTexture.Height}";

    public ExportFormat ExportFormat
    {
        get => _main.Settings.ExportFormat;
        set { _main.Settings.ExportFormat = value; _main.Settings.Save(); Raise(); }
    }

    public int ExportSize
    {
        get => _main.Settings.ExportSize;
        set { _main.Settings.ExportSize = value; _main.Settings.Save(); Raise(); }
    }

    public bool ExportSquare
    {
        get => _main.Settings.ExportSquare;
        set { _main.Settings.ExportSquare = value; _main.Settings.Save(); Raise(); }
    }

    public bool ExportMipmaps
    {
        get => _main.Settings.ExportMipmaps;
        set { _main.Settings.ExportMipmaps = value; _main.Settings.Save(); Raise(); }
    }

    public bool HasOriginalFiles => GroupPlan().Any(f => f.Original is not null);

    public string InstallNote
    {
        get
        {
            IReadOnlyList<string> siblings;
            IReadOnlyList<GameTextureSet.GroupFile> plan;
            try
            {
                siblings = SiblingFiles();
                plan = GroupPlan();
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                return "The files next to the source texture could not be read.";
            }
            var copied = plan.Where(f => f.Original is not null).Select(f => f.Extension).ToList();
            var generated = plan.Where(f => f.Original is null).Select(f => f.Extension).ToList();
            if (copied.Count > 0 && generated.Count == 0)
                return $"Writes {string.Join(", ", copied)} with the headers and sizes of the files next to the source texture.";
            if (copied.Count > 0)
                return $"Writes {string.Join(", ", copied)} with the header of the file next to the source texture, and "
                    + $"{string.Join(", ", generated)} with generated headers of the same layout. The client needs every file of the group replaced.";
            return siblings.Count > 0
                ? "The files next to the source texture are not an original group (same size under several extensions, or no mip chain in the .dds file). The standard layout is written instead."
                : "No game files next to the source texture. Import the unpacked .dds file of the ship so the installed files match the originals.";
        }
    }

    public bool InstallMipSet
    {
        get => _main.Settings.InstallMipSet;
        set { _main.Settings.InstallMipSet = value; _main.Settings.Save(); Raise(); }
    }

    private void RaiseSourceState()
    {
        foreach (string name in new[] { nameof(HasBaseTexture), nameof(HasCustomModel), nameof(UsesBuiltInHull),
                     nameof(ShowUvHint), nameof(BaseTextureLabel), nameof(ModelLabel), nameof(ExportSizeLabel),
                     nameof(HasOriginalFiles), nameof(InstallNote) }) Raise(name);
        CommandManager.InvalidateRequerySuggested();
    }

    private void OnRecipeChanged(string? property)
    {
        if (_loading) return;
        switch (property)
        {
            case nameof(SkinRecipe.Name):
            case nameof(SkinRecipe.TargetPath):
            case nameof(SkinRecipe.PaintDecks):
            case nameof(SkinRecipe.DeckColor):
            case nameof(SkinRecipe.BaseTexturePath):
            case nameof(SkinRecipe.ModelPath):
            case nameof(SkinRecipe.FlipModelV):
                break;
            case nameof(SkinRecipe.Hull):
                if (!HasCustomModel) Model = ShipBuilder.Build(Recipe.Hull);
                break;
            default:
                ScheduleRender();
                break;
        }
        if (property is nameof(SkinRecipe.Color1) or nameof(SkinRecipe.Color2) or nameof(SkinRecipe.Color3)
            or nameof(SkinRecipe.Color4) or nameof(SkinRecipe.ColorCount)) ScheduleThumbnails();
    }

    private (int Width, int Height) PreviewSize()
    {
        if (_baseTexture is not { } b) return (PreviewLongSide, PreviewLongSide / ShipBuilder.TextureAspect);
        double k = Math.Min(1.0, (double)PreviewLongSide / Math.Max(b.Width, b.Height));
        return (Math.Max(4, (int)(b.Width * k)), Math.Max(4, (int)(b.Height * k)));
    }

    /// <summary>Renders a quick draft, then a full-quality preview once input settles.</summary>
    private async void ScheduleRender()
    {
        _renderCts?.Cancel();
        var cts = _renderCts = new CancellationTokenSource();
        var token = cts.Token;
        var snapshot = Recipe.Clone();
        var (width, height) = PreviewSize();
        var basePreview = _basePreview;
        var baseDraft = _baseDraft;
        var islands = _islands;
        try
        {
            int dw = Math.Max(4, width / 2), dh = Math.Max(4, height / 2);
            var draft = await Task.Run(() => SkinRenderer.Render(snapshot, dw, dh, baseDraft, 1, token, _stampImages.Resolve, islands), token);
            if (token.IsCancellationRequested) return;
            Texture = ImageIO.ToBitmap(draft);
            await Task.Delay(160, token);
            var full = await Task.Run(() => SkinRenderer.Render(snapshot, width, height, basePreview, 3, token, _stampImages.Resolve, islands), token);
            if (token.IsCancellationRequested) return;
            Texture = ImageIO.ToBitmap(full);
        }
        catch (OperationCanceledException) { }
        catch (Exception ex)
        {
            _main.ReportError("Preview failed", ex);
        }
    }

    private async void ScheduleThumbnails()
    {
        _thumbCts?.Cancel();
        var cts = _thumbCts = new CancellationTokenSource();
        var token = cts.Token;
        var colors = Recipe.Clone();
        try
        {
            await Task.Delay(220, token);
            foreach (var option in Patterns)
            {
                var recipe = new SkinRecipe
                {
                    Pattern = option.Kind, ColorCount = colors.ColorCount, Seed = 11, Scale = 1.5,
                    Color1 = colors.Color1, Color2 = colors.Color2, Color3 = colors.Color3, Color4 = colors.Color4,
                    Fade = 0, Rust = 0, Grime = 0, Plating = 0, Distortion = 0.1,
                };
                var image = await Task.Run(() => SkinRenderer.Render(recipe, 200, 112, null, 2, token), token);
                if (token.IsCancellationRequested) return;
                option.Thumbnail = ImageIO.ToBitmap(image);
            }
        }
        catch (OperationCanceledException) { }
        catch (Exception ex)
        {
            AppPaths.Log(ex);
        }
    }

    private void Randomize()
    {
        var kinds = Patterns.Select(p => p.Kind).Where(k => k != PatternKind.Solid).ToArray();
        Recipe.Pattern = kinds[_random.Next(kinds.Length)];
        Recipe.Seed = _random.Next(1, 100000);
        Recipe.Scale = Math.Round(0.6 + _random.NextDouble() * 1.4, 2);
        Recipe.Rotation = Recipe.Pattern is PatternKind.Bands ? 0 : _random.Next(-30, 31);
        Recipe.Complexity = Math.Round(0.25 + _random.NextDouble() * 0.6, 2);
        Recipe.Distortion = Math.Round(_random.NextDouble() * 0.35, 2);
        SelectedPalette = PaletteList[_random.Next(PaletteList.Count)];
    }

    public void NewSkin()
    {
        _loading = true;
        Recipe.CopyFrom(new SkinRecipe());
        _loading = false;
        _selectedPalette = null; Raise(nameof(SelectedPalette));
        SetBaseTexture(null, null);
        Model = ShipBuilder.Build(Recipe.Hull);
        Show3D = true;
        ScheduleRender();
        ScheduleThumbnails();
        ViewResetRequested?.Invoke(this, EventArgs.Empty);
    }

    /// <summary>Replaces the current recipe and reloads its texture and model files.</summary>
    public async void LoadRecipe(SkinRecipe recipe)
    {
        _loading = true;
        Recipe.CopyFrom(recipe);
        _loading = false;
        _selectedPalette = null; Raise(nameof(SelectedPalette));
        SetBaseTexture(null, null);
        Model = ShipBuilder.Build(Recipe.Hull);

        string? texturePath = recipe.BaseTexturePath, modelPath = recipe.ModelPath;
        if (!string.IsNullOrEmpty(texturePath))
        {
            if (File.Exists(texturePath)) await LoadTextureAsync(texturePath, adjustRecipe: false);
            else _main.Notify(NoticeKind.Warning, "Source texture is missing", texturePath);
        }
        if (!string.IsNullOrEmpty(modelPath))
        {
            if (File.Exists(modelPath)) await LoadModelAsync(modelPath);
            else _main.Notify(NoticeKind.Warning, "Model file is missing", modelPath);
        }
        foreach (string stampPath in recipe.Stamps.Select(s => s.ImagePath).Distinct(StringComparer.OrdinalIgnoreCase))
        {
            if (File.Exists(stampPath)) await LoadStampImageAsync(stampPath);
            else _main.Notify(NoticeKind.Warning, "Stamp image is missing", stampPath);
        }
        Show3D = !ShowUvHint;
        ScheduleRender();
        ScheduleThumbnails();
        ViewResetRequested?.Invoke(this, EventArgs.Empty);
    }

    private void SetBaseTexture(PixelBuffer? texture, string? path)
    {
        _baseTexture = texture;
        _basePreview = null;
        _baseDraft = null;
        if (texture is not null)
        {
            var (w, h) = PreviewSize();
            _basePreview = texture.Resize(w, h);
            _baseDraft = _basePreview.Resize(Math.Max(4, w / 2), Math.Max(4, h / 2));
        }
        _loading = true;
        Recipe.BaseTexturePath = path;
        _loading = false;
        RaiseSourceState();
    }

    private async void ImportTexture()
    {
        var dialog = new OpenFileDialog
        {
            Title = "Import source texture",
            Filter = "Textures|*.dds;*.dd0;*.dd1;*.dd2;*.png;*.jpg;*.jpeg;*.bmp;*.tif;*.tiff|All files|*.*",
        };
        if (dialog.ShowDialog() == true) await ImportTextureFileAsync(dialog.FileName);
    }

    private async Task<bool> LoadTextureAsync(string path, bool adjustRecipe)
    {
        IsBusy = true;
        try
        {
            // The .dds file of a game texture holds only the smallest size; work from the largest file of the group.
            path = GameTextureSet.LargestSibling(path);
            DdsFormat? format = null;
            var image = await Task.Run(() => ImageIO.Load(path, out format));
            SetBaseTexture(image, path);
            if (HasSkinTargets) SkinTarget = PickSkinTarget();
            if (adjustRecipe || Recipe.Regions.Length == 0)
            {
                // Find the texture's colour areas. On import, limit the pattern to the hull paint.
                var regions = await Task.Run(() => PaintRegions.Detect(image));
                _loading = true;
                Recipe.Regions = regions;
                if (adjustRecipe) Recipe.RegionMask = regions.Length > 1;
                _loading = false;
            }
            if (adjustRecipe) SourceExpanded = true;
            if (adjustRecipe)
            {
                _loading = true;
                Recipe.Plating = 0;
                Recipe.TargetPath = ModInstaller.DeriveRelativePath(path) ?? ModInstaller.GuessRelativePath(path) ?? Recipe.TargetPath;
                _loading = false;
                if (format is DdsFormat.Bc1) ExportFormat = ExportFormat.Bc1;
                else if (format is DdsFormat.Bc3) ExportFormat = ExportFormat.Bc3;
                if (ShowUvHint) Show3D = false;
                if (path.Replace('\\', '/').Contains("/res_mods/", StringComparison.OrdinalIgnoreCase))
                {
                    _main.Notify(NoticeKind.Warning, "Texture comes from res_mods",
                        "Files in res_mods may already be modified. Import the texture from unpacked game files instead.");
                }
            }
            return true;
        }
        catch (Exception ex) when (ex is IOException or InvalidDataException or NotSupportedException
                                       or UnauthorizedAccessException or System.Runtime.InteropServices.COMException
                                       or FileFormatException or ArgumentException)
        {
            _main.ReportError("Could not read the texture", ex);
            return false;
        }
        finally
        {
            IsBusy = false;
        }
    }

    private void ClearTexture()
    {
        SetBaseTexture(null, null);
        _loading = true;
        Recipe.Regions = [];
        Recipe.RegionMask = false;
        _loading = false;
        Show3D = true;
        ScheduleRender();
    }

    private async void ImportModel()
    {
        var dialog = new OpenFileDialog
        {
            Title = "Import ship model",
            Filter = "3D models|*.glb;*.obj|Binary glTF|*.glb|Wavefront OBJ|*.obj|All files|*.*",
        };
        if (dialog.ShowDialog() != true) return;
        if (await LoadModelAsync(dialog.FileName))
        {
            Show3D = true;
            ViewResetRequested?.Invoke(this, EventArgs.Empty);
        }
    }

    private async Task<bool> LoadModelAsync(string path)
    {
        IsBusy = true;
        try
        {
            bool flip = Recipe.FlipModelV;
            bool gltf = Path.GetExtension(path).Equals(".glb", StringComparison.OrdinalIgnoreCase);
            var model = await Task.Run(() => gltf ? GltfLoader.Load(path, ImageIO.DecodeModelImage) : ObjLoader.Load(path, flip));
            _loading = true;
            Recipe.ModelPath = path;
            _loading = false;
            Model = model;
            return true;
        }
        catch (Exception ex) when (ex is IOException or InvalidDataException or FormatException or NotSupportedException
                                       or UnauthorizedAccessException or OverflowException or InvalidOperationException
                                       or System.Text.Json.JsonException or OutOfMemoryException)
        {
            _main.ReportError("Could not read the model", ex);
            return false;
        }
        finally
        {
            IsBusy = false;
        }
    }

    /// <summary>Reloads the imported model after the flip setting changes.</summary>
    public async void ReloadModel()
    {
        if (HasCustomModel && Recipe.ModelPath is { } path && File.Exists(path)) await LoadModelAsync(path);
    }

    private void ClearModel()
    {
        _loading = true;
        Recipe.ModelPath = null;
        _loading = false;
        Model = ShipBuilder.Build(Recipe.Hull);
        if (ShowUvHint) Show3D = false;
        ViewResetRequested?.Invoke(this, EventArgs.Empty);
    }

    private (int Width, int Height) FinalSize()
    {
        if (_baseTexture is { } b) return (b.Width, b.Height);
        int size = Sizes.Contains(ExportSize) ? ExportSize : 2048;
        return ExportSquare ? (size, size) : (size, size / ShipBuilder.TextureAspect);
    }

    private PixelBuffer RenderFinal(SkinRecipe snapshot)
    {
        var (w, h) = FinalSize();
        return SkinRenderer.Render(snapshot, w, h, _baseTexture, 3, stampImage: _stampImages.Resolve, islands: _islands);
    }

    private static byte[] Encode(PixelBuffer image, ExportFormat format, bool mipmaps) => format switch
    {
        ExportFormat.Png => Png.Encode(image),
        ExportFormat.Bc1 => Dds.Encode(image, DdsFormat.Bc1, mipmaps),
        ExportFormat.Bgra8 => Dds.Encode(image, DdsFormat.Bgra8, mipmaps),
        _ => Dds.Encode(image, DdsFormat.Bc3, mipmaps),
    };

    /// <summary>
    /// Files to write on install, each with the game file next to the source texture whose header it copies.
    /// Empty without game files next to the source texture.
    /// </summary>
    private IReadOnlyList<GameTextureSet.GroupFile> GroupPlan()
    {
        var siblings = SiblingFiles();
        if (siblings.Count == 0 || _baseTexture is not { } texture) return [];
        try
        {
            return GameTextureSet.Plan(texture.Width, texture.Height, siblings);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return [];
        }
    }

    private IReadOnlyList<string> SiblingFiles()
    {
        string? source = Recipe.BaseTexturePath;
        if (source is null || !GameTextureSet.Extensions.Contains(Path.GetExtension(source).ToLowerInvariant())) return [];
        try
        {
            return GameTextureSet.FindSiblings(source);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return [];
        }
    }

    private string SafeName()
    {
        string name = Path.GetFileNameWithoutExtension(LibraryViewModel.FileFor(Recipe.Name));
        return Recipe.BaseTexturePath is { } source ? Path.GetFileNameWithoutExtension(source) : name;
    }

    private async void Export()
    {
        var format = ExportFormat;
        string ext = format == ExportFormat.Png ? ".png" : ".dds";
        var dialog = new SaveFileDialog
        {
            Title = "Export texture",
            FileName = SafeName() + ext,
            DefaultExt = ext,
            Filter = format == ExportFormat.Png ? "PNG image|*.png" : "DirectDraw Surface|*.dds",
        };
        if (dialog.ShowDialog() != true) return;

        IsBusy = true;
        try
        {
            var snapshot = Recipe.Clone();
            bool mips = ExportMipmaps;
            string file = dialog.FileName;
            await Task.Run(() => File.WriteAllBytes(file, Encode(RenderFinal(snapshot), format, mips)));
            _main.Notify(NoticeKind.Success, "Texture exported", file);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or OutOfMemoryException)
        {
            _main.ReportError("Export failed", ex);
        }
        finally
        {
            IsBusy = false;
        }
    }

    private async void InstallToGame()
    {
        var game = _main.Game.Install;
        if (game is null)
        {
            _main.Notify(NoticeKind.Warning, "Game not found", "Set the World of Warships folder on the Game page.");
            return;
        }

        string relative;
        try
        {
            relative = ModInstaller.NormalizeRelative(Recipe.TargetPath);
        }
        catch (ArgumentException ex)
        {
            _main.Notify(NoticeKind.Warning, "Texture path needed", ex.Message);
            return;
        }

        IsBusy = true;
        try
        {
            var snapshot = Recipe.Clone();
            // Color textures in the client use DXT1; keep DXT5 only when it was selected.
            var format = ExportFormat == ExportFormat.Bc3 ? DdsFormat.Bc3 : DdsFormat.Bc1;
            bool mipSet = InstallMipSet;
            var plan = GroupPlan();
            string name = Recipe.Name;
            var installer = _main.Game.Installer;
            await Task.Run(() =>
            {
                var top = RenderFinal(snapshot);
                Dictionary<string, byte[]> files;
                if (plan.Any(f => f.Original is not null))
                {
                    // The client rejects files whose header or size differs from its own, so copy both.
                    // Files of the group that have no original next to the texture are written as well.
                    files = GameTextureSet.Build(top, plan, format);
                }
                else if (mipSet)
                {
                    files = GameTextureSet.BuildSynthetic(top, format);
                }
                else
                {
                    files = new() { [".dds"] = Dds.EncodeGame(top, format, mipChain: true, parts: 0) };
                }
                installer.Install(game, name, relative, files);
            });
            _main.Game.RefreshInstalled();
            _main.Notify(NoticeKind.Success, "Skin installed", $"res_mods\\{relative.Replace('/', '\\')} · build {game.Build}");
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or OutOfMemoryException
                                       or InvalidDataException or NotSupportedException)
        {
            _main.ReportError("Install failed", ex);
        }
        finally
        {
            IsBusy = false;
        }
    }

    private async void Save()
    {
        IsBusy = true;
        try
        {
            string file = LibraryViewModel.FileFor(Recipe.Name);
            var snapshot = Recipe.Clone();
            var basePreview = _basePreview;
            var islands = _islands;
            var (w, h) = PreviewSize();
            double k = 480.0 / Math.Max(w, h);
            int tw = Math.Max(4, (int)(w * k)), th = Math.Max(4, (int)(h * k));
            await Task.Run(() =>
            {
                Directory.CreateDirectory(AppPaths.LibraryFolder);
                File.WriteAllText(file, snapshot.ToJson());
                File.WriteAllBytes(Path.ChangeExtension(file, ".png"), Png.Encode(SkinRenderer.Render(snapshot, tw, th, basePreview, 2, stampImage: _stampImages.Resolve, islands: islands)));
            });
            _main.Library.Refresh();
            _main.Notify(NoticeKind.Success, "Saved to library", Path.GetFileName(file));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            _main.ReportError("Save failed", ex);
        }
        finally
        {
            IsBusy = false;
        }
    }
}

/// <summary>Switch for one colour area of the source texture.</summary>
public sealed class RegionToggle(Rgb color, bool paint, double share, Action changed) : ObservableObject
{
    private bool _paint = paint;

    public Rgb Color { get; } = color;
    public double Share { get; } = share;

    public bool Paint
    {
        get => _paint;
        set { if (Set(ref _paint, value)) changed(); }
    }

    public string Label => $"{Color.ToHex()}, {Math.Max(1, Math.Round(Share * 100)):0}% of the texture";
}

/// <summary>Placement controls of one stamp.</summary>
public sealed class StampItem : ObservableObject
{
    private readonly Action<StampItem> _changed;
    private readonly string _path;
    private double _x, _y, _size, _rotation;
    private bool _flip, _removeBackground, _clip, _isActive;

    public StampItem(SkinStamp stamp, Action<StampItem> changed, Action<StampItem> remove)
    {
        _changed = changed;
        _path = stamp.ImagePath;
        _x = stamp.X; _y = stamp.Y; _size = stamp.Size; _rotation = stamp.Rotation;
        _flip = stamp.Flip; _removeBackground = stamp.RemoveBackground; _clip = !stamp.AcrossParts;
        RemoveCommand = new RelayCommand(() => remove(this));
    }

    public string Name => Path.GetFileName(_path);
    public ICommand RemoveCommand { get; }

    public double X { get => _x; set { if (Set(ref _x, value)) _changed(this); } }
    public double Y { get => _y; set { if (Set(ref _y, value)) _changed(this); } }
    public double Size { get => _size; set { if (Set(ref _size, value)) _changed(this); } }
    public double Rotation { get => _rotation; set { if (Set(ref _rotation, value)) _changed(this); } }
    public bool Flip { get => _flip; set { if (Set(ref _flip, value)) _changed(this); } }
    public bool RemoveBackground { get => _removeBackground; set { if (Set(ref _removeBackground, value)) _changed(this); } }

    /// <summary>True to keep the stamp on the part of the ship under its centre.</summary>
    public bool Clip { get => _clip; set { if (Set(ref _clip, value)) _changed(this); } }

    /// <summary>True for the stamp that a click in the Texture view moves.</summary>
    public bool IsActive { get => _isActive; set => Set(ref _isActive, value); }

    /// <summary>Sets both coordinates and reports one change.</summary>
    public void MoveTo(double x, double y)
    {
        bool moved = Set(ref _x, x, nameof(X));
        moved |= Set(ref _y, y, nameof(Y));
        if (moved) _changed(this);
    }

    public SkinStamp ToStamp() => new(_path, _x, _y, _size, _rotation, _flip, _removeBackground, !_clip);
}

/// <summary>Stamp images read from disk and their prepared versions. Safe to use from the render thread.</summary>
public sealed class StampLibrary
{
    private const int MaxSide = 2048;
    private readonly object _gate = new();
    private readonly Dictionary<string, PixelBuffer> _images = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<(string Path, bool Removed), PixelBuffer> _prepared = [];

    /// <summary>Reads an image file, replacing an earlier copy of the same path.</summary>
    public void Load(string path)
    {
        var image = ImageIO.Load(path, out _);
        int longest = Math.Max(image.Width, image.Height);
        if (longest > MaxSide) image = image.Resize(Math.Max(1, image.Width * MaxSide / longest), Math.Max(1, image.Height * MaxSide / longest));
        lock (_gate)
        {
            _images[path] = image;
            foreach (var key in _prepared.Keys.Where(k => string.Equals(k.Path, path, StringComparison.OrdinalIgnoreCase)).ToList())
                _prepared.Remove(key);
        }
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
}
