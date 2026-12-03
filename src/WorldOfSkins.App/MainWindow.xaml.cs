using System.Windows;

namespace WorldOfSkins.App;

public partial class MainWindow : Window
{
    public MainWindow()
    {
        InitializeComponent();
        ThemeService.Attach(this);
    }
}
