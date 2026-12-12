using System.Collections.ObjectModel;
using System.Diagnostics;
using System.IO;
using System.Numerics;
using System.Windows.Input;
using Microsoft.Win32;
using WorldOfSkins.Core;

namespace WorldOfSkins.App.ViewModels;

/// <summary>An entry of a list on the Models page: a value and the text shown for it.</summary>
public sealed record ModChoice(string Key, string Label)
{
    public override string ToString() => Label;
}

/// <summary>A part of a model of the ship, with the check box that hides it.</summary>
public sealed class ModPartItem : ObservableObject
{
    private readonly ModelsViewModel _owner;
    private bool _hidden;

    public ModPartItem(ModelsViewModel owner, ModModel model, ModPart part)
    {
        _owner = owner;
        Key = ModelModEdits.HiddenKey(model.Key, part.Name);
        Name = part.Name;
        string mesh = part.Triangles < 0 ? "no mesh in the geometry file" : $"{part.Triangles:N0} triangles";
        string levels = part.RenderSets.Count == 1 ? "1 level of detail" : $"{part.RenderSets.Count} levels of detail";
        Detail = $"{mesh} · {levels} · {Path.GetFileNameWithoutExtension(part.Material.FileName)}{(part.Skinned ? " · moves with bones" : "")}";
    }

    public string Key { get; }
    public string Name { get; }
    public string Detail { get; }

    /// <summary>True for the part picked in the list or on the ship. The preview tints it.</summary>
    public bool IsSelected { get => _selected; internal set => Set(ref _selected, value); }
    private bool _selected;

    public bool Hidden
    {
        get => _hidden;
        set { if (Set(ref _hidden, value)) _owner.OnEdited(); }
    }

    /// <summary>Sets the check box without counting as an edit.</summary>
    internal void Load(bool hidden)
    {
        _hidden = hidden;
        Raise(nameof(Hidden));
    }
}

/// <summary>A model of the ship in the list of the Models page.</summary>
public sealed class ModModelItem(ModModel model, string label)
{
    public ModModel Model { get; } = model;
    public string Label { get; } = label;
    public ObservableCollection<ModPartItem> Parts { get; } = [];
    public override string ToString() => Label;
}

/// <summary>A model file whose meshes are added to the ship.</summary>
public sealed class AddedPartItem : ObservableObject
{
    public const string OwnSurface = "own";
    private readonly ModelsViewModel _owner;
    private ModChoice? _host;
    private ModChoice? _surface;

    public AddedPartItem(ModelsViewModel owner, string file)
    {
        _owner = owner;
        File = file;
    }

    public string File { get; }
    public string Name => Path.GetFileName(File);
    public string Detail { get; internal set; } = "";

    /// <summary>True for the part file picked in the list or on the ship. The preview tints its first mesh.</summary>
    public bool IsSelected { get => _selected; internal set => Set(ref _selected, value); }
    private bool _selected;

    /// <summary>The middle of the part in the coordinates of the ship. Null for a file that could not be read.</summary>
    internal Vector3? Center { get; set; }

    /// <summary>True when the file names a material for its meshes: an image or a colour.</summary>
    internal bool HasOwnSurface { get; set; }

    public ObservableCollection<ModChoice> Hosts { get; } = [];
    public ObservableCollection<ModChoice> Surfaces { get; } = [];

    public ModChoice? Host
    {
        get => _host;
        set
        {
            if (value is null || !Set(ref _host, value)) return;
            _owner.FillSurfaces(this, keep: true);
            _owner.OnEdited();
        }
    }

    public ModChoice? Surface
    {
        get => _surface;
        set { if (value is not null && Set(ref _surface, value)) _owner.OnEdited(); }
    }

    /// <summary>Sets the lists without counting as an edit.</summary>
    internal void Load(ModChoice? host, ModChoice? surface)
    {
        if (host is not null) { _host = host; Raise(nameof(Host)); }
        if (surface is not null) { _surface = surface; Raise(nameof(Surface)); }
    }
}

/// <summary>
/// The Models page: opens a ship mod folder the game extracted, hides parts of its models, adds parts from model
/// files, and writes the result back into the folder.
/// </summary>
public sealed partial class ModelsViewModel : ObservableObject
{
    private readonly MainViewModel _main;
    private ModelMod? _mod;
    private ModModelItem? _selectedModel;
    private string _written = "";
    private bool _busy;
    // Counts the requests to open a folder; a read that finishes after a newer request is dropped.
    private int _openRequest, _reading;

    public ModelsViewModel(MainViewModel main)
    {
        _main = main;
        ChooseFolderCommand = new RelayCommand(async () => await ChooseFolderAsync(), () => !IsBusy);
        OpenFolderCommand = new RelayCommand(OpenFolder, () => IsOpen);
        ReloadCommand = new RelayCommand(async () => { if (_mod is not null) await OpenAsync(_mod.Root, announce: true); }, () => IsOpen && !IsBusy);
        AddPartCommand = new RelayCommand(async () => await ChoosePartFilesAsync(), () => IsOpen && !IsBusy);
        RemovePartCommand = new RelayCommand(p => { if (p is AddedPartItem item && Added.Remove(item)) OnEdited(); }, _ => !IsBusy);
        WriteCommand = new RelayCommand(async () => await WriteAsync(), () => IsOpen && !IsBusy);
        RestoreCommand = new RelayCommand(async () => await RestoreAsync(), () => IsOpen && !IsBusy);
        _showPreview = main.Settings.ModelsPreview;
    }

    public ICommand ChooseFolderCommand { get; }
    public ICommand OpenFolderCommand { get; }
    public ICommand ReloadCommand { get; }
    public ICommand AddPartCommand { get; }
    public ICommand RemovePartCommand { get; }
    public ICommand WriteCommand { get; }
    public ICommand RestoreCommand { get; }

    public ObservableCollection<ModModelItem> Models { get; } = [];
    public ObservableCollection<AddedPartItem> Added { get; } = [];
    public ObservableCollection<string> Log { get; } = [];

    public ModelMod? Mod => _mod;
    public bool IsOpen => _mod is not null;
    public bool IsBusy { get => _busy; private set { if (Set(ref _busy, value)) CommandManager.InvalidateRequerySuggested(); } }

    /// <summary>True while a mod folder or part files are being read.</summary>
    public bool IsOpening => _reading > 0;

    private void Reading(int change)
    {
        _reading += change;
        Raise(nameof(IsOpening));
    }
    public bool HasAdded => Added.Count > 0;
    public bool HasLog => Log.Count > 0;

    public ModModelItem? SelectedModel
    {
        get => _selectedModel;
        set
        {
            if (!Set(ref _selectedModel, value)) return;
            Raise(nameof(HasParts));
            UpdatePreview();
        }
    }

    public bool HasParts => _selectedModel is { Parts.Count: > 0 };

    public string Title => _mod is null ? "No mod folder open" : Path.GetFileName(_mod.Root);
    public string FolderText => _mod?.Root ?? "Choose the folder the game wrote in res_mods\\PnFMods.";
    public string ShipsText => _mod is null ? "—" : string.Join(", ", _mod.Ships);

    public string ModelsText
    {
        get
        {
            if (_mod is null) return "—";
            int hosts = _mod.Models.Count(m => m.CanHost), unread = _mod.Models.Count(m => m.GeometryPath is null);
            return $"{_mod.Models.Count} model{(_mod.Models.Count == 1 ? "" : "s")}, {hosts} can take parts"
                   + (unread > 0 ? $", {unread} without a readable geometry file" : "");
        }
    }

    /// <summary>True when the mod lies in a <c>PnFMods</c> folder, which is where the game loads ship mods from.</summary>
    public bool InGame => _mod?.ResMods is not null;

    public string PlaceText => _mod switch
    {
        null => "—",
        { ResMods: { } resMods } => "In " + resMods,
        _ => "Not in a PnFMods folder. The game loads ship mods from res_mods\\PnFMods of its current build.",
    };

    public string ScriptText => _mod switch
    {
        null => "—",
        { HasMainScript: true } => "Main.py is in the mod folder and is left as it is",
        _ => "Main.py is written on the first write",
    };

    /// <summary>What a write would do, and whether the folder already holds it.</summary>
    public string PendingText
    {
        get
        {
            if (_mod is null) return "";
            int hidden = Models.Sum(m => m.Parts.Count(p => p.Hidden));
            string changes = hidden == 0 && Added.Count == 0
                ? "No changes: the models stay as the game wrote them."
                : $"{hidden} part{(hidden == 1 ? "" : "s")} hidden, {Added.Count} part file{(Added.Count == 1 ? "" : "s")} added.";
            return changes + (IsDirty ? " Not written yet." : " Written to the mod folder.");
        }
    }

    public bool IsDirty => _mod is not null && Signature(ToEdits()) != _written;

    internal void OnEdited()
    {
        Raise(nameof(PendingText));
        Raise(nameof(IsDirty));
        Raise(nameof(HasAdded));
        UpdatePreview();
    }

    private void RaiseMod()
    {
        foreach (string name in new[] { nameof(Mod), nameof(IsOpen), nameof(Title), nameof(FolderText), nameof(ShipsText), nameof(ModelsText),
                     nameof(InGame), nameof(PlaceText), nameof(ScriptText), nameof(PendingText), nameof(IsDirty), nameof(HasAdded), nameof(HasLog),
                     nameof(PreviewOpen) }) Raise(name);
        CommandManager.InvalidateRequerySuggested();
    }

    /// <summary>Opens the mod folder of the last session, if it is still there.</summary>
    public async void OpenRemembered()
    {
        if (_mod is null && !IsOpening && _main.Settings.ModFolder is { Length: > 0 } folder && Directory.Exists(folder))
            await OpenAsync(folder, announce: false);
    }

    private async Task ChooseFolderAsync()
    {
        var dialog = new OpenFolderDialog { Title = "Choose the ship mod folder in res_mods\\PnFMods" };
        string? start = _mod?.Root ?? _main.Settings.ModFolder;
        if (start is null && _main.Game.Install is { } install) start = Path.Combine(install.ModsPath, "PnFMods");
        if (start is not null && Directory.Exists(start)) dialog.InitialDirectory = start;
        if (dialog.ShowDialog() == true) await OpenAsync(dialog.FolderName, announce: true);
    }

    /// <summary>
    /// Opens a mod folder and shows the changes of its last write. The folder and the part files are read off the
    /// UI thread. Returns false when the folder cannot be read, or when a newer request replaced this one.
    /// </summary>
    public async Task<bool> OpenAsync(string folder, bool announce)
    {
        int request = ++_openRequest;
        Reading(1);
        try
        {
            (ModelMod Mod, ModelModEdits Edits, List<PartInfo> Parts) read;
            try
            {
                read = await Task.Run(() =>
                {
                    var mod = ModelMod.Open(folder);
                    var edits = mod.LoadEdits();
                    return (mod, edits, edits.Parts.Select(p => ReadPart(p.File)).ToList());
                });
            }
            catch (Exception ex) when (ex is IOException or InvalidDataException or UnauthorizedAccessException)
            {
                if (announce && request == _openRequest) _main.ReportError("Could not open the mod folder", ex);
                return false;
            }
            if (request != _openRequest) return false;
            _mod = read.Mod;
            Log.Clear();
            ResetPreview();
            Show(read.Edits, read.Parts);
            _main.Settings.ModFolder = read.Mod.Root;
            _main.Settings.Save();
            if (announce) _main.Notify(NoticeKind.Success, "Mod folder opened", $"{Title}: {ModelsText}");
            return true;
        }
        finally
        {
            Reading(-1);
        }
    }

    /// <summary>Fills the lists from the mod, a set of changes, and the part files read for it, which then count as written.</summary>
    private void Show(ModelModEdits edits, IReadOnlyList<PartInfo> parts)
    {
        if (_mod is not { } mod) return;
        string? selected = _selectedModel?.Model.Key;
        var hidden = edits.Hidden.ToHashSet(StringComparer.Ordinal);
        _filling = true;
        Models.Clear();
        foreach (var model in mod.Models.OrderByDescending(m => m.IsHull).ThenBy(m => m.Key, StringComparer.OrdinalIgnoreCase))
        {
            var item = new ModModelItem(model, Label(model));
            foreach (var part in model.Parts)
            {
                var partItem = new ModPartItem(this, model, part);
                partItem.Load(hidden.Contains(partItem.Key));
                item.Parts.Add(partItem);
            }
            Models.Add(item);
        }
        SelectedModel = Models.FirstOrDefault(m => m.Model.Key == selected) ?? Models.FirstOrDefault();

        Added.Clear();
        for (int index = 0; index < edits.Parts.Count; index++)
        {
            var part = edits.Parts[index];
            var item = NewPartItem(part.File, parts[index]);
            Added.Add(item);
            FillHosts(item);
            item.Load(item.Hosts.FirstOrDefault(h => h.Key == part.Host), null);
            FillSurfaces(item, keep: false);
            string key = part.Texture == PartTexture.Own ? AddedPartItem.OwnSurface : part.Material;
            item.Load(null, item.Surfaces.FirstOrDefault(s => s.Key == key));
        }
        _written = Signature(ToEdits());
        _filling = false;
        RaiseMod();
        UpdatePreview();
    }

    private string Label(ModModel model)
    {
        // Without the ship folder when the mod holds one ship: "ship/ISB007_Lepanto_1945_Bow".
        string label = _mod is { Ships.Count: 1 } ? model.Key[(model.Key.IndexOf('/') + 1)..] : model.Key;
        return model.CanHost ? label : label + " (cannot take parts)";
    }

    private void OpenFolder()
    {
        if (_mod is null) return;
        try
        {
            Process.Start(new ProcessStartInfo { FileName = _mod.Root, UseShellExecute = true });
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.ComponentModel.Win32Exception)
        {
            _main.ReportError("Could not open the mod folder", ex);
        }
    }

    private async Task ChoosePartFilesAsync()
    {
        var dialog = new OpenFileDialog { Title = "Add part files", Multiselect = true, Filter = "Model files|*.glb;*.obj" };
        if (dialog.ShowDialog() != true) return;
        foreach (string file in dialog.FileNames) await AddPartFileAsync(file);
    }

    /// <summary>
    /// Adds a model file to the list of parts, read off the UI thread. Returns false when the file cannot be read,
    /// or when another mod folder was opened meanwhile.
    /// </summary>
    public async Task<bool> AddPartFileAsync(string file)
    {
        if (_mod is not { } mod) return false;
        if (Added.Any(a => string.Equals(a.File, file, StringComparison.OrdinalIgnoreCase)))
        {
            _main.Notify(NoticeKind.Info, "The part file is in the list", Path.GetFileName(file));
            return false;
        }
        int request = _openRequest;
        Reading(1);
        PartInfo info;
        try
        {
            info = await Task.Run(() => ReadPart(file));
        }
        finally
        {
            Reading(-1);
        }
        if (request != _openRequest || !ReferenceEquals(mod, _mod)) return false;
        if (info.Error is { } error)
        {
            _main.ReportError("Could not read the part file", error);
            return false;
        }
        if (Added.Any(a => string.Equals(a.File, file, StringComparison.OrdinalIgnoreCase))) return false;
        var item = NewPartItem(file, info);
        Added.Add(item);
        FillHosts(item);
        FillSurfaces(item, keep: false);
        OnEdited();
        return true;
    }

    /// <summary>What a part file holds: its size and place on the ship, or why it cannot be read.</summary>
    private sealed record PartInfo(string Detail, Vector3? Center, bool HasOwnSurface, Exception? Error);

    private AddedPartItem NewPartItem(string file, PartInfo info) => new(this, file)
    {
        Detail = info.Detail,
        Center = info.Center,
        HasOwnSurface = info.HasOwnSurface,
    };

    /// <summary>Reads a part file for its size and its place on the ship. Runs on any thread.</summary>
    private static PartInfo ReadPart(string file)
    {
        try
        {
            bool gltf = Path.GetExtension(file).Equals(".glb", StringComparison.OrdinalIgnoreCase);
            // The images are not needed for the size and place of the part.
            var model = gltf ? GltfLoader.Load(file, _ => null) : ObjLoader.Load(file);
            var visible = model.Parts.Where(p => !p.Hidden && p.TriangleCount > 0).ToList();
            if (visible.Count == 0) throw new InvalidDataException("The file has no visible triangles.");
            // Meshes of one file can share a list of vertices, so the vertices are counted by use.
            int triangles = visible.Sum(p => p.TriangleCount), vertices = visible.Sum(p => p.Indices.Distinct().Count());
            var size = (X: model.Max.X - model.Min.X, Y: model.Max.Y - model.Min.Y, Z: model.Max.Z - model.Min.Z);
            string detail = $"{triangles:N0} triangles · {vertices:N0} vertices · {visible.Count} mesh{(visible.Count == 1 ? "" : "es")}"
                            + FormattableString.Invariant($" · {size.X:0.##} × {size.Y:0.##} × {size.Z:0.##} units");
            return new PartInfo(detail, ModelMod.GameCenter(model), visible.Any(p => p.Material is not null), null);
        }
        catch (Exception ex) when (ex is IOException or InvalidDataException or FormatException or NotSupportedException
                                       or UnauthorizedAccessException or OverflowException or InvalidOperationException
                                       or System.Text.Json.JsonException or OutOfMemoryException)
        {
            return new PartInfo("The file cannot be read: " + ex.Message, null, false, ex);
        }
    }

    private void FillHosts(AddedPartItem item)
    {
        if (_mod is not { } mod) return;
        var automatic = item.Center is { } center ? mod.HostFor(center) : null;
        item.Hosts.Clear();
        item.Hosts.Add(new ModChoice("", automatic is null ? "Automatic" : $"Automatic: {automatic.Name}"));
        foreach (var model in Models.Where(m => m.Model.CanHost)) item.Hosts.Add(new ModChoice(model.Model.Key, model.Label));
        item.Load(item.Hosts[0], null);
    }

    /// <summary>Lists what the part can be drawn with: its own image or colour, or a material of the model that takes it.</summary>
    internal void FillSurfaces(AddedPartItem item, bool keep)
    {
        if (_mod is not { } mod) return;
        var host = mod.Models.FirstOrDefault(m => m.Key == item.Host?.Key && m.CanHost) ?? (item.Center is { } center ? mod.HostFor(center) : null);
        bool own = keep && item.Surface?.Key == AddedPartItem.OwnSurface;
        item.Surfaces.Clear();
        if (item.HasOwnSurface) item.Surfaces.Add(new ModChoice(AddedPartItem.OwnSurface, "Image or color of the part file"));
        foreach (var material in host?.Materials ?? [])
        {
            item.Surfaces.Add(new ModChoice(material.Mfm, "Ship material: " + Path.GetFileNameWithoutExtension(material.FileName)));
        }
        var choice = item.Surfaces.FirstOrDefault(s => s.Key == AddedPartItem.OwnSurface && (own || !keep))
                     ?? item.Surfaces.FirstOrDefault(s => s.Key == host?.HostMaterial?.Mfm)
                     ?? item.Surfaces.FirstOrDefault();
        item.Load(null, choice);
    }

    /// <summary>The changes the page shows.</summary>
    public ModelModEdits ToEdits() => new()
    {
        Hidden = Models.SelectMany(m => m.Parts).Where(p => p.Hidden).Select(p => p.Key).ToList(),
        Parts = Added.Select(a => new AddedPart
        {
            File = a.File,
            Host = a.Host?.Key ?? "",
            Texture = a.Surface?.Key == AddedPartItem.OwnSurface ? PartTexture.Own : PartTexture.Ship,
            Material = a.Surface is { Key: not AddedPartItem.OwnSurface } surface ? surface.Key : "",
        }).ToList(),
    };

    private static string Signature(ModelModEdits edits) =>
        string.Join('\n', edits.Hidden.Order(StringComparer.Ordinal)) + "\n--\n"
        + string.Join('\n', edits.Parts.Select(p => $"{p.File}|{p.Host}|{p.Texture}|{p.Material}"));

    /// <summary>Writes the changes into the mod folder. Returns false when the write failed.</summary>
    public async Task<bool> WriteAsync()
    {
        if (_mod is not { } mod || IsBusy) return false;
        var edits = ToEdits();
        return await RunAsync(mod, () => mod.Apply(edits, ImageIO.DecodeModelImage), "Mod written", "Could not write the mod");
    }

    /// <summary>Puts the files of the game back. The lists of the page stay, so the changes can be written again.</summary>
    public async Task<bool> RestoreAsync()
    {
        if (_mod is not { } mod || IsBusy) return false;
        return await RunAsync(mod, mod.Restore, "The files of the game are back", "Could not restore the files");
    }

    private async Task<bool> RunAsync(ModelMod mod, Func<ModelModResult> work, string done, string failed)
    {
        IsBusy = true;
        // A write and a build of the preview both read the files of the mod, so they take turns.
        await _modGate.WaitAsync();
        try
        {
            var result = await Task.Run(work);
            Log.Clear();
            foreach (string line in result.Lines) Log.Add(line);
            _main.Notify(NoticeKind.Success, done, result.Lines.Count > 0 ? result.Lines[^1] : "");
            return true;
        }
        catch (Exception ex) when (ex is IOException or InvalidDataException or FormatException or NotSupportedException
                                       or UnauthorizedAccessException or OverflowException or InvalidOperationException
                                       or System.Text.Json.JsonException or OutOfMemoryException or ArgumentException)
        {
            Log.Clear();
            Log.Add(ex.Message);
            _main.ReportError(failed, ex);
            return false;
        }
        finally
        {
            // What the folder holds now: the changes of this write, those of the write before, or none.
            _written = Signature(mod.LoadEdits());
            _modGate.Release();
            IsBusy = false;
            RaiseMod();
        }
    }
}
