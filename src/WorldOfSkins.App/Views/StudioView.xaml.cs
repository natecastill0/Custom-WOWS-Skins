using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using WorldOfSkins.App.ViewModels;

namespace WorldOfSkins.App.Views;

public partial class StudioView : UserControl
{
    private StudioViewModel? _viewModel;

    public StudioView()
    {
        InitializeComponent();
        DataContextChanged += (_, e) =>
        {
            if (_viewModel is not null) _viewModel.ViewResetRequested -= OnViewResetRequested;
            _viewModel = e.NewValue as StudioViewModel;
            if (_viewModel is not null) _viewModel.ViewResetRequested += OnViewResetRequested;
        };
    }

    private void OnViewResetRequested(object? sender, EventArgs e) => Viewport.ResetView();

    private void OnResetView(object sender, RoutedEventArgs e) => Viewport.ResetView();

    private void OnOpenExport(object sender, RoutedEventArgs e) => ExportFlyout.IsOpen = true;

    private void OnOpenInstall(object sender, RoutedEventArgs e) => InstallFlyout.IsOpen = true;

    private void OnFlyoutAction(object sender, RoutedEventArgs e)
    {
        ExportFlyout.IsOpen = false;
        InstallFlyout.IsOpen = false;
    }

    private void OnFlipChanged(object sender, RoutedEventArgs e) => _viewModel?.ReloadModel();

    /// <summary>Picks up files added to the models folder since the list was read.</summary>
    private void OnModelListOpened(object? sender, EventArgs e) => _ = _viewModel?.RefreshModelFilesAsync();

    /// <summary>Click or drag in the Texture view moves the stamp edited last.</summary>
    private void OnTexturePointer(object sender, System.Windows.Input.MouseEventArgs e)
    {
        if (e.LeftButton != System.Windows.Input.MouseButtonState.Pressed) return;
        if (sender is not FrameworkElement image || image.ActualWidth <= 0 || image.ActualHeight <= 0) return;
        var point = e.GetPosition(image);
        _viewModel?.MoveActiveStamp(point.X / image.ActualWidth, point.Y / image.ActualHeight);
    }

    // A Border does not clip children to its rounded corners, so clip the content explicitly.
    private void OnPreviewSizeChanged(object sender, SizeChangedEventArgs e) =>
        PreviewContent.Clip = new RectangleGeometry(new Rect(0, 0, PreviewContent.ActualWidth, PreviewContent.ActualHeight), 7, 7);
}
