using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using WorldOfSkins.App.ViewModels;
using WorldOfSkins.Core;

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
    /// <summary>Stand-in for a hull texture: grey paint with panel lines and a white marking, a dark deck, a red band.</summary>
    private static PixelBuffer SmokeSheet()
    {
        const int size = 512;
        var sheet = new PixelBuffer(size, size);
        for (int y = 0; y < size; y++)
        {
            for (int x = 0; x < size; x++)
            {
                (byte r, byte g, byte b) = y < 280 ? ((byte)115, (byte)137, (byte)148)
                    : y < 410 ? ((byte)61, (byte)64, (byte)64)
                    : ((byte)124, (byte)43, (byte)39);
                if (y < 280 && (x % 64 == 0 || y % 40 == 0)) (r, g, b) = ((byte)(r * 0.7), (byte)(g * 0.7), (byte)(b * 0.7));
                if (x is > 360 and < 470 && y is > 60 and < 120) (r, g, b) = (232, 232, 228);
                int o = (y * size + x) * 4;
                sheet.Data[o] = b; sheet.Data[o + 1] = g; sheet.Data[o + 2] = r; sheet.Data[o + 3] = 255;
            }
        }
        return sheet;
    }

    /// <summary>Stand-in for a stamp image: a red disc with a dark bar on a white background.</summary>
    private static PixelBuffer SmokeEmblem()
    {
        const int size = 200;
        var emblem = new PixelBuffer(size, size);
        for (int y = 0; y < size; y++)
        {
            for (int x = 0; x < size; x++)
            {
                double dx = x - 99.5, dy = y - 99.5;
                bool disc = dx * dx + dy * dy < 80 * 80, bar = disc && Math.Abs(dy) < 14;
                (byte r, byte g, byte b) = bar ? ((byte)24, (byte)28, (byte)36) : disc ? ((byte)200, (byte)36, (byte)40) : ((byte)255, (byte)255, (byte)255);
                int o = (y * size + x) * 4;
                emblem.Data[o] = b; emblem.Data[o + 1] = g; emblem.Data[o + 2] = r; emblem.Data[o + 3] = 255;
            }
        }
        return emblem;
    }

    private static T? FindByName<T>(DependencyObject root, string name) where T : FrameworkElement
    {
        int count = VisualTreeHelper.GetChildrenCount(root);
        for (int i = 0; i < count; i++)
        {
            var child = VisualTreeHelper.GetChild(root, i);
            if (child is T element && element.Name == name) return element;
            if (FindByName<T>(child, name) is { } found) return found;
        }
        return null;
    }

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

            // Source texture import with colour regions, on a generated sheet.
            string sheet = Path.Combine(Path.GetTempPath(), "WorldOfSkins-smoke", "hull_sheet.png");
            Directory.CreateDirectory(Path.GetDirectoryName(sheet)!);
            File.WriteAllBytes(sheet, Png.Encode(SmokeSheet()));
            if (!await main.Studio.ImportTextureFileAsync(sheet))
            {
                WriteSmokeResult(folder, "FAILED\nThe generated source texture did not load.");
                Shutdown(1);
                return;
            }
            await Task.Delay(2500);
            FindByName<ScrollViewer>(window, "OptionsScroll")?.ScrollToEnd();
            await Task.Delay(800);
            Capture(window, Path.Combine(folder, "Studio-regions.png"));
            int regionCount = main.Studio.RegionItems.Count, painted = main.Studio.RegionItems.Count(r => r.Paint);

            // A stamp with a white background, and a colour grade, on the same sheet.
            string emblem = Path.Combine(Path.GetDirectoryName(sheet)!, "emblem.png");
            File.WriteAllBytes(emblem, Png.Encode(SmokeEmblem()));
            if (!await main.Studio.AddStampFileAsync(emblem))
            {
                WriteSmokeResult(folder, "FAILED\nThe generated stamp image did not load.");
                Shutdown(1);
                return;
            }
            main.Studio.MoveActiveStamp(0.3, 0.3);
            main.Studio.Recipe.Saturation = 1.3;
            main.Studio.Recipe.Gamma = 0.8;
            main.Studio.SourceExpanded = false;
            await Task.Delay(2500);
            FindByName<Expander>(window, "StampsSection")?.BringIntoView();
            await Task.Delay(800);
            Capture(window, Path.Combine(folder, "Studio-stamps.png"));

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
            WriteSmokeResult(folder, "OK\n" + Controls.ShipViewport.Status + $"\nregions {regionCount}, painted {painted}");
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
