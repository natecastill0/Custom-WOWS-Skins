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
        Detect(announce: false);
        RefreshInstalled();
    }

    public ICommand DetectCommand { get; }
    public ICommand BrowseCommand { get; }
    public ICommand OpenModsCommand { get; }
    public ICommand LaunchCommand { get; }
    public ICommand RemoveCommand { get; }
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
}
