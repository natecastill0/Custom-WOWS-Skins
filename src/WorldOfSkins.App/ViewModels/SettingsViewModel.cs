using System.Diagnostics;
using System.IO;
using System.Reflection;
using System.Windows;
using System.Windows.Input;
using WorldOfSkins.Core;

namespace WorldOfSkins.App.ViewModels;

public sealed class SettingsViewModel : ObservableObject
{
    private readonly MainViewModel _main;

    public SettingsViewModel(MainViewModel main)
    {
        _main = main;
        OpenDataFolderCommand = new RelayCommand(() => OpenFolder(AppPaths.DataFolder));
        OpenLibraryFolderCommand = new RelayCommand(() => OpenFolder(AppPaths.LibraryFolder));
    }

    /// <summary>The looks in the App theme list: the look of the app, then the Windows looks.</summary>
    public IReadOnlyList<string> Themes { get; } = ThemeService.Looks;
    public ICommand OpenDataFolderCommand { get; }
    public ICommand OpenLibraryFolderCommand { get; }
    public string LibraryFolder => AppPaths.LibraryFolder;
    public string DataFolder => AppPaths.DataFolder;

    public string Version => "Version " + ReadVersion(Assembly.GetExecutingAssembly());

    /// <summary>
    /// Returns the version the build was given, with its pre-release label (<c>0.1.0-preview.5</c>).
    /// The build appends <c>+&lt;commit&gt;</c> to it, which is left out.
    /// </summary>
    internal static string ReadVersion(Assembly assembly)
    {
        string? full = assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion;
        if (!string.IsNullOrWhiteSpace(full))
        {
            int metadata = full.IndexOf('+');
            return metadata < 0 ? full : full[..metadata];
        }
        return assembly.GetName().Version?.ToString(3) ?? "0.1.0";
    }

    /// <summary>The look of the app, stored in the settings as <see cref="AppSettings.Look"/>.</summary>
    public string Theme
    {
        get => ThemeService.Normalize(_main.Settings.Look);
        set
        {
            if (value is null || value == _main.Settings.Look) return;
            _main.Settings.Look = value;
            _main.Settings.Save();
            ApplyTheme(value);
            Raise();
        }
    }

    /// <summary>True to show the explanations under the headings of the Studio, stored as <see cref="AppSettings.StudioHelp"/>.</summary>
    public bool StudioHelp
    {
        get => _main.Settings.StudioHelp;
        set
        {
            if (value == _main.Settings.StudioHelp) return;
            _main.Settings.StudioHelp = value;
            _main.Settings.Save();
            _main.Studio.HelpChanged();
            Raise();
        }
    }

    /// <summary>Applies a look by its name in <see cref="ThemeService.Looks"/>. An unknown name gives the default look.</summary>
    public static void ApplyTheme(string theme) => ThemeService.Apply(theme);

    private void OpenFolder(string folder)
    {
        try
        {
            Directory.CreateDirectory(folder);
            Process.Start(new ProcessStartInfo { FileName = folder, UseShellExecute = true });
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.ComponentModel.Win32Exception)
        {
            _main.ReportError("Could not open the folder", ex);
        }
    }
}
