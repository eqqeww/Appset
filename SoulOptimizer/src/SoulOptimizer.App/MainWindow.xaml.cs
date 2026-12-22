using System.Windows;
using SoulOptimizer.App.ViewModels;

namespace SoulOptimizer.App;

public partial class MainWindow : Window
{
    private readonly MainWindowViewModel _vm;

    public MainWindow(MainWindowViewModel vm)
    {
        InitializeComponent();
        _vm = vm;
        DataContext = _vm;
        Loaded += async (_, _) => await _vm.InitializeAsync();
    }
}
