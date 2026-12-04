using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Shell;
using System.Windows.Threading;

namespace WorldOfSkins.App;

/// <summary>
/// The looks of the app. World of Skins is the app's own dark theme: the WPF Fluent theme in dark mode, with the
/// dictionaries in <c>Themes/WosPalette.xaml</c> and <c>Themes/WosControls.xaml</c> merged after it. The Windows
/// looks are the Fluent theme alone. In the World of Skins look a window that asks for it has no title bar of
/// the system: its content reaches to the top edge and holds a title bar of its own.
/// </summary>
public static class ThemeService
{
    public const string Custom = "World of Skins";
    public const string WindowsSystem = "Windows (system)";
    public const string WindowsLight = "Windows light";
    public const string WindowsDark = "Windows dark";

    /// <summary>The look of a first start, and of a settings file without a look or with an unknown one.</summary>
    public const string Default = Custom;

    /// <summary>Key of the window background brush in the palette of the World of Skins look.</summary>
    private const string WindowBackgroundKey = "WosWindowBackgroundBrush";

    private const string WindowTextKey = "TextFillColorPrimaryBrush";

    /// <summary>
    /// Key of the font of the text. The Windows looks give it the font of Windows (Themes/Styles.xaml); the World
    /// of Skins look gives it the Roboto files of the app.
    /// </summary>
    public const string FontKey = "WosFont";

    /// <summary>
    /// Key of the width of the letters of titles and buttons: normal in the Windows looks, condensed in the World
    /// of Skins look, which draws them with the Roboto Condensed files.
    /// </summary>
    public const string HeadingStretchKey = "WosHeadingStretch";

    /// <summary>
    /// Family of the font files in Assets/Fonts. WPF puts the Roboto and the Roboto Condensed files into this one
    /// family, as two widths of it.
    /// </summary>
    public const string BundledFont = "Roboto";

    /// <summary>Key of the brush for the thin line Windows 11 draws around a window.</summary>
    private const string WindowEdgeKey = "CardStrokeColorDefaultBrush";

    /// <summary>Height of the title bar a window draws itself, in device-independent pixels.</summary>
    public const double TitleBarHeight = 40;

    /// <summary>Width of the edge of a window without a system title bar that sizes it.</summary>
    private const double ResizeEdge = 6;

    // Window attributes of the Desktop Window Manager. The two colours need Windows 11.
    private const int DwmUseImmersiveDarkMode = 20;
    private const int DwmBorderColor = 34;
    private const int DwmCaptionColor = 35;
    private const int DwmTextColor = 36;
    private const uint DwmDefaultColor = 0xFFFFFFFF;

    private static readonly string[] CustomSources = ["Themes/WosPalette.xaml", "Themes/WosControls.xaml"];

    /// <summary>Windows whose background and text colour were set by this class.</summary>
    private static readonly ConditionalWeakTable<Window, object> Painted = new();

    /// <summary>Windows that draw their own title bar in the World of Skins look.</summary>
    private static readonly ConditionalWeakTable<Window, object> Framed = new();

    /// <summary>Windows whose own frame was taken off and whose system frame is not brought back yet.</summary>
    private static readonly ConditionalWeakTable<Window, object> Unframed = new();

    /// <summary>
    /// True on a window that has no title bar of the system at the moment and shows its own. Set by this class;
    /// the title bar in the content of the window binds its visibility to it.
    /// </summary>
    public static readonly DependencyProperty AppFrameProperty = DependencyProperty.RegisterAttached(
        "AppFrame", typeof(bool), typeof(ThemeService), new PropertyMetadata(false));

    public static bool GetAppFrame(DependencyObject element) => (bool)element.GetValue(AppFrameProperty);

    public static void SetAppFrame(DependencyObject element, bool value) => element.SetValue(AppFrameProperty, value);

    /// <summary>
    /// Space a window without a system title bar keeps free at its edges. It is zero except while the window is
    /// maximized: Windows then makes the window larger than the screen by the width of its sizing frame, and the
    /// content would be cut off by that much. Set by this class; the content of the window binds its margin to it.
    /// </summary>
    public static readonly DependencyProperty FrameInsetProperty = DependencyProperty.RegisterAttached(
        "FrameInset", typeof(Thickness), typeof(ThemeService), new PropertyMetadata(default(Thickness)));

    public static Thickness GetFrameInset(DependencyObject element) => (Thickness)element.GetValue(FrameInsetProperty);

    public static void SetFrameInset(DependencyObject element, Thickness value) => element.SetValue(FrameInsetProperty, value);

    private static ResourceDictionary[]? _custom;

    /// <summary>Every look, in the order of the list on the Settings page.</summary>
    public static IReadOnlyList<string> Looks { get; } = [Custom, WindowsSystem, WindowsLight, WindowsDark];

    /// <summary>The look that was applied last.</summary>
    public static string Current { get; private set; } = Default;

    /// <summary>
    /// True when the World of Skins look is applied and its dictionaries are the last ones of the application,
    /// so that they take precedence over the Fluent theme.
    /// </summary>
    public static bool IsCustomActive =>
        Current == Custom && _custom is not null && Application.Current is { } app
        && AreLast(app.Resources.MergedDictionaries, _custom);

    /// <summary>Returns the look as it is, or the default look for a missing or unknown one.</summary>
    public static string Normalize(string? look) => look is not null && Looks.Contains(look) ? look : Default;

    /// <summary>Applies a look to the application and to every open window.</summary>
    public static void Apply(string? look)
    {
        var app = Application.Current;
        if (app is null) return;
        look = Normalize(look);
        var merged = app.Resources.MergedDictionaries;
        // A window gives up its own frame before the theme changes. A change of the theme gives the window a new
        // template, and the frame must not be taken off between that change and the first layout of the template.
        if (look != Custom)
        {
            foreach (Window window in app.Windows) RemoveFrame(window);
        }
        if (look == Custom)
        {
            app.ThemeMode = ThemeMode.Dark;
            // The Fluent dictionary enters the list when the theme mode is set. The dictionaries of this look
            // replace its brushes and styles, so they have to come after it: take them out and add them at the end.
            var custom = _custom ??= LoadCustom();
            if (!AreLast(merged, custom))
            {
                foreach (var dictionary in custom) merged.Remove(dictionary);
                foreach (var dictionary in custom) merged.Add(dictionary);
            }
        }
        else
        {
            if (_custom is not null)
            {
                foreach (var dictionary in _custom) merged.Remove(dictionary);
            }
            app.ThemeMode = look switch
            {
                WindowsLight => ThemeMode.Light,
                WindowsDark => ThemeMode.Dark,
                _ => ThemeMode.System,
            };
        }
        Current = look;
        foreach (Window window in app.Windows) ApplyTo(window);
    }

    /// <summary>Gives a window the current look, now and once more when its native window exists.</summary>
    /// <param name="ownTitleBar">
    /// True for a window that holds a title bar in its content, shown while <see cref="AppFrameProperty"/> is set.
    /// In the World of Skins look the window then loses the title bar of the system.
    /// </param>
    public static void Attach(Window window, bool ownTitleBar = false)
    {
        if (ownTitleBar)
        {
            Framed.AddOrUpdate(window, WindowBackgroundKey);
            window.StateChanged += (_, _) => UpdateInset(window);
        }
        ApplyTo(window);
        window.SourceInitialized += (_, _) => ApplyTo(window);
    }

    private static ResourceDictionary[] LoadCustom()
    {
        string assembly = typeof(ThemeService).Assembly.GetName().Name ?? "WorldOfSkins";
        ResourceDictionary[] custom = [.. CustomSources.Select(source => new ResourceDictionary
        {
            Source = new Uri($"/{assembly};component/{source}", UriKind.Relative),
        })];
        // The font of this look replaces the entry of Themes/Styles.xaml, which names the font of Windows.
        custom[0][FontKey] = Bundled(BundledFont);
        return custom;
    }

    /// <summary>
    /// A family of the font files built into the app as resources of the folder Assets/Fonts, followed by the font
    /// of Windows for characters the files do not hold.
    /// </summary>
    private static FontFamily Bundled(string family) =>
        new(new Uri("pack://application:,,,/"), $"./Assets/Fonts/#{family}, Segoe UI");

    private static bool AreLast(IList<ResourceDictionary> merged, ResourceDictionary[] dictionaries)
    {
        int first = merged.Count - dictionaries.Length;
        if (first < 0) return false;
        for (int i = 0; i < dictionaries.Length; i++)
        {
            if (!ReferenceEquals(merged[first + i], dictionaries[i])) return false;
        }
        return true;
    }

    /// <summary>
    /// Sets the background, the text colour, the font, and the frame of a window for the current look. In the World
    /// of Skins look the background is a solid brush of the palette, which also covers the backdrop the Fluent theme
    /// draws on Windows 11, the text takes the font of the app, and a window with a title bar of its own drops the
    /// one of the system. In the Windows looks the font and the frame are the ones of the system.
    /// </summary>
    private static void ApplyTo(Window window)
    {
        bool custom = Current == Custom;
        bool frame = custom && Framed.TryGetValue(window, out _);
        if (custom)
        {
            window.SetResourceReference(Control.BackgroundProperty, WindowBackgroundKey);
            window.SetResourceReference(Control.ForegroundProperty, WindowTextKey);
            window.SetResourceReference(Control.FontFamilyProperty, FontKey);
            Painted.AddOrUpdate(window, WindowBackgroundKey);
        }
        else if (Painted.Remove(window))
        {
            window.ClearValue(Control.BackgroundProperty);
            window.ClearValue(Control.ForegroundProperty);
            window.ClearValue(Control.FontFamilyProperty);
        }

        if (frame && !GetAppFrame(window))
        {
            WindowChrome.SetWindowChrome(window, OwnFrame());
            SetAppFrame(window, true);
        }
        else if (!frame)
        {
            RemoveFrame(window);
        }

        // After the frame is set or taken off: the maximize button is reported to Windows with the own frame only.
        SnapLayouts.Refresh(window);
        IntPtr handle = new WindowInteropHelper(window).Handle;
        if (handle == IntPtr.Zero) return;
        uint caption = DwmDefaultColor, text = DwmDefaultColor, edge = DwmDefaultColor;
        if (custom && window.TryFindResource(WindowBackgroundKey) is SolidColorBrush background
            && window.TryFindResource(WindowTextKey) is SolidColorBrush foreground)
        {
            caption = ColorRef(background.Color);
            text = ColorRef(foreground.Color);
            if (window.TryFindResource(WindowEdgeKey) is SolidColorBrush stroke) edge = ColorRef(stroke.Color);
        }
        try
        {
            if (!GetAppFrame(window) && Unframed.Remove(window)) RestoreSystemFrame(window, handle);
            // Results are not checked: the colour attributes are not known before Windows 11, and the title bar
            // then keeps the system colours.
            if (custom)
            {
                uint dark = 1;
                _ = DwmSetWindowAttribute(handle, DwmUseImmersiveDarkMode, ref dark, sizeof(uint));
            }
            _ = DwmSetWindowAttribute(handle, DwmBorderColor, ref edge, sizeof(uint));
            _ = DwmSetWindowAttribute(handle, DwmCaptionColor, ref caption, sizeof(uint));
            _ = DwmSetWindowAttribute(handle, DwmTextColor, ref text, sizeof(uint));
        }
        catch (Exception ex) when (ex is DllNotFoundException or EntryPointNotFoundException)
        {
        }
        UpdateInset(window);
    }

    /// <summary>
    /// The outer edges of a window on the screen in device pixels: left, top, right, bottom. Null before the
    /// native window exists.
    /// </summary>
    internal static (int Left, int Top, int Right, int Bottom)? OuterBounds(Window window)
    {
        IntPtr handle = new WindowInteropHelper(window).Handle;
        return handle != IntPtr.Zero && GetWindowRect(handle, out var outer) ? (outer.Left, outer.Top, outer.Right, outer.Bottom) : null;
    }

    /// <summary>
    /// Sets <see cref="FrameInsetProperty"/> of a window to the part of it that lies outside the work area of its
    /// screen while it is maximized without a system title bar, and to zero otherwise. The strip that moves the
    /// window grows by the inset at the top, so the whole title bar still moves it.
    /// </summary>
    private static void UpdateInset(Window window)
    {
        var inset = default(Thickness);
        bool frame = GetAppFrame(window);
        IntPtr handle = new WindowInteropHelper(window).Handle;
        if (frame && window.WindowState == WindowState.Maximized && handle != IntPtr.Zero
            && GetWindowRect(handle, out var outer) && MonitorFromWindow(handle, 2) is var monitor && monitor != IntPtr.Zero)
        {
            var info = new MonitorInfo { Size = Marshal.SizeOf<MonitorInfo>() };
            if (GetMonitorInfo(monitor, ref info))
            {
                var dpi = VisualTreeHelper.GetDpi(window);
                // The frame of a window is a few pixels wide. A larger value means the window is not placed as a
                // maximized window yet, and nothing is kept free.
                double Side(int pixels, double scale) => pixels is > 0 and <= 64 ? pixels / scale : 0;
                inset = new Thickness(Side(info.Work.Left - outer.Left, dpi.DpiScaleX), Side(info.Work.Top - outer.Top, dpi.DpiScaleY),
                    Side(outer.Right - info.Work.Right, dpi.DpiScaleX), Side(outer.Bottom - info.Work.Bottom, dpi.DpiScaleY));
            }
        }
        if (GetFrameInset(window) != inset) SetFrameInset(window, inset);
        if (frame && WindowChrome.GetWindowChrome(window) is { IsFrozen: false } chrome)
        {
            double caption = TitleBarHeight - ResizeEdge + inset.Top;
            if (Math.Abs(chrome.CaptionHeight - caption) > 0.01) chrome.CaptionHeight = caption;
        }
    }

    /// <summary>
    /// Takes the frame of <see cref="OwnFrame"/> off a window that has it. The frame code of WPF reads the first
    /// visual child of the window, now and in work it has put off until the next layout: that work is done first,
    /// and a window without a visual child keeps its frame until it has one.
    /// </summary>
    private static void RemoveFrame(Window window)
    {
        if (!GetAppFrame(window)) return;
        window.ApplyTemplate();
        window.Dispatcher.Invoke(() => { }, DispatcherPriority.Loaded);
        if (VisualTreeHelper.GetChildrenCount(window) == 0)
        {
            window.Dispatcher.BeginInvoke(DispatcherPriority.Loaded, () => ApplyTo(window));
            return;
        }
        WindowChrome.SetWindowChrome(window, null);
        SetAppFrame(window, false);
        Unframed.AddOrUpdate(window, WindowBackgroundKey);
    }

    /// <summary>
    /// The frame of a window that draws its own title bar: the content covers the whole window, the top strip of
    /// <see cref="TitleBarHeight"/> moves the window and opens the system menu, and the edges size it. The system
    /// keeps the shadow and, on Windows 11, the rounded corners.
    /// </summary>
    private static WindowChrome OwnFrame() => new()
    {
        CaptionHeight = TitleBarHeight - ResizeEdge,
        ResizeBorderThickness = new Thickness(ResizeEdge),
        GlassFrameThickness = new Thickness(-1),
        CornerRadius = new CornerRadius(0),
        UseAeroCaptionButtons = false,
    };

    /// <summary>
    /// Brings back the title bar of the system after the frame of <see cref="OwnFrame"/> was taken off a window.
    /// The non-client area is worked out again. Where the Fluent theme shows a backdrop of the system through a
    /// see-through window, the backdrop is spread over the whole window again: taking the frame off limits it to
    /// the title bar and puts a plain colour behind the content.
    /// </summary>
    private static void RestoreSystemFrame(Window window, IntPtr handle)
    {
        const uint noSize = 0x0001, noMove = 0x0002, noZOrder = 0x0004, noActivate = 0x0010, frameChanged = 0x0020, noOwnerZOrder = 0x0200;
        _ = SetWindowPos(handle, IntPtr.Zero, 0, 0, 0, 0, noSize | noMove | noZOrder | noActivate | noOwnerZOrder | frameChanged);
        if (window.Background is not SolidColorBrush { Color.A: 0 }) return;
        if (HwndSource.FromHwnd(handle)?.CompositionTarget is { } target) target.BackgroundColor = Colors.Transparent;
        var whole = new Margins { Left = -1, Right = -1, Top = -1, Bottom = -1 };
        _ = DwmExtendFrameIntoClientArea(handle, ref whole);
    }

    /// <summary>A colour in the byte order of the Windows API: blue, green, red from the high byte down.</summary>
    private static uint ColorRef(Color color) => (uint)(color.R | color.G << 8 | color.B << 16);

    [StructLayout(LayoutKind.Sequential)]
    private struct Margins
    {
        public int Left, Right, Top, Bottom;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct NativeRect
    {
        public int Left, Top, Right, Bottom;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct MonitorInfo
    {
        public int Size;
        public NativeRect Monitor, Work;
        public uint Flags;
    }

    [DllImport("dwmapi.dll", PreserveSig = true)]
    private static extern int DwmSetWindowAttribute(IntPtr window, int attribute, ref uint value, int size);

    [DllImport("dwmapi.dll", PreserveSig = true)]
    private static extern int DwmExtendFrameIntoClientArea(IntPtr window, ref Margins margins);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetWindowRect(IntPtr window, out NativeRect rect);

    [DllImport("user32.dll")]
    private static extern IntPtr MonitorFromWindow(IntPtr window, uint flags);

    [DllImport("user32.dll", EntryPoint = "GetMonitorInfoW")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetMonitorInfo(IntPtr monitor, ref MonitorInfo info);

    [DllImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool SetWindowPos(IntPtr window, IntPtr after, int x, int y, int width, int height, uint flags);
}
