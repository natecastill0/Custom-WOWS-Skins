using System.Collections.ObjectModel;
using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Input;
using Microsoft.Win32;
using WorldOfSkins.Core;

namespace WorldOfSkins.App.ViewModels;

public sealed class GameViewModel : ObservableObject
{
    private readonly MainViewModel _main;
    private readonly ModInstaller _installer = new(AppPaths.ManifestFile);
    private GameInstall? _install;

    public GameViewModel(MainViewModel main)
    {
        _main = main;
        DetectCommand = new RelayCommand(() => Detect(announce: true));
        BrowseCommand = new RelayCommand(Browse);
        OpenModsCommand = new RelayCommand(OpenMods, () => IsFound);
        LaunchCommand = new RelayCommand(Launch, () => IsFound);
        RemoveCommand = new RelayCommand(p => Remove(p as InstalledSkin));
        ExtractCommand = new RelayCommand(async () => await ChooseAndExtractAsync(), () => IsFound && !IsExtracting);
        CancelExtractCommand = new RelayCommand(() => _extractStop?.Cancel(), () => IsExtracting);
        OpenExtractFolderCommand = new RelayCommand(OpenExtractFolder, () => HasExtractFolder);
        Detect(announce: false);
        RefreshInstalled();
    }

    public ICommand DetectCommand { get; }
    public ICommand BrowseCommand { get; }
    public ICommand OpenModsCommand { get; }
    public ICommand LaunchCommand { get; }
    public ICommand RemoveCommand { get; }
    public ICommand ExtractCommand { get; }
    public ICommand CancelExtractCommand { get; }
    public ICommand OpenExtractFolderCommand { get; }
    public ObservableCollection<InstalledSkin> Installed { get; } = [];
    public ModInstaller Installer => _installer;

    public GameInstall? Install
    {
        get => _install;
        private set
        {
            _install = value;
            foreach (string name in new[] { nameof(Install), nameof(IsFound), nameof(StatusTitle), nameof(StatusLine),
                         nameof(RootText), nameof(BuildText), nameof(ModsText), nameof(SourceText) }) Raise(name);
            CommandManager.InvalidateRequerySuggested();
        }
    }

    public bool IsFound => _install is not null;
    public bool HasInstalled => Installed.Count > 0;
    public string StatusTitle => IsFound ? "World of Warships found" : "World of Warships not found";
    public string StatusLine => IsFound ? $"Build {_install!.Build} · {_install.Root}" : "Game not found. Set the folder on the Game page.";
    public string RootText => _install?.Root ?? "Not set";
    public string BuildText => _install?.Build ?? "—";
    public string ModsText => _install?.ModsPath ?? "—";
    public string SourceText => _install is null ? "—" : _install.IsSteam ? "Steam library" : "Selected folder";

    public void Detect(bool announce)
    {
        GameInstall? found = null;
        try
        {
            if (!string.IsNullOrWhiteSpace(_main.Settings.GamePath)) found = GameLocator.Inspect(_main.Settings.GamePath);
            found ??= SteamRoots().Select(GameLocator.FindInSteam).FirstOrDefault(i => i is not null);
            found ??= FallbackFolders().Select(f => GameLocator.Inspect(f)).FirstOrDefault(i => i is not null);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.Security.SecurityException)
        {
            AppPaths.Log(ex);
        }
        Install = found;
        if (!announce) return;
        if (found is null) _main.Notify(NoticeKind.Warning, "Game not found", "Choose the World of Warships folder manually.");
        else _main.Notify(NoticeKind.Success, "Game found", found.Root);
    }

    private static IEnumerable<string> SteamRoots()
    {
        var roots = new List<string?>
        {
            Registry.GetValue(@"HKEY_CURRENT_USER\Software\Valve\Steam", "SteamPath", null) as string,
            Registry.GetValue(@"HKEY_LOCAL_MACHINE\SOFTWARE\WOW6432Node\Valve\Steam", "InstallPath", null) as string,
            Registry.GetValue(@"HKEY_LOCAL_MACHINE\SOFTWARE\Valve\Steam", "InstallPath", null) as string,
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86), "Steam"),
        };
        return roots.Where(r => !string.IsNullOrWhiteSpace(r))
            .Select(r => r!.Replace('/', '\\'))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .Where(Directory.Exists);
    }

    private static IEnumerable<string> FallbackFolders()
    {
        foreach (var drive in DriveInfo.GetDrives().Where(d => d.DriveType == DriveType.Fixed && d.IsReady))
        {
            yield return Path.Combine(drive.RootDirectory.FullName, "Games", "World_of_Warships");
            yield return Path.Combine(drive.RootDirectory.FullName, "Games", "World of Warships");
        }
    }

    /// <summary>Takes a folder as the game without storing it in the settings. False when it is not a game folder.</summary>
    public bool Use(string folder)
    {
        if (GameLocator.Inspect(folder) is not { } found) return false;
        Install = found;
        return true;
    }

    private void Browse()
    {
        var dialog = new OpenFolderDialog { Title = "Choose the World of Warships folder" };
        if (dialog.ShowDialog() != true) return;
        var found = GameLocator.Inspect(dialog.FolderName);
        if (found is null)
        {
            _main.Notify(NoticeKind.Warning, "Not a game folder", "The folder must contain a bin folder with a numbered build.");
            return;
        }
        _main.Settings.GamePath = found.Root;
        _main.Settings.Save();
        Install = found;
        _main.Notify(NoticeKind.Success, "Game folder set", found.Root);
    }

    private void OpenMods()
    {
        if (_install is null) return;
        try
        {
            Directory.CreateDirectory(_install.ModsPath);
            Process.Start(new ProcessStartInfo { FileName = _install.ModsPath, UseShellExecute = true });
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.ComponentModel.Win32Exception)
        {
            _main.ReportError("Could not open the mods folder", ex);
        }
    }

    private void Launch()
    {
        if (_install is null) return;
        try
        {
            string exe = Path.Combine(_install.Root, "WorldOfWarships.exe");
            string target = _install.IsSteam || !File.Exists(exe) ? $"steam://rungameid/{GameLocator.SteamAppId}" : exe;
            Process.Start(new ProcessStartInfo { FileName = target, UseShellExecute = true });
        }
        catch (Exception ex) when (ex is IOException or System.ComponentModel.Win32Exception)
        {
            _main.ReportError("Could not start the game", ex);
        }
    }

    public void RefreshInstalled()
    {
        Installed.Clear();
        foreach (var skin in _installer.Load()) Installed.Add(skin);
        Raise(nameof(HasInstalled));
    }

    private void Remove(InstalledSkin? skin)
    {
        if (skin is null) return;
        var answer = MessageBox.Show($"Remove \"{skin.Name}\" from the game?\n\n{skin.RelativePath}", "Remove skin",
            MessageBoxButton.OKCancel, MessageBoxImage.Question);
        if (answer != MessageBoxResult.OK) return;
        try
        {
            _installer.Remove(skin);
            _main.Notify(NoticeKind.Success, "Skin removed", skin.RelativePath);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            _main.ReportError("Could not remove the skin", ex);
        }
        RefreshInstalled();
    }

    // The model files of the ships, copied out of the packages of the game.

    private CancellationTokenSource? _extractStop;
    private bool _extracting;
    private bool _includeEquipment;
    private double _extractProgress;
    private string _extractStatus = "";

    /// <summary>True to take the models of guns, aircraft, and other equipment along with those of the ships.</summary>
    public bool IncludeEquipment { get => _includeEquipment; set => Set(ref _includeEquipment, value); }

    public bool IsExtracting
    {
        get => _extracting;
        private set
        {
            if (!Set(ref _extracting, value)) return;
            Raise(nameof(CanChooseEquipment));
            CommandManager.InvalidateRequerySuggested();
        }
    }

    public bool CanChooseEquipment => !IsExtracting;

    /// <summary>Share of the files of the run that are done, from 0 to 1.</summary>
    public double ExtractProgress { get => _extractProgress; private set => Set(ref _extractProgress, value); }

    /// <summary>What the run is doing.</summary>
    public string ExtractStatus { get => _extractStatus; private set => Set(ref _extractStatus, value); }

    /// <summary>The outcome of the last run, a line each.</summary>
    public ObservableCollection<string> ExtractLog { get; } = [];
    public bool HasExtractLog => ExtractLog.Count > 0;

    public bool HasExtractFolder => !string.IsNullOrWhiteSpace(_main.Settings.GeometryFolder) && Directory.Exists(_main.Settings.GeometryFolder);
    public string ExtractFolderText => string.IsNullOrWhiteSpace(_main.Settings.GeometryFolder) ? "Not chosen yet" : _main.Settings.GeometryFolder;

    private async Task ChooseAndExtractAsync()
    {
        var dialog = new OpenFolderDialog { Title = "Choose the folder for the ship model files" };
        if (HasExtractFolder) dialog.InitialDirectory = _main.Settings.GeometryFolder;
        if (dialog.ShowDialog() != true) return;
        await ExtractAsync(dialog.FolderName, Confirm);

        static bool Confirm(string question) =>
            MessageBox.Show(question, "Extract ship models", MessageBoxButton.OKCancel, MessageBoxImage.Question) == MessageBoxResult.OK;
    }

    /// <summary>
    /// Copies the model files of the ships out of the packages of the game into <paramref name="folder"/>.
    /// <paramref name="confirm"/> gets the number and size of the files before any is written; without it the
    /// run starts at once. Returns null when nothing was started.
    /// </summary>
    public async Task<PackageExportResult?> ExtractAsync(string folder, Func<string, bool>? confirm = null)
    {
        if (_install is not { } install || IsExtracting) return null;
        IsExtracting = true;
        ExtractProgress = 0;
        ExtractStatus = "Reading the index of the game…";
        ExtractLog.Clear();
        Raise(nameof(HasExtractLog));
        using var stop = new CancellationTokenSource();
        _extractStop = stop;
        try
        {
            bool all = IncludeEquipment;
            var (packages, pending, unchanged) = await Task.Run(() =>
            {
                var found = GamePackages.Open(install, all ? GamePackages.IsGameplayGeometry : GamePackages.IsShipGeometry);
                return (found, found.Files, PackageExport.CountUnchanged(found.Files, folder));
            });
            if (pending.Count == 0)
            {
                foreach (string fault in packages.Faults) ExtractLog.Add($"Index not read: {fault}");
                Raise(nameof(HasExtractLog));
                _main.Notify(NoticeKind.Warning, "No ship models found",
                    packages.Faults.Count > 0 ? $"{packages.Faults.Count} index files of build {install.Build} could not be read." : $"The index of build {install.Build} names no ship model files.");
                return null;
            }

            long size = pending.Sum(f => (long)f.UnpackedSize);
            string count = pending.Count == 1 ? "1 file" : $"{pending.Count:N0} files";
            string question = $"Extract {count} ({Megabytes(size)}) to this folder?\n\n{folder}";
            if (unchanged > 0) question += $"\n\n{unchanged:N0} of them are there from an earlier run and unchanged. They are left as they are.";
            if (FreeSpace(folder) is { } free && free < size)
                question += $"\n\nThe drive has {Megabytes(free)} free. The files that do not fit are listed as failed.";
            if (confirm is not null && !confirm(question)) return null;

            _main.Settings.GeometryFolder = folder;
            _main.Settings.Save();
            Raise(nameof(HasExtractFolder));
            Raise(nameof(ExtractFolderText));

            var progress = new Progress<PackageExportProgress>(p =>
            {
                ExtractProgress = p.Total == 0 ? 1 : (double)p.Done / p.Total;
                ExtractStatus = p.Path.Length == 0 ? "" : $"{p.Done + 1:N0} of {p.Total:N0}: {p.Path[(p.Path.LastIndexOf('/') + 1)..]}";
            });
            var token = stop.Token;
            var result = await Task.Run(() => PackageExport.Extract(packages, pending, folder, progress, token));

            ExtractLog.Add($"Build {install.Build}: {result.Written:N0} written ({Megabytes(result.Bytes)}), {result.Unchanged:N0} unchanged, {result.Failed.Count:N0} failed"
                + (result.Cancelled ? ", stopped before the end" : ""));
            foreach (string fault in packages.Faults) ExtractLog.Add($"Index not read: {fault}");
            foreach (string line in result.SizeDiffers.Take(LogLines)) ExtractLog.Add($"Size differs: {line}");
            foreach (string line in result.Failed.Take(LogLines)) ExtractLog.Add($"Failed: {line}");
            int more = Math.Max(0, result.SizeDiffers.Count - LogLines) + Math.Max(0, result.Failed.Count - LogLines);
            if (more > 0) ExtractLog.Add($"{more:N0} more lines are left out.");
            Raise(nameof(HasExtractLog));

            bool clean = result.Failed.Count == 0 && packages.Faults.Count == 0 && !result.Cancelled;
            _main.Notify(clean ? NoticeKind.Success : NoticeKind.Warning,
                result.Cancelled ? "Extraction stopped" : clean ? "Ship models extracted" : "Ship models extracted with faults", ExtractLog[0]);
            return result;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidDataException)
        {
            _main.ReportError("Could not extract the ship models", ex);
            return null;
        }
        finally
        {
            _extractStop = null;
            ExtractStatus = "";
            IsExtracting = false;
        }
    }

    /// <summary>The most lines of one kind the outcome of a run lists.</summary>
    private const int LogLines = 20;

    private static string Megabytes(long bytes) =>
        bytes >= 1L << 30 ? $"{bytes / (double)(1L << 30):0.0} GB" : bytes >= 1L << 20 ? $"{bytes / (double)(1L << 20):0.0} MB" : $"{Math.Max(1, bytes / 1024):N0} KB";

    /// <summary>Free bytes on the drive of a folder, or null when the drive does not say.</summary>
    private static long? FreeSpace(string folder)
    {
        try
        {
            return Path.GetPathRoot(Path.GetFullPath(folder)) is { Length: > 0 } root ? new DriveInfo(root).AvailableFreeSpace : null;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException)
        {
            return null;
        }
    }

    private void OpenExtractFolder()
    {
        if (!HasExtractFolder) return;
        try
        {
            Process.Start(new ProcessStartInfo { FileName = _main.Settings.GeometryFolder!, UseShellExecute = true });
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.ComponentModel.Win32Exception)
        {
            _main.ReportError("Could not open the folder", ex);
        }
    }
}
