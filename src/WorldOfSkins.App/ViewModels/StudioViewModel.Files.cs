using System.IO;
using System.Windows.Media.Imaging;
using Microsoft.Win32;
using WorldOfSkins.Core;

namespace WorldOfSkins.App.ViewModels;

// Files and Look: the textures of the skin, the files dropped on the window, pattern images, and area fills.
public sealed partial class StudioViewModel
{
    private const string TextureFilter = "Textures|*.dds;*.dd0;*.dd1;*.dd2;*.png;*.jpg;*.jpeg;*.bmp;*.tif;*.tiff|All files|*.*";
    private const string ImageFilter = "Images|*.png;*.jpg;*.jpeg;*.bmp;*.tif;*.tiff;*.dds|All files|*.*";
    private const int MaxFolderFiles = 5000;

    private readonly Dictionary<string, BitmapSource> _patternThumbs = new(StringComparer.OrdinalIgnoreCase);
    private IReadOnlyList<SheetItem> _sheetItems = [];
    private IReadOnlyList<PatternImageItem> _imageItems = [];
    private IReadOnlyList<AreaRow> _areaRows = [];
    private IReadOnlyList<Rgb> _swatches = [];
    private bool _syncingAreas;
    private bool _syncingImages;
    private bool _listsChanging;
    private bool _imagesChanging;

    /// <summary>Every texture of the skin. A skin without a source texture has one entry for its generated pattern.</summary>
    public IReadOnlyList<SheetItem> SheetItems => _sheetItems;

    /// <summary>The textures of the skin that have a source file.</summary>
    public IReadOnlyList<SheetItem> TextureItems => _sheetItems.Where(item => Recipe.SheetAt(item.Index).BaseTexturePath is not null).ToList();

    public bool HasTextures => _states.Any(state => state.Base is not null) || Recipe.BaseTexturePath is not null || Recipe.SheetCount > 1;
    public bool HasSeveralSheets => _sheetItems.Count > 1;

    /// <summary>The texture being edited. Setting it switches to another texture of the skin.</summary>
    public int SelectedSheetIndex
    {
        get => _listsChanging ? -1 : ActiveIndex;
        set
        {
            // The list control reports -1 while its items are replaced.
            if (value >= 0 && !_listsChanging) SelectSheet(value);
        }
    }

    /// <summary>True when a texture of the skin belongs to a ship the app has settings for.</summary>
    public bool HasProfile => ActiveShip() is not null;

    public string AreasTitle => HasSeveralSheets ? $"Areas of {SheetTitle(ActiveIndex)}" : "Areas of the texture";

    private ShipProfile? ActiveShip()
    {
        for (int i = 0; i < Recipe.SheetCount; i++)
        {
            if (ShipProfiles.ForTexture(Recipe.SheetAt(i).BaseTexturePath) is { } known) return known.Ship;
        }
        return null;
    }

    private static string Stem(string? path) => string.IsNullOrEmpty(path)
        ? ""
        : Path.GetFileNameWithoutExtension(SkinFiles.Normalize(Path.GetFileName(path))).ToLowerInvariant();

    private int FindSheet(string stem)
    {
        if (stem.Length == 0) return -1;
        for (int i = 0; i < Recipe.SheetCount; i++)
        {
            if (Stem(Recipe.SheetAt(i).BaseTexturePath) == stem) return i;
        }
        return -1;
    }

    private string SheetTitle(int index)
    {
        var sheet = Recipe.SheetAt(index);
        if (ShipProfiles.ForTexture(sheet.BaseTexturePath) is { } known) return known.Sheet.Label;
        if (sheet.BaseTexturePath is { } path) return Path.GetFileNameWithoutExtension(path);
        return Recipe.SheetCount > 1 ? $"Texture {index + 1}" : "Generated pattern";
    }

    private void RebuildSheetItems()
    {
        if (_states.Count != Recipe.SheetCount) return;
        var items = new List<SheetItem>();
        for (int i = 0; i < _states.Count; i++)
        {
            var sheet = Recipe.SheetAt(i);
            var state = _states[i];
            string file = sheet.BaseTexturePath is { } path ? Path.GetFileName(path) : "";
            string label = state.Base is { } b ? $"{file} · {b.Width} × {b.Height}"
                : sheet.BaseTexturePath is null ? "No source texture. The pattern is generated on its own."
                : $"{file} · file not found";
            string model = !HasCustomModel || sheet.BaseTexturePath is null ? ""
                : state.Target is { } key ? $"Shown on the model as {key}" + (state.TargetByPicture ? ", matched by its picture" : "")
                : "The loaded model has no texture of this name.";
            items.Add(new SheetItem(i, SheetTitle(i), label, state.Warning, model, SheetNote(sheet, state), sheet.TargetPath,
                i == ActiveIndex, item => SelectSheet(item.Index), ReplaceSheet, RemoveSheet, OnSheetTargetChanged));
        }
        // A list control drops its selection when its items are replaced, and does not take the same value again.
        // So the selection is cleared first and set again after the new items are in place.
        _listsChanging = true;
        Raise(nameof(SelectedSheetIndex));
        _sheetItems = items;
        Raise(nameof(SheetItems));
        Raise(nameof(TextureItems));
        Raise(nameof(HasSeveralSheets));
        _listsChanging = false;
        Raise(nameof(SelectedSheetIndex));
        Raise(nameof(AreasTitle));
        Raise(nameof(HasTextures));
        Raise(nameof(PathsNeedCheck));
        RebuildModelTextureItems();
    }

    /// <summary>
    /// True when the path of a texture inside res_mods was not read from the folder of an unpacked game file: it was
    /// guessed from the file name, or the texture has no source file. The Build step then opens the list of paths.
    /// </summary>
    public bool PathsNeedCheck =>
        Enumerable.Range(0, Recipe.SheetCount).Any(i => ModInstaller.DeriveRelativePath(Recipe.SheetAt(i).BaseTexturePath) is null);

    private void OnSheetTargetChanged(SheetItem item)
    {
        if (item.Index >= Recipe.SheetCount) return;
        _loading = true;
        if (item.Index == ActiveIndex)
        {
            Recipe.TargetPath = item.TargetPath;
        }
        else
        {
            var sheet = Recipe.SheetAt(item.Index);
            sheet.TargetPath = item.TargetPath;
            Recipe.SetSheet(item.Index, sheet);
        }
        _loading = false;
    }

    /// <summary>Makes another texture of the skin the one being edited.</summary>
    public void SelectSheet(int index)
    {
        if (index < 0 || index >= _states.Count || index == ActiveIndex) return;
        _loading = true;
        Recipe.SelectSheet(index);
        _loading = false;
        _activeStampIndex = -1;
        // The selected area and a rectangle being drawn belong to the texture that was edited.
        _selectedArea = -1;
        IsDrawingArea = false;
        RebuildSheetItems();
        RebuildAreaRows();
        RebuildStampItems();
        RaiseSourceState();
        Raise(nameof(SkinTarget));
        Raise(nameof(PreviewSkinTarget));
        Raise(nameof(IslandCount));
        Raise(nameof(StripeImageItem));
        RaiseAreaSource();
        if (Shown(Active) is { } image) Texture = image;
        PublishSkins();
        ScheduleRender();
    }

    private async void ReplaceSheet(SheetItem item)
    {
        var dialog = new OpenFileDialog { Title = $"Replace the texture of {item.Title}", Filter = TextureFilter };
        if (dialog.ShowDialog() != true) return;
        if (await AddTextureAsync(dialog.FileName, item.Index) >= 0) await LoadMatchingModelAsync();
    }

    private void RemoveSheet(SheetItem item)
    {
        int index = item.Index;
        if (index < 0 || index >= _states.Count) return;
        _renderCts?.Cancel();
        _states[index].IslandsCts?.Cancel();
        _loading = true;
        if (_states.Count == 1)
        {
            // The last texture: keep the stamps and go back to a generated pattern on its own.
            Recipe.BaseTexturePath = null;
            Recipe.Regions = [];
            Recipe.RegionMask = false;
            Recipe.Areas = [];
            Recipe.CoverStripes = false;
            Recipe.ImageScale = 1;
            _states[0] = new SheetState();
        }
        else
        {
            Recipe.RemoveSheet(index);
            _states.RemoveAt(index);
        }
        _loading = false;
        _activeStampIndex = -1;
        ClearStampHistory();
        Texture = Shown(Active);
        AssignTargets();
        RebuildAllItems();
        Raise(nameof(SkinTarget));
        Raise(nameof(PreviewSkinTarget));
        Raise(nameof(IslandCount));
        if (!HasBaseTexture) Show3D = true;
        ScheduleRender();
    }

    private async void AddFiles()
    {
        var dialog = new OpenFileDialog
        {
            Title = "Add files to the skin",
            Multiselect = true,
            Filter = "Skin files|*.dds;*.dd0;*.dd1;*.dd2;*.png;*.jpg;*.jpeg;*.bmp;*.tif;*.tiff;*.glb;*.obj;*.zip;*.wosskin|All files|*.*",
        };
        if (dialog.ShowDialog() == true) await AddFilesAsync(dialog.FileNames);
    }

    private async void AddFolder()
    {
        var dialog = new OpenFolderDialog { Title = "Add a folder of game files" };
        if (dialog.ShowDialog() == true) await AddFilesAsync([dialog.FolderName]);
    }

    /// <summary>
    /// Lists the files behind dropped paths: the files of folders, and the usable files of ZIP archives, which
    /// are unpacked into the library folder.
    /// </summary>
    private static (List<string> Files, List<string> Problems) Expand(IEnumerable<string> paths)
    {
        var files = new List<string>();
        var problems = new List<string>();
        var options = new EnumerationOptions
        {
            RecurseSubdirectories = true,
            MaxRecursionDepth = 6,
            IgnoreInaccessible = true,
            AttributesToSkip = FileAttributes.Hidden | FileAttributes.System | FileAttributes.ReparsePoint,
        };
        foreach (string path in paths)
        {
            try
            {
                if (Directory.Exists(path)) files.AddRange(Directory.EnumerateFiles(path, "*", options).Take(MaxFolderFiles));
                else if (File.Exists(path)) files.Add(path);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException
                                           or NotSupportedException or System.Security.SecurityException)
            {
                problems.Add($"{Path.GetFileName(path)}: {ex.Message}");
            }
        }

        foreach (string archive in files.Where(f => SkinFiles.Classify(f) == SkinFileKind.Archive).ToList())
        {
            files.Remove(archive);
            try
            {
                string name = Path.GetFileNameWithoutExtension(LibraryViewModel.FileFor(Path.GetFileNameWithoutExtension(archive)));
                files.AddRange(SkinFiles.ExtractArchive(archive, Path.Combine(AppPaths.LibraryFolder, "Imports", name)));
            }
            catch (Exception ex) when (ex is IOException or InvalidDataException or UnauthorizedAccessException
                                           or NotSupportedException or ArgumentException)
            {
                problems.Add($"{Path.GetFileName(archive)}: {ex.Message}");
            }
        }
        return (files, problems);
    }

    /// <summary>
    /// Adds files of any kind to the skin and sorts them by their names: colour textures become textures of the
    /// skin, a model is loaded, pattern images go to their slots, other images become stamps, a ZIP is unpacked,
    /// and a skin file is opened. Folders are read with their subfolders.
    /// </summary>
    public async Task AddFilesAsync(IReadOnlyList<string> paths)
    {
        if (paths.Count == 0) return;
        Begin();
        try
        {
            var (files, problems) = await Task.Run(() => Expand(paths));
            var byKind = files.ToLookup(SkinFiles.Classify);

            if (byKind[SkinFileKind.Skin].FirstOrDefault() is { } skinFile)
            {
                try
                {
                    await LoadRecipeAsync(SkinRecipe.FromJson(await File.ReadAllTextAsync(skinFile)));
                    Step = StudioStep.Look;
                }
                catch (Exception ex) when (ex is IOException or System.Text.Json.JsonException or UnauthorizedAccessException)
                {
                    _main.ReportError("Could not open the skin", ex);
                }
                return;
            }

            // One entry for each texture: the files of a group count once, and a copy outside res_mods wins.
            var textures = byKind[SkinFileKind.Texture]
                .GroupBy(Stem)
                .Select(group => group.OrderBy(f => f.Replace('\\', '/').Contains("/res_mods/", StringComparison.OrdinalIgnoreCase)).First())
                .OrderBy(ProfileOrder)
                // The hull's name is the start of the names of the other parts, so it is the shortest.
                .ThenBy(f => Stem(f).Length)
                .ToList();
            int added = 0, firstAdded = -1;
            foreach (string texture in textures)
            {
                int index = await AddTextureAsync(texture, problems: problems);
                if (index < 0) continue;
                added++;
                if (firstAdded < 0) firstAdded = index;
            }
            // Stamps without a place of their own go on the first texture added.
            if (firstAdded >= 0) SelectSheet(firstAdded);

            int models = 0;
            // A binary glTF file carries its textures; prefer it over other formats.
            string? model = byKind[SkinFileKind.Model].OrderBy(f => !f.EndsWith(".glb", StringComparison.OrdinalIgnoreCase)).FirstOrDefault();
            if (model is not null && await LoadModelAsync(model)) models++;

            int patterns = 0, stamps = 0;
            foreach (string pattern in byKind[SkinFileKind.Pattern])
            {
                if (await AddPatternFileAsync(pattern)) patterns++;
            }
            foreach (string stamp in byKind[SkinFileKind.Stamp])
            {
                if (await AddStampFileAsync(stamp)) stamps++;
            }

            if (firstAdded >= 0) await LoadMatchingModelAsync();
            if (models > 0 || HasCustomModel)
            {
                if (models > 0) ViewResetRequested?.Invoke(this, EventArgs.Empty);
                Show3D = true;
            }
            else if (ShowUvHint)
            {
                Show3D = false;
            }

            int otherMaps = byKind[SkinFileKind.OtherMap].Count(), unknown = byKind[SkinFileKind.Unknown].Count();
            var parts = new List<string>();
            if (added > 0) parts.Add(added == 1 ? "1 texture" : $"{added} textures");
            if (models > 0) parts.Add("1 model");
            if (patterns > 0) parts.Add(patterns == 1 ? "1 pattern image" : $"{patterns} pattern images");
            if (stamps > 0) parts.Add(stamps == 1 ? "1 stamp image" : $"{stamps} stamp images");
            var notes = new List<string>();
            if (otherMaps > 0) notes.Add($"{otherMaps} normal, metal, or occlusion maps are not needed and were left out.");
            if (unknown > 0) notes.Add($"{unknown} other files were left out.");
            notes.AddRange(problems);
            if (parts.Count > 0) _main.Notify(problems.Count > 0 ? NoticeKind.Warning : NoticeKind.Success, "Added " + string.Join(", ", parts), string.Join(" ", notes));
            else _main.Notify(NoticeKind.Warning, "No usable files", notes.Count > 0 ? string.Join(" ", notes)
                : "Add colour textures (_a.dd0 or _a.dds), a .glb model, pattern images, stamp images, or a ZIP of them.");
        }
        finally
        {
            End();
        }
    }

    // Textures of a known ship come in the order of its profile, the hull first.
    private static int ProfileOrder(string path) =>
        ShipProfiles.ForTexture(path) is { } known ? Array.IndexOf(known.Ship.Sheets, known.Sheet) : int.MaxValue;

    /// <summary>
    /// Adds a source texture as a texture of the skin, switches to it, and loads the model of the models folder
    /// that fits it.
    /// </summary>
    public async Task<bool> ImportTextureFileAsync(string path)
    {
        int index = await AddTextureAsync(path);
        if (index < 0) return false;
        SelectSheet(index);
        await LoadMatchingModelAsync();
        if (ShowUvHint) Show3D = false;
        return true;
    }

    /// <summary>
    /// Reads a source texture into the skin: into the sheet given, into the sheet that already holds a texture of
    /// the same name, into the empty skin, or as a new texture. Returns the index of the sheet, or -1.
    /// </summary>
    /// <param name="problems">Takes the reason when the texture is refused. Without it, the reason is shown at once.</param>
    private async Task<int> AddTextureAsync(string path, int? replace = null, List<string>? problems = null)
    {
        Begin();
        try
        {
            if (SkinFiles.CamouflageMaskOf(path) is { } paint)
            {
                // The file of a camouflage has the name of the ship too, and comes first in a search for it.
                string folder = ModInstaller.GuessRelativePath(paint) is { } guess ? guess[..guess.LastIndexOf('/')] : "the textures folder of the ship";
                string reason = "is the color mask of a camouflage, not the paint of the ship: the game reads its red, green, and blue as the places "
                    + $"of the camouflage's colors. Unpack {paint} from {folder} instead, with its .dd0, .dd1, .dd2, and .dds files.";
                if (problems is not null) problems.Add($"{Path.GetFileName(path)} was not added: it {reason}");
                else _main.Notify(NoticeKind.Error, $"{Path.GetFileName(path)} was not added", "It " + reason);
                return -1;
            }
            // The .dds file of a game texture holds only the smallest size; work from the largest file of the group.
            path = GameTextureSet.LargestSibling(path);
            DdsFormat? format = null;
            var image = await Task.Run(() => ImageIO.Load(path, out format));
            if (await Task.Run(() => SkinFiles.LooksLikeTestGrid(image)))
            {
                // A test grid installed for mapping is not an original: a skin built on it carries the grid.
                const string reason = "is a colored test grid, not a game texture. Unpack the original from the game files instead of taking it from res_mods.";
                if (problems is not null) problems.Add($"{Path.GetFileName(path)} was not added: it {reason}");
                else _main.Notify(NoticeKind.Error, $"{Path.GetFileName(path)} was not added", "It " + reason);
                return -1;
            }
            var profile = ShipProfiles.ForTexture(path);
            string stem = Stem(path);

            int count = Recipe.SheetCount;
            bool firstTexture = !_states.Any(state => state.Base is not null);
            bool emptySkin = count == 1 && _states[0].Base is null && Recipe.BaseTexturePath is null;
            int index = replace ?? FindSheet(stem);
            if (index < 0) index = emptySkin ? 0 : count;
            var existing = index < count ? Recipe.SheetAt(index) : null;
            string? target = ModInstaller.DeriveRelativePath(path) ?? ModInstaller.GuessRelativePath(path);

            SkinSheet sheet;
            // The areas as found here, or null when the areas of the sheet were not found by the app.
            PaintRegion[]? detected = null;
            bool sameTexture = false;
            if (existing?.BaseTexturePath is { } old && Stem(old) == stem)
            {
                // The same texture from another place: its settings stay.
                sameTexture = true;
                sheet = existing;
                sheet.BaseTexturePath = path;
                if (string.IsNullOrWhiteSpace(sheet.TargetPath)) sheet.TargetPath = target;
            }
            else if (profile is { } known)
            {
                _loading = true;
                sheet = known.Ship.CreateSheet(Recipe, known.Sheet, path);
                _loading = false;
                sheet.Stamps = existing?.Stamps ?? [];
            }
            else
            {
                // By colour for now. The areas follow the parts of the ship once a loaded model shows the texture.
                detected = await Task.Run(() => PaintRegions.Detect(image));
                // With pattern images loaded, the paint takes the first of them.
                var regions = PaintRegions.UseImages(detected, LoadedImages());
                sheet = new SkinSheet
                {
                    BaseTexturePath = path, TargetPath = target ?? existing?.TargetPath,
                    Regions = regions, RegionMask = regions.Length > 1, Stamps = existing?.Stamps ?? [],
                };
            }

            _loading = true;
            if (index == count)
            {
                Recipe.AddSheet(sheet);
                _states.Add(new SheetState());
            }
            else
            {
                Recipe.SetSheet(index, sheet);
            }
            if (firstTexture)
            {
                Recipe.Plating = 0;
                if (profile is { } ship && !Recipe.HasGrade)
                {
                    Recipe.Saturation = ship.Ship.Saturation;
                    Recipe.Gamma = ship.Ship.Gamma;
                    Recipe.Contrast = ship.Ship.Contrast;
                }
            }
            if (profile is { } placed) PlaceKnownStamps(index, placed.Sheet);
            _loading = false;
            if (firstTexture)
            {
                if (format is DdsFormat.Bc1) ExportFormat = ExportFormat.Bc1;
                else if (format is DdsFormat.Bc3) ExportFormat = ExportFormat.Bc3;
            }

            var state = _states[index];
            SetBase(state, image);
            if (!sameTexture) state.Detected = detected;
            state.TargetChosen = false;
            state.Warning = path.Replace('\\', '/').Contains("/res_mods/", StringComparison.OrdinalIgnoreCase)
                ? "This file comes from res_mods and may already be modified. Use the texture from unpacked game files."
                : null;
            if (state.Warning is not null) _main.Notify(NoticeKind.Warning, $"Check {Path.GetFileName(path)}", state.Warning);

            MarkOthersDirty();
            AssignTargets();
            // A texture that keeps the place of another one on the model has its map already.
            RefreshAreas(state);
            RebuildAllItems();
            Raise(nameof(SkinTarget));
            Raise(nameof(PreviewSkinTarget));
            RaiseAreaSource();
            ScheduleRender();
            return index;
        }
        catch (Exception ex) when (IsReadError(ex))
        {
            _loading = false;
            _main.ReportError("Could not read the texture", ex);
            return -1;
        }
        finally
        {
            End();
        }
    }

    // ---- Pattern images ----

    /// <summary>Pattern images of the skin with their size and mix controls.</summary>
    public IReadOnlyList<PatternImageItem> ImageItems { get => _imageItems; private set { _imageItems = value; Raise(); Raise(nameof(HasImages)); } }

    public bool HasImages => _imageItems.Count > 0;

    /// <summary>Pattern image painted over marking stripes on the texture being edited.</summary>
    public PatternImageItem? StripeImageItem
    {
        get => !_imagesChanging && Recipe.StripeImage < _imageItems.Count ? _imageItems[Recipe.StripeImage] : null;
        set
        {
            // The list control reports null while its items are replaced.
            if (value is not null && !_imagesChanging) Recipe.StripeImage = value.Index;
        }
    }

    private string ImageTitle(int index)
    {
        var image = Recipe.Images[index];
        if (!string.IsNullOrEmpty(image.Name)) return image.Name;
        return string.IsNullOrEmpty(image.Path) ? $"Pattern image {index + 1}" : Path.GetFileName(image.Path);
    }

    private BitmapSource? PatternThumb(string path, PixelBuffer? pixels)
    {
        if (pixels is null) return null;
        if (_patternThumbs.TryGetValue(path, out var ready)) return ready;
        int longest = Math.Max(pixels.Width, pixels.Height);
        var small = pixels.Resize(Math.Max(1, pixels.Width * 96 / longest), Math.Max(1, pixels.Height * 96 / longest));
        return _patternThumbs[path] = ImageIO.ToBitmap(small);
    }

    private void RebuildImageItems()
    {
        var items = new List<PatternImageItem>();
        for (int i = 0; i < Recipe.Images.Length; i++)
        {
            var image = Recipe.Images[i];
            var pixels = _patternImages.Resolve(image.Path);
            bool hasFile = !string.IsNullOrEmpty(image.Path);
            string label = !hasFile ? "No image yet. Areas that use it stay as they are."
                : pixels is null ? $"{Path.GetFileName(image.Path)} · file not found"
                : $"{Path.GetFileName(image.Path)} · {pixels.Width} × {pixels.Height}";
            items.Add(new PatternImageItem(i, ImageTitle(i), label, hasFile, PatternThumb(image.Path, pixels), image,
                OnImageChanged, ReplacePatternImage, RemovePatternImage));
        }
        _imagesChanging = true;
        Raise(nameof(StripeImageItem));
        ImageItems = items;
        _imagesChanging = false;
        Raise(nameof(StripeImageItem));
    }

    private void OnImageChanged(PatternImageItem item)
    {
        if (item.Index >= Recipe.Images.Length) return;
        var images = Recipe.Images.ToArray();
        images[item.Index] = images[item.Index] with { Scale = item.Scale, Mix = item.Mix, MixColor = item.MixColor };
        _syncingImages = true;
        Recipe.Images = images;
        _syncingImages = false;
    }

    private async void AddPattern()
    {
        var dialog = new OpenFileDialog { Title = "Add pattern images", Filter = ImageFilter, Multiselect = true };
        if (dialog.ShowDialog() != true) return;
        foreach (string file in dialog.FileNames) await AddPatternFileAsync(file);
    }

    private async void ReplacePatternImage(PatternImageItem item)
    {
        var dialog = new OpenFileDialog { Title = $"Choose the image for {item.Title}", Filter = ImageFilter };
        if (dialog.ShowDialog() == true) await AddPatternFileAsync(dialog.FileName, item.Index);
    }

    private bool ImageInUse(int index)
    {
        for (int i = 0; i < Recipe.SheetCount; i++)
        {
            var sheet = Recipe.SheetAt(i);
            if (sheet.Regions.Any(r => r.Paint && r.Fill == FillKind.Image && r.Image == index)) return true;
            if (sheet.Areas.Any(a => a.Paint && a.Fill == FillKind.Image && a.Image == index)) return true;
            if (sheet.CoverStripes && sheet.StripeImage == index) return true;
        }
        return false;
    }

    private void RemovePatternImage(PatternImageItem item)
    {
        if (item.Index >= Recipe.Images.Length) return;
        var images = Recipe.Images.ToList();
        // The entry stays while areas refer to it or other entries follow it; only its file goes.
        if (item.Index == images.Count - 1 && string.IsNullOrEmpty(images[item.Index].Name) && !ImageInUse(item.Index)) images.RemoveAt(item.Index);
        else images[item.Index] = images[item.Index] with { Path = "" };
        Recipe.Images = [.. images];
        RefreshSwatches();
    }

    private async Task<bool> LoadPatternImageAsync(string path)
    {
        try
        {
            _patternThumbs.Remove(path);
            await Task.Run(() => _patternImages.Load(path));
            return true;
        }
        catch (Exception ex) when (IsReadError(ex))
        {
            _main.ReportError("Could not read the pattern image", ex);
            return false;
        }
    }

    /// <summary>
    /// Adds a pattern image. Without a slot given, the file name picks it (<c>hull_pattern.png</c> goes to the hull
    /// pattern); a file that fits no slot becomes a new pattern image.
    /// </summary>
    public async Task<bool> AddPatternFileAsync(string path, int slot = -1)
    {
        if (!await LoadPatternImageAsync(path)) return false;
        var images = Recipe.Images.ToList();
        bool firstImage = !images.Any(i => _patternImages.Resolve(i.Path) is not null && !string.Equals(i.Path, path, StringComparison.OrdinalIgnoreCase));
        if (slot < 0 || slot >= images.Count) slot = SkinFiles.PatternSlot(images, path);
        if (slot >= 0)
        {
            images[slot] = images[slot] with { Path = path };
        }
        else
        {
            string? name = SkinFiles.PatternRole(path) is { Length: > 0 } role ? char.ToUpperInvariant(role[0]) + role[1..] + " pattern" : null;
            // A name that a ship profile knows brings the size and mix of that profile.
            var known = ShipProfiles.All.SelectMany(ship => ship.Images)
                .Where(i => name is not null && string.Equals(i.Name, name, StringComparison.OrdinalIgnoreCase)).ToList();
            images.Add(known.Count > 0 ? known[0] with { Path = path } : new PatternImage(path, 0.4, Name: name));
            slot = images.Count - 1;
        }

        _loading = true;
        Recipe.Images = [.. images];
        UseImageForPaint(slot, firstImage);
        _loading = false;
        MarkOthersDirty();
        RebuildImageItems();
        RebuildAreaRows();
        RefreshSwatches();
        ScheduleRender();
        return true;
    }

    /// <summary>
    /// Gives a new pattern image to the areas of textures without a ship profile. Areas as the app found them take
    /// the images by the parts of the ship. Other areas switch from the generated pattern to the image when it is
    /// the first one.
    /// </summary>
    private void UseImageForPaint(int slot, bool first)
    {
        var loaded = LoadedImages();
        for (int i = 0; i < Recipe.SheetCount; i++)
        {
            var sheet = Recipe.SheetAt(i);
            if (sheet.BaseTexturePath is null || ShipProfiles.ForTexture(sheet.BaseTexturePath) is not null) continue;
            if (i < _states.Count && _states[i].Detected is { } detected)
            {
                sheet.Regions = PaintRegions.UseImages(detected, loaded);
                Recipe.SetSheet(i, sheet);
                continue;
            }
            if (!first || !sheet.RegionMask) continue;
            if (!sheet.Regions.Any(r => r.Paint && r.Fill == FillKind.Pattern) || sheet.Regions.Any(r => r.Paint && r.Fill == FillKind.Image)) continue;
            sheet.Regions = sheet.Regions.Select(r => r.Paint && r.Fill == FillKind.Pattern ? r with { Fill = FillKind.Image, Image = slot } : r).ToArray();
            Recipe.SetSheet(i, sheet);
        }
    }

    private async void RefreshSwatches()
    {
        var images = Recipe.Images.Select(i => _patternImages.Resolve(i.Path)).OfType<PixelBuffer>().ToList();
        try
        {
            _swatches = images.Count == 0 ? [] : await Task.Run(() => PatternColors.Swatches(images));
        }
        catch (Exception ex) when (ex is ArgumentException or InvalidOperationException or OutOfMemoryException)
        {
            AppPaths.Log(ex);
            _swatches = [];
        }
        RebuildAreaRows();
    }

    /// <summary>
    /// Takes the colours of the single-colour areas of a known ship from the pattern images: the accent colour for
    /// the waterline band, the darkest colour for the dark areas.
    /// </summary>
    private void MatchColors()
    {
        if (ActiveShip() is not { } ship) return;
        _loading = true;
        var found = ship.MatchColors(Recipe, _patternImages.Resolve);
        _loading = false;
        if (found.Count == 0)
        {
            _main.Notify(NoticeKind.Warning, "No pattern image loaded", "Add a hull, deck, or superstructure pattern first.");
            return;
        }

        _loading = true;
        for (int i = 0; i < Recipe.SheetCount; i++)
        {
            var sheet = Recipe.SheetAt(i);
            bool changed = false;
            var regions = sheet.Regions.Select(r =>
            {
                if (r.Label is null || !r.Paint || r.Fill != FillKind.Color || !found.TryGetValue(r.Label, out var color) || r.Tint == color) return r;
                changed = true;
                return r with { Tint = color };
            }).ToArray();
            if (!changed) continue;
            sheet.Regions = regions;
            Recipe.SetSheet(i, sheet);
        }
        _loading = false;
        MarkOthersDirty();
        RebuildImageItems();
        RebuildAreaRows();
        ScheduleRender();
        _main.Notify(NoticeKind.Success, "Colors matched to the patterns", string.Join(", ", found.Select(pair => $"{pair.Key} {pair.Value.ToHex()}")));
    }

    // ---- Areas ----

    /// <summary>
    /// The areas of the texture being edited and what each is filled with: its colour areas, grouped where they
    /// carry a label, then its outlined areas.
    /// </summary>
    public IReadOnlyList<AreaRow> AreaRows { get => _areaRows; private set { _areaRows = value; Raise(); Raise(nameof(HasAreaRows)); Raise(nameof(HasOutlines)); } }

    public bool HasAreaRows => _areaRows.Count > 0;
    public bool HasOutlines => _areaRows.Any(row => row.IsOutline);

    private List<FillOption> FillOptions(bool outline)
    {
        var options = new List<FillOption> { new(outline ? "Keep the original (outline only)" : "Keep the original", false, FillKind.Pattern, 0) };
        if (!outline) options.Add(new FillOption("Generated pattern", true, FillKind.Pattern, 0));
        for (int i = 0; i < Recipe.Images.Length; i++)
        {
            string title = ImageTitle(i);
            options.Add(new FillOption(string.IsNullOrEmpty(Recipe.Images[i].Path) ? $"{title} (no image yet)" : title, true, FillKind.Image, i));
        }
        options.Add(new FillOption("Single color", true, FillKind.Color, 0));
        return options;
    }

    private static FillOption Pick(List<FillOption> options, bool paint, FillKind fill, int image)
    {
        if (!paint) return options[0];
        var match = fill switch
        {
            FillKind.Image => options.FirstOrDefault(o => o.Paint && o.Kind == FillKind.Image && o.Image == image),
            FillKind.Color => options[^1],
            _ => options.FirstOrDefault(o => o.Paint && o.Kind == FillKind.Pattern),
        };
        return match ?? options[0];
    }

    private void RebuildAreaRows()
    {
        var rows = new List<AreaRow>();
        var regions = Recipe.Regions;
        var options = FillOptions(outline: false);
        var groups = new List<(string? Label, List<int> Indices)>();
        bool canFinish = CanSetFinish, canDepth = CanSetDepth;
        for (int i = 0; i < regions.Length; i++)
        {
            string? label = regions[i].Label;
            var group = label is null ? default : groups.FirstOrDefault(g => g.Label == label);
            if (group.Indices is null) groups.Add((label, [i]));
            else group.Indices.Add(i);
        }
        foreach (var (label, indices) in groups)
        {
            var first = regions[indices[0]];
            double share = indices.Sum(i => regions[i].Share);
            string detail = share > 0 ? $"{Math.Max(1, Math.Round(share * 100)):0}% of the texture" : "";
            // An area without a name of its own is called by its colour. The hex value follows in the detail line.
            if (label is null) detail = detail.Length > 0 ? $"{detail} · {first.Color.ToHex()}" : first.Color.ToHex();
            var row = new AreaRow(label ?? ColorNames.Describe(first.Color), detail, indices.Select(i => regions[i].Color).ToList(), indices, false,
                options, Pick(options, first.Paint, first.Fill, first.Image), first.Tint, _swatches, OnAreaChanged);
            row.SetFinish(first.Gloss, first.Metal, first.Depth, canFinish, canDepth);
            rows.Add(row);
        }

        var outlineOptions = FillOptions(outline: true);
        for (int i = 0; i < Recipe.Areas.Length; i++)
        {
            var area = Recipe.Areas[i];
            if (area.Custom) continue;
            string detail = area.Striped ? "Outlined area with marking stripes" : "Outlined area";
            rows.Add(new AreaRow(area.Name.Length > 0 ? area.Name : $"Outline {i + 1}", detail, [], [i], true,
                outlineOptions, Pick(outlineOptions, area.Paint, area.Fill, area.Image), area.Tint, _swatches, OnAreaChanged));
        }
        AreaRows = rows;
        RebuildCustomAreaRows();
        RaiseAreaSource();
    }

    private void OnAreaChanged(AreaRow row)
    {
        _syncingAreas = true;
        if (row.IsOutline)
        {
            var areas = Recipe.Areas.ToArray();
            foreach (int i in row.Indices.Where(i => i < areas.Length))
            {
                areas[i] = areas[i] with
                {
                    Paint = row.Fill.Paint, Tint = row.Tint,
                    Fill = row.Fill.Paint ? row.Fill.Kind : areas[i].Fill,
                    Image = row.Fill.Paint && row.Fill.Kind == FillKind.Image ? row.Fill.Image : areas[i].Image,
                };
                if (!row.IsCustom) continue;
                var (x, y, width, height) = row.Bounds;
                areas[i] = areas[i] with { Fit = row.Fit, KeepShape = row.KeepShape, Flat = !row.KeepDetail, Points = PaintArea.Rectangle(x, y, width, height).Points };
            }
            Recipe.Areas = areas;
            if (row.IsCustom) RefreshAreaOutlines();
        }
        else
        {
            var regions = Recipe.Regions.ToArray();
            foreach (int i in row.Indices.Where(i => i < regions.Length))
            {
                regions[i] = regions[i] with
                {
                    Paint = row.Fill.Paint, Tint = row.Tint,
                    Fill = row.Fill.Paint ? row.Fill.Kind : regions[i].Fill,
                    Image = row.Fill.Paint && row.Fill.Kind == FillKind.Image ? row.Fill.Image : regions[i].Image,
                    Gloss = row.Gloss, Metal = row.Metal, Depth = row.Depth,
                };
            }
            Recipe.Regions = regions;
            // The areas are no longer as the app found them: a model loaded later leaves them alone.
            Active.Detected = null;
        }
        _syncingAreas = false;
    }
}
