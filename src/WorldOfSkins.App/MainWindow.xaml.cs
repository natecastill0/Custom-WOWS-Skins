using System.IO;
using System.Reflection;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using WorldOfSkins.App.ViewModels;

namespace WorldOfSkins.App;

public partial class MainWindow : Window
{
    public MainWindow()
    {
        InitializeComponent();
        TitleVersion.Text = SettingsViewModel.ReadVersion(Assembly.GetExecutingAssembly());
        TitleIcon.Source = IconFrame(TitleIcon.Width);
        SnapLayouts.Attach(this, MaximizeButton);
        ThemeService.Attach(this, ownTitleBar: true);
    }

    /// <summary>
    /// The picture of the app icon that is nearest in size to a width on this screen. An icon file holds several
    /// sizes; the first one is not the sharpest at the size of a title bar.
    /// </summary>
    private ImageSource? IconFrame(double width)
    {
        try
        {
            var decoder = BitmapDecoder.Create(new Uri("pack://application:,,,/Assets/app.ico"),
                BitmapCreateOptions.None, BitmapCacheOption.OnLoad);
            double wanted = width * VisualTreeHelper.GetDpi(this).DpiScaleX;
            return decoder.Frames.Where(frame => frame.PixelWidth >= wanted).OrderBy(frame => frame.PixelWidth).FirstOrDefault()
                ?? decoder.Frames.OrderByDescending(frame => frame.PixelWidth).FirstOrDefault();
        }
        catch (Exception ex) when (ex is IOException or NotSupportedException or ArgumentException)
        {
            return Icon;
        }
    }

    private void OnMinimize(object sender, RoutedEventArgs e) => SystemCommands.MinimizeWindow(this);

    private void OnMaximizeOrRestore(object sender, RoutedEventArgs e)
    {
        if (WindowState == WindowState.Maximized) SystemCommands.RestoreWindow(this);
        else SystemCommands.MaximizeWindow(this);
    }

    private void OnClose(object sender, RoutedEventArgs e) => SystemCommands.CloseWindow(this);
}
