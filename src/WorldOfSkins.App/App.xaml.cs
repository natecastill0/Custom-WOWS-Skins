using System.IO;
using System.Numerics;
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

    /// <summary>
    /// Stand-in for a ship export: a hull box and a deckhouse box in a binary glTF file, with the long axis on Z,
    /// one material, and the given PNG as its base colour image. Port side, starboard side, deck, deckhouse, and
    /// underside each have their own area of the texture.
    /// </summary>
    private static byte[] SmokeModel(byte[] png, string imageName)
    {
        var positions = new List<float>();
        var normals = new List<float>();
        var uvs = new List<float>();
        var indices = new List<ushort>();

        void Quad(Vector3 a, Vector3 b, Vector3 c, Vector3 d, Vector3 normal, float u0, float v0, float u1, float v1)
        {
            // Corners run counter-clockwise seen from the side the normal points to.
            if (Vector3.Dot(Vector3.Cross(b - a, c - a), normal) < 0) (b, d) = (d, b);
            int first = positions.Count / 3;
            Vector3[] corners = [a, b, c, d];
            float[] cornerUvs = [u0, v1, u1, v1, u1, v0, u0, v0];
            for (int i = 0; i < 4; i++)
            {
                positions.AddRange([corners[i].X, corners[i].Y, corners[i].Z]);
                normals.AddRange([normal.X, normal.Y, normal.Z]);
            }
            uvs.AddRange(cornerUvs);
            foreach (int i in new[] { 0, 1, 2, 0, 2, 3 }) indices.Add((ushort)(first + i));
        }

        void Box(Vector3 min, Vector3 max, (float U0, float V0, float U1, float V1) port, (float U0, float V0, float U1, float V1) starboard,
            (float U0, float V0, float U1, float V1) top, (float U0, float V0, float U1, float V1) rest)
        {
            Quad(new(min.X, min.Y, min.Z), new(min.X, min.Y, max.Z), new(min.X, max.Y, max.Z), new(min.X, max.Y, min.Z), -Vector3.UnitX, port.U0, port.V0, port.U1, port.V1);
            Quad(new(max.X, min.Y, min.Z), new(max.X, min.Y, max.Z), new(max.X, max.Y, max.Z), new(max.X, max.Y, min.Z), Vector3.UnitX, starboard.U0, starboard.V0, starboard.U1, starboard.V1);
            Quad(new(min.X, max.Y, min.Z), new(min.X, max.Y, max.Z), new(max.X, max.Y, max.Z), new(max.X, max.Y, min.Z), Vector3.UnitY, top.U0, top.V0, top.U1, top.V1);
            Quad(new(min.X, min.Y, min.Z), new(min.X, min.Y, max.Z), new(max.X, min.Y, max.Z), new(max.X, min.Y, min.Z), -Vector3.UnitY, rest.U0, rest.V0, rest.U1, rest.V1);
            Quad(new(min.X, min.Y, min.Z), new(max.X, min.Y, min.Z), new(max.X, max.Y, min.Z), new(min.X, max.Y, min.Z), -Vector3.UnitZ, rest.U0, rest.V0, rest.U1, rest.V1);
            Quad(new(min.X, min.Y, max.Z), new(max.X, min.Y, max.Z), new(max.X, max.Y, max.Z), new(min.X, max.Y, max.Z), Vector3.UnitZ, rest.U0, rest.V0, rest.U1, rest.V1);
        }

        var underside = (0.02f, 0.82f, 0.98f, 0.98f);
        var house = (0.70f, 0.02f, 0.98f, 0.52f);
        Box(new(-1.2f, -0.5f, -9f), new(1.2f, 0.7f, 9f), (0.02f, 0.02f, 0.66f, 0.26f), (0.02f, 0.28f, 0.66f, 0.52f), (0.02f, 0.56f, 0.98f, 0.78f), underside);
        Box(new(-0.7f, 0.7f, -3f), new(0.7f, 1.7f, 2f), house, house, house, underside);

        using var bin = new MemoryStream();
        using (var writer = new BinaryWriter(bin, System.Text.Encoding.UTF8, leaveOpen: true))
        {
            foreach (float f in positions) writer.Write(f);
            foreach (float f in normals) writer.Write(f);
            foreach (float f in uvs) writer.Write(f);
            foreach (ushort i in indices) writer.Write(i);
            while (bin.Length % 4 != 0) writer.Write((byte)0);
            writer.Write(png);
        }
        int vertices = positions.Count / 3;
        int positionBytes = vertices * 12, uvBytes = vertices * 8, indexBytes = indices.Count * 2;
        int imageOffset = (positionBytes * 2 + uvBytes + indexBytes + 3) & ~3;
        string json = System.Text.Json.JsonSerializer.Serialize(new Dictionary<string, object>
        {
            ["asset"] = new { version = "2.0" },
            ["scene"] = 0,
            ["scenes"] = new[] { new { nodes = new[] { 0 } } },
            ["nodes"] = new[] { new { mesh = 0 } },
            ["meshes"] = new[] { new { primitives = new[] { new { attributes = new Dictionary<string, int> { ["POSITION"] = 0, ["NORMAL"] = 1, ["TEXCOORD_0"] = 2 }, indices = 3, material = 0 } } } },
            ["materials"] = new[] { new { name = "Hull", pbrMetallicRoughness = new { baseColorTexture = new { index = 0 }, metallicFactor = 0.0, roughnessFactor = 0.7 } } },
            ["textures"] = new[] { new { source = 0 } },
            ["images"] = new[] { new { name = imageName, bufferView = 4, mimeType = "image/png" } },
            ["buffers"] = new[] { new { byteLength = bin.Length } },
            ["bufferViews"] = new[]
            {
                new { buffer = 0, byteOffset = 0, byteLength = positionBytes },
                new { buffer = 0, byteOffset = positionBytes, byteLength = positionBytes },
                new { buffer = 0, byteOffset = positionBytes * 2, byteLength = uvBytes },
                new { buffer = 0, byteOffset = positionBytes * 2 + uvBytes, byteLength = indexBytes },
                new { buffer = 0, byteOffset = imageOffset, byteLength = png.Length },
            },
            ["accessors"] = new object[]
            {
                new { bufferView = 0, componentType = 5126, count = vertices, type = "VEC3", min = new[] { -1.2f, -0.5f, -9f }, max = new[] { 1.2f, 1.7f, 9f } },
                new { bufferView = 1, componentType = 5126, count = vertices, type = "VEC3" },
                new { bufferView = 2, componentType = 5126, count = vertices, type = "VEC2" },
                new { bufferView = 3, componentType = 5123, count = indices.Count, type = "SCALAR" },
            },
        });

        byte[] jsonBytes = System.Text.Encoding.UTF8.GetBytes(json);
        int jsonPadded = (jsonBytes.Length + 3) & ~3, binPadded = ((int)bin.Length + 3) & ~3;
        using var file = new MemoryStream();
        using (var writer = new BinaryWriter(file, System.Text.Encoding.UTF8, leaveOpen: true))
        {
            writer.Write(0x46546C67u); writer.Write(2u); writer.Write((uint)(12 + 8 + jsonPadded + 8 + binPadded));
            writer.Write((uint)jsonPadded); writer.Write(0x4E4F534Au); writer.Write(jsonBytes);
            for (int i = jsonBytes.Length; i < jsonPadded; i++) writer.Write((byte)' ');
            writer.Write((uint)binPadded); writer.Write(0x004E4942u); writer.Write(bin.ToArray());
            for (long i = bin.Length; i < binPadded; i++) writer.Write((byte)0);
        }
        return file.ToArray();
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

            // A model from the models folder: a generated ship export, picked by the name of the imported texture.
            // The stamp is centred on the port side and reaches over the starboard side's area of the texture.
            string models = Path.Combine(Path.GetDirectoryName(sheet)!, "Models");
            Directory.CreateDirectory(models);
            byte[] sheetPng = Png.Encode(SmokeSheet());
            File.WriteAllBytes(Path.Combine(models, "SmokeShip.glb"), SmokeModel(sheetPng, "SMK001_SmokeShip_1945"));
            string named = Path.Combine(Path.GetDirectoryName(sheet)!, "SMK001_SmokeShip_1945_a.png");
            File.WriteAllBytes(named, sheetPng);
            await main.Studio.SetModelsFolderAsync(models, remember: false);
            if (!await main.Studio.ImportTextureFileAsync(named) || !main.Studio.HasCustomModel
                || main.Studio.SelectedModelFile?.Name != "SmokeShip" || main.Studio.SkinTarget != "SMK001_SmokeShip_1945")
            {
                WriteSmokeResult(folder, "FAILED\nThe model from the models folder did not load with the texture. "
                    + $"Models {main.Studio.ModelFiles.Count}, selected {main.Studio.SelectedModelFile?.Name}, skin target {main.Studio.SkinTarget}.");
                Shutdown(1);
                return;
            }
            main.Studio.StampItems[^1].Size = 0.3;
            main.Studio.MoveActiveStamp(0.3, 0.2);
            main.Studio.StampsExpanded = false;
            main.Studio.SourceExpanded = true;
            await Task.Delay(4000);
            FindByName<ScrollViewer>(window, "OptionsScroll")?.ScrollToEnd();
            await Task.Delay(800);
            Capture(window, Path.Combine(folder, "Studio-model.png"));
            int islands = main.Studio.IslandCount;
            main.Studio.Show3D = false;
            await Task.Delay(1200);
            Capture(window, Path.Combine(folder, "Studio-clip.png"));
            if (islands != 5)
            {
                WriteSmokeResult(folder, $"FAILED\nThe generated model has 5 texture parts; {islands} were found.");
                Shutdown(1);
                return;
            }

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
            WriteSmokeResult(folder, "OK\n" + Controls.ShipViewport.Status + $"\nregions {regionCount}, painted {painted}\nmodels {main.Studio.ModelFiles.Count}, parts {islands}");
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
