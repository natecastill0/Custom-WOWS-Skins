using System.IO;
using System.Windows.Input;
using Microsoft.Win32;
using WorldOfSkins.Core;

namespace WorldOfSkins.App.ViewModels;

/// <summary>
/// The color textures of the loaded model in the Files step: which of them the skin covers, the meshes that show
/// each one, the game files of the missing ones from a folder, and one fill for the paint of several textures.
/// </summary>
public sealed partial class StudioViewModel
{
    private IReadOnlyList<ModelTextureItem> _modelTextureItems = [];
    private ModelTextureItem? _selectedModelTexture;
    private FillOption? _bulkFill;
    private ICommand? _addMissingTextures, _applyBulkFill, _tickAddedTextures, _clearTickedTextures;

    /// <summary>The color textures of the loaded model, the textures of the ship first.</summary>
    public IReadOnlyList<ModelTextureItem> ModelTextureItems => _modelTextureItems;

    public bool HasModelTextures => _modelTextureItems.Count > 0;

    /// <summary>How many textures of the model the skin covers, in one line.</summary>
    public string ModelTexturesSummary
    {
        get
        {
            int total = _modelTextureItems.Count, added = _modelTextureItems.Count(item => item.IsAdded);
            if (total == 0) return "";
            int missing = total - added;
            return missing == 0
                ? $"The skin covers all {total} textures of the model."
                : $"{added} of {total} textures of the model added. {missing} missing: those parts keep the images stored in the model and are not written by a build.";
        }
    }

    /// <summary>The texture picked in the list. The meshes that show it are tinted in the preview.</summary>
    public ModelTextureItem? SelectedModelTexture
    {
        get => _selectedModelTexture;
        set
        {
            if (!Set(ref _selectedModelTexture, value)) return;
            Raise(nameof(MarkedTextureParts));
        }
    }

    /// <summary>The meshes of the texture picked in the list, tinted in the preview of the Files step.</summary>
    public IReadOnlySet<MeshPart>? MarkedTextureParts
    {
        get
        {
            if (Step != StudioStep.Files || _selectedModelTexture is not { } item) return null;
            var parts = item.Texture.Parts.Where(i => i < _model.Parts.Count).Select(i => _model.Parts[i]).ToHashSet();
            return parts.Count > 0 ? parts : null;
        }
    }

    /// <summary>Choices for the fill of the paint of the ticked textures.</summary>
    public IReadOnlyList<FillOption> BulkFillOptions => FillOptions(outline: false);

    public FillOption? BulkFill
    {
        get => _bulkFill;
        set => Set(ref _bulkFill, value);
    }

    public bool HasTickedTextures => _modelTextureItems.Any(item => item.IsTicked && item.IsAdded);

    /// <summary>Asks for a folder of unpacked game files and adds the color textures of the model that the skin lacks.</summary>
    public ICommand AddMissingTexturesCommand => _addMissingTextures ??= new RelayCommand(AddMissingTextures,
        () => !IsBusy && _modelTextureItems.Any(item => !item.IsAdded));

    /// <summary>Gives the paint of every ticked texture the fill picked in <see cref="BulkFill"/>.</summary>
    public ICommand ApplyBulkFillCommand => _applyBulkFill ??= new RelayCommand(() => _ = ApplyBulkFillAsync(),
        () => !IsBusy && _bulkFill is not null && HasTickedTextures);

    public ICommand TickAddedTexturesCommand => _tickAddedTextures ??= new RelayCommand(() => TickTextures(item => item.IsAdded),
        () => _modelTextureItems.Any(item => item.IsAdded));

    public ICommand ClearTickedTexturesCommand => _clearTickedTextures ??= new RelayCommand(() => TickTextures(_ => false),
        () => _modelTextureItems.Any(item => item.IsTicked));

    private void TickTextures(Func<ModelTextureItem, bool> ticked)
    {
        foreach (var item in _modelTextureItems) item.IsTicked = ticked(item);
        Raise(nameof(HasTickedTextures));
        CommandManager.InvalidateRequerySuggested();
    }

    /// <summary>Index of the texture of the skin that the model shows as <paramref name="key"/>, or -1.</summary>
    private int SheetShownAs(string key)
    {
        for (int i = 0; i < Math.Min(_states.Count, Recipe.SheetCount); i++)
        {
            if (_states[i].Target == key && Recipe.SheetAt(i).BaseTexturePath is not null) return i;
        }
        return -1;
    }

    private void RebuildModelTextureItems()
    {
        string? selected = _selectedModelTexture?.Key;
        var ticked = _modelTextureItems.Where(item => item.IsTicked).Select(item => item.Key).ToHashSet(StringComparer.Ordinal);
        var items = new List<ModelTextureItem>();
        if (HasCustomModel && _model.HasAuthoredUvs)
        {
            var options = FillOptions(outline: false);
            foreach (var texture in ModelTextures.List(_model))
            {
                int sheet = SheetShownAs(texture.Key);
                FillOption? fill = null;
                if (sheet >= 0)
                {
                    var regions = Recipe.SheetAt(sheet).Regions;
                    var paint = PaintRegions.PaintOf(regions);
                    int first = Array.IndexOf(paint, true);
                    fill = first < 0 || !regions[first].Paint ? options[0] : Pick(options, true, regions[first].Fill, regions[first].Image);
                }
                items.Add(new ModelTextureItem(texture, sheet, options, fill, ticked.Contains(texture.Key), OnTextureFillChanged, OnTextureTicked));
            }
        }
        _modelTextureItems = items;
        Raise(nameof(ModelTextureItems));
        Raise(nameof(HasModelTextures));
        Raise(nameof(ModelTexturesSummary));
        Raise(nameof(HasTickedTextures));
        Raise(nameof(BulkFillOptions));
        _selectedModelTexture = selected is null ? null : items.FirstOrDefault(item => item.Key == selected);
        Raise(nameof(SelectedModelTexture));
        Raise(nameof(MarkedTextureParts));
        CommandManager.InvalidateRequerySuggested();
    }

    private void OnTextureTicked(ModelTextureItem item)
    {
        Raise(nameof(HasTickedTextures));
        CommandManager.InvalidateRequerySuggested();
    }

    private void OnTextureFillChanged(ModelTextureItem item)
    {
        if (item.Fill is { } fill && item.SheetIndex >= 0) _ = FillTexturesAsync([item.SheetIndex], fill);
    }

    private async Task ApplyBulkFillAsync()
    {
        if (_bulkFill is not { } fill) return;
        var sheets = _modelTextureItems.Where(item => item.IsTicked && item.SheetIndex >= 0).Select(item => item.SheetIndex).Distinct().ToList();
        if (sheets.Count == 0) return;
        await FillTexturesAsync(sheets, fill);
        _main.Notify(NoticeKind.Success, sheets.Count == 1 ? "Fill set for 1 texture" : $"Fill set for {sheets.Count} textures",
            $"The paint of each texture takes: {fill.Name}. The other areas of the textures stay as they are.");
    }

    /// <summary>
    /// Gives the paint of textures of the skin one fill. The areas of the model are read first, so a texture whose
    /// areas are still being found does not lose the fill to them. The areas count as changed by hand afterwards.
    /// </summary>
    private async Task FillTexturesAsync(IReadOnlyList<int> sheets, FillOption fill)
    {
        Begin();
        try
        {
            await MapsReadyAsync();
            foreach (int index in sheets)
            {
                if (index < 0 || index >= Recipe.SheetCount || index >= _states.Count) continue;
                var sheet = Recipe.SheetAt(index);
                var first = sheet.Regions.FirstOrDefault(r => r.Paint);
                var tint = first.Paint && first.Tint != default ? first.Tint : Recipe.Color1;
                sheet.Regions = PaintRegions.FillPaint(sheet.Regions, fill.Paint, fill.Kind, fill.Image, tint);
                sheet.RegionMask = sheet.Regions.Length > 1;
                _syncingAreas = index == ActiveIndex;
                Recipe.SetSheet(index, sheet);
                _syncingAreas = false;
                _states[index].Detected = null;
                _states[index].Dirty = true;
            }
            RebuildAreaRows();
            RebuildModelTextureItems();
            ScheduleRender();
        }
        finally
        {
            End();
        }
    }

    private async void AddMissingTextures()
    {
        var dialog = new OpenFolderDialog { Title = "Folder of unpacked game files with the textures of the model" };
        if (dialog.ShowDialog() == true) await AddMissingTexturesAsync(dialog.FolderName);
    }

    /// <summary>
    /// Searches a folder of unpacked game files for the color textures of the model that the skin lacks, and adds
    /// each one found with its group of files. Returns the number added.
    /// </summary>
    public async Task<int> AddMissingTexturesAsync(string folder)
    {
        var missing = _modelTextureItems.Where(item => !item.IsAdded).Select(item => item.Key).ToList();
        if (missing.Count == 0) return 0;
        Begin();
        try
        {
            IReadOnlyDictionary<string, string> found;
            try
            {
                found = await Task.Run(() => ModelTextures.FindInFolder(folder, missing));
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or System.Security.SecurityException)
            {
                _main.ReportError("Could not search the folder", ex);
                return 0;
            }

            var problems = new List<string>();
            int added = 0;
            // The textures of the ship first, as the list shows them.
            foreach (string key in missing)
            {
                if (!found.TryGetValue(key, out string? file)) continue;
                if (await AddTextureAsync(file, problems: problems) >= 0) added++;
            }
            RebuildModelTextureItems();
            int still = _modelTextureItems.Count(item => !item.IsAdded);
            var notes = new List<string>();
            if (still > 0) notes.Add(still == 1 ? "1 texture of the model was not found in the folder." : $"{still} textures of the model were not found in the folder.");
            if (_modelTextureItems.Any(item => item.IsAdded && item.Texture.Shared))
                notes.Add("Gun and equipment textures can be shared between ships: a skin on them changes those ships too.");
            notes.AddRange(problems);
            if (added > 0)
                _main.Notify(problems.Count > 0 ? NoticeKind.Warning : NoticeKind.Success,
                    added == 1 ? "Added 1 texture of the model" : $"Added {added} textures of the model", string.Join(" ", notes));
            else
                _main.Notify(NoticeKind.Warning, "No textures of the model found",
                    $"The folder holds no color texture (<name>_a.dd0 to _a.dds) of the {missing.Count} missing textures. Pick the folder the game files were unpacked to. "
                    + string.Join(" ", problems));
            return added;
        }
        finally
        {
            End();
        }
    }
}
