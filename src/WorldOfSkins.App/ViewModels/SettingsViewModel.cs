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

    public IReadOnlyList<string> Themes { get; } = ["System", "Light", "Dark"];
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

    public string Theme
    {
        get => _main.Settings.Theme;
        set
        {
            if (value is null || value == _main.Settings.Theme) return;
            _main.Settings.Theme = value;
            _main.Settings.Save();
            ApplyTheme(value);
            Raise();
        }
    }

    public static void ApplyTheme(string theme)
    {
        if (Application.Current is null) return;
        Application.Current.ThemeMode = theme switch
        {
            "Light" => ThemeMode.Light,
            "Dark" => ThemeMode.Dark,
            _ => ThemeMode.System,
        };
    }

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
