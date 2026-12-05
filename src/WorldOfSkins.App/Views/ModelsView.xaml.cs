using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using WorldOfSkins.App.ViewModels;

namespace WorldOfSkins.App.Views;

public partial class ModelsView : UserControl
{
    private ModelsViewModel? _viewModel;

    public ModelsView()
    {
        InitializeComponent();
        ModelViewport.PartClicked = index => _viewModel?.SelectPreviewPart(index);
        // The preview takes two fifths of the page, so a larger window shows more of the ship and of the lists.
        SizeChanged += (_, e) => PreviewHost.Height = Math.Clamp(e.NewSize.Height * 0.42, 220, 560);
        DataContextChanged += (_, e) =>
        {
            if (_viewModel is not null)
            {
                _viewModel.ViewRequested -= ModelViewport.SetView;
                _viewModel.ItemFocusRequested -= OnItemFocusRequested;
            }
            _viewModel = e.NewValue as ModelsViewModel;
            if (_viewModel is not null)
            {
                _viewModel.ViewRequested += ModelViewport.SetView;
                _viewModel.ItemFocusRequested += OnItemFocusRequested;
            }
        };
    }

    /// <summary>
    /// A press on a row of the parts or of the part files picks it, and the preview tints its mesh. A press on a
    /// control of the row is left to the control.
    /// </summary>
    private void OnPartPressed(object sender, MouseButtonEventArgs e)
    {
        if (sender is not FrameworkElement row) return;
        for (var element = e.OriginalSource as DependencyObject; element is not null && !ReferenceEquals(element, row);
             element = ParentOf(element))
        {
            if (element is ButtonBase or ComboBox or TextBoxBase) return;
        }
        _viewModel?.SelectPart(row.DataContext);
    }

    private static DependencyObject? ParentOf(DependencyObject element) =>
        element is Visual or System.Windows.Media.Media3D.Visual3D
            ? VisualTreeHelper.GetParent(element)
            : LogicalTreeHelper.GetParent(element);

    /// <summary>Scrolls the row of an entry picked on the ship into view.</summary>
    private void OnItemFocusRequested(object item)
    {
        // The rows of another model are made after its list is bound.
        Dispatcher.BeginInvoke(DispatcherPriority.Loaded, () =>
        {
            var list = item is AddedPartItem ? AddedList : PartList;
            if (list.ItemContainerGenerator.ContainerFromItem(item) is FrameworkElement row) row.BringIntoView();
        });
    }
}
