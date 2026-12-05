using System.Collections.ObjectModel;
using System.Windows.Input;
using WorldOfSkins.App.Controls;
using WorldOfSkins.Core;

namespace WorldOfSkins.App.ViewModels;

/// <summary>
/// The 3D preview of the Models page: the models of the ship from the files the game wrote, with the parts hidden
/// and the part files added as the lists of the page have them, before anything is written.
/// </summary>
public sealed partial class ModelsViewModel
{
    // A write and a build of the preview both read the files of the mod, so they take turns.
    private readonly SemaphoreSlim _modGate = new(1, 1);
    private ModPreview? _preview;
    private ModPreviewCache _previewCache = new();
    private readonly Dictionary<string, MeshPart> _previewMeshes = new(StringComparer.Ordinal);

    /// <summary>What the build asked for last shows: the models and the part files with their settings.</summary>
    private string? _previewSignature;

    private int _previewWanted, _previewVersion;
    private bool _filling, _showPreview, _markAdded = true, _previewBusy, _previewFitHeight;
    private ShipModel? _previewModel;
    private MeshPart? _previewSelected;
    private IReadOnlySet<MeshPart>? _previewMarked;
    private string _previewKey = "", _previewCaption = "";
    private object? _selectedItem;
    private ICommand? _viewCommand;

    /// <summary>What the preview could not draw.</summary>
    public ObservableCollection<string> PreviewNotes { get; } = [];

    public bool HasPreviewNotes => PreviewNotes.Count > 0;

    /// <summary>True to show the preview above the lists. Kept between sessions.</summary>
    public bool ShowPreview
    {
        get => _showPreview;
        set
        {
            if (!Set(ref _showPreview, value)) return;
            _main.Settings.ModelsPreview = value;
            _main.Settings.Save();
            Raise(nameof(PreviewOpen));
            UpdatePreview();
        }
    }

    /// <summary>True when a mod is open and the preview is shown.</summary>
    public bool PreviewOpen => IsOpen && ShowPreview;

    /// <summary>True to tint the meshes of the part files, so their place on the ship shows.</summary>
    public bool MarkAdded
    {
        get => _markAdded;
        set { if (Set(ref _markAdded, value)) UpdateMarked(); }
    }

    public ShipModel? PreviewModel { get => _previewModel; private set => Set(ref _previewModel, value); }

    /// <summary>Changes when a part of the preview was shown or hidden.</summary>
    public int PreviewVersion { get => _previewVersion; private set => Set(ref _previewVersion, value); }

    /// <summary>The mesh of the part picked in a list or on the ship.</summary>
    public MeshPart? PreviewSelected { get => _previewSelected; private set => Set(ref _previewSelected, value); }

    public IReadOnlySet<MeshPart>? PreviewMarked { get => _previewMarked; private set => Set(ref _previewMarked, value); }

    /// <summary>Names the models the preview shows. The camera returns to its default view when it changes.</summary>
    public string PreviewKey { get => _previewKey; private set => Set(ref _previewKey, value); }

    /// <summary>True for a mounted model shown alone, which can be as tall as it is long.</summary>
    public bool PreviewFitHeight { get => _previewFitHeight; private set => Set(ref _previewFitHeight, value); }

    public bool PreviewBusy
    {
        get => _previewBusy;
        private set { if (Set(ref _previewBusy, value)) Raise(nameof(PreviewEmpty)); }
    }

    /// <summary>What the preview shows, in one line.</summary>
    public string PreviewCaption { get => _previewCaption; private set => Set(ref _previewCaption, value); }

    /// <summary>True when the preview was built and has nothing to draw.</summary>
    public bool PreviewEmpty => !PreviewBusy && _preview is { } preview && preview.Model.VisibleTriangleCount == 0;

    /// <summary>Raised when the camera of the preview should move to a fixed position.</summary>
    public event Action<ViewPreset>? ViewRequested;

    /// <summary>Raised with the entry of a list that a click on the ship picked, to scroll it into view.</summary>
    public event Action<object>? ItemFocusRequested;

    public ICommand ViewCommand => _viewCommand ??= new RelayCommand(parameter =>
    {
        if (parameter is ViewPreset preset) ViewRequested?.Invoke(preset);
        else if (parameter is string name && Enum.TryParse(name, out ViewPreset parsed)) ViewRequested?.Invoke(parsed);
    });

    /// <summary>Forgets the preview of the mod that was open.</summary>
    private void ResetPreview()
    {
        _previewWanted++;
        _preview = null;
        _previewMeshes.Clear();
        _previewCache = new ModPreviewCache();
        _previewSignature = null;
        _selectedItem = null;
        PreviewModel = null;
        PreviewSelected = null;
        PreviewMarked = null;
        PreviewCaption = "";
        PreviewBusy = false;
        PreviewNotes.Clear();
        Raise(nameof(HasPreviewNotes));
        Raise(nameof(PreviewEmpty));
    }

    /// <summary>
    /// Brings the preview up to the lists of the page. A part that was hidden or shown changes the model on
    /// screen at once. Another model, or a change to the part files, builds the model again.
    /// </summary>
    internal void UpdatePreview()
    {
        if (_filling) return;
        if (_selectedItem is AddedPartItem added && !Added.Contains(added)) SelectPart(null);
        if (_mod is not { } mod || !ShowPreview || _selectedModel is not { } selected) return;
        SyncHidden();
        string modelKey = selected.Model.Key;
        string signature = string.Join('|', mod.PreviewModels(modelKey).Select(m => m.Key)) + "\n"
                           + string.Join('\n', Added.Select(a => $"{a.File}|{a.Host?.Key}|{a.Surface?.Key}"));
        if (signature == _previewSignature) return;
        _previewSignature = signature;
        _ = BuildPreviewAsync(mod, modelKey);
    }

    private async Task BuildPreviewAsync(ModelMod mod, string modelKey)
    {
        int wanted = ++_previewWanted;
        PreviewBusy = true;
        await _modGate.WaitAsync();
        try
        {
            // A later request builds in place of this one.
            if (wanted != _previewWanted || !ReferenceEquals(mod, _mod)) return;
            var edits = ToEdits();
            var cache = _previewCache;
            var preview = await Task.Run(() => mod.Preview(modelKey, edits, ImageIO.DecodeModelImage, cache));
            if (wanted != _previewWanted || !ReferenceEquals(mod, _mod)) return;
            ShowBuilt(mod, preview);
        }
        catch (Exception ex)
        {
            // Nothing awaits this task. A model file can fail in many ways, and none of them may end the app.
            AppPaths.Log(ex);
            if (wanted != _previewWanted) return;
            PreviewNotes.Clear();
            PreviewNotes.Add("The preview could not be built: " + ex.Message);
            Raise(nameof(HasPreviewNotes));
        }
        finally
        {
            _modGate.Release();
            if (wanted == _previewWanted) PreviewBusy = false;
        }
    }

    private void ShowBuilt(ModelMod mod, ModPreview preview)
    {
        _preview = preview;
        _previewMeshes.Clear();
        foreach (var part in preview.Parts)
        {
            if (!part.Added) _previewMeshes.TryAdd(ModelModEdits.HiddenKey(part.ModelKey, part.Part!), part.Mesh);
        }
        // A part hidden or shown while the model was built.
        foreach (var item in Models.SelectMany(m => m.Parts))
        {
            if (_previewMeshes.TryGetValue(item.Key, out var mesh)) mesh.Hidden = item.Hidden;
        }
        var shown = mod.Models.FirstOrDefault(m => preview.Models.Count == 1 && m.Key == preview.Models[0]);
        PreviewFitHeight = shown is { IsHull: false };
        PreviewKey = mod.Root + "|" + string.Join('|', preview.Models);
        PreviewModel = preview.Model;
        UpdateMarked();
        PreviewSelected = MeshOf(_selectedItem);
        PreviewNotes.Clear();
        foreach (string note in preview.Notes) PreviewNotes.Add(note);
        Raise(nameof(HasPreviewNotes));
        RaiseCaption();
    }

    private void RaiseCaption()
    {
        if (_preview is not { } preview || preview.Models.Count == 0)
        {
            PreviewCaption = "";
        }
        else
        {
            string first = preview.Models[0];
            string triangles = $"{preview.Model.VisibleTriangleCount:N0} triangles shown";
            bool hull = _mod?.Models.FirstOrDefault(m => m.Key == first) is { IsHull: true };
            PreviewCaption = hull
                ? $"Hull of {first[..first.IndexOf('/')]} · {preview.Models.Count} model{(preview.Models.Count == 1 ? "" : "s")} · {triangles}"
                : $"{first[(first.LastIndexOf('/') + 1)..]} alone · {triangles}";
        }
        Raise(nameof(PreviewEmpty));
    }

    private void SyncHidden()
    {
        if (_preview is null) return;
        bool changed = false;
        foreach (var item in Models.SelectMany(m => m.Parts))
        {
            if (!_previewMeshes.TryGetValue(item.Key, out var mesh) || mesh.Hidden == item.Hidden) continue;
            mesh.Hidden = item.Hidden;
            changed = true;
        }
        if (!changed) return;
        PreviewVersion++;
        RaiseCaption();
    }

    private void UpdateMarked()
    {
        var added = MarkAdded ? _preview?.Parts.Where(p => p.Added).Select(p => p.Mesh).ToHashSet() : null;
        PreviewMarked = added is { Count: > 0 } ? added : null;
    }

    private MeshPart? MeshOf(object? item) => item switch
    {
        ModPartItem part => _previewMeshes.GetValueOrDefault(part.Key),
        AddedPartItem added => _preview?.Parts.FirstOrDefault(p => p.File == added.File)?.Mesh,
        _ => null,
    };

    /// <summary>Picks an entry of the list of parts or of part files, or none. The preview tints its mesh.</summary>
    public void SelectPart(object? item)
    {
        if (item is not (ModPartItem or AddedPartItem)) item = null;
        if (!ReferenceEquals(item, _selectedItem))
        {
            if (_selectedItem is ModPartItem lastPart) lastPart.IsSelected = false;
            if (_selectedItem is AddedPartItem lastFile) lastFile.IsSelected = false;
            _selectedItem = item;
            if (item is ModPartItem part) part.IsSelected = true;
            if (item is AddedPartItem file) file.IsSelected = true;
        }
        PreviewSelected = MeshOf(item);
    }

    /// <summary>
    /// Picks the entry that belongs to a mesh of the preview, after a click on the ship. The index is that of
    /// the mesh in the model, or -1 for a click beside the ship.
    /// </summary>
    public void SelectPreviewPart(int index)
    {
        if (_preview is not { } preview || index < 0 || index >= preview.Parts.Count)
        {
            SelectPart(null);
            return;
        }
        var picked = preview.Parts[index];
        object? item;
        if (picked.Added)
        {
            item = Added.FirstOrDefault(a => a.File == picked.File);
        }
        else
        {
            var model = Models.FirstOrDefault(m => m.Model.Key == picked.ModelKey);
            item = model?.Parts.FirstOrDefault(p => p.Name == picked.Part);
            // The other hull models are in the same preview, so this builds nothing.
            if (model is not null && !ReferenceEquals(model, SelectedModel)) SelectedModel = model;
        }
        SelectPart(item);
        // A part file can hold several meshes: the tint goes on the one that was clicked.
        if (item is not null) PreviewSelected = picked.Mesh;
        if (item is not null) ItemFocusRequested?.Invoke(item);
    }
}
