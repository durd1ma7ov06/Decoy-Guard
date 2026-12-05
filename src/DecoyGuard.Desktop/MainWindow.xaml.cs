using System.Drawing;
using System.Windows;
using System.Windows.Controls;
using DecoyGuard.Desktop.ViewModels;

namespace DecoyGuard.Desktop;

public partial class MainWindow : Window
{
    private readonly MainViewModel _viewModel = new();
    private System.Windows.Forms.NotifyIcon? _trayIcon;

    public MainWindow()
    {
        InitializeComponent();
        DataContext = _viewModel;
        InitializeTrayIcon();

        _viewModel.CriticalNotificationRaised += (title, message) =>
        {
            _trayIcon?.ShowBalloonTip(5000, title, message, System.Windows.Forms.ToolTipIcon.Warning);
        };

        Loaded += async (_, _) => await _viewModel.InitializeAsync();
        Closed += async (_, _) =>
        {
            if (_trayIcon is not null)
            {
                _trayIcon.Visible = false;
                _trayIcon.Dispose();
                _trayIcon = null;
            }
            await _viewModel.DisposeAsync();
        };
    }

    private void InitializeTrayIcon()
    {
        try
        {
            var exePath = Environment.ProcessPath;
            var icon = !string.IsNullOrWhiteSpace(exePath)
                ? System.Drawing.Icon.ExtractAssociatedIcon(exePath) ?? System.Drawing.SystemIcons.Shield
                : System.Drawing.SystemIcons.Shield;

            _trayIcon = new System.Windows.Forms.NotifyIcon
            {
                Icon = icon,
                Visible = true,
                Text = "DecoyGuard himoya tizimi"
            };
        }
        catch
        {
            // Tray icon optional if shell tray is unavailable
        }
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
    }

    private void QuickFillEmployee_Click(object sender, RoutedEventArgs e)
    {
        _viewModel.Username = "xodim";
    }
}
