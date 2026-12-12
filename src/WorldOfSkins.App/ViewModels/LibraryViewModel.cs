using System.Collections.ObjectModel;
using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Input;
using System.Windows.Media.Imaging;
using WorldOfSkins.Core;

namespace WorldOfSkins.App.ViewModels;

public sealed record LibraryItem(string Name, string Path, string Detail, BitmapSource? Thumbnail);

public sealed class LibraryViewModel : ObservableObject
{
    public const string Extension = ".wosskin";
    private readonly MainViewModel _main;

    public LibraryViewModel(MainViewModel main)
    {
        _main = main;
        OpenCommand = new RelayCommand(async p => await OpenAsync(p as LibraryItem));
        DeleteCommand = new RelayCommand(p => Delete(p as LibraryItem));
        OpenFolderCommand = new RelayCommand(OpenFolder);
        NewCommand = new RelayCommand(() => { _main.Studio.NewSkin(); _main.Page = AppPage.Studio; });
    }

    public ObservableCollection<LibraryItem> Items { get; } = [];
    public ICommand OpenCommand { get; }
    public ICommand DeleteCommand { get; }
    public ICommand OpenFolderCommand { get; }
    public ICommand NewCommand { get; }
    public bool IsEmpty => Items.Count == 0;

    public static string FileFor(string name)
    {
        char[] invalid = Path.GetInvalidFileNameChars();
        string safe = new string(name.Select(c => invalid.Contains(c) ? '_' : c).ToArray()).Trim().TrimEnd('.');
        if (safe.Length == 0) safe = "Untitled skin";
        if (safe.Length > 80) safe = safe[..80];
        return Path.Combine(AppPaths.LibraryFolder, safe + Extension);
    }

    public void Refresh()
    {
        Items.Clear();
        try
        {
            if (Directory.Exists(AppPaths.LibraryFolder))
            {
                foreach (var file in new DirectoryInfo(AppPaths.LibraryFolder).EnumerateFiles("*" + Extension)
                             .OrderByDescending(f => f.LastWriteTime))
                {
                    string detail = file.LastWriteTime.ToString("g");
                    string name = Path.GetFileNameWithoutExtension(file.Name);
                    try
                    {
                        var recipe = SkinRecipe.FromJson(File.ReadAllText(file.FullName));
                        name = string.IsNullOrWhiteSpace(recipe.Name) ? name : recipe.Name;
                        detail = $"{recipe.Pattern} · {detail}";
                    }
                    catch (Exception ex) when (ex is IOException or System.Text.Json.JsonException) { detail = "Unreadable file"; }
                    Items.Add(new LibraryItem(name, file.FullName, detail,
                        ImageIO.LoadThumbnail(Path.ChangeExtension(file.FullName, ".png"))));
                }
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            _main.ReportError("Could not read the library", ex);
        }
        Raise(nameof(IsEmpty));
    }

    private async Task OpenAsync(LibraryItem? item)
    {
        if (item is null) return;
        try
        {
            var recipe = SkinRecipe.FromJson(File.ReadAllText(item.Path));
            _main.Page = AppPage.Studio;
            await _main.Studio.LoadRecipeAsync(recipe);
        }
        catch (Exception ex) when (ex is IOException or System.Text.Json.JsonException)
        {
            _main.ReportError("Could not open the skin", ex);
        }
    }

    private void Delete(LibraryItem? item)
    {
        if (item is null) return;
        var answer = MessageBox.Show($"Delete \"{item.Name}\" from the library?", "Delete skin",
            MessageBoxButton.OKCancel, MessageBoxImage.Question);
        if (answer != MessageBoxResult.OK) return;
        try
        {
            File.Delete(item.Path);
            string thumb = Path.ChangeExtension(item.Path, ".png");
            if (File.Exists(thumb)) File.Delete(thumb);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            _main.ReportError("Could not delete the skin", ex);
        }
        Refresh();
    }

    private void OpenFolder()
    {
        try
        {
            Directory.CreateDirectory(AppPaths.LibraryFolder);
            Process.Start(new ProcessStartInfo { FileName = AppPaths.LibraryFolder, UseShellExecute = true });
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.ComponentModel.Win32Exception)
        {
            _main.ReportError("Could not open the library folder", ex);
        }
    }
}
