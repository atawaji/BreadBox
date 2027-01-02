namespace Bread.Desktop.Services;

using Avalonia;
using Avalonia.Controls;
using Avalonia.Media.Imaging;

/// <summary>
/// System tray icon and context menu. Every menu item is wired to a real callback supplied
/// by the application (no placeholder entries); the status line mirrors live host state.
/// </summary>
public sealed class TrayIconService : IDisposable
{
    private const int MaxTooltipLength = 63;

    private readonly TrayIcon _trayIcon;
    private readonly NativeMenu _menu;
    private readonly NativeMenuItem _statusItem;
    private readonly NativeMenuItem _startItem;
    private readonly NativeMenuItem _stopItem;
    private readonly NativeMenuItem _pauseItem;
    private readonly NativeMenuItem _emergencyItem;
    private bool _disposed;

    public TrayIconService(
        string applicationName,
        Action open,
        Action toggleEmulation,
        Action stopEmulation,
        Action togglePause,
        Action emergencyStop,
        Action exit)
    {
        ArgumentNullException.ThrowIfNull(open);
        ArgumentNullException.ThrowIfNull(toggleEmulation);
        ArgumentNullException.ThrowIfNull(stopEmulation);
        ArgumentNullException.ThrowIfNull(togglePause);
        ArgumentNullException.ThrowIfNull(emergencyStop);
        ArgumentNullException.ThrowIfNull(exit);

        _menu = new NativeMenu();
        _statusItem = new NativeMenuItem("Bread - starting") { IsEnabled = false };
        _startItem = new NativeMenuItem("Start Emulation");
        _stopItem = new NativeMenuItem("Stop Emulation");
        _pauseItem = new NativeMenuItem("Pause Translation");
        _emergencyItem = new NativeMenuItem("Emergency Stop (release controls)");
        var openItem = new NativeMenuItem("Open Bread");
        var exitItem = new NativeMenuItem("Exit");

        openItem.Click += (_, _) => open();
        _startItem.Click += (_, _) => toggleEmulation();
        _stopItem.Click += (_, _) => stopEmulation();
        _pauseItem.Click += (_, _) => togglePause();
        _emergencyItem.Click += (_, _) => emergencyStop();
        exitItem.Click += (_, _) => exit();

        _menu.Items.Add(_statusItem);
        _menu.Items.Add(new NativeMenuItemSeparator());
        _menu.Items.Add(openItem);
        _menu.Items.Add(_startItem);
        _menu.Items.Add(_stopItem);
        _menu.Items.Add(_pauseItem);
        _menu.Items.Add(_emergencyItem);
        _menu.Items.Add(new NativeMenuItemSeparator());
        _menu.Items.Add(exitItem);

        var icon = UiAssets.LoadWindowIcon("/Assets/app.ico");
        _trayIcon = new TrayIcon
        {
            Icon = icon,
            ToolTipText = Truncate(applicationName),
            Menu = _menu,
            IsVisible = true,
        };
        _trayIcon.Clicked += (_, _) => open();

        var application = Application.Current;
        if (application is not null)
        {
            TrayIcon.SetIcons(application, new TrayIcons { _trayIcon });
        }

        UpdateState(emulationStarted: false, translationPaused: false);
        UpdateStatus($"{applicationName} - idle");
    }

    public NativeMenuItem StatusItem => _statusItem;

    public NativeMenuItem StartItem => _startItem;

    public NativeMenuItem StopItem => _stopItem;

    public NativeMenuItem PauseItem => _pauseItem;

    public NativeMenuItem EmergencyItem => _emergencyItem;

    public void UpdateState(bool emulationStarted, bool translationPaused)
    {
        if (_disposed)
        {
            return;
        }

        _startItem.IsEnabled = !emulationStarted;
        _stopItem.IsEnabled = emulationStarted;
        _pauseItem.IsEnabled = emulationStarted;
        _pauseItem.IsChecked = translationPaused;
        _emergencyItem.IsEnabled = emulationStarted;
    }

    public void UpdateStatus(string status)
    {
        if (_disposed)
        {
            return;
        }

        var text = string.IsNullOrWhiteSpace(status) ? "Bread" : status.Trim();
        _statusItem.Header = text;
        _trayIcon.ToolTipText = Truncate(text);
    }

    public void ShowCriticalError(string title, string message) => ShowNotice(title, message);

    public void ShowUpdateAvailable(string title, string message) => ShowNotice(title, message);

    public void ShowPendingApproval(string title, string message) => ShowNotice(title, message);

    private void ShowNotice(string title, string message)
    {
        if (_disposed)
        {
            return;
        }

        _statusItem.Header = string.IsNullOrWhiteSpace(message) ? title : $"{title}: {message}";
        _trayIcon.ToolTipText = Truncate(string.IsNullOrWhiteSpace(message) ? title : $"{title} - {message}");
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        _trayIcon.IsVisible = false;
        var application = Application.Current;
        if (application is not null)
        {
            var icons = TrayIcon.GetIcons(application);
            icons?.Remove(_trayIcon);
        }

        _trayIcon.Dispose();
    }

    private static string Truncate(string text)
    {
        if (text.Length <= MaxTooltipLength)
        {
            return text;
        }

        return text[..(MaxTooltipLength - 1)] + "\u2026";
    }
}
