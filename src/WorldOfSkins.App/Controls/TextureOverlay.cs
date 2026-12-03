using System.Globalization;
using System.Windows;
using System.Windows.Documents;
using System.Windows.Media;
using WorldOfSkins.App.ViewModels;

namespace WorldOfSkins.App.Controls;

/// <summary>
/// Drawn over the Texture view: grid lines with their pixel positions in the source texture, a numbered outline
/// for each stamp with the handles of the selected stamp, and the rectangles of the areas added by hand.
/// </summary>
public sealed class TextureOverlay : FrameworkElement
{
    public static readonly DependencyProperty StampsProperty =
        DependencyProperty.Register(nameof(Stamps), typeof(IEnumerable<StampItem>), typeof(TextureOverlay),
            new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.AffectsRender));

    public static readonly DependencyProperty SourceWidthProperty =
        DependencyProperty.Register(nameof(SourceWidth), typeof(int), typeof(TextureOverlay),
            new FrameworkPropertyMetadata(0, FrameworkPropertyMetadataOptions.AffectsRender));

    public static readonly DependencyProperty SourceHeightProperty =
        DependencyProperty.Register(nameof(SourceHeight), typeof(int), typeof(TextureOverlay),
            new FrameworkPropertyMetadata(0, FrameworkPropertyMetadataOptions.AffectsRender));

    public static readonly DependencyProperty ShowGridProperty =
        DependencyProperty.Register(nameof(ShowGrid), typeof(bool), typeof(TextureOverlay),
            new FrameworkPropertyMetadata(false, FrameworkPropertyMetadataOptions.AffectsRender));

    public static readonly DependencyProperty VersionProperty =
        DependencyProperty.Register(nameof(Version), typeof(int), typeof(TextureOverlay),
            new FrameworkPropertyMetadata(0, FrameworkPropertyMetadataOptions.AffectsRender));

    public static readonly DependencyProperty AreasProperty =
        DependencyProperty.Register(nameof(Areas), typeof(IEnumerable<AreaOutline>), typeof(TextureOverlay),
            new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.AffectsRender));

    public static readonly DependencyProperty ShowAreasProperty =
        DependencyProperty.Register(nameof(ShowAreas), typeof(bool), typeof(TextureOverlay),
            new FrameworkPropertyMetadata(false, FrameworkPropertyMetadataOptions.AffectsRender));

    public static readonly DependencyProperty ShowStampsProperty =
        DependencyProperty.Register(nameof(ShowStamps), typeof(bool), typeof(TextureOverlay),
            new FrameworkPropertyMetadata(true, FrameworkPropertyMetadataOptions.AffectsRender));

    private static readonly Brush BandBrush = Frozen(Color.FromRgb(0x4C, 0xC2, 0xFF));
    private static readonly Brush Shade = Frozen(Color.FromArgb(0xB0, 0x10, 0x14, 0x18));
    private static readonly Brush ActiveBrush = Frozen(Color.FromRgb(0xFF, 0xD4, 0x3B));
    private static readonly Brush StampBrush = Frozen(Color.FromRgb(0xFF, 0xFF, 0xFF));
    private static readonly Brush MutedBrush = Frozen(Color.FromRgb(0xA9, 0xB4, 0xC0));

    public TextureOverlay() => IsHitTestVisible = false;

    /// <summary>Stamps of the texture, drawn as numbered outlines.</summary>
    public IEnumerable<StampItem>? Stamps { get => (IEnumerable<StampItem>?)GetValue(StampsProperty); set => SetValue(StampsProperty, value); }

    /// <summary>Width of the source texture in pixels, for the grid labels.</summary>
    public int SourceWidth { get => (int)GetValue(SourceWidthProperty); set => SetValue(SourceWidthProperty, value); }

    public int SourceHeight { get => (int)GetValue(SourceHeightProperty); set => SetValue(SourceHeightProperty, value); }
    public bool ShowGrid { get => (bool)GetValue(ShowGridProperty); set => SetValue(ShowGridProperty, value); }

    /// <summary>Rectangles of the areas added by hand, drawn while <see cref="ShowAreas"/> is on.</summary>
    public IEnumerable<AreaOutline>? Areas { get => (IEnumerable<AreaOutline>?)GetValue(AreasProperty); set => SetValue(AreasProperty, value); }

    public bool ShowAreas { get => (bool)GetValue(ShowAreasProperty); set => SetValue(ShowAreasProperty, value); }

    /// <summary>False to leave out the outlines of the stamps.</summary>
    public bool ShowStamps { get => (bool)GetValue(ShowStampsProperty); set => SetValue(ShowStampsProperty, value); }

    /// <summary>Any change of this value draws the overlay again.</summary>
    public int Version { get => (int)GetValue(VersionProperty); set => SetValue(VersionProperty, value); }

    private static Brush Frozen(Color color)
    {
        var brush = new SolidColorBrush(color);
        brush.Freeze();
        return brush;
    }

    private static Pen Line(Brush brush, double thickness)
    {
        var pen = new Pen(brush, thickness);
        pen.Freeze();
        return pen;
    }

    protected override void OnRender(DrawingContext dc)
    {
        double width = ActualWidth, height = ActualHeight;
        if (width < 8 || height < 8) return;
        bool grid = ShowGrid;
        int sourceWidth = SourceWidth > 0 ? SourceWidth : (int)width, sourceHeight = SourceHeight > 0 ? SourceHeight : (int)height;
        double longest = Math.Max(width, height);
        // The view scales the overlay with the image, so sizes are fractions of the image.
        double thin = longest / 1400, fontSize = longest / 56;
        double dip = VisualTreeHelper.GetDpi(this).PixelsPerDip;
        // The labels take the font the view has: the one of Windows, or the one of the World of Skins look.
        var labelFace = new Typeface(TextElement.GetFontFamily(this), FontStyles.Normal, FontWeights.Normal, FontStretches.Normal);

        void Label(string text, double x, double y, Brush brush, double scale = 1)
        {
            var formatted = new FormattedText(text, CultureInfo.CurrentUICulture, FlowDirection.LeftToRight, labelFace, fontSize * scale, brush, dip);
            double pad = fontSize * scale * 0.25;
            dc.DrawRectangle(Shade, null, new Rect(x, y, formatted.Width + pad * 2, formatted.Height + pad));
            dc.DrawText(formatted, new Point(x + pad, y + pad / 2));
        }

        if (grid)
        {
            // Eight cells along the longer side: 512 pixels on a 4096-pixel texture.
            int step = 16;
            while (step * 8 < Math.Max(sourceWidth, sourceHeight)) step *= 2;
            var dark = Line(Frozen(Color.FromArgb(0x66, 0, 0, 0)), thin * 2.4);
            var light = Line(Frozen(Color.FromArgb(0x99, 0xFF, 0xFF, 0xFF)), thin);
            for (int x = step; x < sourceWidth; x += step)
            {
                double at = x * width / sourceWidth;
                dc.DrawLine(dark, new Point(at, 0), new Point(at, height));
                dc.DrawLine(light, new Point(at, 0), new Point(at, height));
                Label(x.ToString(CultureInfo.InvariantCulture), at + thin * 2, thin * 2, Brushes.White);
            }
            for (int y = step; y < sourceHeight; y += step)
            {
                double at = y * height / sourceHeight;
                dc.DrawLine(dark, new Point(0, at), new Point(width, at));
                dc.DrawLine(light, new Point(0, at), new Point(width, at));
                Label(y.ToString(CultureInfo.InvariantCulture), thin * 2, at + thin * 2, Brushes.White);
            }
        }

        var shadow = Line(Frozen(Color.FromArgb(0x99, 0, 0, 0)), thin * 4);
        if (ShowAreas && Areas is not null)
        {
            foreach (var area in Areas)
            {
                var box = new Rect(area.X * width, area.Y * height, Math.Max(0, area.Width * width), Math.Max(0, area.Height * height));
                var brush = area.Band ? BandBrush : area.Selected ? ActiveBrush : StampBrush;
                var outline = new Pen(brush, thin * (area.Selected ? 3 : 2));
                if (area.Band || !area.Selected) outline.DashStyle = new DashStyle([4, 3], 0);
                outline.Freeze();
                dc.DrawRectangle(null, shadow, box);
                dc.DrawRectangle(null, outline, box);
                if (area.Handles)
                {
                    // Corner handles size the area.
                    double reach = StudioViewModel.AreaHandleReach * longest;
                    foreach (var corner in new[] { box.TopLeft, box.TopRight, box.BottomRight, box.BottomLeft })
                        dc.DrawRectangle(Brushes.White, outline, new Rect(corner.X - reach, corner.Y - reach, reach * 2, reach * 2));
                }
                if (area.Label.Length > 0) Label(area.Label, box.Left + thin * 3, box.Top + thin * 3, brush, 1.1);
            }
        }

        if (!ShowStamps || Stamps is null) return;
        foreach (var stamp in Stamps)
        {
            // Without the grid, only the selected stamp is marked.
            if (!grid && !stamp.IsActive) continue;
            double h = stamp.Size * height, w = h * Math.Clamp(stamp.Aspect, 0.05, 20);
            var centre = new Point(stamp.X * width, stamp.Y * height);
            var brush = stamp.IsActive ? ActiveBrush : stamp.Locked || stamp.Hidden ? MutedBrush : StampBrush;
            var outline = new Pen(brush, thin * (stamp.IsActive ? 3 : 2));
            if (stamp.Hidden) outline.DashStyle = new DashStyle([4, 3], 0);
            outline.Freeze();
            dc.PushTransform(new RotateTransform(stamp.Rotation, centre.X, centre.Y));
            var box = new Rect(centre.X - w / 2, centre.Y - h / 2, w, h);
            dc.DrawRectangle(null, shadow, box);
            dc.DrawRectangle(null, outline, box);
            if (stamp.IsActive && stamp.CanEdit && !stamp.Hidden)
            {
                // Corner handles size the stamp; the handle above the top edge turns it.
                double reach = Core.Stamps.HandleReach * longest * 0.62;
                var top = new Point(centre.X, box.Top);
                var turn = new Point(centre.X, box.Top - Core.Stamps.RotateOffset * longest);
                dc.DrawLine(shadow, top, turn);
                dc.DrawLine(outline, top, turn);
                foreach (var corner in new[] { box.TopLeft, box.TopRight, box.BottomRight, box.BottomLeft })
                    dc.DrawRectangle(Brushes.White, outline, new Rect(corner.X - reach, corner.Y - reach, reach * 2, reach * 2));
                dc.DrawEllipse(Brushes.White, outline, turn, reach * 1.15, reach * 1.15);
            }
            dc.Pop();
            string mark = stamp.Number.ToString(CultureInfo.InvariantCulture) + (stamp.Locked ? " locked" : "") + (stamp.Hidden ? " hidden" : "");
            Label(mark, centre.X - fontSize * 0.8, centre.Y - fontSize * 1.1, brush, stamp.Locked || stamp.Hidden ? 1.1 : 1.6);
        }
    }
}
