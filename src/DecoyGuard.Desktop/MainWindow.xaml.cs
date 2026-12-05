using System.Windows;
using System.Windows.Controls;
using DecoyGuard.Desktop.ViewModels;

namespace DecoyGuard.Desktop;

public partial class MainWindow : Window
{
    private readonly MainViewModel _viewModel = new();

    public MainWindow()
    {
        InitializeComponent();
        DataContext = _viewModel;
        Loaded += async (_, _) => await _viewModel.InitializeAsync();
        Closed += async (_, _) => await _viewModel.DisposeAsync();
    }

    private void PasswordInput_PasswordChanged(object sender, RoutedEventArgs e)
    {
        if (sender is PasswordBox box)
        {
            _viewModel.Password = box.Password;
        }
    }

    private void QuickFillOperator_Click(object sender, RoutedEventArgs e)
    {
        _viewModel.Username = "operator";
        PasswordInput.Password = "OperatorDemo!2026";
    }

    private void QuickFillEmployee_Click(object sender, RoutedEventArgs e)
    {
        _viewModel.Username = "xodim";
        PasswordInput.Password = "XodimDemo!2026";
    }
}
