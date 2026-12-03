using System.IO;
using System.Windows.Input;
using Microsoft.Win32;
using WorldOfSkins.Core;

namespace WorldOfSkins.App.ViewModels;

// Files: the mesh list of an imported glTF model.
public sealed partial class StudioViewModel
{
    private const int MaxRememberedModels = 200;

    private IReadOnlyList<MeshItem> _allMeshItems = [];
    private IReadOnlyList<MeshItem> _meshItems = [];
    private MeshItem? _selectedMesh;
    private string _meshFilter = "";
    private int _partsVersion;
    private bool _changingMeshes, _meshesOpen, _colorPerMesh, _wireframe;
    private ICommand? _showMeshes, _hideMeshes, _invertMeshes, _keepHighestLod, _hideDuplicateMeshes, _hideUntexturedMeshes, _soloMesh,
        _saveCleanedModel;

    /// <summary>The meshes of the model that fit the filter. Empty for built-in hulls and OBJ models.</summary>
    public IReadOnlyList<MeshItem> MeshItems => _meshItems;

    public bool HasMeshes => _allMeshItems.Count > 0;

    /// <summary>
    /// True while the mesh list of the Files step is open. It starts closed and opens when a mesh is selected by a
    /// click on the ship.
    /// </summary>
    public bool MeshesOpen { get => _meshesOpen; set => Set(ref _meshesOpen, value); }

    /// <summary>Text that a mesh must contain in its name, node path, material, or flags to be listed.</summary>
    public string MeshFilter
    {
        get => _meshFilter;
        set
        {
            if (Set(ref _meshFilter, value ?? "")) ApplyMeshFilter();
        }
    }

    public MeshItem? SelectedMesh
    {
        get => _selectedMesh;
        set
        {
            if (!Set(ref _selectedMesh, value)) return;
            Raise(nameof(HighlightedPart));
            CommandManager.InvalidateRequerySuggested();
        }
    }

    /// <summary>The selected mesh, highlighted in the 3D preview while the Files step is open.</summary>
    public MeshPart? HighlightedPart => Step == StudioStep.Files ? _selectedMesh?.Part : null;

    /// <summary>
    /// True to draw each mesh in a colour of its own, in place of its textures, in the 3D preview of the Files
    /// step. Kept for the session only: it is not part of the skin, the settings, or any file.
    /// </summary>
    public bool ColorPerMesh
    {
        get => _colorPerMesh;
        set
        {
            if (Set(ref _colorPerMesh, value)) Raise(nameof(PreviewMeshColors));
        }
    }

    /// <summary>
    /// True to draw the triangles of the model as lines in the 3D preview of the Files step. Kept for the session
    /// only, as <see cref="ColorPerMesh"/>.
    /// </summary>
    public bool Wireframe
    {
        get => _wireframe;
        set
        {
            if (Set(ref _wireframe, value)) Raise(nameof(PreviewWireframe));
        }
    }

    /// <summary>
    /// True while the preview draws a colour per mesh: with the switch on, the Files step open, and a model that
    /// has a mesh list. The other steps always show the skin.
    /// </summary>
    public bool PreviewMeshColors => _colorPerMesh && Step == StudioStep.Files && HasMeshes;

    /// <summary>True while the preview draws the model as lines, under the conditions of <see cref="PreviewMeshColors"/>.</summary>
    public bool PreviewWireframe => _wireframe && Step == StudioStep.Files && HasMeshes;

    /// <summary>Changes each time a mesh is shown or hidden, for the preview to draw again.</summary>
    public int PartsVersion { get => _partsVersion; private set => Set(ref _partsVersion, value); }

    public string MeshSummary
    {
        get
        {
            int shown = _allMeshItems.Count(m => m.Shown);
            string listed = _meshItems.Count == _allMeshItems.Count ? "" : $" · {_meshItems.Count} listed";
            return $"{shown:N0} of {_allMeshItems.Count:N0} meshes shown · {_model.VisibleTriangleCount:N0} of {_model.TriangleCount:N0} triangles{listed}";
        }
    }

    public ICommand ShowMeshesCommand => _showMeshes ??= new RelayCommand(() => SetListedMeshes(_ => true), () => HasMeshes);
    public ICommand HideMeshesCommand => _hideMeshes ??= new RelayCommand(() => SetListedMeshes(_ => false), () => HasMeshes);
    public ICommand InvertMeshesCommand => _invertMeshes ??= new RelayCommand(() => SetListedMeshes(m => !m.Shown), () => HasMeshes);

    public ICommand KeepHighestLodCommand => _keepHighestLod ??= new RelayCommand(
        () => HideMeshes(MeshCleanup.LowerLods(MeshInfos()), "lower levels of detail"), () => HasMeshes);

    public ICommand HideDuplicateMeshesCommand => _hideDuplicateMeshes ??= new RelayCommand(
        () => HideMeshes(MeshCleanup.Duplicates(MeshInfos()), "duplicates"), () => HasMeshes);

    public ICommand HideUntexturedMeshesCommand => _hideUntexturedMeshes ??= new RelayCommand(
        () => HideMeshes(MeshCleanup.Untextured(MeshInfos()), "meshes without a texture"), () => HasMeshes);

    public ICommand SoloMeshCommand => _soloMesh ??= new RelayCommand(SoloMesh, () => _selectedMesh is not null);
    public ICommand SaveCleanedModelCommand => _saveCleanedModel ??= new RelayCommand(SaveCleanedModel, () => HasMeshes && !IsBusy);

    private List<MeshInfo> MeshInfos() => _allMeshItems.Select(m => m.Info).ToList();

    /// <summary>Reads the mesh list from the model. Called when the model changes.</summary>
    private void RebuildMeshItems()
    {
        var parts = _model.Parts;
        _allMeshItems = _model.HasAuthoredUvs && parts.Count > 0 && parts.All(p => p.Source is not null)
            ? MeshCleanup.Describe(_model).Select(info => new MeshItem(info, parts[info.Index], OnMeshChanged)).ToList()
            : [];
        _selectedMesh = null;
        _meshFilter = "";
        Raise(nameof(MeshFilter));
        Raise(nameof(SelectedMesh));
        Raise(nameof(HighlightedPart));
        Raise(nameof(HasMeshes));
        Raise(nameof(PreviewMeshColors));
        Raise(nameof(PreviewWireframe));
        ApplyMeshFilter();
    }

    private void ApplyMeshFilter()
    {
        string[] words = _meshFilter.Split(' ', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        _meshItems = words.Length == 0
            ? _allMeshItems
            : _allMeshItems.Where(m => words.All(w => m.SearchText.Contains(w, StringComparison.OrdinalIgnoreCase))).ToList();
        Raise(nameof(MeshItems));
        Raise(nameof(MeshSummary));
        if (_selectedMesh is not null && !_meshItems.Contains(_selectedMesh)) SelectedMesh = null;
    }

    private void OnMeshChanged(MeshItem item)
    {
        if (!_changingMeshes) AfterMeshChange();
    }

    private void AfterMeshChange()
    {
        PartsVersion++;
        Raise(nameof(MeshSummary));
        Raise(nameof(ModelLabel));
        RememberHiddenMeshes();
    }

    /// <summary>Shows or hides the meshes that fit the filter.</summary>
    private void SetListedMeshes(Func<MeshItem, bool> shown) => SetMeshes(_meshItems, shown);

    private void SetMeshes(IEnumerable<MeshItem> items, Func<MeshItem, bool> shown)
    {
        _changingMeshes = true;
        try
        {
            foreach (var item in items.ToList()) item.Shown = shown(item);
        }
        finally
        {
            _changingMeshes = false;
        }
        AfterMeshChange();
    }

    private void HideMeshes(IReadOnlyList<int> indices, string what)
    {
        var wanted = indices.ToHashSet();
        var items = _allMeshItems.Where(m => wanted.Contains(m.Info.Index) && m.Shown).ToList();
        if (items.Count == 0)
        {
            _main.Notify(NoticeKind.Info, "Nothing to hide", $"The model shows no {what}.");
            return;
        }
        SetMeshes(items, _ => false);
        _main.Notify(NoticeKind.Success, $"{items.Count:N0} meshes hidden", $"Hidden: {what}.");
    }

    /// <summary>Shows the selected mesh alone.</summary>
    private void SoloMesh()
    {
        if (_selectedMesh is not { } solo) return;
        SetMeshes(_allMeshItems, m => ReferenceEquals(m, solo));
    }

    /// <summary>Selects the mesh of a part of the model, for a click in the 3D preview. Clears the filter when it hides the mesh.</summary>
    public void SelectMeshOfPart(int partIndex)
    {
        if (Step != StudioStep.Files || !HasMeshes) return;
        var item = _allMeshItems.FirstOrDefault(m => m.Info.Index == partIndex);
        if (item is not null && !_meshItems.Contains(item)) MeshFilter = "";
        if (item is not null) MeshesOpen = true;
        SelectedMesh = item;
    }

    private static string MeshMemoryKey(string path) => Path.GetFullPath(path).ToUpperInvariant();

    /// <summary>Hides the meshes that were hidden when the model file was last used.</summary>
    private void ApplyRememberedMeshes(ShipModel model, string path)
    {
        if (!_main.Settings.HiddenMeshes.TryGetValue(MeshMemoryKey(path), out var remembered)) return;
        var hidden = remembered.ToHashSet(StringComparer.Ordinal);
        var keys = MeshCleanup.Keys(model);
        for (int i = 0; i < keys.Count; i++) model.Parts[i].Hidden = hidden.Contains(keys[i]);
    }

    private void RememberHiddenMeshes()
    {
        if (Recipe.ModelPath is not { } path || !HasMeshes) return;
        var store = _main.Settings.HiddenMeshes;
        string key = MeshMemoryKey(path);
        store.Remove(key);
        // A model in its state after loading needs no entry.
        if (_allMeshItems.Any(m => m.Part.Hidden != m.Info.Armor))
        {
            while (store.Count >= MaxRememberedModels) store.Remove(store.Keys.First());
            store[key] = _allMeshItems.Where(m => m.Part.Hidden).Select(m => m.Info.Key).ToArray();
        }
        _main.Settings.Save();
    }

    private async void SaveCleanedModel()
    {
        if (Recipe.ModelPath is not { } source) return;
        var dialog = new SaveFileDialog
        {
            Title = "Save the model without the hidden meshes",
            FileName = Path.GetFileNameWithoutExtension(source) + "_cleaned.glb",
            InitialDirectory = Path.GetDirectoryName(source),
            DefaultExt = ".glb",
            Filter = "Binary glTF model|*.glb",
        };
        if (dialog.ShowDialog() == true) await SaveCleanedModelAsync(dialog.FileName);
    }

    /// <summary>
    /// Writes the model file without the hidden meshes, and next to it a text file that lists them.
    /// The loaded model file is not overwritten.
    /// </summary>
    public async Task<bool> SaveCleanedModelAsync(string target)
    {
        if (Recipe.ModelPath is not { } source || !HasMeshes) return false;
        if (string.Equals(Path.GetFullPath(target), Path.GetFullPath(source), StringComparison.OrdinalIgnoreCase))
        {
            _main.Notify(NoticeKind.Warning, "Choose another file name", "The loaded model file is not overwritten.");
            return false;
        }
        var hidden = _allMeshItems.Where(m => m.Part.Hidden).ToList();
        var remove = hidden.Select(m => m.Part.Source!.Value).ToList();
        var removed = hidden.Select(m => m.Info).ToList();
        string list = Path.ChangeExtension(target, null) + ".removed.txt";
        Begin();
        try
        {
            var cleaned = await Task.Run(() =>
            {
                var result = MeshCleanup.RemoveFromGlb(File.ReadAllBytes(source), remove);
                File.WriteAllBytes(target, result.File);
                File.WriteAllText(list, MeshCleanup.RemovedList(Path.GetFileName(source), removed));
                return result;
            });
            _main.Notify(NoticeKind.Success, "Cleaned model saved",
                $"{cleaned.PrimitivesRemoved:N0} meshes removed, {cleaned.File.Length / 1048576.0:0.0} MB. {target}. Removed meshes are listed in {Path.GetFileName(list)}."
                + (cleaned.Compacted ? "" : " Data of the removed meshes stayed in the file: it uses an extension that is not read."));
            return true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidDataException or InvalidOperationException
                                       or NotSupportedException or System.Text.Json.JsonException or OutOfMemoryException)
        {
            _main.ReportError("Could not save the cleaned model", ex);
            return false;
        }
        finally
        {
            End();
        }
    }
}
