namespace Bread.Desktop;

using System.ComponentModel;
using System.IO;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Markup.Xaml;
using Avalonia.Threading;
using Bread.Application;
using Bread.Application.Logging;
using Bread.Application.Settings;
using Bread.Core.Settings;
using Bread.Desktop.Services;
using Bread.Desktop.ViewModels;
using Bread.Desktop.Views;
using Microsoft.Extensions.Logging;

/// <summary>
/// Application entry point: composes the real host from persisted settings, enforces a
/// single interactive instance, wires tray/hotkeys/theme/startup behavior and guarantees
/// an orderly shutdown even when startup partially fails.
/// </summary>
public partial class App : Avalonia.Application
{
    private BreadHost? _host;
    private LogHub? _logHub;
    private MainViewModel? _viewModel;
    private SettingsService? _settingsService;
    private MainWindow? _window;
    private IClassicDesktopStyleApplicationLifetime? _desktop;
    private SingleInstanceGuard? _singleInstance;
    private GlobalHotkeyManager? _hotkeys;
    private TrayIconService? _tray;
    private bool _cleanedUp;

    public App()
    {
        // Wheel over a closed ComboBox scrolls the page instead of changing the selection, and
        // the wheel chains from inner scroll areas to the page when they reach their end.
        ComboBoxWheelRouter.Register();
        ScrollViewerWheelChaining.Register();

        // Capture unhandled UI thread exceptions so we can see the real error.
        Dispatcher.UIThread.UnhandledException += (_, e) =>
        {
            try
            {
                _logHub?.CreateLogger<App>().LogError(e.Exception, "Unhandled UI exception");
            }
            catch
            {
            }

            try
            {
                AppendCrashLog("Unhandled UI exception", e.Exception.ToString());
            }
            catch
            {
            }

            NativeMessageBox.ShowError(
                $"Unhandled exception:{Environment.NewLine}{e.Exception.Message}{Environment.NewLine}{Environment.NewLine}{e.Exception.StackTrace}",
                "Bread - Unhandled Exception");
            e.Handled = true;
        };

        // Capture unhandled task exceptions.
        TaskScheduler.UnobservedTaskException += (_, e) =>
        {
            try
            {
                AppendCrashLog("Unobserved task exception", e.Exception.ToString());
            }
            catch
            {
            }

            e.SetObserved();
        };

        // Capture app domain exceptions.
        AppDomain.CurrentDomain.UnhandledException += (_, e) =>
        {
            try
            {
                AppendCrashLog("AppDomain unhandled exception", e.ExceptionObject?.ToString() ?? "(no exception)");
            }
            catch
            {
            }
        };
    }

    public override void Initialize()
    {
        AvaloniaXamlLoader.Load(this);
    }

    public override void OnFrameworkInitializationCompleted()
    {
        if (ApplicationLifetime is not IClassicDesktopStyleApplicationLifetime desktop)
        {
            base.OnFrameworkInitializationCompleted();
            return;
        }

        _desktop = desktop;
        desktop.ShutdownMode = ShutdownMode.OnMainWindowClose;
        desktop.ShutdownRequested += OnShutdownRequested;
        desktop.Exit += OnDesktopExit;

        if (DriverInstallation.IsInstallDriverRequest(desktop.Args ?? Array.Empty<string>()))
        {
            desktop.Shutdown(RunDriverInstallationHelper());
            base.OnFrameworkInitializationCompleted();
            return;
        }

        _singleInstance = SingleInstanceGuard.TryAcquire(OnSecondInstanceActivation);
        if (_singleInstance is null)
        {
            SingleInstanceGuard.SignalPrimaryInstance(TimeSpan.FromSeconds(3));
            desktop.Shutdown(0);
            base.OnFrameworkInitializationCompleted();
            return;
        }

        _logHub = new LogHub(capacity: 400);
        try
        {
            _settingsService = new SettingsService(
                Path.Combine(BreadHostOptions.DefaultDataDirectory, SettingsStore.FileName));
            _settingsService.Load();
            LogSettingsLoadResult();
        }
        catch (Exception exception)
        {
            _logHub.CreateLogger<App>().LogError(exception, "Loading persisted settings failed; using defaults");
            _settingsService = new SettingsService(
                Path.Combine(BreadHostOptions.DefaultDataDirectory, SettingsStore.FileName));
        }

        var hostOptions = SettingsService.CreateHostOptions(new BreadHostOptions(), _settingsService.Current);
        try
        {
            _host = BreadHost.CreateDefault(hostOptions, _logHub);
        }
        catch (Exception exception)
        {
            _logHub.CreateLogger<App>().LogCritical(exception, "Bread could not start");
            NativeMessageBox.ShowError(
                $"Bread could not be initialized.{Environment.NewLine}{Environment.NewLine}{exception.Message}",
                "Bread");
            desktop.Shutdown(1);
            base.OnFrameworkInitializationCompleted();
            return;
        }

        ApplyTheme(_settingsService.Current.General.Theme);
        _viewModel = new MainViewModel(
            _host,
            _logHub,
            confirmDiscard: ConfirmDiscard,
            settingsService: _settingsService,
            startupRegistration: new RegistryStartupRegistration());
        _window = new MainWindow { DataContext = _viewModel };
        desktop.MainWindow = _window;

        _viewModel.SettingsApplied += OnSettingsApplied;
        _viewModel.Settings.PropertyChanged += OnSettingsPropertyChanged;
        _viewModel.ToggleWindowRequested += OnToggleWindowRequested;
        _viewModel.CriticalErrorRaised += OnCriticalErrorRaised;
        _viewModel.UpdateAvailableRaised += OnUpdateAvailableRaised;
        _viewModel.PendingApprovalRaised += OnPendingApprovalRaised;
        _viewModel.PropertyChanged += OnViewModelPropertyChanged;

        _window.Opened += OnWindowOpened;
        _window.Show();
        CreateTrayIcon();

        // Capture starts according to the persisted preference; emulation is always explicit.
        _viewModel.Initialize();
        // Apply the persisted setup scenario (gamepad passthrough) and open the first-run
        // wizard for a profile that has never finished setup.
        _viewModel.ApplySetupOnStartup();
        SyncTrayState();
        _ = _viewModel.CheckForUpdatesOnStartupAsync();
        if (_settingsService.Current.General.StartMinimized && !_viewModel.Setup.IsOpen)
        {
            _window.HideToTray();
        }

        base.OnFrameworkInitializationCompleted();
    }

    private void OnShutdownRequested(object? sender, ShutdownRequestedEventArgs e)
    {
        _window?.PrepareForExit();
    }

    private void OnDesktopExit(object? sender, ControlledApplicationLifetimeExitEventArgs e)
    {
        Cleanup();
    }

    private void Cleanup()
    {
        if (_cleanedUp)
        {
            return;
        }

        _cleanedUp = true;
        if (_desktop is not null)
        {
            _desktop.ShutdownRequested -= OnShutdownRequested;
            _desktop.Exit -= OnDesktopExit;
        }

        if (_viewModel is not null)
        {
            _viewModel.SettingsApplied -= OnSettingsApplied;
            _viewModel.Settings.PropertyChanged -= OnSettingsPropertyChanged;
            _viewModel.ToggleWindowRequested -= OnToggleWindowRequested;
            _viewModel.CriticalErrorRaised -= OnCriticalErrorRaised;
            _viewModel.UpdateAvailableRaised -= OnUpdateAvailableRaised;
            _viewModel.PendingApprovalRaised -= OnPendingApprovalRaised;
            _viewModel.PropertyChanged -= OnViewModelPropertyChanged;
        }

        if (_window is not null)
        {
            _window.Opened -= OnWindowOpened;
            _window.PrepareForExit();
        }

        _hotkeys?.Dispose();
        _hotkeys = null;
        _tray?.Dispose();
        _tray = null;
        _viewModel?.Dispose();
        _viewModel = null;
        _host?.Dispose();
        _host = null;
        _logHub?.Dispose();
        _logHub = null;
        _settingsService = null;
        _singleInstance?.Dispose();
        _singleInstance = null;
    }

    private void LogSettingsLoadResult()
    {
        if (_logHub is null || _settingsService is null)
        {
            return;
        }

        var logger = _logHub.CreateLogger<App>();
        if (_settingsService.LastLoadRecoveredFromBackup)
        {
            logger.LogWarning("{Message}", _settingsService.LastLoadError);
        }
        else if (!string.IsNullOrWhiteSpace(_settingsService.LastLoadError))
        {
            logger.LogWarning("Persisted settings could not be used; defaults loaded. {Error}", _settingsService.LastLoadError);
        }
    }

    private void OnWindowOpened(object? sender, EventArgs e)
    {
        if (_window is null || _viewModel is null)
        {
            return;
        }

        try
        {
            _hotkeys = new GlobalHotkeyManager(_window);
            _hotkeys.Pressed += OnHotkeyPressed;
            RegisterHotkeys();
        }
        catch (Exception exception)
        {
            _logHub?.CreateLogger<App>().LogError(exception, "Global hotkey manager could not initialize");
            _viewModel.SetHotkeyStatus($"Global hotkeys are unavailable: {exception.Message}");
        }
    }

    private void OnHotkeyPressed(object? sender, HotkeyAction action) =>
        _viewModel?.HandleHotkeyAction(action);

    private void RegisterHotkeys()
    {
        if (_hotkeys is null || _viewModel is null || _settingsService is null)
        {
            return;
        }

        var logger = _logHub?.CreateLogger<App>();
        var settings = _settingsService.Current;
        var results = _hotkeys.RegisterAll(settings);
        if (!settings.Hotkeys.Enabled)
        {
            _viewModel.SetHotkeyStatus("Global hotkeys are disabled in Settings.");
            return;
        }

        var registered = results.Where(result => result.Registered).ToList();
        var failed = results.Where(result => !result.Registered).ToList();
        if (registered.Count == 0 && failed.Count == 0)
        {
            var message = "No global hotkeys are bound. Assign chords in Settings and save.";
            _viewModel.SetHotkeyStatus(message);
            return;
        }

        var status = $"{registered.Count} global hotkey(s) active";
        if (failed.Count > 0)
        {
            status += $". {failed.Count} unavailable: " +
                string.Join("; ", failed.Select(result =>
                    $"{result.Action} ({result.Gesture.Normalized}): {result.Error ?? "registration failed"}"));
            foreach (var result in failed)
            {
                logger?.LogWarning(
                    "Global hotkey {Action} ({Gesture}) was not registered: {Error}",
                    result.Action,
                    result.Gesture.Normalized,
                    result.Error ?? "registration failed");
            }
        }
        else
        {
            status += ".";
        }

        logger?.LogInformation("Registered {Count} global hotkey(s)", registered.Count);
        _viewModel.SetHotkeyStatus(status);
    }

    private void CreateTrayIcon()
    {
        if (_window is null || _viewModel is null)
        {
            return;
        }

        try
        {
            _tray = new TrayIconService(
                "Bread",
                () => RunOnUi(() => _window.ShowFromTray()),
                () => RunOnUi(() => _viewModel.ToggleEmulationFromUi()),
                () => RunOnUi(() => _viewModel.StopEmulationFromUi()),
                () => RunOnUi(() => _viewModel.TogglePauseTranslationFromUi()),
                () => RunOnUi(() => _viewModel.EmergencyStopFromUi()),
                () => RunOnUi(ExitFromTray));
        }
        catch (Exception exception)
        {
            _logHub?.CreateLogger<App>().LogWarning(exception, "The system tray icon could not be created");
        }
    }

    private void ExitFromTray()
    {
        _window?.PrepareForExit();
        _desktop?.Shutdown();
    }

    private void OnSettingsApplied(object? sender, AppSettings settings)
    {
        void Apply()
        {
            ApplyTheme(settings.General.Theme);
            RegisterHotkeys();
            SyncTrayState();
        }

        RunOnUi(Apply);
    }

    /// <summary>
    /// Previews the theme as soon as the Settings selection changes (or is reverted), before Save.
    /// Saving still applies the persisted theme through <see cref="OnSettingsApplied"/>.
    /// </summary>
    private void OnSettingsPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName != nameof(SettingsViewModel.Theme) || sender is not SettingsViewModel settings)
        {
            return;
        }

        var theme = settings.Theme;
        RunOnUi(() => ApplyTheme(theme));
    }

    private void ApplyTheme(string theme)
    {
        try
        {
            ThemeService.Apply(theme);
        }
        catch (Exception exception)
        {
            _logHub?.CreateLogger<App>().LogWarning(exception, "Applying theme {Theme} failed", theme);
        }
    }

    private void OnToggleWindowRequested(object? sender, EventArgs e) => _window?.ToggleVisibilityFromTray();

    private void OnCriticalErrorRaised(object? sender, string message) =>
        _tray?.ShowCriticalError("Bread", message);

    private void OnUpdateAvailableRaised(object? sender, string message) =>
        _tray?.ShowUpdateAvailable("Bread update available", message);

    private void OnPendingApprovalRaised(object? sender, string message) =>
        _tray?.ShowPendingApproval("Bread integration approval requested", message);

    private void OnViewModelPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName is nameof(MainViewModel.IsEmulationStarted)
            or nameof(MainViewModel.IsTranslationPaused)
            or nameof(MainViewModel.TrayStatusText))
        {
            SyncTrayState();
        }
    }

    private void SyncTrayState()
    {
        if (_tray is null || _viewModel is null)
        {
            return;
        }

        _tray.UpdateState(_viewModel.IsEmulationStarted, _viewModel.IsTranslationPaused);
        _tray.UpdateStatus(_viewModel.TrayStatusText);
    }

    private void OnSecondInstanceActivation()
    {
        try
        {
            Dispatcher.UIThread.Post(() => _window?.ShowFromTray());
        }
        catch (TaskCanceledException)
        {
        }
    }

    private void RunOnUi(Action action)
    {
        if (Dispatcher.UIThread.CheckAccess())
        {
            action();
        }
        else
        {
            Dispatcher.UIThread.Post(action);
        }
    }

    private static bool ConfirmDiscard(string message) =>
        NativeMessageBox.ConfirmDiscard(message, "Bread");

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

            NativeMessageBox.ShowWarning(
                "The virtual controller driver is still not available after installation. Check the activity log or run Bread as administrator and try again.",
                "Bread");
            return 1;
        }
        catch (Exception exception)
        {
            logHub.CreateLogger<App>().LogError(exception, "Installing the virtual controller driver failed");
            NativeMessageBox.ShowError(
                $"The virtual controller driver could not be installed.{Environment.NewLine}{Environment.NewLine}{exception.Message}",
                "Bread");
            return 1;
        }
        finally
        {
            host?.Dispose();
            logHub.Dispose();
        }
    }
}

