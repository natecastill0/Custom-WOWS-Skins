using System.IO;
using System.Windows.Input;
using Microsoft.Win32;
using WorldOfSkins.Core;

namespace WorldOfSkins.App.ViewModels;

// Look: areas added by hand. An area covers the whole texture or a rectangle drawn in the Texture view, and takes
// an image fitted to it, a repeated pattern image, or a single colour.
public sealed partial class StudioViewModel
{
    /// <summary>Reach of a corner handle of the selected area, as a fraction of the longer side of the texture.</summary>
    public const double AreaHandleReach = 1 / 80.0;

    private enum AreaGesture { None, Draw, Move, Corner }

    private IReadOnlyList<AreaRow> _customAreaRows = [];
    private IReadOnlyList<AreaOutline> _areaOutlines = [];
    private ICommand? _addWholeArea;
    private int _selectedArea = -1;
    private bool _drawingArea;
    private int _redrawArea = -1;
    private AreaGesture _areaGesture;
    private double _areaGrabX, _areaGrabY;
    private (double X, double Y, double Width, double Height) _areaStart;
    private (double X, double Y, double Width, double Height)? _areaBand;

    /// <summary>The areas added by hand on the texture being edited, in their drawing order.</summary>
    public IReadOnlyList<AreaRow> CustomAreaRows
    {
        get => _customAreaRows;
        private set { _customAreaRows = value; Raise(); Raise(nameof(HasCustomAreas)); }
    }

    public bool HasCustomAreas => _customAreaRows.Count > 0;

    /// <summary>Rectangles drawn over the Texture view in the Look step.</summary>
    public IReadOnlyList<AreaOutline> AreaOutlines { get => _areaOutlines; private set { _areaOutlines = value; Raise(); } }

    /// <summary>True while the Texture view shows the outlines of the areas: in the Look step.</summary>
    public bool ShowAreaOutlines => Step == StudioStep.Look;

    /// <summary>True while the Texture view shows the outlines of the stamps: in the Placement step.</summary>
    public bool ShowStampOutlines => Step == StudioStep.Placement;

    public bool ShowTextureOverlay => Step is StudioStep.Look or StudioStep.Placement;

    public ICommand AddWholeAreaCommand => _addWholeArea ??= new RelayCommand(() => AddArea(0, 0, 1, 1), () => HasBaseTexture);

    /// <summary>
    /// True while the next drag in the Texture view draws a rectangle. Turning it on switches the preview to the
    /// Texture view.
    /// </summary>
    public bool IsDrawingArea
    {
        get => _drawingArea;
        set
        {
            if (value && !HasBaseTexture) value = false;
            if (!Set(ref _drawingArea, value)) return;
            if (value) Show3D = false;
            else _redrawArea = -1;
            if (!value && _areaGesture == AreaGesture.Draw) _areaGesture = AreaGesture.None;
            _areaBand = null;
            RefreshAreaOutlines();
        }
    }

    /// <summary>Index of the selected area in the areas of the recipe, or -1.</summary>
    public int SelectedArea => _selectedArea;

    private void OnStepChangedForAreas()
    {
        if (Step != StudioStep.Look) IsDrawingArea = false;
        Raise(nameof(ShowAreaOutlines));
        Raise(nameof(ShowStampOutlines));
        Raise(nameof(ShowTextureOverlay));
    }

    private static bool Editable(PaintArea area) => area.Custom && !area.CoversAll();

    private string CustomAreaTitle(int index)
    {
        var area = Recipe.Areas[index];
        if (area.Name.Length > 0) return area.Name;
        if (area.CoversAll()) return "Whole texture";
        int number = Recipe.Areas.Take(index + 1).Count(a => a.Custom && !a.CoversAll());
        return $"Rectangle {number}";
    }

    private void RebuildCustomAreaRows()
    {
        var areas = Recipe.Areas;
        if (_selectedArea >= areas.Length || (_selectedArea >= 0 && !areas[_selectedArea].Custom)) _selectedArea = -1;
        var options = FillOptions(outline: true);
        options[0] = options[0] with { Name = "Keep the original" };
        var (width, height) = SourceSize();
        var rows = new List<AreaRow>();
        for (int i = 0; i < areas.Length; i++)
        {
            var area = areas[i];
            if (!area.Custom) continue;
            string detail = area.CoversAll() ? "Covers the whole texture" : "A rectangle of the texture";
            rows.Add(new AreaRow(CustomAreaTitle(i), detail, [], [i], true, options,
                    Pick(options, area.Paint, area.Fill, area.Image), area.Tint, _swatches, OnAreaChanged)
                .AsCustom(area, width, height, i == _selectedArea, row => SelectArea(row.Indices[0]), ChooseAreaImage,
                    row => RedrawArea(row.Indices[0]), row => RemoveArea(row.Indices[0])));
        }
        CustomAreaRows = rows;
        RefreshAreaOutlines();
    }

    private void RefreshAreaOutlines()
    {
        var outlines = new List<AreaOutline>();
        var areas = Recipe.Areas;
        for (int i = 0; i < areas.Length; i++)
        {
            if (!areas[i].Custom) continue;
            bool selected = i == _selectedArea, whole = areas[i].CoversAll();
            // The outline of an area over the whole texture is the edge of the texture: shown only while selected.
            if (whole && !selected) continue;
            var (x, y, w, h) = areas[i].Bounds();
            outlines.Add(new AreaOutline(x, y, w, h, CustomAreaTitle(i), selected, selected && !whole, false));
        }
        if (_areaBand is { } band) outlines.Add(new AreaOutline(band.X, band.Y, band.Width, band.Height, "", true, false, true));
        AreaOutlines = outlines;
        OverlayVersion++;
    }

    /// <summary>Selects an area added by hand, or clears the selection with -1.</summary>
    public void SelectArea(int index)
    {
        if (index >= Recipe.Areas.Length || (index >= 0 && !Recipe.Areas[index].Custom)) index = -1;
        if (index == _selectedArea) return;
        _selectedArea = index;
        RebuildCustomAreaRows();
    }

    /// <summary>
    /// Adds an area over a rectangle of the texture being edited, in fractions of its width and height, and
    /// selects it. Returns its index in the areas of the recipe, or -1 without a source texture.
    /// </summary>
    public int AddArea(double x, double y, double width, double height)
    {
        if (!HasBaseTexture) return -1;
        var (snapX, snapY, snapWidth, snapHeight) = Snap(x, y, width, height);
        var area = PaintArea.Rectangle(snapX, snapY, snapWidth, snapHeight);
        _selectedArea = Recipe.Areas.Length;
        Recipe.Areas = [.. Recipe.Areas, area];
        return _selectedArea;
    }

    /// <summary>Removes an area added by hand.</summary>
    public void RemoveArea(int index)
    {
        if (index < 0 || index >= Recipe.Areas.Length || !Recipe.Areas[index].Custom) return;
        if (_selectedArea == index) _selectedArea = -1;
        else if (_selectedArea > index) _selectedArea--;
        if (_redrawArea == index) IsDrawingArea = false;
        else if (_redrawArea > index) _redrawArea--;
        Recipe.Areas = Recipe.Areas.Where((_, i) => i != index).ToArray();
    }

    /// <summary>Arms the Texture view to draw the rectangle of an existing area again.</summary>
    private void RedrawArea(int index)
    {
        if (index < 0 || index >= Recipe.Areas.Length || !Recipe.Areas[index].Custom) return;
        SelectArea(index);
        IsDrawingArea = true;
        _redrawArea = index;
    }

    private async void ChooseAreaImage(AreaRow row)
    {
        var dialog = new OpenFileDialog { Title = $"Choose the image for {row.Title}", Filter = ImageFilter };
        if (dialog.ShowDialog() == true) await SetAreaImageAsync(row.Indices[0], dialog.FileName);
    }

    /// <summary>
    /// Fills an area added by hand with an image file. The image joins the pattern images of the skin, or is found
    /// there when it was added before.
    /// </summary>
    public async Task<bool> SetAreaImageAsync(int index, string path)
    {
        if (index < 0 || index >= Recipe.Areas.Length || !Recipe.Areas[index].Custom) return false;
        if (!await LoadPatternImageAsync(path)) return false;
        // The areas may have changed while the file was read.
        if (index >= Recipe.Areas.Length || !Recipe.Areas[index].Custom) return false;
        var images = Recipe.Images.ToList();
        int image = images.FindIndex(i => string.Equals(i.Path, path, StringComparison.OrdinalIgnoreCase));
        if (image < 0)
        {
            images.Add(new PatternImage(path, 0.4));
            image = images.Count - 1;
            _loading = true;
            Recipe.Images = [.. images];
            _loading = false;
            MarkOthersDirty();
            RebuildImageItems();
            RefreshSwatches();
        }
        var areas = Recipe.Areas.ToArray();
        areas[index] = areas[index] with { Paint = true, Fill = FillKind.Image, Image = image };
        Recipe.Areas = areas;
        return true;
    }

    /// <summary>Rounds a rectangle to whole pixels of the source texture and keeps it inside the texture.</summary>
    private (double X, double Y, double Width, double Height) Snap(double x, double y, double width, double height)
    {
        var (sourceWidth, sourceHeight) = SourceSize();
        sourceWidth = Math.Max(1, sourceWidth);
        sourceHeight = Math.Max(1, sourceHeight);
        int left = Math.Clamp((int)Math.Round(Math.Min(x, x + width) * sourceWidth), 0, sourceWidth - 1);
        int top = Math.Clamp((int)Math.Round(Math.Min(y, y + height) * sourceHeight), 0, sourceHeight - 1);
        int right = Math.Clamp((int)Math.Round(Math.Max(x, x + width) * sourceWidth), left + 1, sourceWidth);
        int bottom = Math.Clamp((int)Math.Round(Math.Max(y, y + height) * sourceHeight), top + 1, sourceHeight);
        return ((double)left / sourceWidth, (double)top / sourceHeight, (double)(right - left) / sourceWidth, (double)(bottom - top) / sourceHeight);
    }

    /// <summary>Sets the rectangle of an area without building the rows again, for use while the pointer is down.</summary>
    private void SetAreaBounds(int index, double x, double y, double width, double height)
    {
        var (snapX, snapY, snapWidth, snapHeight) = Snap(x, y, width, height);
        var areas = Recipe.Areas.ToArray();
        areas[index] = areas[index] with { Points = PaintArea.Rectangle(snapX, snapY, snapWidth, snapHeight).Points };
        _syncingAreas = true;
        Recipe.Areas = areas;
        _syncingAreas = false;
        RefreshAreaOutlines();
    }

    /// <summary>
    /// A press in the Texture view during the Look step, at a position in fractions of the texture. With drawing
    /// armed it starts a rectangle. Otherwise it takes a corner of the selected area, or selects the area under the
    /// pointer to move it; a press beside the areas clears the selection. Returns true when a drag follows.
    /// </summary>
    public bool GrabArea(double x, double y)
    {
        _areaGesture = AreaGesture.None;
        if (!HasBaseTexture || Step != StudioStep.Look) return false;
        x = Math.Clamp(x, 0, 1);
        y = Math.Clamp(y, 0, 1);
        _areaGrabX = x;
        _areaGrabY = y;
        if (_drawingArea)
        {
            _areaGesture = AreaGesture.Draw;
            _areaBand = (x, y, 0, 0);
            RefreshAreaOutlines();
            return true;
        }

        var areas = Recipe.Areas;
        var (sourceWidth, sourceHeight) = SourceSize();
        double longest = Math.Max(1, Math.Max(sourceWidth, sourceHeight));
        double reachX = AreaHandleReach * 1.6 * longest / Math.Max(1, sourceWidth);
        double reachY = AreaHandleReach * 1.6 * longest / Math.Max(1, sourceHeight);
        if (_selectedArea >= 0 && _selectedArea < areas.Length && Editable(areas[_selectedArea]))
        {
            var (left, top, width, height) = areas[_selectedArea].Bounds();
            foreach (var (cornerX, cornerY, fixedX, fixedY) in new[]
                     {
                         (left, top, left + width, top + height), (left + width, top, left, top + height),
                         (left + width, top + height, left, top), (left, top + height, left + width, top),
                     })
            {
                if (Math.Abs(x - cornerX) > reachX || Math.Abs(y - cornerY) > reachY) continue;
                // The corner across stays where it is.
                _areaGesture = AreaGesture.Corner;
                _areaGrabX = fixedX;
                _areaGrabY = fixedY;
                return true;
            }
        }

        // Later areas are drawn over earlier ones, so the last one under the pointer is the one seen.
        for (int i = areas.Length - 1; i >= 0; i--)
        {
            if (!Editable(areas[i]) || !areas[i].Contains(x, y)) continue;
            SelectArea(i);
            _areaGesture = AreaGesture.Move;
            _areaStart = areas[i].Bounds();
            return true;
        }
        SelectArea(-1);
        return false;
    }

    /// <summary>Continues the gesture that <see cref="GrabArea"/> started.</summary>
    public void DragArea(double x, double y)
    {
        x = Math.Clamp(x, 0, 1);
        y = Math.Clamp(y, 0, 1);
        switch (_areaGesture)
        {
            case AreaGesture.Draw:
                _areaBand = Snap(_areaGrabX, _areaGrabY, x - _areaGrabX, y - _areaGrabY);
                RefreshAreaOutlines();
                break;
            case AreaGesture.Move when _selectedArea >= 0 && _selectedArea < Recipe.Areas.Length:
                double left = Math.Clamp(_areaStart.X + x - _areaGrabX, 0, 1 - _areaStart.Width);
                double top = Math.Clamp(_areaStart.Y + y - _areaGrabY, 0, 1 - _areaStart.Height);
                SetAreaBounds(_selectedArea, left, top, _areaStart.Width, _areaStart.Height);
                break;
            case AreaGesture.Corner when _selectedArea >= 0 && _selectedArea < Recipe.Areas.Length:
                SetAreaBounds(_selectedArea, _areaGrabX, _areaGrabY, x - _areaGrabX, y - _areaGrabY);
                break;
        }
    }

    /// <summary>Ends the gesture. A drawn rectangle becomes a new area, or the new rectangle of the area drawn again.</summary>
    public void EndAreaDrag()
    {
        var gesture = _areaGesture;
        _areaGesture = AreaGesture.None;
        if (gesture == AreaGesture.None) return;
        if (gesture == AreaGesture.Draw)
        {
            var band = _areaBand;
            int redraw = _redrawArea;
            var (sourceWidth, sourceHeight) = SourceSize();
            IsDrawingArea = false;
            // A click without a drag draws nothing.
            if (band is not { } drawn || drawn.Width * sourceWidth < 2 || drawn.Height * sourceHeight < 2) return;
            if (redraw >= 0 && redraw < Recipe.Areas.Length && Recipe.Areas[redraw].Custom)
            {
                var areas = Recipe.Areas.ToArray();
                areas[redraw] = areas[redraw] with { Points = PaintArea.Rectangle(drawn.X, drawn.Y, drawn.Width, drawn.Height).Points };
                _selectedArea = redraw;
                Recipe.Areas = areas;
            }
            else
            {
                AddArea(drawn.X, drawn.Y, drawn.Width, drawn.Height);
            }
            return;
        }
        // The rows show the pixel values of the rectangle.
        RebuildCustomAreaRows();
    }

    /// <summary>Escape in the Look step: stops drawing, or clears the selection. Returns true when it did either.</summary>
    public bool CancelAreaEdit()
    {
        if (_drawingArea)
        {
            IsDrawingArea = false;
            return true;
        }
        if (_selectedArea < 0) return false;
        SelectArea(-1);
        return true;
    }
}
