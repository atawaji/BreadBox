namespace Bread.Desktop;

using System.IO;
using System.Threading.Tasks;
using System.Windows;
using Bread.Application;
using Bread.Application.Logging;
using Bread.Desktop.Services;
using Bread.Desktop.ViewModels;
using Bread.Desktop.Views;
using Microsoft.Extensions.Logging;

/// <summary>
/// Application entry point: composes the real host, creates the main view model and
/// guarantees an orderly shutdown even when startup partially fails.
/// </summary>
public partial class App : Application
{
    private BreadHost? _host;
    private LogHub? _logHub;
    private MainViewModel? _viewModel;

    public App()
    {
        // Capture unhandled UI thread exceptions so we can see the real error.
        DispatcherUnhandledException += (s, e) =>
        {
            try
            {
                _logHub?.CreateLogger<App>().LogError(e.Exception, "Unhandled UI exception");
            }
            catch { }
            try
            {
                AppendCrashLog("Unhandled UI exception", e.Exception.ToString());
            }
            catch { }
            MessageBox.Show(
                $"Unhandled exception:{Environment.NewLine}{e.Exception.Message}{Environment.NewLine}{Environment.NewLine}{e.Exception.StackTrace}",
                "Bread - Unhandled Exception",
                MessageBoxButton.OK,
                MessageBoxImage.Error);
            e.Handled = true;
        };

        // Capture unhandled task exceptions.
        TaskScheduler.UnobservedTaskException += (s, e) =>
        {
            try
            {
                AppendCrashLog("Unobserved task exception", e.Exception.ToString());
            }
            catch { }
            e.SetObserved();
        };

        // Capture app domain exceptions.
        AppDomain.CurrentDomain.UnhandledException += (s, e) =>
        {
            try
            {
                AppendCrashLog("AppDomain unhandled exception", e.ExceptionObject?.ToString() ?? "(no exception)");
            }
            catch { }
        };
    }

    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);

        if (DriverInstallation.IsInstallDriverRequest(e.Args))
        {
            Shutdown(RunDriverInstallationHelper());
            return;
        }

        _logHub = new LogHub(capacity: 400);
        try
        {
            _host = BreadHost.CreateDefault(loggerFactory: _logHub);
        }
        catch (Exception exception)
        {
            _logHub.CreateLogger<App>().LogCritical(exception, "Bread could not start");
            MessageBox.Show(
                $"Bread could not be initialized.{Environment.NewLine}{Environment.NewLine}{exception.Message}",
                "Bread",
                MessageBoxButton.OK,
                MessageBoxImage.Error);
            Shutdown(1);
            return;
        }

        _viewModel = new MainViewModel(_host, _logHub, confirmDiscard: ConfirmDiscard);
        var window = new MainWindow { DataContext = _viewModel };
        MainWindow = window;
        window.Show();

        // Capture starts automatically so connected devices appear immediately and game
        // profile polling is active. Emulation itself is always started explicitly.
        _viewModel.Initialize();
    }

    protected override void OnExit(ExitEventArgs e)
    {
        _viewModel?.Dispose();
        _host?.Dispose();
        _logHub?.Dispose();
        base.OnExit(e);
    }

    private static bool ConfirmDiscard(string message) =>
        MessageBox.Show(
            message,
            "Bread",
            MessageBoxButton.YesNo,
            MessageBoxImage.Question,
            MessageBoxResult.No) == MessageBoxResult.Yes;

    private static void AppendCrashLog(string category, string details)
    {
        var directory = BreadHostOptions.DefaultDataDirectory;
        Directory.CreateDirectory(directory);
        var path = Path.Combine(directory, "bread-crash.log");
        File.AppendAllText(
            path,
            $"[{DateTime.Now:HH:mm:ss.fff}] {category}:{Environment.NewLine}{details}{Environment.NewLine}");
    }

    /// <summary>
    /// Runs in the short-lived elevated instance started by the "Install driver" button.
    /// Returns 0 when the driver is ready and 1 otherwise.
    /// </summary>
    private static int RunDriverInstallationHelper()
    {
        var logHub = new LogHub(capacity: 50);
        BreadHost? host = null;
        try
        {
            host = BreadHost.CreateDefault(loggerFactory: logHub);
            if (DriverInstallation.InstallInCurrentProcess(host))
            {
                return 0;
            }

            MessageBox.Show(
                "The virtual controller driver is still not available after installation. Check the activity log or run Bread as administrator and try again.",
                "Bread",
                MessageBoxButton.OK,
                MessageBoxImage.Warning);
            return 1;
        }
        catch (Exception exception)
        {
            logHub.CreateLogger<App>().LogError(exception, "Installing the virtual controller driver failed");
            MessageBox.Show(
                $"The virtual controller driver could not be installed.{Environment.NewLine}{Environment.NewLine}{exception.Message}",
                "Bread",
                MessageBoxButton.OK,
                MessageBoxImage.Error);
            return 1;
        }
        finally
        {
            host?.Dispose();
            logHub.Dispose();
        }
    }
}
