using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using WorldOfSkins.App.ViewModels;

namespace WorldOfSkins.App.Views;

public partial class StudioView : UserControl
{
    private StudioViewModel? _viewModel;
    private Window? _window;
    private bool _textureDrag;
    private bool _areaDrag;

    public StudioView()
    {
        InitializeComponent();
        Viewport.SurfacePicked = (u, v, start) =>
        {
            if (_viewModel is null) return false;
            // The handles are drawn in the Texture view only.
            if (start) return _viewModel.GrabStamp(u, v, handles: false);
            _viewModel.DragStamp(u, v);
            return true;
        };
        Viewport.PickEnded += () => _viewModel?.EndStampDrag();
        Viewport.PartClicked = index => _viewModel?.SelectMeshOfPart(index);
        Loaded += (_, _) =>
        {
            _window = Window.GetWindow(this);
            if (_window is not null) _window.PreviewKeyDown += OnWindowKey;
        };
        Unloaded += (_, _) =>
        {
            if (_window is not null) _window.PreviewKeyDown -= OnWindowKey;
            _window = null;
        };
        DataContextChanged += (_, e) =>
        {
            if (_viewModel is not null)
            {
                _viewModel.ViewResetRequested -= OnViewResetRequested;
                _viewModel.ViewRequested -= Viewport.SetView;
            }
            _viewModel = e.NewValue as StudioViewModel;
            if (_viewModel is not null)
            {
                _viewModel.ViewResetRequested += OnViewResetRequested;
                _viewModel.ViewRequested += Viewport.SetView;
            }
        };
    }

    private void OnViewResetRequested(object? sender, EventArgs e) => Viewport.ResetView();

    private void OnResetView(object sender, RoutedEventArgs e) => Viewport.ResetView();

    /// <summary>Brings the selected mesh into view, also when it was selected by a click on the ship.</summary>
    private void OnMeshSelected(object sender, SelectionChangedEventArgs e)
    {
        if (sender is ListBox { SelectedItem: { } item } list) list.ScrollIntoView(item);
    }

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
    /// Keys of the Studio: Ctrl+S saves to the library in any step. In the Placement step, Escape clears the stamp
    /// selection, Ctrl+Z and Ctrl+Y undo and redo changes to the stamps. A text box keeps its own undo.
    /// </summary>
    private void OnWindowKey(object sender, System.Windows.Input.KeyEventArgs e)
    {
        if (_viewModel is { } saving && IsVisible && e.Key == System.Windows.Input.Key.S
            && System.Windows.Input.Keyboard.Modifiers == System.Windows.Input.ModifierKeys.Control)
        {
            // A text box sends its value on losing focus; send it now so the save has the text just typed.
            if (System.Windows.Input.Keyboard.FocusedElement is System.Windows.Controls.TextBox box)
                box.GetBindingExpression(System.Windows.Controls.TextBox.TextProperty)?.UpdateSource();
            if (saving.SaveCommand.CanExecute(null)) saving.SaveCommand.Execute(null);
            e.Handled = true;
            return;
        }
        if (_viewModel is { Step: StudioStep.Look } look && IsVisible && e.Key == System.Windows.Input.Key.Escape
            && System.Windows.Input.Keyboard.FocusedElement is not System.Windows.Controls.Primitives.TextBoxBase)
        {
            // Escape in the Look step stops drawing a rectangle, or clears the selected area.
            e.Handled = look.CancelAreaEdit();
            return;
        }
        if (_viewModel is not { Step: StudioStep.Placement } studio || !IsVisible) return;
        if (System.Windows.Input.Keyboard.FocusedElement is System.Windows.Controls.Primitives.TextBoxBase) return;
        var modifiers = System.Windows.Input.Keyboard.Modifiers;
        bool control = modifiers.HasFlag(System.Windows.Input.ModifierKeys.Control);
        bool shift = modifiers.HasFlag(System.Windows.Input.ModifierKeys.Shift);
        if (e.Key == System.Windows.Input.Key.Escape && studio.HasActiveStamp)
        {
            studio.DeselectStamp();
            e.Handled = true;
        }
        else if (control && e.Key == System.Windows.Input.Key.Z)
        {
            e.Handled = shift ? studio.RedoStamps() : studio.UndoStamps();
        }
        else if (control && e.Key == System.Windows.Input.Key.Y)
        {
            e.Handled = studio.RedoStamps();
        }
    }

    /// <summary>
    /// A press in the Texture view selects the stamp under the pointer, and a drag moves it. A press on a handle
    /// of the selected stamp sizes or turns it. A press beside the stamps clears the selection. In the Look step
    /// the same goes for the areas added by hand, and a drag draws a rectangle while drawing is on.
    /// </summary>
    private void OnTexturePointer(object sender, System.Windows.Input.MouseEventArgs e)
    {
        if (sender is not FrameworkElement image || image.ActualWidth <= 0 || image.ActualHeight <= 0) return;
        if (e.LeftButton != System.Windows.Input.MouseButtonState.Pressed)
        {
            EndTextureDrag(image);
            return;
        }
        var point = e.GetPosition(image);
        double x = point.X / image.ActualWidth, y = point.Y / image.ActualHeight;
        if (e is System.Windows.Input.MouseButtonEventArgs)
        {
            // In the Look step the pointer first draws and moves the areas added by hand; a press beside them goes
            // to the stamps, as in the other steps.
            _areaDrag = _viewModel is { Step: StudioStep.Look } look && look.GrabArea(x, y);
            // The pointer stays with the texture until the button is released, so a drag can leave its edge.
            _textureDrag = (_areaDrag || _viewModel?.GrabStamp(x, y) == true) && image.CaptureMouse();
        }
        else if (_textureDrag)
        {
            if (_areaDrag) _viewModel?.DragArea(x, y);
            else _viewModel?.DragStamp(x, y);
        }
    }

    private void OnTextureReleased(object sender, System.Windows.Input.MouseEventArgs e)
    {
        if (sender is FrameworkElement image) EndTextureDrag(image);
    }

    private void EndTextureDrag(FrameworkElement image)
    {
        if (!_textureDrag) return;
        _textureDrag = false;
        if (image.IsMouseCaptured) image.ReleaseMouseCapture();
        if (_areaDrag) _viewModel?.EndAreaDrag();
        else _viewModel?.EndStampDrag();
    }

    // A Border does not clip children to its rounded corners, so clip the content explicitly.
    private void OnPreviewSizeChanged(object sender, SizeChangedEventArgs e) =>
        PreviewContent.Clip = new RectangleGeometry(new Rect(0, 0, PreviewContent.ActualWidth, PreviewContent.ActualHeight), 7, 7);
}
