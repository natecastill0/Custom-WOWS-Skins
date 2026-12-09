using System.Windows.Input;
using WorldOfSkins.Core;

namespace WorldOfSkins.App.ViewModels;

/// <summary>
/// Areas of a texture that follow the parts of the ship. A texture without a ship profile takes its areas from the
/// loaded model: hull sides, superstructure, decks, guns, and the hull below the waterline. Without a model that
/// shows the texture, its areas are found by colour alone.
/// </summary>
public sealed partial class StudioViewModel
{
    private const int SurfaceMapSize = 2048;
    private ICommand? _areasFromModel, _areasByColor;

    /// <summary>True when the areas of the texture being edited are told apart by the part of the ship they are on.</summary>
    public bool AreasFollowModel => Recipe.Regions.Any(region => region.Surface != ShipSurface.None);

    /// <summary>True when the texture being edited has a source file and no ship profile.</summary>
    private bool ActiveFindsAreas => Active.Base is not null && Recipe.BaseTexturePath is { } path && ShipProfiles.ForTexture(path) is null;

    /// <summary>True when the areas of the texture being edited are found by colour and the loaded model can name them.</summary>
    public bool CanTakeAreasFromModel => ActiveFindsAreas && Active.Surfaces is not null && !AreasFollowModel;

    /// <summary>True when the areas of the texture being edited follow the model.</summary>
    public bool CanFindAreasByColor => ActiveFindsAreas && AreasFollowModel;

    /// <summary>Says where the areas of the texture being edited come from and what they need.</summary>
    public string AreasNote
    {
        get
        {
            if (!ActiveFindsAreas) return "";
            bool reading = Active.Reading;
            if (AreasFollowModel)
            {
                if (Active.Surfaces is not null) return "The areas follow the parts of the ship, read from the loaded model.";
                return reading ? "Reading the parts of the ship from the model."
                    : "These areas follow the parts of a ship, and no loaded model shows this texture. Load the model of the ship in the Files step. Until then the areas are told apart by color alone.";
            }
            if (Active.Surfaces is not null) return "The areas are found by color. The loaded model can tell the hull sides, decks, and superstructure apart.";
            return reading ? "Reading the parts of the ship from the model."
                : "The areas are found by color: a color that is on the hull sides and on the deck is one area. Load the model of the ship in the Files step to tell the parts of the ship apart.";
        }
    }

    public bool HasAreasNote => AreasNote.Length > 0;

    /// <summary>Replaces the colour areas of the texture being edited with the areas of the loaded model.</summary>
    public ICommand AreasFromModelCommand => _areasFromModel ??= new RelayCommand(() => _ = ChooseAreasAsync(true), () => CanTakeAreasFromModel);

    /// <summary>Replaces the areas of the texture being edited with areas found by colour alone.</summary>
    public ICommand AreasByColorCommand => _areasByColor ??= new RelayCommand(() => _ = ChooseAreasAsync(false), () => CanFindAreasByColor);

    private void RaiseAreaSource()
    {
        Raise(nameof(AreasFollowModel));
        Raise(nameof(CanTakeAreasFromModel));
        Raise(nameof(CanFindAreasByColor));
        Raise(nameof(AreasNote));
        Raise(nameof(HasAreasNote));
        Raise(nameof(CanSetFinish));
        Raise(nameof(CanSetDepth));
        Raise(nameof(FinishNote));
        Raise(nameof(HasFinishNote));
        CommandManager.InvalidateRequerySuggested();
    }

    /// <summary>Slots of the pattern images with a loaded file, with their names.</summary>
    private List<(int Slot, string? Name)> LoadedImages()
    {
        var loaded = new List<(int Slot, string? Name)>();
        for (int i = 0; i < Recipe.Images.Length; i++)
        {
            if (_patternImages.Resolve(Recipe.Images[i].Path) is not null) loaded.Add((i, Recipe.Images[i].Name));
        }
        return loaded;
    }

    /// <summary>
    /// Finds the areas of a texture without a ship profile again: by the parts of the ship when a loaded model
    /// shows the texture, by colour otherwise. Without <paramref name="chosen"/> this happens only while the areas
    /// are as the app found them, and only when their source changes.
    /// </summary>
    /// <param name="chosen">True for the model and false for colour alone, as picked by hand. Null to follow the model.</param>
    /// <returns>True when the areas of the texture changed.</returns>
    private async Task<bool> DetectAreasAsync(SheetState state, bool? chosen = null, CancellationToken token = default)
    {
        int index = _states.IndexOf(state);
        if (index < 0 || index >= Recipe.SheetCount || state.Base is not { } image) return false;
        var sheet = Recipe.SheetAt(index);
        if (sheet.BaseTexturePath is null || ShipProfiles.ForTexture(sheet.BaseTexturePath) is not null) return false;
        if (chosen is null && state.Detected is null) return false;
        var surfaces = chosen == false ? null : state.Surfaces;
        bool follows = sheet.Regions.Any(region => region.Surface != ShipSurface.None);
        // The areas are found by colour already.
        if (chosen is null && surfaces is null && !follows) return false;
        if (chosen == true && surfaces is null) return false;

        PaintRegion[] regions;
        try
        {
            regions = await Task.Run(() => surfaces is null ? PaintRegions.Detect(image) : PaintRegions.Detect(image, surfaces), token);
        }
        catch (OperationCanceledException)
        {
            return false;
        }
        // The textures of the skin and the areas may have changed while the texture was read.
        index = _states.IndexOf(state);
        if (token.IsCancellationRequested || index < 0 || index >= Recipe.SheetCount || !ReferenceEquals(state.Base, image)) return false;
        if (chosen is null && (state.Detected is null || !ReferenceEquals(state.Surfaces, surfaces))) return false;

        sheet = Recipe.SheetAt(index);
        sheet.Regions = PaintRegions.UseImages(regions, LoadedImages());
        sheet.RegionMask = regions.Length > 1;
        _loading = true;
        Recipe.SetSheet(index, sheet);
        _loading = false;
        // Areas found by colour on request stay, whatever model is loaded later.
        state.Detected = chosen == false ? null : regions;
        state.Dirty = true;
        if (index == ActiveIndex)
        {
            RebuildAreaRows();
            RaiseAreaSource();
        }
        return true;
    }

    private async Task ChooseAreasAsync(bool byModel)
    {
        var state = Active;
        Begin();
        try
        {
            if (!await DetectAreasAsync(state, byModel)) return;
            ScheduleRender();
            _main.Notify(NoticeKind.Success, byModel ? "Areas taken from the model" : "Areas found by color",
                "What each area is filled with was set again. Outlined areas and images on parts of the texture stay.");
        }
        catch (Exception ex) when (ex is ArgumentException or InvalidOperationException or OutOfMemoryException)
        {
            _main.ReportError("Could not find the areas", ex);
        }
        finally
        {
            End();
        }
    }

    /// <summary>
    /// Finds the areas of a texture again when no map of the model is being built for it. A map that is being
    /// built does this itself when it is ready.
    /// </summary>
    private async void RefreshAreas(SheetState state)
    {
        if (state.Reading) return;
        try
        {
            if (await DetectAreasAsync(state)) ScheduleRender();
        }
        catch (Exception ex) when (ex is ArgumentException or InvalidOperationException or OutOfMemoryException)
        {
            AppPaths.Log(ex);
        }
    }

    /// <summary>Waits for the maps of the model that are being built, so a build paints with them.</summary>
    private async Task MapsReadyAsync()
    {
        foreach (var maps in _states.Select(state => state.Maps).OfType<Task>().ToList())
        {
            try
            {
                await maps;
            }
            catch (Exception ex) when (ex is not OutOfMemoryException)
            {
                // Reported where the map was built.
            }
        }
    }
}
