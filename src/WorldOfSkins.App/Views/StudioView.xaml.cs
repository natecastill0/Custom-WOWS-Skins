using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using WorldOfSkins.App.ViewModels;

namespace WorldOfSkins.App.Views;

public partial class StudioView : UserControl
{
    private StudioViewModel? _viewModel;
    private bool _textureDrag;

    public StudioView()
    {
        InitializeComponent();
        Viewport.SurfacePicked += (u, v, start) =>
        {
            if (start) _viewModel?.GrabStamp(u, v);
            else _viewModel?.DragStamp(u, v);
        };
        DataContextChanged += (_, e) =>
        {
            if (_viewModel is not null) _viewModel.ViewResetRequested -= OnViewResetRequested;
            _viewModel = e.NewValue as StudioViewModel;
            if (_viewModel is not null) _viewModel.ViewResetRequested += OnViewResetRequested;
        };
    }

    private void OnViewResetRequested(object? sender, EventArgs e) => Viewport.ResetView();

    private void OnResetView(object sender, RoutedEventArgs e) => Viewport.ResetView();

    private static bool HasFiles(DragEventArgs e) => e.Data.GetDataPresent(DataFormats.FileDrop);

    private void OnDragOver(object sender, DragEventArgs e)
    {
        bool files = HasFiles(e);
        e.Effects = files ? DragDropEffects.Copy : DragDropEffects.None;
        DropOverlay.Visibility = files ? Visibility.Visible : Visibility.Collapsed;
        e.Handled = true;
    }

    private void OnDragLeave(object sender, DragEventArgs e)
    {
        // The event also fires when the pointer moves from one child element to another.
        var point = e.GetPosition(this);
        if (point.X > 0 && point.Y > 0 && point.X < ActualWidth && point.Y < ActualHeight) return;
        DropOverlay.Visibility = Visibility.Collapsed;
    }

    private async void OnDrop(object sender, DragEventArgs e)
    {
        DropOverlay.Visibility = Visibility.Collapsed;
        e.Handled = true;
        if (_viewModel is null || e.Data.GetData(DataFormats.FileDrop) is not string[] paths || paths.Length == 0) return;
        await _viewModel.AddFilesAsync(paths);
    }

    private void OnFlipChanged(object sender, RoutedEventArgs e) => _viewModel?.ReloadModel();

    /// <summary>Picks up files added to the models folder since the list was read.</summary>
    private void OnModelListOpened(object? sender, EventArgs e) => _ = _viewModel?.RefreshModelFilesAsync();

    /// <summary>
    /// A press in the Texture view selects the stamp under the pointer, and a drag moves it. A press beside the
    /// stamps moves the selected stamp there.
    /// </summary>
    private void OnTexturePointer(object sender, System.Windows.Input.MouseEventArgs e)
    {
        if (e.LeftButton != System.Windows.Input.MouseButtonState.Pressed)
        {
            _textureDrag = false;
            return;
        }
        if (sender is not FrameworkElement image || image.ActualWidth <= 0 || image.ActualHeight <= 0) return;
        var point = e.GetPosition(image);
        double x = point.X / image.ActualWidth, y = point.Y / image.ActualHeight;
        // A press, or a drag that comes in from outside the texture, starts a new drag.
        bool start = !_textureDrag || e is System.Windows.Input.MouseButtonEventArgs;
        _textureDrag = true;
        if (start) _viewModel?.GrabStamp(x, y);
        else _viewModel?.DragStamp(x, y);
    }

    // A Border does not clip children to its rounded corners, so clip the content explicitly.
    private void OnPreviewSizeChanged(object sender, SizeChangedEventArgs e) =>
        PreviewContent.Clip = new RectangleGeometry(new Rect(0, 0, PreviewContent.ActualWidth, PreviewContent.ActualHeight), 7, 7);
}
