using System.Windows;
using DecoyGuard.Desktop.Services;

namespace DecoyGuard.Desktop;

public partial class App : System.Windows.Application
{
    protected override async void OnStartup(StartupEventArgs e)
    {
        if (e.Args.Length >= 1 && string.Equals(e.Args[0], "--experiment", StringComparison.OrdinalIgnoreCase))
        {
            var variant = e.Args.Length >= 2 ? e.Args[1] : "A";
            var iterations = e.Args.Length >= 3 && int.TryParse(e.Args[2], out var n) ? n : 10;
            var code = await ExperimentRunner.RunAsync(variant, iterations);
            Shutdown(code);
            return;
        }

        base.OnStartup(e);
        var mainWindow = new MainWindow();
        mainWindow.Show();
    }
}
