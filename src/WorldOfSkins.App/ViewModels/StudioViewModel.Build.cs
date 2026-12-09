using System.Diagnostics;
using System.IO;
using System.Text;
using System.Windows.Input;
using System.Windows.Media.Imaging;
using Microsoft.Win32;
using WorldOfSkins.Core;

namespace WorldOfSkins.App.ViewModels;

// Placement and Build: stamps, and the files written for the game.
public sealed partial class StudioViewModel
{
    private List<StampItem> _stampItems = [];
    private StampItem? _activeStamp;
    private int _activeStampIndex = -1;
    private double _grabX, _grabY;
    private StampHandle _gesture;
    private int _gestureId;
    private bool _dragging;
    private bool _syncingStamps;
    private IReadOnlyList<StampImageItem> _stampImageItems = [];
    private readonly Dictionary<string, BitmapSource> _stampThumbs = new(StringComparer.OrdinalIgnoreCase);
    private readonly EditHistory<(int Sheet, SkinStamp[] Stamps)> _stampHistory = new();
    private bool _showGrid = true;
    private bool _pickOnDrag;
    private int _overlayVersion;
    private string _buildLog = "";
    private IReadOnlyList<BuildFileRow> _buildFiles = [];
    private bool _isBuilding;
    private double _buildProgress;
    private string _buildStatus = "";
    private int _buildId;

    // ---- Stamps ----

    /// <summary>Stamps of the texture being edited, each with its placement controls.</summary>
    public IReadOnlyList<StampItem> StampItems => _stampItems;

    public bool HasStamps => _stampItems.Count > 0;

    /// <summary>True to draw the pixel grid and the numbered outlines of the stamps over the Texture view.</summary>
    public bool ShowGrid { get => _showGrid; set => Set(ref _showGrid, value); }

    /// <summary>True to select and move stamps by dragging on the ship in the 3D view while Placement is open.</summary>
    public bool PickOnDrag { get => _pickOnDrag; set { if (Set(ref _pickOnDrag, value)) Raise(nameof(PickOnModel)); } }

    public bool PickOnModel => _pickOnDrag && _showSkin && Step == StudioStep.Placement;

    /// <summary>Changes whenever the grid of the Texture view has to be drawn again.</summary>
    public int OverlayVersion { get => _overlayVersion; private set => Set(ref _overlayVersion, value); }

    /// <summary>Width and height of the texture being edited, in pixels of its source file.</summary>
    public int SourceWidth => SourceSize().Width;
    public int SourceHeight => SourceSize().Height;

    private (int Width, int Height) SourceSize() => FinalSize(Active);

    /// <summary>The stamp images read so far. Each can be placed any number of times.</summary>
    public IReadOnlyList<StampImageItem> StampImages => _stampImageItems;

    public bool HasStampImages => _stampImageItems.Count > 0;

    public bool HasActiveStamp => _activeStamp is not null;

    /// <summary>True when the texture has stamps and none is selected: the list then shows no placement controls.</summary>
    public bool StampsWaitForSelection => _stampItems.Count > 0 && _activeStamp is null;

    public ICommand UndoStampsCommand => _undoStamps ??= new RelayCommand(() => UndoStamps(), () => _stampHistory.CanUndo);
    public ICommand RedoStampsCommand => _redoStamps ??= new RelayCommand(() => RedoStamps(), () => _stampHistory.CanRedo);
    public ICommand DeselectStampCommand => _deselectStamp ??= new RelayCommand(DeselectStamp, () => _activeStamp is not null);
    private ICommand? _undoStamps, _redoStamps, _deselectStamp;

    private IReadOnlyList<string> SheetTitles() => Enumerable.Range(0, Recipe.SheetCount).Select(SheetTitle).ToList();

    private void RebuildStampItems()
    {
        var presets = ShipProfiles.ForTexture(Recipe.BaseTexturePath)?.Sheet.Presets ?? [];
        var sheets = SheetTitles();
        int count = Recipe.Stamps.Length, number = 1;
        _stampItems = Recipe.Stamps.Select(s => new StampItem(s, number++, count, presets, sheets, ActiveIndex, SourceSize,
            _stampImages.Aspect, OnStampChanged, RemoveStamp, DuplicateStamp, SetActiveStamp, MoveStamp, MoveStampToSheet)).ToList();
        // -1 keeps the selection empty; a number past the end selects the last stamp.
        int index = Math.Min(_activeStampIndex, _stampItems.Count - 1);
        _activeStamp = null;
        _activeStampIndex = -1;
        SetActiveStamp(index >= 0 ? _stampItems[index] : null);
        Raise(nameof(StampItems));
        Raise(nameof(HasStamps));
        Raise(nameof(HasActiveStamp));
        Raise(nameof(StampsWaitForSelection));
        Raise(nameof(SourceWidth));
        Raise(nameof(SourceHeight));
        RebuildStampImages();
        OverlayVersion++;
    }

    /// <summary>Lists the stamp images: those of the skin, then the others read in this session.</summary>
    private void RebuildStampImages()
    {
        var used = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        for (int i = 0; i < Recipe.SheetCount; i++)
        {
            foreach (var stamp in i == ActiveIndex ? Recipe.Stamps : Recipe.SheetAt(i).Stamps)
                used[stamp.ImagePath] = used.GetValueOrDefault(stamp.ImagePath) + 1;
        }
        var items = new List<StampImageItem>();
        foreach (string path in _stampImages.Paths)
        {
            if (!_stampThumbs.TryGetValue(path, out var thumb) && _stampImages.Thumbnail(path, 96) is { } small)
                thumb = _stampThumbs[path] = ImageIO.ToBitmap(small);
            int placed = used.GetValueOrDefault(path);
            items.Add(new StampImageItem(path, thumb, placed == 0 ? "Not placed" : placed == 1 ? "Placed once" : $"Placed {placed} times",
                PlaceStamp));
        }
        _stampImageItems = items;
        Raise(nameof(StampImages));
        Raise(nameof(HasStampImages));
    }

    private void SetActiveStamp(StampItem? item)
    {
        if (ReferenceEquals(_activeStamp, item)) return;
        if (_activeStamp is not null) _activeStamp.IsActive = false;
        _activeStamp = item;
        _activeStampIndex = item is null ? -1 : _stampItems.IndexOf(item);
        if (item is not null) item.IsActive = true;
        Raise(nameof(HasActiveStamp));
        Raise(nameof(StampsWaitForSelection));
        OverlayVersion++;
        CommandManager.InvalidateRequerySuggested();
    }

    /// <summary>Clears the selection. Nothing moves until a stamp is selected again.</summary>
    public void DeselectStamp() => SetActiveStamp(null);

    /// <summary>
    /// Stores the stamps of the texture being edited before a change, for undo. Changes with the same group
    /// name that follow each other count as one.
    /// </summary>
    private void RecordStamps(string? group = null, long window = 0)
    {
        _stampHistory.Record((ActiveIndex, Recipe.Stamps), group, Environment.TickCount64, window);
        CommandManager.InvalidateRequerySuggested();
    }

    private void ClearStampHistory()
    {
        _stampHistory.Clear();
        CommandManager.InvalidateRequerySuggested();
    }

    /// <summary>Takes back the last change to the stamps. Returns false when there is none.</summary>
    public bool UndoStamps() => StepStamps(undo: true);

    /// <summary>Applies again the change that the last undo took back.</summary>
    public bool RedoStamps() => StepStamps(undo: false);

    private bool StepStamps(bool undo)
    {
        if (!(undo ? _stampHistory.TryPeekUndo(out var next) : _stampHistory.TryPeekRedo(out next))) return false;
        if (next.Sheet < 0 || next.Sheet >= Recipe.SheetCount)
        {
            ClearStampHistory();
            return false;
        }
        // The change shows on the texture it was made on.
        if (next.Sheet != ActiveIndex) SelectSheet(next.Sheet);
        var current = (ActiveIndex, Recipe.Stamps);
        if (!(undo ? _stampHistory.TryUndo(current, out next) : _stampHistory.TryRedo(current, out next))) return false;
        _gesture = StampHandle.None;
        Recipe.Stamps = next.Stamps;
        CommandManager.InvalidateRequerySuggested();
        return true;
    }

    private void OnStampChanged(StampItem item)
    {
        SetActiveStamp(item);
        // One pointer drag is one step. Edits in the side panel to one stamp join while they follow each other closely.
        if (_dragging) RecordStamps($"drag{_gestureId}");
        else RecordStamps($"edit{_stampItems.IndexOf(item)}", 800);
        _syncingStamps = true;
        Recipe.Stamps = _stampItems.Select(i => i.ToStamp()).ToArray();
        _syncingStamps = false;
        OverlayVersion++;
    }

    private void RemoveStamp(StampItem item)
    {
        int at = _stampItems.IndexOf(item);
        if (at < 0) return;
        RecordStamps();
        // The selection follows the stamp it was on, or is cleared with it.
        _activeStampIndex = _activeStampIndex == at ? -1 : _activeStampIndex > at ? _activeStampIndex - 1 : _activeStampIndex;
        Recipe.Stamps = _stampItems.Where(i => !ReferenceEquals(i, item)).Select(i => i.ToStamp()).ToArray();
    }

    private void DuplicateStamp(StampItem item)
    {
        int at = _stampItems.IndexOf(item);
        if (at < 0) return;
        RecordStamps();
        var stamps = _stampItems.Select(i => i.ToStamp()).ToList();
        var copy = stamps[at];
        // The copy sits a little down and to the right, so both can be seen. It is free to move.
        stamps.Insert(at + 1, copy with { X = Math.Min(1, copy.X + 0.03), Y = Math.Min(1, copy.Y + 0.03), Locked = false });
        _activeStampIndex = at + 1;
        Recipe.Stamps = [.. stamps];
    }

    /// <summary>Moves a stamp one place in the drawing order. Later stamps are drawn over earlier ones.</summary>
    private void MoveStamp(StampItem item, int delta)
    {
        int at = _stampItems.IndexOf(item), to = at + delta;
        if (at < 0 || to < 0 || to >= _stampItems.Count) return;
        RecordStamps();
        var stamps = _stampItems.Select(i => i.ToStamp()).ToList();
        (stamps[at], stamps[to]) = (stamps[to], stamps[at]);
        _activeStampIndex = to;
        Recipe.Stamps = [.. stamps];
    }

    /// <summary>Moves a stamp to another texture of the skin, at the same relative position.</summary>
    private void MoveStampToSheet(StampItem item, int sheetIndex)
    {
        int at = _stampItems.IndexOf(item);
        if (at < 0 || sheetIndex < 0 || sheetIndex >= Recipe.SheetCount || sheetIndex == ActiveIndex) return;
        // The change covers two textures, which one undo step cannot hold.
        ClearStampHistory();
        var moved = item.ToStamp();
        var target = Recipe.SheetAt(sheetIndex);
        target.Stamps = [.. target.Stamps, moved];
        _loading = true;
        Recipe.SetSheet(sheetIndex, target);
        _loading = false;
        _states[sheetIndex].Dirty = true;
        _activeStampIndex = -1;
        Recipe.Stamps = _stampItems.Where(i => !ReferenceEquals(i, item)).Select(i => i.ToStamp()).ToArray();
        _main.Notify(NoticeKind.Info, "Stamp moved", $"{item.Title} is now on {SheetTitle(sheetIndex)}.");
    }

    /// <summary>Adds a stamp of an image that was read before, at the centre of the texture being edited.</summary>
    public void PlaceStamp(string path)
    {
        RecordStamps();
        // A new stamp does not cover one that already sits at the centre.
        double offset = 0.03 * Recipe.Stamps.Count(s => Math.Abs(s.X - 0.5) < 0.2 && Math.Abs(s.Y - 0.5) < 0.2) % 0.3;
        _activeStampIndex = int.MaxValue;
        Recipe.Stamps = [.. Recipe.Stamps, new SkinStamp(path, 0.5 + offset, 0.5 + offset, Size: 0.16)];
    }

    /// <summary>Moves the selected stamp to a point of the texture, given as fractions of its width and height.</summary>
    public void MoveActiveStamp(double x, double y)
    {
        if (_activeStamp is { Locked: false } stamp) stamp.MoveTo(Math.Clamp(x, 0, 1), Math.Clamp(y, 0, 1));
    }

    /// <summary>
    /// Starts a drag at a point of the texture, given as fractions of its width and height. A handle of the
    /// selected stamp under the point starts sizing or turning it. A stamp under the point becomes the selected
    /// stamp and stays where it is. A point beside the stamps clears the selection, so nothing moves.
    /// Returns true when the drag changes a stamp.
    /// </summary>
    /// <param name="handles">False where the handles are not shown, as on the ship in 3D.</param>
    public bool GrabStamp(double x, double y, bool handles = true)
    {
        _gestureId++;
        _gesture = StampHandle.None;
        _grabX = _grabY = 0;
        var (width, height) = SourceSize();
        var stamps = _stampItems.Select(i => i.ToStamp()).ToArray();
        // The handles of the selected stamp come first: they lie on and outside its border.
        if (handles && _activeStamp is { Locked: false, Hidden: false } active && _activeStampIndex < stamps.Length)
        {
            var handle = Stamps.HandleAt(stamps[_activeStampIndex], active.Aspect, x, y, width, height);
            if (handle is StampHandle.Corner or StampHandle.Rotate)
            {
                _gesture = handle;
                return true;
            }
        }
        int hit = Stamps.HitTest(stamps, _stampImages.Aspect, x, y, width, height, _activeStampIndex);
        if (hit < 0)
        {
            SetActiveStamp(null);
            return false;
        }
        SetActiveStamp(_stampItems[hit]);
        _gesture = StampHandle.Body;
        // The stamp keeps its distance to the pointer, so it does not jump when the drag starts.
        _grabX = stamps[hit].X - x;
        _grabY = stamps[hit].Y - y;
        return true;
    }

    /// <summary>
    /// Continues a drag started with <see cref="GrabStamp"/>: the selected stamp follows the point, or is sized
    /// or turned toward it.
    /// </summary>
    public void DragStamp(double x, double y)
    {
        if (_activeStamp is not { Locked: false } stamp || _gesture == StampHandle.None) return;
        var (width, height) = SourceSize();
        _dragging = true;
        try
        {
            switch (_gesture)
            {
                case StampHandle.Body:
                    stamp.MoveTo(Math.Clamp(x + _grabX, 0, 1), Math.Clamp(y + _grabY, 0, 1));
                    break;
                case StampHandle.Corner:
                    stamp.Size = Math.Clamp(Stamps.SizeToward(stamp.ToStamp(), stamp.Aspect, x, y, width, height), 0.005, 1);
                    break;
                case StampHandle.Rotate:
                    stamp.Rotation = Math.Round(Stamps.RotationToward(stamp.ToStamp(), x, y, width, height));
                    break;
            }
        }
        finally
        {
            _dragging = false;
        }
    }

    /// <summary>Ends a drag. The next drag is a step of its own for undo.</summary>
    public void EndStampDrag()
    {
        _gesture = StampHandle.None;
        _stampHistory.Seal();
    }

    private async void AddStamp()
    {
        var dialog = new OpenFileDialog { Title = "Add stamp images", Filter = ImageFilter, Multiselect = true };
        if (dialog.ShowDialog() != true) return;
        foreach (string file in dialog.FileNames) await AddStampFileAsync(file);
    }

    private async Task<bool> LoadStampImageAsync(string path)
    {
        try
        {
            await Task.Run(() => _stampImages.Load(path));
            _stampThumbs.Remove(path);
            return true;
        }
        catch (Exception ex) when (IsReadError(ex))
        {
            _main.ReportError("Could not read the stamp image", ex);
            return false;
        }
    }

    /// <summary>The texture of a known ship whose default placements an image takes by its file name, or null.</summary>
    private static SheetProfile? StampRoute(string path)
    {
        string stem = Stem(path);
        SheetProfile? best = null;
        foreach (var sheet in ShipProfiles.All.SelectMany(ship => ship.Sheets))
        {
            if (sheet.StampFile is not { Length: > 0 } start || sheet.Stamps.Length == 0) continue;
            if (stem.StartsWith(start, StringComparison.OrdinalIgnoreCase) && (best is null || start.Length > best.StampFile!.Length)) best = sheet;
        }
        return best;
    }

    /// <summary>
    /// Adds a stamp from an image file. An image named for a known ship (<c>character.png</c> for the hull of the
    /// Lepanto) takes that ship's default placements on its texture; any other image goes to the centre of the
    /// texture being edited.
    /// </summary>
    public async Task<bool> AddStampFileAsync(string path)
    {
        if (!await LoadStampImageAsync(path)) return false;
        var route = StampRoute(path);
        int index = route is null ? -1 : FindSheet(route.Stem.ToLowerInvariant());
        if (route is not null && index >= 0)
        {
            var sheet = Recipe.SheetAt(index);
            _stampHistory.Record((index, index == ActiveIndex ? Recipe.Stamps : sheet.Stamps));
            bool placed = sheet.Stamps.Any(s => ReferenceEquals(StampRoute(s.ImagePath), route));
            // Placements made from an earlier image of this kind stay and take the new image.
            sheet.Stamps = placed
                ? sheet.Stamps.Select(s => ReferenceEquals(StampRoute(s.ImagePath), route) ? s with { ImagePath = path } : s).ToArray()
                : [.. sheet.Stamps, .. route.Stamps.Select(p => p.ToStamp(path))];
            _loading = true;
            Recipe.SetSheet(index, sheet);
            _loading = false;
            _states[index].Dirty = true;
            if (index == ActiveIndex) RebuildStampItems();
            else RebuildStampImages();
            ScheduleRender();
            return true;
        }
        PlaceStamp(path);
        return true;
    }

    /// <summary>
    /// When the texture of a known ship arrives after its stamp image, the stamps made from that image move to the
    /// texture and take its default placements.
    /// </summary>
    private void PlaceKnownStamps(int index, SheetProfile profile)
    {
        if (profile.StampFile is null || profile.Stamps.Length == 0) return;
        string? image = null;
        for (int i = 0; i < Recipe.SheetCount; i++)
        {
            var sheet = Recipe.SheetAt(i);
            var routed = sheet.Stamps.Where(s => s.Name is null && ReferenceEquals(StampRoute(s.ImagePath), profile)).ToList();
            if (routed.Count == 0) continue;
            image ??= routed[0].ImagePath;
            sheet.Stamps = sheet.Stamps.Where(s => !routed.Contains(s)).ToArray();
            Recipe.SetSheet(i, sheet);
            _states[i].Dirty = true;
        }
        if (image is null) return;
        // Stamps moved between textures: earlier undo steps no longer fit.
        ClearStampHistory();
        var target = Recipe.SheetAt(index);
        target.Stamps = [.. target.Stamps, .. profile.Stamps.Select(p => p.ToStamp(image))];
        Recipe.SetSheet(index, target);
    }

    // ---- Build ----

    /// <summary>What the last build did, one line for each step.</summary>
    public string BuildLog { get => _buildLog; private set { if (Set(ref _buildLog, value)) Raise(nameof(HasBuildLog)); } }

    public bool HasBuildLog => _buildLog.Length > 0;

    /// <summary>True from the start of a build until its files are written, installed, or the build has failed.</summary>
    public bool IsBuilding { get => _isBuilding; private set => Set(ref _isBuilding, value); }

    /// <summary>How far the build is, from 0 to 1. Painting and encoding the textures take it to 0.95.</summary>
    public double BuildProgress { get => _buildProgress; private set => Set(ref _buildProgress, value); }

    /// <summary>The step of the build that is running, such as <c>Texture 2 of 3: Hull, painting</c>.</summary>
    public string BuildStatus { get => _buildStatus; private set => Set(ref _buildStatus, value); }

    /// <summary>Share of the build bar that painting and encoding fill. The rest is writing the files.</summary>
    private const double TextureShare = 0.95;

    /// <summary>Shows a step of the running build. A step that lies before the one shown is left out.</summary>
    private void ShowBuildStep(double progress, string status)
    {
        if (!_isBuilding || progress < _buildProgress) return;
        BuildProgress = progress;
        BuildStatus = status;
    }

    /// <summary>Ends the build bar: full, then hidden.</summary>
    private void EndBuild()
    {
        if (!_isBuilding) return;
        BuildProgress = 1;
        BuildStatus = "";
        IsBuilding = false;
    }

    /// <summary>The files the last build wrote, with their sizes.</summary>
    public IReadOnlyList<BuildFileRow> BuildFiles { get => _buildFiles; private set { _buildFiles = value; Raise(); Raise(nameof(HasBuildFiles)); } }

    public bool HasBuildFiles => _buildFiles.Count > 0;

    /// <summary>True when every texture of the skin has game files next to it whose headers a build copies.</summary>
    public bool HasOriginalFiles
    {
        get
        {
            for (int i = 0; i < _states.Count && i < Recipe.SheetCount; i++)
            {
                if (!GroupPlan(Recipe.SheetAt(i), _states[i]).Any(f => f.Original is not null)) return false;
            }
            return true;
        }
    }

    private (int Width, int Height) FinalSize(SheetState state)
    {
        if (state.Base is { } b) return (b.Width, b.Height);
        int size = Sizes.Contains(ExportSize) ? ExportSize : 2048;
        return ExportSquare ? (size, size) : (size, size / ShipBuilder.TextureAspect);
    }

    private static IReadOnlyList<string> SiblingFiles(SkinSheet sheet)
    {
        string? source = sheet.BaseTexturePath;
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

    /// <summary>
    /// Files to write for a texture, each with the game file next to the source texture whose header it copies.
    /// Empty without game files next to the source texture.
    /// </summary>
    private static IReadOnlyList<GameTextureSet.GroupFile> GroupPlan(SkinSheet sheet, SheetState state)
    {
        var siblings = SiblingFiles(sheet);
        if (siblings.Count == 0 || state.Base is not { } texture) return [];
        try
        {
            return GameTextureSet.Plan(texture.Width, texture.Height, siblings);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return [];
        }
    }

    private string SheetNote(SkinSheet sheet, SheetState state)
    {
        string note = GroupNote(sheet, state);
        // A gun of one ship is often the gun of others: the game loads the same file for all of them.
        if (sheet.BaseTexturePath is { } path && ModelTextures.IsShared(Path.GetFileNameWithoutExtension(path)))
            note += " This is a gun or equipment texture. The game may use it on other ships too, and the skin changes it there as well.";
        return note;
    }

    private string GroupNote(SkinSheet sheet, SheetState state)
    {
        var siblings = SiblingFiles(sheet);
        var plan = GroupPlan(sheet, state);
        var copied = plan.Where(f => f.Original is not null).Select(f => f.Extension).ToList();
        var generated = plan.Where(f => f.Original is null).Select(f => f.Extension).ToList();
        if (copied.Count > 0 && generated.Count == 0)
            return $"Writes {string.Join(", ", copied)} with the headers and sizes of the game files next to the source texture.";
        if (copied.Count > 0)
            return $"Writes {string.Join(", ", copied)} with the header of the game file next to the source texture, and "
                + $"{string.Join(", ", generated)} with generated headers of the same layout. The game needs every file of the group replaced.";
        if (siblings.Count > 0)
            return "The files next to the source texture are not an original group (same size under several extensions, or no mip chain in the .dds file). The standard layout is written instead.";
        return InstallMipSet
            ? "No game files next to the source texture. Writes .dd0, .dd1, .dd2, and .dds in the standard layout."
            : "No game files next to the source texture. Writes one .dds file.";
    }

    private sealed record SheetBuild(string Title, SkinRecipe Recipe, PixelBuffer? Base, IslandMap? Islands, SurfaceMap? Surfaces, string Relative,
        IReadOnlyList<GameTextureSet.GroupFile> Plan, int Width, int Height);

    /// <summary>
    /// Writes the gloss and metal map and the normal map of a texture when a painted area changes them: changed copies
    /// of the files of the game next to the source texture, each with the header, format, size, and mip count of its
    /// original. A map that no area changes is not written.
    /// </summary>
    /// <exception cref="NotSupportedException">A map uses a format that cannot be written. Nothing is converted.</exception>
    private static List<BuiltTexture> BuildMaps(SheetBuild job, PixelBuffer skin, StringBuilder log)
    {
        var result = new List<BuiltTexture>();
        var regions = job.Recipe.RegionMask ? job.Recipe.Regions : [];
        if (job.Base is not { } color || job.Recipe.BaseTexturePath is not { } path) return result;
        foreach (var (suffix, changes, name) in new[]
                 {
                     (SurfaceFinish.GlossSuffix, SurfaceFinish.ChangesFinish(regions), "gloss and metal map"),
                     (SurfaceFinish.NormalSuffix, SurfaceFinish.ChangesDepth(regions), "normal map"),
                 })
        {
            if (!changes) continue;
            var files = SurfaceFinish.MapFiles(path, suffix);
            if (files.Count == 0 || SurfaceFinish.MapPath(job.Relative, suffix) is not { } relative)
            {
                log.AppendLine($"  {name} not written: no {suffix} files next to {Path.GetFileName(path)}");
                continue;
            }
            var watch = Stopwatch.StartNew();
            var written = suffix == SurfaceFinish.GlossSuffix
                ? SurfaceFinish.EditGroup(files, level => SurfaceFinish.GlossMetal(level, color, regions, job.Surfaces))
                : SurfaceFinish.EditGroup(files, level => SurfaceFinish.Depth(level, color, skin, regions, job.Surfaces));
            log.AppendLine($"  {name} changed in {watch.Elapsed.TotalSeconds:0.0} s");
            result.Add(new BuiltTexture(relative, written));
        }
        return result;
    }

    /// <summary>One built texture: where it goes inside res_mods and its files by extension.</summary>
    private sealed record BuiltTexture(string Relative, Dictionary<string, byte[]> Files);

    private static string Megabytes(long bytes) => bytes >= 1024 * 1024 ? $"{bytes / 1048576.0:0.00} MB" : $"{Math.Max(1, bytes / 1024):N0} KB";

    /// <summary>
    /// Paints every texture of the skin at its full size and encodes the files the game loads for it.
    /// Returns null, with a message shown, when a texture cannot be built.
    /// </summary>
    private async Task<List<BuiltTexture>?> BuildAsync()
    {
        await MapsReadyAsync();
        var jobs = new List<SheetBuild>();
        var skipped = new List<string>();
        var snapshot = Recipe.Clone();
        for (int i = 0; i < _states.Count && i < snapshot.SheetCount; i++)
        {
            var sheet = snapshot.SheetAt(i);
            var state = _states[i];
            string title = SheetTitle(i);
            if (state.Base is null && _states.Count > 1)
            {
                skipped.Add($"{title}: left out, its source texture is not loaded.");
                continue;
            }
            string relative;
            try
            {
                relative = ModInstaller.NormalizeRelative(sheet.TargetPath);
            }
            catch (ArgumentException ex)
            {
                _main.Notify(NoticeKind.Warning, $"Texture path needed for {title}", ex.Message);
                return null;
            }
            if (jobs.Any(job => job.Relative.Equals(relative, StringComparison.OrdinalIgnoreCase)))
            {
                _main.Notify(NoticeKind.Warning, "Two textures share one path", $"{title} and another texture are both written to {relative}.");
                return null;
            }
            var (width, height) = FinalSize(state);
            jobs.Add(new SheetBuild(title, snapshot.ForSheet(i), state.Base, state.Islands, state.Surfaces, relative, GroupPlan(sheet, state), width, height));
        }
        if (jobs.Count == 0)
        {
            _main.Notify(NoticeKind.Warning, "Nothing to build", "Add a source texture first.");
            return null;
        }

        // Color textures in the client use DXT1; keep DXT5 only when it was selected.
        var format = ExportFormat == ExportFormat.Bc3 ? DdsFormat.Bc3 : DdsFormat.Bc1;
        bool mipSet = InstallMipSet;
        var log = new StringBuilder();
        var rows = new List<BuildFileRow>();
        var built = new List<BuiltTexture>();
        Begin();
        BuildProgress = 0;
        BuildStatus = "Preparing";
        IsBuilding = true;
        // Made here, on the thread of the window, so that the steps reported by the build arrive on it.
        int id = ++_buildId;
        IProgress<(double Progress, string Status)> steps = new Progress<(double Progress, string Status)>(step =>
        {
            if (id == _buildId) ShowBuildStep(step.Progress, step.Status);
        });
        bool done = false;
        try
        {
            var total = Stopwatch.StartNew();
            await Task.Run(() =>
            {
                for (int index = 0; index < jobs.Count; index++)
                {
                    var job = jobs[index];
                    string step = $"Texture {index + 1} of {jobs.Count}: {job.Title}";
                    steps.Report((TextureShare * index / jobs.Count, step + ", painting"));
                    var watch = Stopwatch.StartNew();
                    var image = SkinRenderer.Render(job.Recipe, job.Width, job.Height, job.Base, 3,
                        stampImage: _stampImages.Resolve, islands: job.Islands, fillImage: _patternImages.Resolve, surfaces: job.Surfaces);
                    double painted = watch.Elapsed.TotalSeconds;
                    steps.Report((TextureShare * (index + 0.5) / jobs.Count, step + ", encoding"));
                    watch.Restart();
                    Dictionary<string, byte[]> files;
                    if (job.Plan.Any(f => f.Original is not null))
                    {
                        // The client rejects files whose header or size differs from its own, so copy both.
                        // Files of the group that have no original next to the texture are written as well.
                        files = GameTextureSet.Build(image, job.Plan, format);
                    }
                    else if (mipSet)
                    {
                        files = GameTextureSet.BuildSynthetic(image, format);
                    }
                    else
                    {
                        files = new() { [".dds"] = Dds.EncodeGame(image, format, mipChain: true, parts: 0) };
                    }
                    built.Add(new BuiltTexture(job.Relative, files));
                    log.AppendLine($"{job.Title}: {job.Width} × {job.Height}, painted in {painted:0.0} s, encoded in {watch.Elapsed.TotalSeconds:0.0} s");
                    var maps = BuildMaps(job, image, log);
                    built.AddRange(maps);
                    foreach (var map in maps)
                    {
                        foreach (var file in SkinPackage.Files(map.Relative, map.Files))
                        {
                            rows.Add(new BuildFileRow(SkinPackage.Root + "/" + file.RelativePath, $"{Megabytes(file.Data.LongLength)} · changed copy of the original"));
                            log.AppendLine($"  {Path.GetFileName(file.RelativePath)}  {Megabytes(file.Data.LongLength)}  changed copy of the original");
                        }
                    }
                    foreach (var file in SkinPackage.Files(job.Relative, files))
                    {
                        string extension = Path.GetExtension(file.RelativePath);
                        bool copied = job.Plan.Any(f => f.Original is not null && f.Extension.Equals(extension, StringComparison.OrdinalIgnoreCase));
                        string detail = $"{Megabytes(file.Data.LongLength)} · {(copied ? "header and size of the original" : "generated header")}";
                        rows.Add(new BuildFileRow(SkinPackage.Root + "/" + file.RelativePath, detail));
                        log.AppendLine($"  {Path.GetFileName(file.RelativePath)}  {Megabytes(file.Data.LongLength)}  {(copied ? "original header" : "generated header")}");
                    }
                }
            });
            foreach (string line in skipped) log.AppendLine(line);
            log.AppendLine($"{rows.Count} files, {Megabytes(built.Sum(b => b.Files.Values.Sum(f => f.LongLength)))}, {total.Elapsed.TotalSeconds:0.0} s");
            BuildFiles = rows;
            BuildLog = log.ToString().TrimEnd();
            ShowBuildStep(TextureShare, "Writing the files");
            done = true;
            return built;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or OutOfMemoryException
                                       or InvalidDataException or NotSupportedException)
        {
            log.AppendLine("Failed: " + ex.Message);
            BuildLog = log.ToString().TrimEnd();
            _main.ReportError("Build failed", ex);
            return null;
        }
        finally
        {
            // After a build that worked the bar stays until the files are written: the caller ends it.
            if (!done) EndBuild();
            End();
        }
    }

    private string PackageName() => Path.GetFileNameWithoutExtension(LibraryViewModel.FileFor(Recipe.Name));

    private async void InstallToGame()
    {
        var game = _main.Game.Install;
        if (game is null)
        {
            _main.Notify(NoticeKind.Warning, "Game not found", "Set the World of Warships folder on the Game page.");
            return;
        }
        if (await BuildAsync() is not { } built) return;
        Begin();
        try
        {
            string name = Recipe.Name;
            var installer = _main.Game.Installer;
            await Task.Run(() =>
            {
                foreach (var texture in built) installer.Install(game, name, texture.Relative, texture.Files);
            });
            _main.Game.RefreshInstalled();
            BuildLog += $"\nInstalled to {game.ModsPath}";
            string what = built.Count == 1 ? $"res_mods\\{built[0].Relative.Replace('/', '\\')}" : $"{built.Count} textures";
            _main.Notify(NoticeKind.Success, "Skin installed", $"{what} · build {game.Build}");
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or InvalidDataException or NotSupportedException)
        {
            _main.ReportError("Install failed", ex);
        }
        finally
        {
            EndBuild();
            End();
        }
    }

    private async void SaveZip()
    {
        var dialog = new SaveFileDialog
        {
            Title = "Save the skin as a ZIP file",
            FileName = PackageName() + "_res_mods.zip",
            DefaultExt = ".zip",
            Filter = "ZIP archive|*.zip",
        };
        if (dialog.ShowDialog() == true) await BuildZipAsync(dialog.FileName);
    }

    private async void SaveFolder()
    {
        var dialog = new OpenFolderDialog { Title = "Choose the folder to write res_mods into" };
        if (dialog.ShowDialog() == true) await BuildToFolderAsync(dialog.FolderName);
    }

    /// <summary>Builds the skin and writes a ZIP file that holds the <c>res_mods</c> folder.</summary>
    public async Task<bool> BuildZipAsync(string zipPath)
    {
        if (await BuildAsync() is not { } built) return false;
        Begin();
        try
        {
            await Task.Run(() => SkinPackage.WriteZip(zipPath, built.SelectMany(texture => SkinPackage.Files(texture.Relative, texture.Files))));
            BuildLog += $"\nSaved {zipPath}";
            _main.Notify(NoticeKind.Success, "ZIP saved", zipPath);
            return true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException)
        {
            _main.ReportError("Could not save the ZIP file", ex);
            return false;
        }
        finally
        {
            EndBuild();
            End();
        }
    }

    /// <summary>Builds the skin and writes its files below <c>res_mods</c> in a folder.</summary>
    public async Task<bool> BuildToFolderAsync(string folder)
    {
        if (await BuildAsync() is not { } built) return false;
        Begin();
        try
        {
            await Task.Run(() => SkinPackage.WriteFolder(folder, built.SelectMany(texture => SkinPackage.Files(texture.Relative, texture.Files))));
            BuildLog += $"\nSaved to {Path.Combine(folder, SkinPackage.Root)}";
            _main.Notify(NoticeKind.Success, "Files saved", Path.Combine(folder, SkinPackage.Root));
            return true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException)
        {
            _main.ReportError("Could not save the files", ex);
            return false;
        }
        finally
        {
            EndBuild();
            End();
        }
    }

    private static byte[] Encode(PixelBuffer image, ExportFormat format, bool mipmaps) => format switch
    {
        ExportFormat.Png => Png.Encode(image),
        ExportFormat.Bc1 => Dds.Encode(image, DdsFormat.Bc1, mipmaps),
        ExportFormat.Bgra8 => Dds.Encode(image, DdsFormat.Bgra8, mipmaps),
        _ => Dds.Encode(image, DdsFormat.Bc3, mipmaps),
    };

    /// <summary>Writes the texture being edited as one image file, for use outside the game.</summary>
    private async void Export()
    {
        var format = ExportFormat;
        string ext = format == ExportFormat.Png ? ".png" : ".dds";
        string name = Recipe.BaseTexturePath is { } source ? Path.GetFileNameWithoutExtension(source) : PackageName();
        var dialog = new SaveFileDialog
        {
            Title = "Export texture",
            FileName = name + ext,
            DefaultExt = ext,
            Filter = format == ExportFormat.Png ? "PNG image|*.png" : "DirectDraw Surface|*.dds",
        };
        if (dialog.ShowDialog() != true) return;

        Begin();
        try
        {
            await MapsReadyAsync();
            var snapshot = Recipe.Clone();
            var state = Active;
            var (width, height) = FinalSize(state);
            var texture = state.Base;
            var islands = state.Islands;
            var surfaces = state.Surfaces;
            bool mips = ExportMipmaps;
            string file = dialog.FileName;
            await Task.Run(() => File.WriteAllBytes(file, Encode(SkinRenderer.Render(snapshot, width, height, texture, 3,
                stampImage: _stampImages.Resolve, islands: islands, fillImage: _patternImages.Resolve, surfaces: surfaces), format, mips)));
            _main.Notify(NoticeKind.Success, "Texture exported", file);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or OutOfMemoryException)
        {
            _main.ReportError("Export failed", ex);
        }
        finally
        {
            End();
        }
    }

    private async void Save()
    {
        Begin();
        try
        {
            string file = LibraryViewModel.FileFor(Recipe.Name);
            var snapshot = Recipe.Clone();
            var state = Active;
            var basePreview = state.Preview;
            var islands = state.Islands;
            var surfaces = state.Surfaces;
            var (w, h) = PreviewSize(state.Base);
            double k = 480.0 / Math.Max(w, h);
            int tw = Math.Max(4, (int)(w * k)), th = Math.Max(4, (int)(h * k));
            await Task.Run(() =>
            {
                Directory.CreateDirectory(AppPaths.LibraryFolder);
                File.WriteAllText(file, snapshot.ToJson());
                File.WriteAllBytes(Path.ChangeExtension(file, ".png"), Png.Encode(SkinRenderer.Render(snapshot, tw, th, basePreview, 2,
                    stampImage: _stampImages.Resolve, islands: islands, fillImage: _patternImages.Resolve, surfaces: surfaces)));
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
            End();
        }
    }
}
