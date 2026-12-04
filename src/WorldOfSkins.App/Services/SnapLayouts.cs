using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Interop;

namespace WorldOfSkins.App;

/// <summary>
/// Tells Windows where the maximize button of a title bar drawn by the app is. Windows 11 opens the snap layouts
/// menu while the pointer rests on the place a window reports as its maximize button. That place is then outside
/// the client area and the button gets no pointer events of WPF, so its hover and pressed states and its click
/// come from the window messages handled here.
/// </summary>
public static class SnapLayouts
{
    /// <summary>The hit-test value of the maximize button of a window (<c>HTMAXBUTTON</c>).</summary>
    public const int HitMaximize = 9;

    internal const int HitTestMessage = 0x0084, PointerMoveMessage = 0x00A0, ButtonDownMessage = 0x00A1, ButtonUpMessage = 0x00A2,
        DoubleClickMessage = 0x00A3, PointerLeaveMessage = 0x02A2;

    /// <summary>True on a title bar button while the pointer is over it and it is reported as the maximize button.</summary>
    public static readonly DependencyProperty HoverProperty = DependencyProperty.RegisterAttached(
        "Hover", typeof(bool), typeof(SnapLayouts), new PropertyMetadata(false));

    public static bool GetHover(DependencyObject element) => (bool)element.GetValue(HoverProperty);
    public static void SetHover(DependencyObject element, bool value) => element.SetValue(HoverProperty, value);

    /// <summary>True on a title bar button while it is held down and reported as the maximize button.</summary>
    public static readonly DependencyProperty PressedProperty = DependencyProperty.RegisterAttached(
        "Pressed", typeof(bool), typeof(SnapLayouts), new PropertyMetadata(false));

    public static bool GetPressed(DependencyObject element) => (bool)element.GetValue(PressedProperty);
    public static void SetPressed(DependencyObject element, bool value) => element.SetValue(PressedProperty, value);

    /// <summary>
    /// True when the maximize button is reported to Windows. Windows 10 has no snap layouts menu, and there the
    /// button keeps the pointer events of WPF and its tooltip. The smoke test turns it on for every version.
    /// </summary>
    internal static bool Enabled { get; set; } = OperatingSystem.IsWindowsVersionAtLeast(10, 0, 22000);

    private static readonly ConditionalWeakTable<Window, State> States = new();

    /// <summary>
    /// Names the maximize button of a window. It is reported to Windows while the window draws its own title bar.
    /// The tooltip of the button does not open then: the button gets no pointer events of WPF.
    /// </summary>
    public static void Attach(Window window, ButtonBase maximize)
    {
        var state = new State(window, maximize);
        States.AddOrUpdate(window, state);
        window.Deactivated += (_, _) => state.Show(hover: false, pressed: false);
        Refresh(window);
    }

    /// <summary>True while the messages of the window are read for its maximize button.</summary>
    public static bool IsActive(Window window) => States.TryGetValue(window, out var state) && state.Source is not null;

    /// <summary>
    /// Starts or stops reading the messages of a window, after its frame changed or its native window was made.
    /// The reader is put in again each time, behind the one of the window frame: the reader put in last sees a
    /// message first, and the one of the frame answers the hit test for every button of the title bar.
    /// </summary>
    internal static void Refresh(Window window)
    {
        if (!States.TryGetValue(window, out var state)) return;
        state.Source?.RemoveHook(state.Hook);
        state.Source = null;
        state.Show(hover: false, pressed: false);
        IntPtr handle = new WindowInteropHelper(window).Handle;
        if (!Enabled || handle == IntPtr.Zero || !ThemeService.GetAppFrame(window)
            || HwndSource.FromHwnd(handle) is not { IsDisposed: false } source) return;
        source.AddHook(state.Hook);
        state.Source = source;
    }

    private sealed class State
    {
        private readonly Window _window;
        private readonly ButtonBase _button;

        public State(Window window, ButtonBase button)
        {
            _window = window;
            _button = button;
            Hook = Filter;
        }

        public HwndSourceHook Hook { get; }
        public HwndSource? Source { get; set; }

        public void Show(bool hover, bool pressed)
        {
            if (GetHover(_button) != hover) SetHover(_button, hover);
            if (GetPressed(_button) != pressed) SetPressed(_button, pressed);
        }

        private IntPtr Filter(IntPtr window, int message, IntPtr wParam, IntPtr lParam, ref bool handled)
        {
            bool onButton = (int)wParam.ToInt64() == HitMaximize;
            switch (message)
            {
                case HitTestMessage:
                    if (Over(lParam))
                    {
                        handled = true;
                        return HitMaximize;
                    }
                    Show(hover: false, pressed: false);
                    break;
                case PointerMoveMessage:
                    if (onButton)
                    {
                        Show(hover: true, pressed: GetPressed(_button));
                        // Asks for the message that says the pointer left the frame of the window.
                        var track = new TrackMouse { Size = Marshal.SizeOf<TrackMouse>(), Flags = 0x00000002 | 0x00000010, Window = window };
                        _ = TrackMouseEvent(ref track);
                    }
                    else
                    {
                        Show(hover: false, pressed: false);
                    }
                    break;
                case PointerLeaveMessage:
                    Show(hover: false, pressed: false);
                    break;
                case ButtonDownMessage or DoubleClickMessage when onButton:
                    // Not passed on: Windows would draw a button of its own and wait for the release itself.
                    Show(hover: true, pressed: true);
                    handled = true;
                    break;
                case ButtonUpMessage when onButton:
                    bool click = GetPressed(_button);
                    Show(hover: true, pressed: false);
                    handled = true;
                    if (click) _button.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
                    break;
            }
            return IntPtr.Zero;
        }

        /// <summary>True when a point of the screen, packed as a message holds it, lies on the button.</summary>
        private bool Over(IntPtr point)
        {
            if (!_button.IsVisible || _window.ResizeMode is ResizeMode.NoResize or ResizeMode.CanMinimize
                || PresentationSource.FromVisual(_button) is null) return false;
            long packed = point.ToInt64();
            int x = (short)(packed & 0xFFFF), y = (short)(packed >> 16 & 0xFFFF);
            var corner = _button.PointToScreen(new Point(0, 0));
            var far = _button.PointToScreen(new Point(_button.ActualWidth, _button.ActualHeight));
            return x >= corner.X && x < far.X && y >= corner.Y && y < far.Y;
        }
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct TrackMouse
    {
        public int Size;
        public uint Flags;
        public IntPtr Window;
        public uint HoverTime;
    }

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool TrackMouseEvent(ref TrackMouse track);
}
