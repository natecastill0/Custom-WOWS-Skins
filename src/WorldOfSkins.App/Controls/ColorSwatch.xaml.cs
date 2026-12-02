using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using WorldOfSkins.Core;

namespace WorldOfSkins.App.Controls;

/// <summary>Color well that opens a hue, saturation, and value picker.</summary>
public partial class ColorSwatch : UserControl
{
    public static readonly DependencyProperty ColorProperty =
        DependencyProperty.Register(nameof(Color), typeof(Rgb), typeof(ColorSwatch),
            new FrameworkPropertyMetadata(default(Rgb), FrameworkPropertyMetadataOptions.BindsTwoWayByDefault,
                (d, _) => ((ColorSwatch)d).OnColorChanged()));

    public static readonly DependencyProperty SwatchBrushProperty =
        DependencyProperty.Register(nameof(SwatchBrush), typeof(Brush), typeof(ColorSwatch), new PropertyMetadata(Brushes.Black));

    public static readonly DependencyProperty HueBrushProperty =
        DependencyProperty.Register(nameof(HueBrush), typeof(Brush), typeof(ColorSwatch), new PropertyMetadata(Brushes.Red));

    public static readonly DependencyProperty HexTextProperty =
        DependencyProperty.Register(nameof(HexText), typeof(string), typeof(ColorSwatch), new PropertyMetadata("#000000"));

    private double _hue, _saturation, _value;
    private bool _updating;

    public ColorSwatch()
    {
        InitializeComponent();
        Flyout.Opened += (_, _) => UpdateVisuals();
        SvArea.SizeChanged += (_, _) => UpdateThumbs();
        HueArea.SizeChanged += (_, _) => UpdateThumbs();
        OnColorChanged();
    }

    public Rgb Color { get => (Rgb)GetValue(ColorProperty); set => SetValue(ColorProperty, value); }
    public Brush SwatchBrush { get => (Brush)GetValue(SwatchBrushProperty); private set => SetValue(SwatchBrushProperty, value); }
    public Brush HueBrush { get => (Brush)GetValue(HueBrushProperty); private set => SetValue(HueBrushProperty, value); }
    public string HexText { get => (string)GetValue(HexTextProperty); private set => SetValue(HexTextProperty, value); }

    private void OnColorChanged()
    {
        if (!_updating)
        {
            var c = Color;
            ToHsv(c, out double h, out double s, out double v);
            // Keep the current hue for grays so the hue slider does not jump.
            if (s > 0.0001 && v > 0.0001) _hue = h;
            _saturation = s; _value = v;
        }
        UpdateVisuals();
    }

    private void UpdateVisuals()
    {
        var c = Color;
        SwatchBrush = Frozen(System.Windows.Media.Color.FromRgb(c.R, c.G, c.B));
        var pure = FromHsv(_hue, 1, 1);
        HueBrush = Frozen(System.Windows.Media.Color.FromRgb(pure.R, pure.G, pure.B));
        HexText = c.ToHex();
        if (HexBox is not null && !HexBox.IsKeyboardFocusWithin)
        {
            _updating = true;
            HexBox.Text = c.ToHex();
            _updating = false;
        }
        UpdateThumbs();
    }

    private void UpdateThumbs()
    {
        if (SvArea is null || HueArea is null) return;
        Canvas.SetLeft(SvThumb, _saturation * SvArea.ActualWidth - SvThumb.Width / 2);
        Canvas.SetTop(SvThumb, (1 - _value) * SvArea.ActualHeight - SvThumb.Height / 2);
        Canvas.SetLeft(HueThumb, _hue / 360.0 * HueArea.ActualWidth - HueThumb.Width / 2);
        Canvas.SetTop(HueThumb, (HueArea.ActualHeight - HueThumb.Height) / 2);
    }

    private static SolidColorBrush Frozen(Color color)
    {
        var brush = new SolidColorBrush(color);
        brush.Freeze();
        return brush;
    }

    private void Commit()
    {
        _updating = true;
        Color = FromHsv(_hue, _saturation, _value);
        _updating = false;
        UpdateVisuals();
    }

    private void OnOpen(object sender, RoutedEventArgs e) => Flyout.IsOpen = true;

    private void OnSvDown(object sender, MouseButtonEventArgs e)
    {
        SvArea.CaptureMouse();
        SetSv(e.GetPosition(SvArea));
    }

    private void OnSvMove(object sender, MouseEventArgs e)
    {
        if (SvArea.IsMouseCaptured) SetSv(e.GetPosition(SvArea));
    }

    private void SetSv(Point p)
    {
        if (SvArea.ActualWidth <= 0 || SvArea.ActualHeight <= 0) return;
        _saturation = Math.Clamp(p.X / SvArea.ActualWidth, 0, 1);
        _value = 1 - Math.Clamp(p.Y / SvArea.ActualHeight, 0, 1);
        Commit();
    }

    private void OnHueDown(object sender, MouseButtonEventArgs e)
    {
        HueArea.CaptureMouse();
        SetHue(e.GetPosition(HueArea));
    }

    private void OnHueMove(object sender, MouseEventArgs e)
    {
        if (HueArea.IsMouseCaptured) SetHue(e.GetPosition(HueArea));
    }

    private void SetHue(Point p)
    {
        if (HueArea.ActualWidth <= 0) return;
        _hue = Math.Clamp(p.X / HueArea.ActualWidth, 0, 1) * 360;
        Commit();
    }

    private void OnAreaUp(object sender, MouseButtonEventArgs e) => ((UIElement)sender).ReleaseMouseCapture();

    private void OnHexChanged(object sender, TextChangedEventArgs e)
    {
        if (_updating || !HexBox.IsKeyboardFocusWithin) return;
        if (Rgb.TryParse(HexBox.Text, out var color) && HexBox.Text.Trim().TrimStart('#').Length == 6) Color = color;
    }

    private static void ToHsv(Rgb c, out double h, out double s, out double v)
    {
        double r = c.R / 255.0, g = c.G / 255.0, b = c.B / 255.0;
        double max = Math.Max(r, Math.Max(g, b)), min = Math.Min(r, Math.Min(g, b)), d = max - min;
        h = 0;
        if (d > 0)
        {
            if (max == r) h = 60 * (((g - b) / d) % 6);
            else if (max == g) h = 60 * ((b - r) / d + 2);
            else h = 60 * ((r - g) / d + 4);
        }
        if (h < 0) h += 360;
        s = max <= 0 ? 0 : d / max;
        v = max;
    }

    private static Rgb FromHsv(double h, double s, double v)
    {
        h = ((h % 360) + 360) % 360;
        double c = v * s, x = c * (1 - Math.Abs(h / 60 % 2 - 1)), m = v - c;
        (double r, double g, double b) = h switch
        {
            < 60 => (c, x, 0.0),
            < 120 => (x, c, 0.0),
            < 180 => (0.0, c, x),
            < 240 => (0.0, x, c),
            < 300 => (x, 0.0, c),
            _ => (c, 0.0, x),
        };
        return new Rgb((byte)Math.Round((r + m) * 255), (byte)Math.Round((g + m) * 255), (byte)Math.Round((b + m) * 255));
    }
}
