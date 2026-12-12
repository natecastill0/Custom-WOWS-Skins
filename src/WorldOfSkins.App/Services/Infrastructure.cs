using System.Globalization;
using System.IO;
using System.Text.Json;
using System.Windows;
using System.Windows.Data;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using WorldOfSkins.Core;

namespace WorldOfSkins.App;

public sealed class RelayCommand(Action<object?> execute, Func<object?, bool>? canExecute = null) : ICommand
{
    public RelayCommand(Action execute, Func<bool>? canExecute = null)
        : this(_ => execute(), canExecute is null ? null : _ => canExecute()) { }

    public event EventHandler? CanExecuteChanged
    {
        add => CommandManager.RequerySuggested += value;
        remove => CommandManager.RequerySuggested -= value;
    }

    public bool CanExecute(object? parameter) => canExecute?.Invoke(parameter) ?? true;

    public void Execute(object? parameter) => execute(parameter);
}

public static class AppPaths
{
    public static string DataFolder { get; } =
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "WorldOfSkins");

    public static string LibraryFolder { get; } =
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments), "World of Skins");

    /// <summary>Folder for ship models (.glb) until another one is chosen.</summary>
    public static string ModelsFolder => Path.Combine(LibraryFolder, "Models");

    public static string SettingsFile => Path.Combine(DataFolder, "settings.json");
    public static string ManifestFile => Path.Combine(DataFolder, "installed.json");
    public static string LogFile => Path.Combine(DataFolder, "error.log");

    private static string Version =>
        ViewModels.SettingsViewModel.ReadVersion(System.Reflection.Assembly.GetExecutingAssembly());

    public static void Log(Exception ex)
    {
        try
        {
            Directory.CreateDirectory(DataFolder);
            File.AppendAllText(LogFile, $"[{DateTime.Now:u}] {Version} {ex}\n\n");
        }
        catch (IOException) { }
        catch (UnauthorizedAccessException) { }
    }
}

public enum ExportFormat { Bc1, Bc3, Bgra8, Png }

public sealed class AppSettings
{
    /// <summary>
    /// Look of the app, one of <see cref="ThemeService.Looks"/>. Settings files written before the app had a look
    /// of its own hold a <c>Theme</c> value instead. It is not read, so those files start with the default look.
    /// </summary>
    public string Look { get; set; } = ThemeService.Default;

    /// <summary>True to show the explanations under the headings of the Studio. False for shorter panels.</summary>
    public bool StudioHelp { get; set; } = true;

    public string? GamePath { get; set; }
    public ExportFormat ExportFormat { get; set; } = ExportFormat.Bc3;
    public int ExportSize { get; set; } = 2048;
    public bool ExportSquare { get; set; }
    public bool ExportMipmaps { get; set; } = true;
    public bool InstallMipSet { get; set; } = true;

    /// <summary>Folder that holds ship models (.glb). Null for the default folder.</summary>
    public string? ModelsFolder { get; set; }

    /// <summary>The ship mod folder last opened on the Models page.</summary>
    public string? ModFolder { get; set; }

    /// <summary>The folder the ship model files of the game were last extracted to.</summary>
    public string? GeometryFolder { get; set; }

    /// <summary>True to show the 3D preview on the Models page.</summary>
    public bool ModelsPreview { get; set; } = true;

    /// <summary>True to show the ship at sea in the 3D preview. False to show it in open space.</summary>
    public bool PreviewWater { get; set; }

    /// <summary>True to draw the shadow of the ship and a grid below it in the preview without the sea.</summary>
    public bool PreviewFloor { get; set; } = true;

    /// <summary>Direction of the light in the 3D preview, in degrees around the ship.</summary>
    public double PreviewLight { get; set; }

    /// <summary>
    /// Meshes hidden in the mesh list, per model file: the full path in upper case, and the keys of its hidden
    /// meshes. A model without an entry shows every mesh except its armour model.
    /// </summary>
    public Dictionary<string, string[]> HiddenMeshes { get; set; } = [];

    public static AppSettings Load()
    {
        try
        {
            if (File.Exists(AppPaths.SettingsFile))
                return JsonSerializer.Deserialize<AppSettings>(File.ReadAllText(AppPaths.SettingsFile)) ?? new AppSettings();
        }
        catch (JsonException) { }
        catch (IOException) { }
        return new AppSettings();
    }

    public void Save()
    {
        try
        {
            Directory.CreateDirectory(AppPaths.DataFolder);
            File.WriteAllText(AppPaths.SettingsFile, JsonSerializer.Serialize(this, new JsonSerializerOptions { WriteIndented = true }));
        }
        catch (IOException ex) { AppPaths.Log(ex); }
        catch (UnauthorizedAccessException ex) { AppPaths.Log(ex); }
    }
}

public static class ImageIO
{
    public const long MaxFileBytes = 512L * 1024 * 1024;

    /// <summary>Loads a DDS file through the core decoder and other formats through WIC.</summary>
    public static PixelBuffer Load(string path, out DdsFormat? ddsFormat)
    {
        ddsFormat = null;
        var info = new FileInfo(path);
        if (info.Length > MaxFileBytes) throw new InvalidDataException("The texture file is larger than 512 MB.");
        string ext = Path.GetExtension(path).ToLowerInvariant();
        if (ext is ".dds" or ".dd0" or ".dd1" or ".dd2")
        {
            byte[] bytes = File.ReadAllBytes(path);
            var image = Dds.Decode(bytes);
            ddsFormat = Dds.TryGetFormat(bytes, out var f) ? f : null;
            return image;
        }

        var decoder = BitmapDecoder.Create(new Uri(path), BitmapCreateOptions.PreservePixelFormat, BitmapCacheOption.OnLoad);
        var converted = new FormatConvertedBitmap(decoder.Frames[0], PixelFormats.Bgra32, null, 0);
        var buffer = new PixelBuffer(converted.PixelWidth, converted.PixelHeight);
        converted.CopyPixels(buffer.Data, buffer.Stride, 0);
        return buffer;
    }

    /// <summary>
    /// Decodes an image embedded in a model file. Images are reduced to 2048 pixels on the longer side
    /// to bound memory use. Returns null when the format is not readable.
    /// </summary>
    public static PixelBuffer? DecodeModelImage(byte[] bytes)
    {
        const int maxSide = 2048;
        try
        {
            PixelBuffer image;
            if (bytes.Length > 4 && bytes[0] == 'D' && bytes[1] == 'D' && bytes[2] == 'S' && bytes[3] == ' ')
            {
                image = Dds.Decode(bytes);
            }
            else
            {
                using var stream = new MemoryStream(bytes);
                var decoder = BitmapDecoder.Create(stream, BitmapCreateOptions.PreservePixelFormat, BitmapCacheOption.OnLoad);
                var converted = new FormatConvertedBitmap(decoder.Frames[0], PixelFormats.Bgra32, null, 0);
                image = new PixelBuffer(converted.PixelWidth, converted.PixelHeight);
                converted.CopyPixels(image.Data, image.Stride, 0);
            }
            int longest = Math.Max(image.Width, image.Height);
            return longest <= maxSide
                ? image
                : image.Resize(Math.Max(1, image.Width * maxSide / longest), Math.Max(1, image.Height * maxSide / longest));
        }
        catch (Exception ex) when (ex is NotSupportedException or InvalidDataException or IOException or ArgumentException
                                       or System.Runtime.InteropServices.COMException or InvalidOperationException)
        {
            return null;
        }
    }

    public static BitmapSource ToBitmap(PixelBuffer image)
    {
        var bitmap = BitmapSource.Create(image.Width, image.Height, 96, 96, PixelFormats.Bgra32, null, image.Data, image.Stride);
        bitmap.Freeze();
        return bitmap;
    }

    public static BitmapSource? LoadThumbnail(string path)
    {
        try
        {
            if (!File.Exists(path)) return null;
            var bitmap = new BitmapImage();
            bitmap.BeginInit();
            bitmap.CacheOption = BitmapCacheOption.OnLoad;
            bitmap.CreateOptions = BitmapCreateOptions.IgnoreImageCache;
            bitmap.UriSource = new Uri(path);
            bitmap.EndInit();
            bitmap.Freeze();
            return bitmap;
        }
        catch (Exception ex) when (ex is IOException or NotSupportedException or FileFormatException)
        {
            return null;
        }
    }
}

public sealed class RgbToBrushConverter : IValueConverter
{
    public object Convert(object value, Type targetType, object parameter, CultureInfo culture)
    {
        var c = value is Rgb rgb ? rgb : default;
        var brush = new SolidColorBrush(Color.FromRgb(c.R, c.G, c.B));
        brush.Freeze();
        return brush;
    }

    public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture) => Binding.DoNothing;
}

public sealed class RgbToColorConverter : IValueConverter
{
    public object Convert(object value, Type targetType, object parameter, CultureInfo culture)
    {
        var c = value is Rgb rgb ? rgb : default;
        return Color.FromRgb(c.R, c.G, c.B);
    }

    public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture) =>
        value is Color c ? new Rgb(c.R, c.G, c.B) : Binding.DoNothing;
}

/// <summary>True when the bound value equals the converter parameter. Used for radio groups.</summary>
public sealed class EqualsConverter : IValueConverter
{
    public object Convert(object value, Type targetType, object parameter, CultureInfo culture)
    {
        bool equal = string.Equals(value?.ToString(), parameter?.ToString(), StringComparison.Ordinal);
        if (targetType == typeof(Visibility)) return equal ? Visibility.Visible : Visibility.Collapsed;
        return equal;
    }

    public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture)
    {
        if (value is not true || parameter is null) return Binding.DoNothing;
        if (targetType.IsEnum) return Enum.Parse(targetType, parameter.ToString()!);
        return System.Convert.ChangeType(parameter, targetType, CultureInfo.InvariantCulture);
    }
}

/// <summary>Maps true to Visible. Pass "invert" as the parameter to reverse.</summary>
public sealed class BoolToVisibilityConverter : IValueConverter
{
    public object Convert(object value, Type targetType, object parameter, CultureInfo culture)
    {
        bool flag = value switch { bool b => b, null => false, string s => s.Length > 0, int i => i > 0, _ => true };
        if (parameter is "invert") flag = !flag;
        return flag ? Visibility.Visible : Visibility.Collapsed;
    }

    public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture) => Binding.DoNothing;
}

/// <summary>True when the bound number is at least the parameter.</summary>
public sealed class AtLeastConverter : IValueConverter
{
    public object Convert(object value, Type targetType, object parameter, CultureInfo culture) =>
        System.Convert.ToDouble(value, CultureInfo.InvariantCulture) >=
        System.Convert.ToDouble(parameter, CultureInfo.InvariantCulture);

    public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture) => Binding.DoNothing;
}
