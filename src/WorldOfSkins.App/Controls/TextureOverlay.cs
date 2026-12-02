using System.Globalization;
using System.Windows;
using System.Windows.Media;
using WorldOfSkins.App.ViewModels;

namespace WorldOfSkins.App.Controls;

/// <summary>
/// Drawn over the Texture view: grid lines with their pixel positions in the source texture, and a numbered
/// outline for each stamp.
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

    private static readonly Typeface LabelFace = new("Segoe UI");
    private static readonly Brush Shade = Frozen(Color.FromArgb(0xB0, 0x10, 0x14, 0x18));
    private static readonly Brush ActiveBrush = Frozen(Color.FromRgb(0xFF, 0xD4, 0x3B));
    private static readonly Brush StampBrush = Frozen(Color.FromRgb(0xFF, 0xFF, 0xFF));

    public TextureOverlay() => IsHitTestVisible = false;

    /// <summary>Stamps of the texture, drawn as numbered outlines.</summary>
    public IEnumerable<StampItem>? Stamps { get => (IEnumerable<StampItem>?)GetValue(StampsProperty); set => SetValue(StampsProperty, value); }

    /// <summary>Width of the source texture in pixels, for the grid labels.</summary>
    public int SourceWidth { get => (int)GetValue(SourceWidthProperty); set => SetValue(SourceWidthProperty, value); }

    public int SourceHeight { get => (int)GetValue(SourceHeightProperty); set => SetValue(SourceHeightProperty, value); }
    public bool ShowGrid { get => (bool)GetValue(ShowGridProperty); set => SetValue(ShowGridProperty, value); }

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
        if (!ShowGrid || width < 8 || height < 8) return;
        int sourceWidth = SourceWidth > 0 ? SourceWidth : (int)width, sourceHeight = SourceHeight > 0 ? SourceHeight : (int)height;
        double longest = Math.Max(width, height);
        // The view scales the overlay with the image, so sizes are fractions of the image.
        double thin = longest / 1400, fontSize = longest / 56;
        double dip = VisualTreeHelper.GetDpi(this).PixelsPerDip;

        // Eight cells along the longer side: 512 pixels on a 4096-pixel texture.
        int step = 16;
        while (step * 8 < Math.Max(sourceWidth, sourceHeight)) step *= 2;
        var dark = Line(Frozen(Color.FromArgb(0x66, 0, 0, 0)), thin * 2.4);
        var light = Line(Frozen(Color.FromArgb(0x99, 0xFF, 0xFF, 0xFF)), thin);

        void Label(string text, double x, double y, Brush brush, double scale = 1)
        {
            var formatted = new FormattedText(text, CultureInfo.CurrentUICulture, FlowDirection.LeftToRight, LabelFace, fontSize * scale, brush, dip);
            double pad = fontSize * scale * 0.25;
            dc.DrawRectangle(Shade, null, new Rect(x, y, formatted.Width + pad * 2, formatted.Height + pad));
            dc.DrawText(formatted, new Point(x + pad, y + pad / 2));
        }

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

        if (Stamps is null) return;
        foreach (var stamp in Stamps)
        {
            double h = stamp.Size * height, w = h * Math.Clamp(stamp.Aspect, 0.05, 20);
            var centre = new Point(stamp.X * width, stamp.Y * height);
            var brush = stamp.IsActive ? ActiveBrush : StampBrush;
            dc.PushTransform(new RotateTransform(stamp.Rotation, centre.X, centre.Y));
            var box = new Rect(centre.X - w / 2, centre.Y - h / 2, w, h);
            dc.DrawRectangle(null, Line(Frozen(Color.FromArgb(0x99, 0, 0, 0)), thin * 4), box);
            dc.DrawRectangle(null, Line(brush, thin * 2), box);
            dc.Pop();
            Label(stamp.Number.ToString(CultureInfo.InvariantCulture), centre.X - fontSize * 0.8, centre.Y - fontSize * 1.1, brush, 1.6);
        }
    }
}
