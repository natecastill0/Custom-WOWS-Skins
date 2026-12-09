using System.IO;
using WorldOfSkins.Core;

namespace WorldOfSkins.App.ViewModels;

/// <summary>The gloss and metal map and the normal map of a texture for the 3D preview.</summary>
/// <param name="Normal">Normal map with Z in blue, or null to keep the map of the model.</param>
/// <param name="MetalRough">Map with roughness in green and metal in blue, or null to keep the map of the model.</param>
public sealed record SurfacePreview(PixelBuffer? Normal, PixelBuffer? MetalRough);

/// <summary>
/// Gloss, metal, and depth of the painted areas: whether the source texture has the maps of the game next to it, and
/// the changed maps for the 3D preview.
/// </summary>
public sealed partial class StudioViewModel
{
    private IReadOnlyDictionary<string, SurfacePreview> _surfaceMaps = new Dictionary<string, SurfacePreview>();

    /// <summary>The changed maps of the textures of the skin, by texture key of the model, for the 3D preview.</summary>
    public IReadOnlyDictionary<string, SurfacePreview> SurfaceMaps { get => _surfaceMaps; private set => Set(ref _surfaceMaps, value); }

    /// <summary>True when the texture being edited has its gloss and metal map (<c>_mg</c>) next to it.</summary>
    public bool CanSetFinish => SurfaceFinish.MapFiles(Recipe.BaseTexturePath, SurfaceFinish.GlossSuffix).Count > 0;

    /// <summary>True when the texture being edited has its normal map (<c>_n</c>) next to it.</summary>
    public bool CanSetDepth => SurfaceFinish.MapFiles(Recipe.BaseTexturePath, SurfaceFinish.NormalSuffix).Count > 0;

    /// <summary>Which maps of the game the painted areas can change, in one line.</summary>
    public string FinishNote
    {
        get
        {
            if (Recipe.BaseTexturePath is not { } path || !HasBaseTexture) return "";
            string name = Path.GetFileNameWithoutExtension(path);
            bool finish = CanSetFinish, depth = CanSetDepth;
            if (finish && depth)
                return "Painted areas can set gloss, metal, and depth: the gloss and metal map (_mg) and the normal map (_n) are next to the texture.";
            if (finish)
                return "Painted areas can set gloss and metal. Depth needs the normal map (_n) next to the texture.";
            if (depth)
                return "Painted areas can set depth. Gloss and metal need the gloss and metal map (_mg) next to the texture.";
            return $"Gloss, metal, and depth need the _mg and _n files of {name} next to it, from the same unpacked game folder.";
        }
    }

    public bool HasFinishNote => FinishNote.Length > 0;

    /// <summary>
    /// Makes the changed maps of a texture for the 3D preview from the maps of the game next to its source texture,
    /// or drops them when no painted area changes a map.
    /// </summary>
    private async Task UpdateFinishAsync(SheetState state, SkinRecipe recipe, PixelBuffer? source, PixelBuffer skin,
        SurfaceMap? surfaces, CancellationToken token)
    {
        var regions = recipe.RegionMask ? recipe.Regions : [];
        bool finish = SurfaceFinish.ChangesFinish(regions), depth = SurfaceFinish.ChangesDepth(regions);
        string? path = recipe.BaseTexturePath;
        if (source is null || path is null || (!finish && !depth))
        {
            if (state.Finish is null) return;
            state.Finish = null;
            PublishSurfaceMaps();
            return;
        }
        try
        {
            var result = await Task.Run(() =>
            {
                if (state.MapsOf != path)
                {
                    var glossFiles = SurfaceFinish.MapFiles(path, SurfaceFinish.GlossSuffix);
                    var normalFiles = SurfaceFinish.MapFiles(path, SurfaceFinish.NormalSuffix);
                    int side = Math.Max(source.Width, source.Height);
                    state.GlossOriginal = glossFiles.Count > 0 ? SurfaceFinish.LoadLevel(glossFiles, side).Resize(source.Width, source.Height) : null;
                    state.NormalOriginal = normalFiles.Count > 0 ? SurfaceFinish.LoadLevel(normalFiles, side).Resize(source.Width, source.Height) : null;
                    state.MapsOf = path;
                }
                PixelBuffer? metalRough = null, normal = null;
                if (finish && state.GlossOriginal is { } gloss)
                {
                    var map = SurfaceFinish.GlossMetal(new PixelBuffer(gloss.Width, gloss.Height, (byte[])gloss.Data.Clone()), source, regions, surfaces, token);
                    metalRough = SurfaceFinish.ToMetalRoughness(map);
                }
                if (depth && state.NormalOriginal is { } original)
                {
                    var map = SurfaceFinish.Depth(new PixelBuffer(original.Width, original.Height, (byte[])original.Data.Clone()), source, skin, regions, surfaces, token);
                    normal = SurfaceFinish.ToNormal(map);
                }
                return metalRough is null && normal is null ? null : new SurfacePreview(normal, metalRough);
            }, token);
            if (token.IsCancellationRequested) return;
            state.Finish = result;
            PublishSurfaceMaps();
        }
        catch (OperationCanceledException) { }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidDataException or NotSupportedException)
        {
            state.MapsOf = path;
            state.GlossOriginal = state.NormalOriginal = null;
            AppPaths.Log(ex);
        }
    }

    /// <summary>Hands the changed maps of every texture of the skin to the 3D preview.</summary>
    private void PublishSurfaceMaps()
    {
        var map = new Dictionary<string, SurfacePreview>(StringComparer.Ordinal);
        foreach (var state in _states)
        {
            if (!_showSkin) break;
            if (state.Target is { } key && state.Finish is { } finish) map.TryAdd(key, finish);
        }
        SurfaceMaps = map;
    }
}
