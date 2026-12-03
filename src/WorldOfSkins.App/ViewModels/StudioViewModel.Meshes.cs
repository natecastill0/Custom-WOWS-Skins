using System.IO;
using System.Windows.Input;
using WorldOfSkins.Core;

namespace WorldOfSkins.App.ViewModels;

/// <summary>One mesh of the loaded model in the mesh list of the Files step.</summary>
public sealed class MeshItem : ObservableObject
{
    private readonly MeshPart _part;
    private readonly Action _changed;
    private bool _isVisible;

    public MeshItem(MeshInfo info, MeshPart part, Action changed)
    {
        Info = info;
        _part = part;
        _changed = changed;
        _isVisible = !part.Hidden;

        var details = new List<string>();
        if (info.NodePath.Length > 0) details.Add(info.NodePath);
        details.Add($"{info.Triangles:N0} triangles");
        if (info.Material.Length > 0) details.Add(info.Material);
        if (info.TextureSize is { } size) details.Add($"{size.Width} × {size.Height}");
        Detail = string.Join(" · ", details);

        var flags = new List<string>();
        if (info.Untextured) flags.Add("no texture");
        if (info.Lod is { } lod) flags.Add($"LOD {lod}");
        if (info.Overlaps is { } other) flags.Add($"overlaps #{other + 1}");
        Flags = string.Join(" · ", flags);
    }

    public MeshInfo Info { get; }

    /// <summary>Number in the list, starting at 1, and the name of the mesh.</summary>
    public string Title => $"{Info.Index + 1}. {Info.Name}";

    /// <summary>Node path, triangle count, material name, and texture size.</summary>
    public string Detail { get; }

    /// <summary>Warnings: no texture, level of detail, and the mesh this one overlaps.</summary>
    public string Flags { get; }

    public bool HasFlags => Flags.Length > 0;

    public bool IsVisible
    {
        get => _isVisible;
        set { if (Show(value)) _changed(); }
    }

    /// <summary>Shows or hides the mesh without reporting the change. Returns true when the state changed.</summary>
    public bool Show(bool visible)
    {
        _part.Hidden = !visible;
        return Set(ref _isVisible, visible, nameof(IsVisible));
    }
}

// Files: the meshes of an imported GLB model, switched on and off for the preview.
public sealed partial class StudioViewModel
{
    private IReadOnlyList<MeshItem> _meshItems = [];
    private MeshItem? _selectedMesh;
    private string? _meshVisibilityFile;
    private ICommand? _showAllMeshes, _hideAllMeshes, _invertMeshes, _keepBestLod, _hideDuplicateMeshes, _hideUntexturedMeshes, _soloMesh;

    /// <summary>Meshes of the loaded GLB model. Empty for the built-in hulls and OBJ models.</summary>
    public IReadOnlyList<MeshItem> MeshItems => _meshItems;

    public bool HasMeshItems => _meshItems.Count > 0;

    public MeshItem? SelectedMesh { get => _selectedMesh; set => Set(ref _selectedMesh, value); }

    public string MeshSummary
    {
        get
        {
            int untextured = _meshItems.Count(m => m.Info.Untextured), lods = _meshItems.Count(m => m.Info.Lod is not null),
                overlaps = _meshItems.Count(m => m.Info.Overlaps is not null);
            return $"{_meshItems.Count(m => m.IsVisible):N0} of {_meshItems.Count:N0} shown · {untextured:N0} without a texture · "
                   + $"{lods:N0} with a LOD number · {overlaps:N0} overlapping";
        }
    }

    /// <summary>File that keeps the hidden meshes of each model.</summary>
    public string MeshVisibilityFile { get => _meshVisibilityFile ?? AppPaths.MeshVisibilityFile; set => _meshVisibilityFile = value; }

    public ICommand ShowAllMeshesCommand => _showAllMeshes ??= new RelayCommand(() => SetMeshes(_ => true));
    public ICommand HideAllMeshesCommand => _hideAllMeshes ??= new RelayCommand(() => SetMeshes(_ => false));
    public ICommand InvertMeshesCommand => _invertMeshes ??= new RelayCommand(() => SetMeshes(m => !m.IsVisible));
    public ICommand KeepBestLodCommand => _keepBestLod ??= new RelayCommand(() => HideMeshes(MeshCleanup.LowerLods));
    public ICommand HideDuplicateMeshesCommand => _hideDuplicateMeshes ??= new RelayCommand(() => HideMeshes(MeshCleanup.Duplicates));
    public ICommand HideUntexturedMeshesCommand => _hideUntexturedMeshes ??= new RelayCommand(() => HideMeshes(MeshCleanup.Untextured));

    public ICommand SoloMeshCommand => _soloMesh ??= new RelayCommand(
        () => { var only = _selectedMesh; SetMeshes(m => ReferenceEquals(m, only)); }, () => _selectedMesh is not null);

    /// <summary>Lists the meshes of the model and hides the ones stored as hidden for its file.</summary>
    private void RebuildMeshItems()
    {
        _selectedMesh = null;
        var items = new List<MeshItem>();
        if (HasCustomModel && Recipe.ModelPath is { } path && Path.GetExtension(path).Equals(".glb", StringComparison.OrdinalIgnoreCase))
        {
            var hidden = MeshVisibilityStore.Load(MeshVisibilityFile, path);
            foreach (var info in MeshCleanup.Describe(_model))
            {
                var part = _model.Parts[info.Index];
                part.Hidden = hidden.Contains(info.Key);
                items.Add(new MeshItem(info, part, OnMeshVisibilityChanged));
            }
        }
        _meshItems = items;
        Raise(nameof(MeshItems));
        Raise(nameof(HasMeshItems));
        Raise(nameof(SelectedMesh));
        Raise(nameof(MeshSummary));
    }

    private void HideMeshes(Func<IReadOnlyList<MeshInfo>, IReadOnlySet<int>> find)
    {
        var hide = find(_meshItems.Select(m => m.Info).ToList());
        SetMeshes(m => m.IsVisible && !hide.Contains(m.Info.Index));
    }

    private void SetMeshes(Func<MeshItem, bool> visible)
    {
        bool changed = false;
        foreach (var item in _meshItems) changed |= item.Show(visible(item));
        if (changed) OnMeshVisibilityChanged();
    }

    private void OnMeshVisibilityChanged()
    {
        Raise(nameof(MeshSummary));
        if (Recipe.ModelPath is not { } path) return;
        try
        {
            MeshVisibilityStore.Save(MeshVisibilityFile, path, _meshItems.Where(m => !m.IsVisible).Select(m => m.Info.Key));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or NotSupportedException)
        {
            _main.ReportError("Could not save the hidden meshes", ex);
        }
    }
}
