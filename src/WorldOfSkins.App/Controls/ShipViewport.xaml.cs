using System.Diagnostics;
using System.Numerics;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using WorldOfSkins.App.Rendering;
using WorldOfSkins.Core;

namespace WorldOfSkins.App.Controls;

/// <summary>Orbit-camera preview of a <see cref="ShipModel"/> at sea, drawn by <see cref="SceneRenderer"/>.</summary>
public partial class ShipViewport : UserControl
{
    public static readonly DependencyProperty ModelProperty =
        DependencyProperty.Register(nameof(Model), typeof(ShipModel), typeof(ShipViewport),
            new PropertyMetadata(null, (d, _) => { var v = (ShipViewport)d; v._modelDirty = true; v._resetOnModel = true; }));

    public static readonly DependencyProperty TextureProperty =
        DependencyProperty.Register(nameof(Texture), typeof(ImageSource), typeof(ShipViewport),
            new PropertyMetadata(null, (d, _) => ((ShipViewport)d)._textureDirty = true));

    public static readonly DependencyProperty DeckColorProperty =
        DependencyProperty.Register(nameof(DeckColor), typeof(Rgb), typeof(ShipViewport), new PropertyMetadata(new Rgb(0x7A, 0x62, 0x48)));

    public static readonly DependencyProperty PaintDecksProperty =
        DependencyProperty.Register(nameof(PaintDecks), typeof(bool), typeof(ShipViewport), new PropertyMetadata(false));

    public static readonly DependencyProperty SkinTargetProperty =
        DependencyProperty.Register(nameof(SkinTarget), typeof(string), typeof(ShipViewport), new PropertyMetadata(null));

    public static readonly DependencyProperty AutoRotateProperty =
        DependencyProperty.Register(nameof(AutoRotate), typeof(bool), typeof(ShipViewport), new PropertyMetadata(false));

    public static readonly DependencyProperty ExtraSkinsProperty =
        DependencyProperty.Register(nameof(ExtraSkins), typeof(IReadOnlyDictionary<string, BitmapSource>), typeof(ShipViewport),
            new PropertyMetadata(null, (d, _) => ((ShipViewport)d)._extraDirty = true));

    public static readonly DependencyProperty PickOnDragProperty =
        DependencyProperty.Register(nameof(PickOnDrag), typeof(bool), typeof(ShipViewport), new PropertyMetadata(false));

    private const float HorizontalFov = 32f * MathF.PI / 180f;
    private const int MaxPixels = 2560;

    private readonly Stopwatch _clock = Stopwatch.StartNew();
    // One renderer for the process: the device and compiled shaders outlive any single view.
    private static SceneRenderer? _renderer;
    private static Task<SceneRenderer>? _startup;
    private static bool _failed;
    private WriteableBitmap? _bitmap;
    private bool _modelDirty = true, _textureDirty = true, _extraDirty = true, _resetOnModel = true, _attached, _picking;
    private readonly Dictionary<string, BitmapSource> _uploadedSkins = new(StringComparer.Ordinal);
    private double _scale = 1, _nextFrame, _lastFrame, _smoothedCost;

    private Vector3 _target = new(0, 8, 0);
    private double _yaw = 35, _pitch = 14, _distance = 300, _extent = 180;
    private Point _lastMouse;

    public ShipViewport()
    {
        InitializeComponent();
        Loaded += (_, _) => Attach();
        Unloaded += (_, _) => Detach();
        IsVisibleChanged += (_, _) => _nextFrame = 0;
        Dispatcher.ShutdownStarted += (_, _) => { Detach(); _renderer?.Dispose(); _renderer = null; _startup = null; };
        Loaded += (_, _) => { if (_failed && LastError is { } error) ShowError(error); };
    }

    /// <summary>Message of the last renderer failure in this process, or null.</summary>
    public static string? LastError { get; private set; }

    /// <summary>Description of the active renderer and its frame cost, for diagnostics.</summary>
    public static string? Status { get; private set; }

    /// <summary>Keeps the full resolution on slow renderers. Used for captures.</summary>
    public static bool FixedQuality { get; set; }

    public ShipModel? Model { get => (ShipModel?)GetValue(ModelProperty); set => SetValue(ModelProperty, value); }
    public ImageSource? Texture { get => (ImageSource?)GetValue(TextureProperty); set => SetValue(TextureProperty, value); }
    public Rgb DeckColor { get => (Rgb)GetValue(DeckColorProperty); set => SetValue(DeckColorProperty, value); }
    public bool PaintDecks { get => (bool)GetValue(PaintDecksProperty); set => SetValue(PaintDecksProperty, value); }
    public bool AutoRotate { get => (bool)GetValue(AutoRotateProperty); set => SetValue(AutoRotateProperty, value); }
    public string? SkinTarget { get => (string?)GetValue(SkinTargetProperty); set => SetValue(SkinTargetProperty, value); }

    /// <summary>
    /// Live textures for the materials of the model other than <see cref="SkinTarget"/>, keyed by texture key.
    /// Replace the dictionary to change it.
    /// </summary>
    public IReadOnlyDictionary<string, BitmapSource>? ExtraSkins
    {
        get => (IReadOnlyDictionary<string, BitmapSource>?)GetValue(ExtraSkinsProperty);
        set => SetValue(ExtraSkinsProperty, value);
    }

    /// <summary>
    /// True to report the texture point under the pointer when a left drag starts on the skinned surface.
    /// A drag that starts with Shift held does so in any case.
    /// </summary>
    public bool PickOnDrag { get => (bool)GetValue(PickOnDragProperty); set => SetValue(PickOnDragProperty, value); }

    /// <summary>
    /// Raised with a point of the skin texture, as fractions of its width and height, while the pointer is dragged
    /// over the surface that shows it. The last value is true for the point a drag starts at; the handler then
    /// returns true to take the drag, or false to leave it to the camera.
    /// </summary>
    public Func<double, double, bool, bool>? SurfacePicked { get; set; }

    /// <summary>Raised when a drag that a <see cref="SurfacePicked"/> handler took ends.</summary>
    public event Action? PickEnded;

    private void Attach()
    {
        if (_attached) return;
        _attached = true;
        CompositionTarget.Rendering += OnRendering;
    }

    private void Detach()
    {
        if (!_attached) return;
        _attached = false;
        CompositionTarget.Rendering -= OnRendering;
    }

    private void OnRendering(object? sender, EventArgs e)
    {
        if (_failed || !_attached || !IsVisible || Surface.ActualWidth < 8 || Surface.ActualHeight < 8) return;
        double now = _clock.Elapsed.TotalSeconds;
        if (now < _nextFrame) return;
        double delta = Math.Min(0.25, now - _lastFrame);
        _lastFrame = now;
        if (AutoRotate && !Surface.IsMouseCaptured) _yaw = (_yaw + delta * 7.5) % 360;

        try
        {
            RenderFrame((float)now);
        }
        catch (Exception ex)
        {
            // Graphics drivers fail in many ways. Any failure turns the preview off instead of ending the app.
            Fail(ex);
            return;
        }

        if (_renderer is null || _bitmap is null) return;

        // Leave the interface thread at least as much time as a frame took.
        double cost = _clock.Elapsed.TotalSeconds - now;
        _smoothedCost = _smoothedCost == 0 ? cost : _smoothedCost * 0.9 + cost * 0.1;
        _nextFrame = now + Math.Clamp(cost * 2, 1 / 61.0, 0.25);
        if (!FixedQuality)
        {
            if (_smoothedCost > 0.030 && _scale > 0.5) { _scale = Math.Max(0.5, _scale - 0.1); _smoothedCost = 0; }
            else if (_smoothedCost < 0.008 && _scale < 1) { _scale = Math.Min(1, _scale + 0.1); _smoothedCost = 0; }
        }
        Status = $"{(_renderer.IsSoftware ? "software" : "hardware")} renderer, {_bitmap.PixelWidth} x {_bitmap.PixelHeight}, {_smoothedCost * 1000:0.0} ms per frame";
    }

    private void RenderFrame(float time)
    {
        if (_renderer is null)
        {
            // Device creation and shader compilation take a moment: keep them off the interface thread.
            _startup ??= Task.Run(() => new SceneRenderer());
            if (!_startup.IsCompleted) return;
            _renderer = _startup.GetAwaiter().GetResult();
            _uploadedSkins.Clear();
            _modelDirty = _textureDirty = _extraDirty = true;
        }

        if (_modelDirty)
        {
            _modelDirty = false;
            _renderer.SetModel(Model, PaintDecks);
            _extent = _renderer.ShipLength;
            if (_resetOnModel) ResetView();
            _resetOnModel = false;
        }
        if (_textureDirty)
        {
            _textureDirty = false;
            UploadTexture();
        }
        if (_extraDirty)
        {
            _extraDirty = false;
            UploadExtraSkins();
        }
        _renderer.PaintDecks = PaintDecks;
        _renderer.DeckColor = DeckColor;
        _renderer.SkinTarget = SkinTarget;

        var dpi = VisualTreeHelper.GetDpi(this);
        double fit = Math.Min(1, MaxPixels / Math.Max(1, Math.Max(Surface.ActualWidth * dpi.DpiScaleX, Surface.ActualHeight * dpi.DpiScaleY)));
        int width = Math.Max(16, (int)(Surface.ActualWidth * dpi.DpiScaleX * _scale * fit));
        int height = Math.Max(16, (int)(Surface.ActualHeight * dpi.DpiScaleY * _scale * fit));
        if (_bitmap is null || _bitmap.PixelWidth != width || _bitmap.PixelHeight != height)
        {
            _bitmap = new WriteableBitmap(width, height, 96, 96, PixelFormats.Bgr32, null);
            Frame.Source = _bitmap;
        }

        _bitmap.Lock();
        try
        {
            _renderer.Render(new SceneCamera(CameraPosition(), _target, HorizontalFov), time, width, height,
                _bitmap.BackBuffer, _bitmap.BackBufferStride);
            _bitmap.AddDirtyRect(new Int32Rect(0, 0, width, height));
        }
        finally
        {
            _bitmap.Unlock();
        }
    }

    private static byte[] Pixels(BitmapSource source)
    {
        if (source.Format != PixelFormats.Bgra32 && source.Format != PixelFormats.Pbgra32 && source.Format != PixelFormats.Bgr32)
            source = new FormatConvertedBitmap(source, PixelFormats.Bgra32, null, 0);
        int stride = source.PixelWidth * 4;
        var pixels = new byte[stride * source.PixelHeight];
        source.CopyPixels(pixels, stride, 0);
        return pixels;
    }

    private void UploadTexture()
    {
        if (Texture is not BitmapSource source || _renderer is null) return;
        _renderer.SetTexture(Pixels(source), source.PixelWidth, source.PixelHeight);
    }

    /// <summary>Sends the textures that changed since the last frame and drops the ones that left the list.</summary>
    private void UploadExtraSkins()
    {
        if (_renderer is null) return;
        var wanted = ExtraSkins;
        foreach (string key in _renderer.ExtraSkinKeys.ToList())
        {
            if (wanted is not null && wanted.ContainsKey(key)) continue;
            _renderer.RemoveExtraSkin(key);
            _uploadedSkins.Remove(key);
        }
        if (wanted is null) return;
        foreach (var (key, image) in wanted)
        {
            if (_uploadedSkins.TryGetValue(key, out var sent) && ReferenceEquals(sent, image)) continue;
            _renderer.SetExtraSkin(key, Pixels(image), image.PixelWidth, image.PixelHeight);
            _uploadedSkins[key] = image;
        }
    }

    /// <summary>Finds the point of the skin texture under a point of the view and reports it.</summary>
    private bool Pick(Point point, bool start)
    {
        if (_renderer is null || Model is not { } model || Surface.ActualWidth < 8 || Surface.ActualHeight < 8) return false;
        if (!Matrix4x4.Invert(_renderer.World, out var toModel)) return false;

        var position = CameraPosition();
        var forward = _target - position;
        if (forward.LengthSquared() < 1e-9f) return false;
        forward = Vector3.Normalize(forward);
        var right = Vector3.Cross(forward, Vector3.UnitY);
        if (right.LengthSquared() < 1e-9f) return false;
        right = Vector3.Normalize(right);
        var up = Vector3.Cross(right, forward);
        float aspect = (float)(Surface.ActualWidth / Surface.ActualHeight);
        float tanX = MathF.Tan(HorizontalFov / 2);
        // The renderer limits the vertical angle the same way.
        float tanY = MathF.Tan(Math.Clamp(2f * MathF.Atan(tanX / aspect), 0.05f, 1.6f) / 2);
        tanX = tanY * aspect;
        float x = (float)(point.X / Surface.ActualWidth * 2 - 1), y = (float)(1 - point.Y / Surface.ActualHeight * 2);
        var direction = forward + right * (x * tanX) + up * (y * tanY);

        string? target = SkinTarget;
        bool byTexture = model.Parts.Any(part => part.Material is not null);
        bool paintDecks = PaintDecks;
        bool Shows(MeshPart part) => byTexture
            ? part.Material is { Blend: false } material && string.Equals(material.TextureKey, target, StringComparison.Ordinal)
            : part.Kind is SurfaceKind.Camo or SurfaceKind.Textured || (part.Kind == SurfaceKind.Deck && paintDecks);
        static bool Hides(MeshPart part) => part.Material is not { Blend: true };

        var hit = ModelPicker.Pick(model, Shows, Hides, Vector3.Transform(position, toModel), Vector3.TransformNormal(direction, toModel));
        if (hit is not { } uv) return false;
        return SurfacePicked?.Invoke(uv.U, uv.V, start) ?? false;
    }

    private void Fail(Exception ex)
    {
        _failed = true;
        LastError = ex.Message;
        AppPaths.Log(ex);
        try { _renderer?.Dispose(); }
        catch (Exception disposeError) when (disposeError is SharpGen.Runtime.SharpGenException or InvalidOperationException) { }
        _renderer = null;
        _startup = null;
        _uploadedSkins.Clear();
        ShowError(ex.Message);
    }

    private void ShowError(string message)
    {
        Frame.Source = null;
        ErrorText.Text = "The 3D preview could not start on this graphics device. The texture view and all export functions still work.\n\n" + message;
        ErrorText.Visibility = Visibility.Visible;
    }

    private Vector3 CameraPosition()
    {
        double yaw = _yaw * Math.PI / 180, pitch = _pitch * Math.PI / 180;
        var offset = new Vector3((float)(Math.Cos(pitch) * Math.Cos(yaw)), (float)Math.Sin(pitch), (float)(Math.Cos(pitch) * Math.Sin(yaw)));
        var position = _target + offset * (float)_distance;
        // Stay above the swell.
        position.Y = Math.Max(position.Y, 1.5f);
        return position;
    }

    /// <summary>Returns the camera to the default three-quarter view.</summary>
    public void ResetView()
    {
        float height = _renderer?.ShipHeight ?? 30;
        _target = new Vector3(0, Math.Clamp(height * 0.22f, 2f, 14f), 0);
        _yaw = 35; _pitch = 14;
        _distance = _extent * 0.5 / Math.Tan(HorizontalFov / 2);
        _nextFrame = 0;
    }

    private void OnMouseDown(object sender, MouseButtonEventArgs e)
    {
        if (e.ChangedButton == MouseButton.Left && e.ClickCount == 2)
        {
            ResetView();
            return;
        }
        _lastMouse = e.GetPosition(Surface);
        // A drag that starts on a stamp moves it; one that starts elsewhere turns the view.
        _picking = e.ChangedButton == MouseButton.Left && SurfacePicked is not null
                   && (PickOnDrag || Keyboard.Modifiers.HasFlag(ModifierKeys.Shift)) && Pick(_lastMouse, start: true);
        Surface.CaptureMouse();
        Focus();
    }

    private void OnMouseMove(object sender, MouseEventArgs e)
    {
        if (!Surface.IsMouseCaptured) return;
        var p = e.GetPosition(Surface);
        double dx = p.X - _lastMouse.X, dy = p.Y - _lastMouse.Y;
        _lastMouse = p;
        if (_picking)
        {
            if (e.LeftButton == MouseButtonState.Pressed) Pick(p, start: false);
            return;
        }
        if (e.LeftButton == MouseButtonState.Pressed)
        {
            _yaw = (_yaw + dx * 0.35) % 360;
            _pitch = Math.Clamp(_pitch + dy * 0.3, 1, 85);
        }
        else if (e.RightButton == MouseButtonState.Pressed || e.MiddleButton == MouseButtonState.Pressed)
        {
            var look = Vector3.Normalize(_target - CameraPosition());
            var right = Vector3.Cross(look, Vector3.UnitY);
            if (right.LengthSquared() < 1e-9f) return;
            right = Vector3.Normalize(right);
            var up = Vector3.Cross(right, look);
            float scale = (float)(_distance * 2 * Math.Tan(HorizontalFov / 2) / Math.Max(1, Surface.ActualWidth));
            _target += (-right * (float)dx + up * (float)dy) * scale;
            float reach = (float)_extent * 2;
            _target = Vector3.Clamp(_target, new Vector3(-reach, 0.5f, -reach), new Vector3(reach, reach, reach));
        }
        _nextFrame = 0;
    }

    private void OnMouseUp(object sender, MouseButtonEventArgs e)
    {
        if (e.LeftButton == MouseButtonState.Released && _picking)
        {
            _picking = false;
            PickEnded?.Invoke();
        }
        if (e.LeftButton == MouseButtonState.Released && e.RightButton == MouseButtonState.Released &&
            e.MiddleButton == MouseButtonState.Released) Surface.ReleaseMouseCapture();
    }

    private void OnMouseWheel(object sender, MouseWheelEventArgs e)
    {
        _distance = Math.Clamp(_distance * Math.Pow(0.9, e.Delta / 120.0), _extent * 0.08, _extent * 12);
        _nextFrame = 0;
        e.Handled = true;
    }
}
