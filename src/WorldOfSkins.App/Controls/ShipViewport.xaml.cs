using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Media3D;
using System.Windows.Threading;
using WorldOfSkins.Core;

namespace WorldOfSkins.App.Controls;

/// <summary>Orbit-camera 3D preview of a <see cref="ShipModel"/> with a live camo texture.</summary>
public partial class ShipViewport : UserControl
{
    public static readonly DependencyProperty ModelProperty =
        DependencyProperty.Register(nameof(Model), typeof(ShipModel), typeof(ShipViewport),
            new PropertyMetadata(null, (d, _) => ((ShipViewport)d).RebuildModel(resetView: true)));

    public static readonly DependencyProperty TextureProperty =
        DependencyProperty.Register(nameof(Texture), typeof(ImageSource), typeof(ShipViewport),
            new PropertyMetadata(null, (d, e) => ((ShipViewport)d)._camoBrush.ImageSource = (ImageSource?)e.NewValue));

    public static readonly DependencyProperty DeckColorProperty =
        DependencyProperty.Register(nameof(DeckColor), typeof(Rgb), typeof(ShipViewport),
            new PropertyMetadata(default(Rgb), (d, _) => ((ShipViewport)d).UpdateDeck()));

    public static readonly DependencyProperty PaintDecksProperty =
        DependencyProperty.Register(nameof(PaintDecks), typeof(bool), typeof(ShipViewport),
            new PropertyMetadata(false, (d, _) => ((ShipViewport)d).RebuildModel(resetView: false)));

    public static readonly DependencyProperty AutoRotateProperty =
        DependencyProperty.Register(nameof(AutoRotate), typeof(bool), typeof(ShipViewport),
            new PropertyMetadata(false, (d, e) => ((ShipViewport)d).SetAutoRotate((bool)e.NewValue)));

    private readonly ImageBrush _camoBrush = new()
    {
        ViewportUnits = BrushMappingMode.Absolute,
        Viewport = new Rect(0, 0, 1, 1),
        TileMode = TileMode.Tile,
        Stretch = Stretch.Fill,
    };
    private readonly SolidColorBrush _deckBrush = new(Color.FromRgb(0x7A, 0x62, 0x48));
    private readonly DispatcherTimer _timer = new(DispatcherPriority.Render) { Interval = TimeSpan.FromMilliseconds(16) };

    private Point3D _target;
    private double _yaw = 35, _pitch = 16, _distance = 100, _extent = 100;
    private Point _lastMouse;

    public ShipViewport()
    {
        InitializeComponent();
        RenderOptions.SetBitmapScalingMode(_camoBrush, BitmapScalingMode.HighQuality);
        RenderOptions.SetCachingHint(_camoBrush, CachingHint.Cache);
        _timer.Tick += (_, _) => { _yaw = (_yaw + 0.12) % 360; UpdateCamera(); };
        Unloaded += (_, _) => _timer.Stop();
        Loaded += (_, _) => { if (AutoRotate) _timer.Start(); };
    }

    public ShipModel? Model { get => (ShipModel?)GetValue(ModelProperty); set => SetValue(ModelProperty, value); }
    public ImageSource? Texture { get => (ImageSource?)GetValue(TextureProperty); set => SetValue(TextureProperty, value); }
    public Rgb DeckColor { get => (Rgb)GetValue(DeckColorProperty); set => SetValue(DeckColorProperty, value); }
    public bool PaintDecks { get => (bool)GetValue(PaintDecksProperty); set => SetValue(PaintDecksProperty, value); }
    public bool AutoRotate { get => (bool)GetValue(AutoRotateProperty); set => SetValue(AutoRotateProperty, value); }

    private void SetAutoRotate(bool on)
    {
        if (on && IsLoaded) _timer.Start(); else _timer.Stop();
    }

    private void UpdateDeck()
    {
        var c = DeckColor;
        _deckBrush.Color = Color.FromRgb(c.R, c.G, c.B);
    }

    private static Material Matte(Brush brush, byte shine = 0x28, double power = 28)
    {
        var group = new MaterialGroup();
        group.Children.Add(new DiffuseMaterial(brush));
        group.Children.Add(new SpecularMaterial(new SolidColorBrush(Color.FromRgb(shine, shine, shine)), power));
        return group;
    }

    private void RebuildModel(bool resetView)
    {
        var model = Model;
        var group = new Model3DGroup();
        WaterVisual.Content = null;
        if (model is null)
        {
            ShipVisual.Content = group;
            return;
        }

        UpdateDeck();
        var camo = Matte(_camoBrush);
        var deck = PaintDecks ? camo : Matte(_deckBrush, 0x14, 16);
        var antifoul = Matte(new SolidColorBrush(Color.FromRgb(0x7C, 0x2B, 0x27)), 0x18, 20);
        var dark = Matte(new SolidColorBrush(Color.FromRgb(0x33, 0x38, 0x3D)), 0x40, 40);

        foreach (var part in model.Parts)
        {
            if (part.Indices.Count == 0) continue;
            var mesh = new MeshGeometry3D();
            var positions = new Point3DCollection(part.VertexCount);
            var uvs = new PointCollection(part.VertexCount);
            for (int i = 0; i < part.VertexCount; i++)
            {
                positions.Add(new Point3D(part.Positions[i * 3], part.Positions[i * 3 + 1], part.Positions[i * 3 + 2]));
                uvs.Add(new Point(part.Uvs[i * 2], part.Uvs[i * 2 + 1]));
            }
            mesh.Positions = positions;
            mesh.TextureCoordinates = uvs;
            mesh.TriangleIndices = new Int32Collection(part.Indices);
            mesh.Freeze();
            var material = part.Kind switch
            {
                SurfaceKind.Deck => deck,
                SurfaceKind.Antifoul => antifoul,
                SurfaceKind.Dark => dark,
                _ => camo,
            };
            group.Children.Add(new GeometryModel3D(mesh, material) { BackMaterial = material });
        }
        ShipVisual.Content = group;

        double sizeX = model.Max.X - model.Min.X, sizeY = model.Max.Y - model.Min.Y, sizeZ = model.Max.Z - model.Min.Z;
        if (!model.HasAuthoredUvs) WaterVisual.Content = BuildWater(model, sizeX);
        if (resetView)
        {
            _extent = Math.Max(1e-3, Math.Max(sizeX, Math.Max(sizeY, sizeZ)));
            ResetView();
        }
    }

    private static GeometryModel3D BuildWater(ShipModel model, double length)
    {
        double cx = (model.Min.X + model.Max.X) / 2, r = length * 6;
        var mesh = new MeshGeometry3D
        {
            Positions = [new Point3D(cx - r, 0, -r), new Point3D(cx - r, 0, r), new Point3D(cx + r, 0, r), new Point3D(cx + r, 0, -r)],
            TriangleIndices = [0, 1, 2, 0, 2, 3],
        };
        mesh.Freeze();
        var brush = new SolidColorBrush(Color.FromArgb(0xB8, 0x1D, 0x45, 0x5E));
        var material = new MaterialGroup();
        material.Children.Add(new DiffuseMaterial(brush));
        material.Children.Add(new SpecularMaterial(new SolidColorBrush(Color.FromRgb(0x50, 0x58, 0x60)), 60));
        return new GeometryModel3D(mesh, material) { BackMaterial = material };
    }

    /// <summary>Returns the camera to the default three-quarter view.</summary>
    public void ResetView()
    {
        var model = Model;
        if (model is null) return;
        double midY = model.HasAuthoredUvs ? (model.Min.Y + model.Max.Y) / 2 : model.Max.Y * 0.28;
        _target = new Point3D((model.Min.X + model.Max.X) / 2, midY, (model.Min.Z + model.Max.Z) / 2);
        _yaw = 35; _pitch = 16;
        _distance = _extent * 0.62 / Math.Tan(Camera.FieldOfView * Math.PI / 360);
        UpdateCamera();
    }

    private void UpdateCamera()
    {
        double yaw = _yaw * Math.PI / 180, pitch = _pitch * Math.PI / 180;
        var offset = new Vector3D(Math.Cos(pitch) * Math.Cos(yaw), Math.Sin(pitch), Math.Cos(pitch) * Math.Sin(yaw)) * _distance;
        Camera.Position = _target + offset;
        Camera.LookDirection = -offset;
        Camera.NearPlaneDistance = Math.Max(_distance * 0.02, _extent * 0.002);
        Camera.FarPlaneDistance = _distance + _extent * 30;
    }

    private void OnMouseDown(object sender, MouseButtonEventArgs e)
    {
        if (e.ChangedButton == MouseButton.Left && e.ClickCount == 2)
        {
            ResetView();
            return;
        }
        _lastMouse = e.GetPosition(Surface);
        Surface.CaptureMouse();
        Focus();
    }

    private void OnMouseMove(object sender, MouseEventArgs e)
    {
        if (!Surface.IsMouseCaptured) return;
        var p = e.GetPosition(Surface);
        double dx = p.X - _lastMouse.X, dy = p.Y - _lastMouse.Y;
        _lastMouse = p;
        if (e.LeftButton == MouseButtonState.Pressed)
        {
            _yaw = (_yaw + dx * 0.35) % 360;
            _pitch = Math.Clamp(_pitch + dy * 0.3, Model?.HasAuthoredUvs == true ? -85 : 2, 85);
        }
        else if (e.RightButton == MouseButtonState.Pressed || e.MiddleButton == MouseButtonState.Pressed)
        {
            var look = Camera.LookDirection;
            look.Normalize();
            var right = Vector3D.CrossProduct(look, new Vector3D(0, 1, 0));
            if (right.LengthSquared < 1e-9) return;
            right.Normalize();
            var up = Vector3D.CrossProduct(right, look);
            double scale = _distance * 2 * Math.Tan(Camera.FieldOfView * Math.PI / 360) / Math.Max(1, Surface.ActualWidth);
            _target += (-right * dx + up * dy) * scale;
        }
        UpdateCamera();
    }

    private void OnMouseUp(object sender, MouseButtonEventArgs e)
    {
        if (e.LeftButton == MouseButtonState.Released && e.RightButton == MouseButtonState.Released &&
            e.MiddleButton == MouseButtonState.Released) Surface.ReleaseMouseCapture();
    }

    private void OnMouseWheel(object sender, MouseWheelEventArgs e)
    {
        _distance = Math.Clamp(_distance * Math.Pow(0.9, e.Delta / 120.0), _extent * 0.08, _extent * 12);
        UpdateCamera();
        e.Handled = true;
    }
}
