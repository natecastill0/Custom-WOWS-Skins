using System.Collections.ObjectModel;
using System.Diagnostics;
using System.IO;
using System.Windows.Input;
using System.Windows.Media.Imaging;
using Microsoft.Win32;
using WorldOfSkins.Core;

namespace WorldOfSkins.App.ViewModels;

/// <summary>
/// The Studio page: the skin being edited, its textures, the preview, and the four steps Files, Look, Placement,
/// and Build. A skin covers one texture or several; the texture being edited is the active sheet of the recipe.
/// </summary>
public sealed partial class StudioViewModel : ObservableObject
{
    private const int PreviewLongSide = 2048;

    /// <summary>What the page holds for one texture of the skin besides the values in the recipe.</summary>
    private sealed class SheetState
    {
        /// <summary>The source texture at full size, and reduced for the preview and for the quick draft.</summary>
        public PixelBuffer? Base, Preview, Draft;

        /// <summary>Parts of the model that show this texture, for keeping stamps on one of them.</summary>
        public IslandMap? Islands;

        /// <summary>Which part of the ship draws each piece of this texture on the loaded model, or null.</summary>
        public SurfaceMap? Surfaces;

        public CancellationTokenSource? IslandsCts;

        /// <summary>The maps of the model being built for this texture, or the ones built last.</summary>
        public Task? Maps;

        /// <summary>True while the maps of the model are being built for this texture.</summary>
        public bool Reading;

        /// <summary>
        /// The colour areas as the app found them, before pattern images were given to them. Null once a fill
        /// was changed by hand, and for a texture with a ship profile or from a saved skin.
        /// </summary>
        public PaintRegion[]? Detected;

        /// <summary>Texture of the loaded model that this sheet replaces, or null.</summary>
        public string? Target;

        /// <summary>True when the target was picked by hand.</summary>
        public bool TargetChosen;

        /// <summary>True when the target was found by comparing pictures, because no name of the model fits the file.</summary>
        public bool TargetByPicture;

        /// <summary>The preview rendered last.</summary>
        public BitmapSource? Image;

        /// <summary>The gloss and metal map and the normal map of the game next to the source texture, at preview size.</summary>
        public PixelBuffer? GlossOriginal, NormalOriginal;

        /// <summary>The source texture whose maps <see cref="GlossOriginal"/> and <see cref="NormalOriginal"/> hold.</summary>
        public string? MapsOf;

        /// <summary>The changed maps for the 3D preview, or null when the skin leaves them as they are.</summary>
        public SurfacePreview? Finish;

        /// <summary>The texture without the skin, made when the skin is first hidden.</summary>
        public BitmapSource? Bare;

        /// <summary>True when the preview does not show the current settings.</summary>
        public bool Dirty = true;

        public string? Warning;
    }

    private readonly MainViewModel _main;
    private readonly Random _random = new();
    private readonly List<SheetState> _states = [new()];
    private readonly StampLibrary _stampImages = new();
    private readonly PatternLibrary _patternImages = new();
    private CancellationTokenSource? _renderCts;
    private CancellationTokenSource? _thumbCts;
    private BitmapSource? _texture;
    private IReadOnlyDictionary<string, BitmapSource> _extraSkins = new Dictionary<string, BitmapSource>();
    private ShipModel _model;
    private Palette? _selectedPalette;
    private StudioStep _step = StudioStep.Files;
    private bool _show3D = true;
    private bool _showSkin = true;
    private bool _autoRotate;
    private int _busy;
    // Count the requests to open a skin and to load a model. A load that resumes after a newer request stops
    // without touching the Studio, so the last skin or model asked for is the one shown.
    private int _recipeRequest, _modelRequest;
    private bool _loading;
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
        SaveCommand = new RelayCommand(Save, () => !IsBusy);
        AddFilesCommand = new RelayCommand(AddFiles);
        AddFolderCommand = new RelayCommand(AddFolder);
        ImportModelCommand = new RelayCommand(ImportModel);
        ClearModelCommand = new RelayCommand(ClearModel, () => HasCustomModel);
        ChooseModelsFolderCommand = new RelayCommand(ChooseModelsFolder);
        OpenModelsFolderCommand = new RelayCommand(OpenModelsFolder);
        AddStampCommand = new RelayCommand(AddStamp);
        AddPatternCommand = new RelayCommand(AddPattern);
        MatchColorsCommand = new RelayCommand(MatchColors, () => HasProfile);
        ResetGradeCommand = new RelayCommand(() => { Recipe.Saturation = 1; Recipe.Gamma = 1; Recipe.Contrast = 1; }, () => Recipe.HasGrade);
        ExportCommand = new RelayCommand(Export, () => !IsBusy);
        InstallCommand = new RelayCommand(InstallToGame, () => !IsBusy);
        SaveZipCommand = new RelayCommand(SaveZip, () => !IsBusy);
        SaveFolderCommand = new RelayCommand(SaveFolder, () => !IsBusy);
        NextStepCommand = new RelayCommand(() => Step = (StudioStep)Math.Min((int)Step + 1, (int)StudioStep.Build), () => Step != StudioStep.Build);
        PreviousStepCommand = new RelayCommand(() => Step = (StudioStep)Math.Max((int)Step - 1, 0), () => Step != StudioStep.Files);

        Recipe.PropertyChanged += (_, e) => OnRecipeChanged(e.PropertyName);
        RebuildAllItems();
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

    /// <summary>True to show the explanations under the headings. Set in Settings as <see cref="AppSettings.StudioHelp"/>.</summary>
    public bool ShowHelp => _main.Settings.StudioHelp;

    /// <summary>Tells the panels that <see cref="ShowHelp"/> changed.</summary>
    public void HelpChanged() => Raise(nameof(ShowHelp));
    public ICommand RandomizeCommand { get; }
    public ICommand NewSeedCommand { get; }
    public ICommand NewCommand { get; }
    public ICommand SaveCommand { get; }
    public ICommand AddFilesCommand { get; }
    public ICommand AddFolderCommand { get; }
    public ICommand ImportModelCommand { get; }
    public ICommand ClearModelCommand { get; }
    public ICommand ChooseModelsFolderCommand { get; }
    public ICommand OpenModelsFolderCommand { get; }
    public ICommand AddStampCommand { get; }
    public ICommand AddPatternCommand { get; }
    public ICommand MatchColorsCommand { get; }
    public ICommand ResetGradeCommand { get; }
    public ICommand ExportCommand { get; }
    public ICommand InstallCommand { get; }
    public ICommand SaveZipCommand { get; }
    public ICommand SaveFolderCommand { get; }
    public ICommand NextStepCommand { get; }
    public ICommand PreviousStepCommand { get; }

    /// <summary>Raised when the preview camera should return to its default position.</summary>
    public event EventHandler? ViewResetRequested;

    /// <summary>The step whose options are shown.</summary>
    public StudioStep Step
    {
        get => _step;
        set
        {
            if (!Set(ref _step, value)) return;
            Raise(nameof(NextStepLabel));
            Raise(nameof(HasNextStep));
            Raise(nameof(PickOnModel));
            Raise(nameof(HighlightedPart));
            Raise(nameof(MarkedTextureParts));
            Raise(nameof(PreviewMeshColors));
            Raise(nameof(PreviewWireframe));
            OnStepChangedForAreas();
            CommandManager.InvalidateRequerySuggested();
        }
    }

    public bool HasNextStep => Step != StudioStep.Build;

    public string NextStepLabel => Step switch
    {
        StudioStep.Files => "Next: Look",
        StudioStep.Look => "Next: Placement",
        _ => "Next: Build",
    };

    private int ActiveIndex => Math.Clamp(Recipe.ActiveSheet, 0, _states.Count - 1);
    private SheetState Active => _states[ActiveIndex];

    /// <summary>Preview of the texture being edited.</summary>
    public BitmapSource? Texture { get => _texture; private set => Set(ref _texture, value); }

    /// <summary>Previews of the other textures of the skin, keyed by the texture of the model each one replaces.</summary>
    public IReadOnlyDictionary<string, BitmapSource> ExtraSkins { get => _extraSkins; private set => Set(ref _extraSkins, value); }

    public ShipModel Model
    {
        get => _model;
        private set
        {
            if (!Set(ref _model, value)) return;
            SkinTargets = value.Materials.Where(m => !m.Blend).Select(m => m.TextureKey).Distinct().ToList();
            Raise(nameof(SkinTargets));
            Raise(nameof(HasSkinTargets));
            AssignTargets(reset: true);
            SyncSelectedModelFile();
            RebuildSheetItems();
            RebuildMeshItems();
            RaiseSourceState();
        }
    }

    /// <summary>
    /// Textures of an imported model, named after their base colour image. Each texture of the skin shows on the
    /// one whose name fits its file; the rest keep the images stored in the model.
    /// </summary>
    public IReadOnlyList<string> SkinTargets { get; private set; } = [];
    public bool HasSkinTargets => SkinTargets.Count > 0;

    /// <summary>Texture of the model that shows the texture being edited.</summary>
    public string? SkinTarget
    {
        get => Active.Target;
        set
        {
            // The list control reports null while its items are replaced.
            if (value is null || value == Active.Target) return;
            Active.Target = value;
            Active.TargetChosen = true;
            Active.TargetByPicture = false;
            Raise();
            Raise(nameof(PreviewSkinTarget));
            RebuildIslands(Active);
            PublishSkins();
            RebuildSheetItems();
        }
    }

    /// <summary>Texture of the model that shows the texture being edited in the 3D preview. None while the skin is hidden.</summary>
    public string? PreviewSkinTarget => _showSkin ? Active.Target : null;

    /// <summary>
    /// Number of separate parts found in the layout of the texture being edited on the imported model.
    /// Stamps are kept on one of them.
    /// </summary>
    public int IslandCount => Active.Islands?.Count ?? 0;

    /// <summary>
    /// Picks, for each texture of the skin, the texture of the model with the same name. A texture whose name fits
    /// none goes on the texture of the model that shows the same picture: a model saved by another tool can lose
    /// the image names of the export.
    /// </summary>
    private void AssignTargets(bool reset = false)
    {
        int count = Math.Min(_states.Count, Recipe.SheetCount);
        var keys = new string?[count];
        var kept = new bool[count];
        var byPicture = new bool[count];
        var taken = new HashSet<string>(StringComparer.Ordinal);
        for (int i = 0; i < count; i++)
        {
            var state = _states[i];
            kept[i] = !reset && state.TargetChosen && state.Target is { } chosen && SkinTargets.Contains(chosen);
            keys[i] = kept[i] ? state.Target : ModelCatalog.TextureKey(SkinTargets, Recipe.SheetAt(i).BaseTexturePath);
            if (keys[i] is { } named) taken.Add(named);
        }
        for (int i = 0; i < count; i++)
        {
            if (kept[i] || keys[i] is not null || SkinTargets.Count == 0 || _states[i].Preview is not { } picture) continue;
            string? shown = TextureMatch.Find(TextureMatch.Print(picture), ModelPrints().Where(print => !taken.Contains(print.Key)));
            if (shown is null) continue;
            keys[i] = shown;
            byPicture[i] = true;
            taken.Add(shown);
        }
        for (int i = 0; i < count; i++)
        {
            if (kept[i]) continue;
            var state = _states[i];
            string? key = keys[i];
            // A lone texture that fits nothing goes on the hull, which comes first in ship exports.
            if (key is null && _states.Count == 1 && SkinTargets.Count > 0) key = SkinTargets[0];
            state.TargetChosen = false;
            state.TargetByPicture = byPicture[i];
            if (key == state.Target && !reset) continue;
            state.Target = key;
            RebuildIslands(state);
        }
        Raise(nameof(SkinTarget));
        Raise(nameof(PreviewSkinTarget));
        PublishSkins();
    }

    private ShipModel? _printsOf;
    private IReadOnlyDictionary<string, byte[]> _prints = new Dictionary<string, byte[]>();

    /// <summary>
    /// Reduced pictures of the textures of the loaded model. They are made while the model is read: the 3D view
    /// releases the images of a model once they are on the graphics adapter.
    /// </summary>
    private IReadOnlyDictionary<string, byte[]> ModelPrints() =>
        ReferenceEquals(_printsOf, _model) ? _prints : new Dictionary<string, byte[]>();

    /// <summary>
    /// Maps the parts of the imported model that show a texture: its separate pieces, so stamps can be kept on one
    /// of them, and the part of the ship each piece is drawn on, for the areas of the texture. The built-in hulls
    /// project the texture from the side and have neither.
    /// </summary>
    private async void RebuildIslands(SheetState state)
    {
        var maps = RebuildMapsAsync(state);
        state.Maps = maps;
        if (ReferenceEquals(state, Active)) RaiseAreaSource();
        await maps;
        if (ReferenceEquals(state, Active)) RaiseAreaSource();
    }

    private async Task RebuildMapsAsync(SheetState state)
    {
        state.IslandsCts?.Cancel();
        var cts = state.IslandsCts = new CancellationTokenSource();
        var token = cts.Token;
        bool hadMap = state.Islands is not null, hadSurfaces = state.Surfaces is not null;
        state.Islands = null;
        state.Surfaces = null;
        state.Reading = true;
        try
        {
            await RebuildMapsAsync(state, hadMap, hadSurfaces, token);
        }
        finally
        {
            // A later run for the same texture has its own token.
            if (ReferenceEquals(state.IslandsCts, cts)) state.Reading = false;
        }
    }

    private async Task RebuildMapsAsync(SheetState state, bool hadMap, bool hadSurfaces, CancellationToken token)
    {
        var model = _model;
        string? target = state.Target;
        bool byTexture = SkinTargets.Count > 0;
        try
        {
            if (model.HasAuthoredUvs && (!byTexture || target is not null))
            {
                bool Shows(MeshPart part) => !byTexture || (part.Material is { Blend: false } material && material.TextureKey == target);
                // A map finer than its texture tells nothing more. A gun texture is often 512 pixels or less, and a
                // ship has dozens of them.
                int longest = state.Base is { } image ? Math.Max(image.Width, image.Height) : SurfaceMapSize;
                int islandSize = Math.Min(1024, longest), surfaceSize = Math.Min(SurfaceMapSize, longest);
                var (map, surfaces) = await Task.Run(() =>
                    (IslandMap.Build(model, Shows, islandSize, token), SurfaceMap.Build(model, Shows, surfaceSize, token)), token);
                if (token.IsCancellationRequested) return;
                state.Islands = map.Count > 0 ? map : null;
                state.Surfaces = surfaces;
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
        int index = _states.IndexOf(state);
        if (index < 0 || index >= Recipe.SheetCount) return;
        if (index == ActiveIndex) Raise(nameof(IslandCount));

        // Areas the app found follow the model: named after the parts of the ship with it, by colour without it.
        bool areas = await DetectAreasAsync(state, token: token);
        if (token.IsCancellationRequested) return;
        index = _states.IndexOf(state);
        if (index < 0 || index >= Recipe.SheetCount) return;
        var sheet = Recipe.SheetAt(index);
        bool follows = sheet.Regions.Any(region => region.Surface != ShipSurface.None);
        if (areas || ((hadMap || state.Islands is not null) && sheet.Stamps.Length > 0)
            || ((hadSurfaces || state.Surfaces is not null) && follows))
        {
            state.Dirty = true;
            ScheduleRender();
        }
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
        int request = _modelRequest + 1;
        if (await LoadModelAsync(entry.Path))
        {
            Show3D = true;
            ViewResetRequested?.Invoke(this, EventArgs.Empty);
            return true;
        }
        // A newer load sets the list when it ends; only a failed load puts the list back.
        if (request == _modelRequest) SyncSelectedModelFile();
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

    public bool IsBusy => _busy > 0;

    /// <summary>Marks the start of work that shows the progress bar. Calls nest.</summary>
    private void Begin()
    {
        if (++_busy != 1) return;
        Raise(nameof(IsBusy));
        CommandManager.InvalidateRequerySuggested();
    }

    private void End()
    {
        if (--_busy != 0) return;
        Raise(nameof(IsBusy));
        CommandManager.InvalidateRequerySuggested();
    }

    public bool AutoRotate { get => _autoRotate; set => Set(ref _autoRotate, value); }

    /// <summary>True to show the ship at sea in the 3D preview. False to show it in open space, down to the keel.</summary>
    public bool ShowWater
    {
        get => _main.Settings.PreviewWater;
        set
        {
            if (value == _main.Settings.PreviewWater) return;
            _main.Settings.PreviewWater = value;
            _main.Settings.Save();
            Raise();
            Raise(nameof(NoWater));
        }
    }

    public bool NoWater => !ShowWater;

    /// <summary>True to draw the shadow of the ship and a grid below it in the preview without the sea.</summary>
    public bool ShowFloor
    {
        get => _main.Settings.PreviewFloor;
        set
        {
            if (value == _main.Settings.PreviewFloor) return;
            _main.Settings.PreviewFloor = value;
            _main.Settings.Save();
            Raise();
        }
    }

    /// <summary>Direction of the light in the 3D preview, in degrees around the ship.</summary>
    public double LightAngle
    {
        get => _main.Settings.PreviewLight;
        set
        {
            if (Math.Abs(value - _main.Settings.PreviewLight) < 1e-9) return;
            _main.Settings.PreviewLight = value;
            Raise();
            _lightSave?.Cancel();
            var cts = _lightSave = new CancellationTokenSource();
            // The slider reports many values during a drag: write the settings file once it rests.
            _ = Task.Delay(600, cts.Token).ContinueWith(_ => _main.Settings.Save(), cts.Token,
                TaskContinuationOptions.OnlyOnRanToCompletion, TaskScheduler.FromCurrentSynchronizationContext());
        }
    }

    private CancellationTokenSource? _lightSave;

    /// <summary>Raised when the preview camera should move to a fixed position.</summary>
    public event Action<Controls.ViewPreset>? ViewRequested;

    public ICommand ViewCommand => _viewCommand ??= new RelayCommand(parameter =>
    {
        if (parameter is Controls.ViewPreset preset) RequestView(preset);
        else if (parameter is string name && Enum.TryParse(name, out Controls.ViewPreset parsed)) RequestView(parsed);
    });
    private ICommand? _viewCommand;

    /// <summary>Moves the camera of the 3D preview to a fixed position and shows the 3D preview.</summary>
    public void RequestView(Controls.ViewPreset preset)
    {
        Show3D = true;
        ViewRequested?.Invoke(preset);
    }

    /// <summary>
    /// False to preview the ship without the skin. The Texture view shows the source texture, or a plain grey
    /// without one. The 3D view shows the images stored in an imported model, and the same texture as the
    /// Texture view on a built-in hull. Build and export are not affected.
    /// </summary>
    public bool ShowSkin
    {
        get => _showSkin;
        set
        {
            if (!Set(ref _showSkin, value)) return;
            Raise(nameof(SkinHidden));
            Raise(nameof(PreviewSkinTarget));
            Raise(nameof(PickOnModel));
            // The skin of a texture that has not been rendered yet arrives with its render.
            if (Shown(Active) is { } image) Texture = image;
            PublishSkins();
        }
    }

    public bool SkinHidden => !_showSkin;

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

    /// <summary>True when the texture being edited has a source texture.</summary>
    public bool HasBaseTexture => Active.Base is not null;

    public bool HasCustomModel => _model.HasAuthoredUvs;
    public bool UsesBuiltInHull => !HasCustomModel;
    public bool ShowUvHint => HasBaseTexture && !HasCustomModel;

    public string ModelLabel => HasCustomModel
        ? $"{Path.GetFileName(Recipe.ModelPath)} · {_model.VisibleTriangleCount:N0} triangles"
        : "Built-in hull";

    public string ExportSizeLabel => Active.Base is { } b ? $"Matches the source texture: {b.Width} × {b.Height}" : "";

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

    public bool InstallMipSet
    {
        get => _main.Settings.InstallMipSet;
        set { _main.Settings.InstallMipSet = value; _main.Settings.Save(); Raise(); RebuildSheetItems(); }
    }

    private void RaiseSourceState()
    {
        foreach (string name in new[] { nameof(HasBaseTexture), nameof(HasCustomModel), nameof(UsesBuiltInHull),
                     nameof(ShowUvHint), nameof(ModelLabel), nameof(ExportSizeLabel), nameof(HasTextures),
                     nameof(HasProfile), nameof(AreasTitle), nameof(HasOriginalFiles) }) Raise(name);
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
            case nameof(SkinRecipe.ActiveSheet):
            case nameof(SkinRecipe.Sheets):
                break;
            case nameof(SkinRecipe.Hull):
                if (!HasCustomModel) Model = ShipBuilder.Build(Recipe.Hull);
                break;
            case nameof(SkinRecipe.Regions):
            case nameof(SkinRecipe.Areas):
                if (!_syncingAreas) RebuildAreaRows();
                ScheduleRender();
                break;
            case nameof(SkinRecipe.Stamps):
                if (!_syncingStamps) RebuildStampItems();
                ScheduleRender();
                break;
            case nameof(SkinRecipe.RegionMask):
            case nameof(SkinRecipe.ImageScale):
            case nameof(SkinRecipe.CoverStripes):
            case nameof(SkinRecipe.StripeImage):
                // Values of the texture being edited: the other textures stay as they are.
                ScheduleRender();
                break;
            case nameof(SkinRecipe.Images):
                if (!_syncingImages)
                {
                    RebuildImageItems();
                    RebuildAreaRows();
                    RebuildModelTextureItems();
                }
                MarkOthersDirty();
                ScheduleRender();
                break;
            default:
                MarkOthersDirty();
                ScheduleRender();
                break;
        }
        if (property is nameof(SkinRecipe.Color1) or nameof(SkinRecipe.Color2) or nameof(SkinRecipe.Color3)
            or nameof(SkinRecipe.Color4) or nameof(SkinRecipe.ColorCount)) ScheduleThumbnails();
    }

    private void MarkOthersDirty()
    {
        foreach (var state in _states) state.Dirty = true;
    }

    private static (int Width, int Height) PreviewSize(PixelBuffer? texture)
    {
        if (texture is not { } b) return (PreviewLongSide, PreviewLongSide / ShipBuilder.TextureAspect);
        double k = Math.Min(1.0, (double)PreviewLongSide / Math.Max(b.Width, b.Height));
        return (Math.Max(4, (int)(b.Width * k)), Math.Max(4, (int)(b.Height * k)));
    }

    /// <summary>Sets the source texture of a sheet and prepares its reduced copies.</summary>
    private static void SetBase(SheetState state, PixelBuffer? texture)
    {
        state.Base = texture;
        state.Preview = null;
        state.Draft = null;
        state.Bare = null;
        state.Dirty = true;
        if (texture is null) return;
        var (w, h) = PreviewSize(texture);
        state.Preview = texture.Width == w && texture.Height == h ? texture : texture.Resize(w, h);
        state.Draft = state.Preview.Resize(Math.Max(4, w / 2), Math.Max(4, h / 2));
    }

    /// <summary>
    /// Renders a quick draft of the texture being edited, then its full preview once input settles, then the
    /// other textures of the skin whose previews are out of date.
    /// </summary>
    private async void ScheduleRender()
    {
        if (_states.Count != Recipe.SheetCount) return;
        _renderCts?.Cancel();
        var cts = _renderCts = new CancellationTokenSource();
        var token = cts.Token;
        var snapshot = Recipe.Clone();
        var states = _states.ToList();
        int active = ActiveIndex;
        var state = states[active];
        state.Dirty = true;
        var (width, height) = PreviewSize(state.Base);
        var basePreview = state.Preview;
        var baseDraft = state.Draft;
        var islands = state.Islands;
        var surfaces = state.Surfaces;
        try
        {
            int dw = Math.Max(4, width / 2), dh = Math.Max(4, height / 2);
            var draft = await Task.Run(() => SkinRenderer.Render(snapshot, dw, dh, baseDraft, 1, token,
                _stampImages.Resolve, islands, _patternImages.Resolve, surfaces), token);
            if (token.IsCancellationRequested) return;
            Show(state, ImageIO.ToBitmap(draft));
            await Task.Delay(160, token);
            var full = await Task.Run(() => SkinRenderer.Render(snapshot, width, height, basePreview, 3, token,
                _stampImages.Resolve, islands, _patternImages.Resolve, surfaces), token);
            if (token.IsCancellationRequested) return;
            Show(state, ImageIO.ToBitmap(full));
            state.Dirty = false;
            OverlayVersion++;
            await UpdateFinishAsync(state, snapshot.ForSheet(active), basePreview, full, surfaces, token);

            for (int i = 0; i < states.Count; i++)
            {
                var other = states[i];
                if (i == active || !other.Dirty) continue;
                if (other.Preview is not { } preview)
                {
                    other.Dirty = false;
                    continue;
                }
                var recipe = snapshot.ForSheet(i);
                var map = other.Islands;
                var parts = other.Surfaces;
                var image = await Task.Run(() => SkinRenderer.Render(recipe, preview.Width, preview.Height, preview, 2, token,
                    _stampImages.Resolve, map, _patternImages.Resolve, parts), token);
                if (token.IsCancellationRequested) return;
                Show(other, ImageIO.ToBitmap(image));
                other.Dirty = false;
                await UpdateFinishAsync(other, recipe, preview, image, parts, token);
            }
        }
        catch (OperationCanceledException) { }
        catch (Exception ex)
        {
            _main.ReportError("Preview failed", ex);
        }
    }

    /// <summary>Puts a rendered preview on screen: in the Texture view for the active sheet, on the model for the others.</summary>
    private void Show(SheetState state, BitmapSource image)
    {
        state.Image = image;
        if (!_showSkin)
        {
            // The source texture may have changed since the skin was hidden.
            if (ReferenceEquals(state, Active)) Texture = Bare(state);
            return;
        }
        if (ReferenceEquals(state, Active)) Texture = image;
        else PublishSkins();
    }

    /// <summary>The image that stands for a texture in the preview: its skin, or the texture without it while the skin is hidden.</summary>
    private BitmapSource? Shown(SheetState state) => _showSkin ? state.Image : Bare(state);

    /// <summary>The source texture at preview size, or a plain grey when the texture has no source.</summary>
    private static BitmapSource Bare(SheetState state)
    {
        if (state.Bare is { } bare) return bare;
        var (width, height) = PreviewSize(state.Base);
        return state.Bare = ImageIO.ToBitmap(SkinRenderer.RenderBare(width, height, state.Preview));
    }

    /// <summary>Hands the previews of the textures that are not being edited to the 3D preview.</summary>
    private void PublishSkins()
    {
        // The changed maps follow the same textures: a removed texture takes its maps with it.
        PublishSurfaceMaps();
        var map = new Dictionary<string, BitmapSource>(StringComparer.Ordinal);
        var active = Active;
        foreach (var state in _states)
        {
            // While the skin is hidden, the model keeps its own images.
            if (!_showSkin) break;
            if (ReferenceEquals(state, active) || state.Target is not { } key || key == active.Target || state.Image is not { } image) continue;
            map.TryAdd(key, image);
        }
        if (map.Count == _extraSkins.Count && map.All(pair => _extraSkins.TryGetValue(pair.Key, out var shown) && ReferenceEquals(shown, pair.Value))) return;
        ExtraSkins = map;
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

    /// <summary>Replaces the per-texture state with empty entries, one for each sheet of the recipe.</summary>
    private void ResetStates()
    {
        _renderCts?.Cancel();
        foreach (var state in _states) state.IslandsCts?.Cancel();
        _states.Clear();
        for (int i = 0; i < Recipe.SheetCount; i++) _states.Add(new SheetState());
        ClearStampHistory();
        _activeStampIndex = -1;
        // A new or opened skin is shown.
        if (!_showSkin)
        {
            _showSkin = true;
            Raise(nameof(ShowSkin));
            Raise(nameof(SkinHidden));
            Raise(nameof(PickOnModel));
        }
        Texture = null;
        ExtraSkins = new Dictionary<string, BitmapSource>();
        SurfaceMaps = new Dictionary<string, SurfacePreview>();
    }

    private void RebuildAllItems()
    {
        RebuildImageItems();
        RebuildSheetItems();
        RebuildAreaRows();
        RebuildStampItems();
        RaiseSourceState();
    }

    public void NewSkin()
    {
        _recipeRequest++;
        _modelRequest++;
        _loading = true;
        Recipe.CopyFrom(new SkinRecipe());
        _loading = false;
        _selectedPalette = null; Raise(nameof(SelectedPalette));
        ResetStates();
        _swatches = [];
        BuildLog = "";
        BuildFiles = [];
        Model = ShipBuilder.Build(Recipe.Hull);
        RebuildAllItems();
        Show3D = true;
        Step = StudioStep.Files;
        ScheduleRender();
        ScheduleThumbnails();
        ViewResetRequested?.Invoke(this, EventArgs.Empty);
    }

    /// <summary>
    /// Replaces the current recipe and reloads its texture, model, pattern, and stamp files. Stops when another skin is
    /// opened or a new skin is started before the files are read.
    /// </summary>
    public async Task LoadRecipeAsync(SkinRecipe recipe)
    {
        int request = ++_recipeRequest;
        _modelRequest++;
        Begin();
        try
        {
            _loading = true;
            Recipe.CopyFrom(recipe);
            _loading = false;
            _selectedPalette = null; Raise(nameof(SelectedPalette));
            ResetStates();
            BuildLog = "";
            BuildFiles = [];
            Model = ShipBuilder.Build(Recipe.Hull);

            for (int i = 0; i < _states.Count; i++)
            {
                var sheet = Recipe.SheetAt(i);
                if (string.IsNullOrEmpty(sheet.BaseTexturePath)) continue;
                string texturePath = sheet.BaseTexturePath;
                if (!File.Exists(texturePath))
                {
                    _main.Notify(NoticeKind.Warning, "Source texture is missing", texturePath);
                    continue;
                }
                PixelBuffer image;
                try
                {
                    image = await Task.Run(() => ImageIO.Load(texturePath, out _));
                }
                catch (Exception ex) when (IsReadError(ex))
                {
                    if (request != _recipeRequest) return;
                    _main.ReportError("Could not read the texture", ex);
                    continue;
                }
                if (request != _recipeRequest) return;
                SetBase(_states[i], image);
                if (sheet.Regions.Length > 0) continue;
                // Skins saved before colour areas existed get them now.
                sheet.Regions = await Task.Run(() => PaintRegions.Detect(image));
                if (request != _recipeRequest) return;
                _states[i].Detected = sheet.Regions;
                _loading = true;
                Recipe.SetSheet(i, sheet);
                _loading = false;
            }

            string? modelPath = Recipe.ModelPath;
            if (!string.IsNullOrEmpty(modelPath))
            {
                if (File.Exists(modelPath)) await LoadModelAsync(modelPath);
                else _main.Notify(NoticeKind.Warning, "Model file is missing", modelPath);
                if (request != _recipeRequest) return;
            }
            var stampPaths = Enumerable.Range(0, Recipe.SheetCount).SelectMany(i => Recipe.SheetAt(i).Stamps).Select(s => s.ImagePath)
                .Distinct(StringComparer.OrdinalIgnoreCase).ToList();
            foreach (string stampPath in stampPaths)
            {
                if (File.Exists(stampPath)) await LoadStampImageAsync(stampPath);
                else _main.Notify(NoticeKind.Warning, "Stamp image is missing", stampPath);
                if (request != _recipeRequest) return;
            }
            foreach (string patternPath in Recipe.Images.Select(i => i.Path).Where(p => !string.IsNullOrEmpty(p))
                         .Distinct(StringComparer.OrdinalIgnoreCase).ToList())
            {
                if (File.Exists(patternPath)) await LoadPatternImageAsync(patternPath);
                else _main.Notify(NoticeKind.Warning, "Pattern image is missing", patternPath);
                if (request != _recipeRequest) return;
            }

            AssignTargets(reset: true);
            RebuildAllItems();
            RefreshSwatches();
            Show3D = !ShowUvHint;
            ScheduleRender();
            ScheduleThumbnails();
            ViewResetRequested?.Invoke(this, EventArgs.Empty);
        }
        finally
        {
            End();
        }
    }

    private static bool IsReadError(Exception ex) => ex is IOException or InvalidDataException or NotSupportedException
        or UnauthorizedAccessException or System.Runtime.InteropServices.COMException or FileFormatException or ArgumentException;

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

    /// <summary>
    /// Loads a model file and shows it. Returns false when the file cannot be read, or when another model load, a
    /// skin, or a new skin replaced the request before the file was read.
    /// </summary>
    private async Task<bool> LoadModelAsync(string path)
    {
        int request = ++_modelRequest;
        Begin();
        try
        {
            bool flip = Recipe.FlipModelV;
            bool gltf = Path.GetExtension(path).Equals(".glb", StringComparison.OrdinalIgnoreCase);
            var (model, prints) = await Task.Run(() =>
            {
                var loaded = gltf ? GltfLoader.Load(path, ImageIO.DecodeModelImage) : ObjLoader.Load(path, flip);
                return (loaded, TextureMatch.Prints(loaded));
            });
            if (request != _modelRequest) return false;
            _printsOf = model;
            _prints = prints;
            ApplyRememberedMeshes(model, path);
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
            if (request == _modelRequest) _main.ReportError("Could not read the model", ex);
            return false;
        }
        finally
        {
            End();
        }
    }

    /// <summary>
    /// After textures were added without a model: loads the model of the models folder whose name fits one of them.
    /// </summary>
    private async Task LoadMatchingModelAsync()
    {
        if (HasCustomModel) return;
        await RefreshModelFilesAsync();
        ModelEntry? match = null;
        for (int i = 0; i < Recipe.SheetCount && match is null; i++) match = ModelCatalog.Match(_modelFiles, Recipe.SheetAt(i).BaseTexturePath);
        if (match is null || !await LoadModelAsync(match.Path)) return;
        Show3D = true;
        ViewResetRequested?.Invoke(this, EventArgs.Empty);
        _main.Notify(NoticeKind.Info, "Model loaded from the models folder", match.Name);
    }

    /// <summary>Reloads the imported model after the flip setting changes.</summary>
    public async void ReloadModel()
    {
        if (HasCustomModel && Recipe.ModelPath is { } path && File.Exists(path)) await LoadModelAsync(path);
    }

    private void ClearModel()
    {
        _modelRequest++;
        _loading = true;
        Recipe.ModelPath = null;
        _loading = false;
        Model = ShipBuilder.Build(Recipe.Hull);
        if (ShowUvHint) Show3D = false;
        ViewResetRequested?.Invoke(this, EventArgs.Empty);
    }
}
