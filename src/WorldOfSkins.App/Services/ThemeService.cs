using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media;

namespace WorldOfSkins.App;

/// <summary>
/// The looks of the app. World of Skins is the app's own dark theme: the WPF Fluent theme in dark mode, with the
/// dictionaries in <c>Themes/WosPalette.xaml</c> and <c>Themes/WosControls.xaml</c> merged after it. The Windows
/// looks are the Fluent theme alone.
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

    // Window attributes of the Desktop Window Manager. The two colours need Windows 11.
    private const int DwmUseImmersiveDarkMode = 20;
    private const int DwmCaptionColor = 35;
    private const int DwmTextColor = 36;
    private const uint DwmDefaultColor = 0xFFFFFFFF;

    private static readonly string[] CustomSources = ["Themes/WosPalette.xaml", "Themes/WosControls.xaml"];

    /// <summary>Windows whose background and text colour were set by this class.</summary>
    private static readonly ConditionalWeakTable<Window, object> Painted = new();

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
    public static void Attach(Window window)
    {
        ApplyTo(window);
        window.SourceInitialized += (_, _) => ApplyTo(window);
    }

    private static ResourceDictionary[] LoadCustom()
    {
        string assembly = typeof(ThemeService).Assembly.GetName().Name ?? "WorldOfSkins";
        return [.. CustomSources.Select(source => new ResourceDictionary
        {
            Source = new Uri($"/{assembly};component/{source}", UriKind.Relative),
        })];
    }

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
    /// Sets the background, the text colour, and the title bar of a window for the current look. The window frame
    /// stays the one of the system. In the World of Skins look the background is a solid brush of the palette,
    /// which also covers the backdrop the Fluent theme draws on Windows 11.
    /// </summary>
    private static void ApplyTo(Window window)
    {
        bool custom = Current == Custom;
        if (custom)
        {
            window.SetResourceReference(Control.BackgroundProperty, WindowBackgroundKey);
            window.SetResourceReference(Control.ForegroundProperty, WindowTextKey);
            Painted.AddOrUpdate(window, WindowBackgroundKey);
        }
        else if (Painted.Remove(window))
        {
            window.ClearValue(Control.BackgroundProperty);
            window.ClearValue(Control.ForegroundProperty);
        }

        IntPtr handle = new WindowInteropHelper(window).Handle;
        if (handle == IntPtr.Zero) return;
        uint caption = DwmDefaultColor, text = DwmDefaultColor;
        if (custom && window.TryFindResource(WindowBackgroundKey) is SolidColorBrush background
            && window.TryFindResource(WindowTextKey) is SolidColorBrush foreground)
        {
            caption = ColorRef(background.Color);
            text = ColorRef(foreground.Color);
        }
        try
        {
            // Results are not checked: the colour attributes are not known before Windows 11, and the title bar
            // then keeps the system colours.
            if (custom)
            {
                uint dark = 1;
                _ = DwmSetWindowAttribute(handle, DwmUseImmersiveDarkMode, ref dark, sizeof(uint));
            }
            _ = DwmSetWindowAttribute(handle, DwmCaptionColor, ref caption, sizeof(uint));
            _ = DwmSetWindowAttribute(handle, DwmTextColor, ref text, sizeof(uint));
        }
        catch (Exception ex) when (ex is DllNotFoundException or EntryPointNotFoundException)
        {
        }
    }

    /// <summary>A colour in the byte order of the Windows API: blue, green, red from the high byte down.</summary>
    private static uint ColorRef(Color color) => (uint)(color.R | color.G << 8 | color.B << 16);

    [DllImport("dwmapi.dll", PreserveSig = true)]
    private static extern int DwmSetWindowAttribute(IntPtr window, int attribute, ref uint value, int size);
}
