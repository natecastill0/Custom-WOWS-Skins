using System.IO;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using WorldOfSkins.App.ViewModels;

namespace WorldOfSkins.App;

public partial class App : Application
{
    private const string SmokeTestSwitch = "--smoke-test";

    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);
        int smoke = Array.IndexOf(e.Args, SmokeTestSwitch);
        string? smokeFolder = smoke >= 0 ? (smoke + 1 < e.Args.Length ? e.Args[smoke + 1] : "smoke-test") : null;
        if (smokeFolder is null) DispatcherUnhandledException += OnUnhandledException;

        try
        {
            if (smokeFolder is not null) Controls.ShipViewport.FixedQuality = true;
            var settings = AppSettings.Load();
            SettingsViewModel.ApplyTheme(smokeFolder is null ? settings.Theme : "Dark");
            var main = new MainViewModel(settings);
            var window = new MainWindow { DataContext = main };
            MainWindow = window;
            window.Show();
            if (smokeFolder is not null) RunSmokeTest(window, main, smokeFolder);
        }
        catch (Exception ex)
        {
            AppPaths.Log(ex);
            if (smokeFolder is not null)
            {
                WriteSmokeResult(smokeFolder, "FAILED\n" + ex);
                Shutdown(1);
                return;
            }
            MessageBox.Show($"World of Skins could not start.\n\n{ex.Message}\n\nDetails were written to:\n{AppPaths.LogFile}",
                "World of Skins", MessageBoxButton.OK, MessageBoxImage.Error);
            Shutdown(1);
        }
    }

    private void OnUnhandledException(object sender, DispatcherUnhandledExceptionEventArgs e)
    {
        AppPaths.Log(e.Exception);
        if (MainWindow?.DataContext is MainViewModel main)
        {
            main.Notify(NoticeKind.Error, "Something went wrong", e.Exception.Message);
            e.Handled = true;
        }
    }

    /// <summary>
    /// Opens every page, saves a screenshot of each, and exits with code 0 on success.
    /// Started with <c>--smoke-test &lt;folder&gt;</c>. Used by the build pipeline.
    /// </summary>
    private async void RunSmokeTest(Window window, MainViewModel main, string folder)
    {
        DispatcherUnhandledException += (_, e) =>
        {
            WriteSmokeResult(folder, "FAILED\n" + e.Exception);
            e.Handled = true;
            Shutdown(1);
        };
        try
        {
            Directory.CreateDirectory(folder);
            await Task.Delay(9000);
            foreach (var page in Enum.GetValues<AppPage>())
            {
                main.Page = page;
                await Task.Delay(900);
                Capture(window, Path.Combine(folder, $"{page}.png"));
            }
            main.Page = AppPage.Studio;
            main.Studio.Show3D = false;
            await Task.Delay(600);
            Capture(window, Path.Combine(folder, "Studio-texture.png"));
            SettingsViewModel.ApplyTheme("Light");
            main.Studio.Show3D = true;
            await Task.Delay(2500);
            Capture(window, Path.Combine(folder, "Studio-light.png"));
            if (Controls.ShipViewport.LastError is { } error)
            {
                WriteSmokeResult(folder, "FAILED\n3D preview: " + error);
                Shutdown(1);
                return;
            }
            if (Controls.ShipViewport.Status is null)
            {
                WriteSmokeResult(folder, "FAILED\n3D preview did not render a frame.");
                Shutdown(1);
                return;
            }
            WriteSmokeResult(folder, "OK\n" + Controls.ShipViewport.Status);
            Shutdown(0);
        }
        catch (Exception ex)
        {
            WriteSmokeResult(folder, "FAILED\n" + ex);
            Shutdown(1);
        }
    }

    private static void Capture(Window window, string file)
    {
        if (window.Content is not FrameworkElement root) return;
        var dpi = VisualTreeHelper.GetDpi(root);
        var bitmap = new RenderTargetBitmap((int)Math.Ceiling(root.ActualWidth * dpi.DpiScaleX),
            (int)Math.Ceiling(root.ActualHeight * dpi.DpiScaleY), dpi.PixelsPerInchX, dpi.PixelsPerInchY, PixelFormats.Pbgra32);
        var visual = new DrawingVisual();
        using (var context = visual.RenderOpen())
        {
            // The window backdrop is drawn by the system, so paint a stand-in behind the content.
            context.DrawRectangle(new SolidColorBrush(Color.FromRgb(0x20, 0x20, 0x20)), null, new Rect(0, 0, root.ActualWidth, root.ActualHeight));
            context.DrawRectangle(new VisualBrush(root), null, new Rect(0, 0, root.ActualWidth, root.ActualHeight));
        }
        bitmap.Render(visual);
        var encoder = new PngBitmapEncoder();
        encoder.Frames.Add(BitmapFrame.Create(bitmap));
        using var stream = File.Create(file);
        encoder.Save(stream);
    }

    private static void WriteSmokeResult(string folder, string text)
    {
        try
        {
            Directory.CreateDirectory(folder);
            File.WriteAllText(Path.Combine(folder, "result.txt"), text);
        }
        catch (IOException) { }
        catch (UnauthorizedAccessException) { }
    }
}
