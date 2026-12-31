namespace Bread.Desktop.Services;

using System.Drawing;
using System.Windows.Forms;

/// <summary>
/// System tray icon and context menu. Every menu item is wired to a real callback supplied
/// by the application (no placeholder entries); the status line mirrors live host state.
/// </summary>
public sealed class TrayIconService : IDisposable
{
    private const int MaxTooltipLength = 63;

    private readonly NotifyIcon _notifyIcon;
    private readonly ContextMenuStrip _menu;
    private readonly ToolStripMenuItem _statusItem;
    private readonly ToolStripMenuItem _startItem;
    private readonly ToolStripMenuItem _stopItem;
    private readonly ToolStripMenuItem _pauseItem;
    private readonly ToolStripMenuItem _emergencyItem;
    private readonly Icon? _icon;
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

        _menu = new ContextMenuStrip();
        _statusItem = new ToolStripMenuItem("Bread - starting") { Enabled = false };
        _startItem = new ToolStripMenuItem("Start Emulation");
        _stopItem = new ToolStripMenuItem("Stop Emulation");
        _pauseItem = new ToolStripMenuItem("Pause Translation") { CheckOnClick = false };
        _emergencyItem = new ToolStripMenuItem("Emergency Stop (release controls)");
        var openItem = new ToolStripMenuItem("Open Bread");
        var exitItem = new ToolStripMenuItem("Exit");

        openItem.Click += (_, _) => open();
        _startItem.Click += (_, _) => toggleEmulation();
        _stopItem.Click += (_, _) => stopEmulation();
        _pauseItem.Click += (_, _) => togglePause();
        _emergencyItem.Click += (_, _) => emergencyStop();
        exitItem.Click += (_, _) => exit();

        _menu.Items.AddRange(new ToolStripItem[]
        {
            _statusItem,
            new ToolStripSeparator(),
            openItem,
            _startItem,
            _stopItem,
            _pauseItem,
            _emergencyItem,
            new ToolStripSeparator(),
            exitItem,
        });

        try
        {
            _icon = Icon.ExtractAssociatedIcon(Environment.ProcessPath ?? string.Empty);
        }
        catch (Exception)
        {
            _icon = null;
        }

        _notifyIcon = new NotifyIcon
        {
            Icon = _icon ?? SystemIcons.Application,
            Text = Truncate(applicationName),
            ContextMenuStrip = _menu,
            Visible = true,
        };
        _notifyIcon.DoubleClick += (_, _) => open();
        UpdateState(emulationStarted: false, translationPaused: false);
        UpdateStatus($"{applicationName} - idle");
    }

    public ToolStripMenuItem StatusItem => _statusItem;

    public ToolStripMenuItem StartItem => _startItem;

    public ToolStripMenuItem StopItem => _stopItem;

    public ToolStripMenuItem PauseItem => _pauseItem;

    public ToolStripMenuItem EmergencyItem => _emergencyItem;

    public void UpdateState(bool emulationStarted, bool translationPaused)
    {
        if (_disposed)
        {
            return;
        }

        _startItem.Enabled = !emulationStarted;
        _stopItem.Enabled = emulationStarted;
        _pauseItem.Enabled = emulationStarted;
        _pauseItem.Checked = translationPaused;
        _emergencyItem.Enabled = emulationStarted;
    }

    public void UpdateStatus(string status)
    {
        if (_disposed)
        {
            return;
        }

        var text = string.IsNullOrWhiteSpace(status) ? "Bread" : status.Trim();
        // The menu can show the full line; the tray tooltip is capped by the shell.
        _statusItem.Text = text;
        _notifyIcon.Text = Truncate(text);
    }

    public void ShowCriticalError(string title, string message)
    {
        if (_disposed)
        {
            return;
        }

        _notifyIcon.ShowBalloonTip(
            5000,
            title,
            message,
            ToolTipIcon.Error);
    }

    public void ShowUpdateAvailable(string title, string message)
    {
        if (_disposed)
        {
            return;
        }

        _notifyIcon.ShowBalloonTip(
            8000,
            title,
            message,
            ToolTipIcon.Info);
    }

    public void ShowPendingApproval(string title, string message)
    {
        if (_disposed)
        {
            return;
        }

        _notifyIcon.ShowBalloonTip(
            8000,
            title,
            message,
            ToolTipIcon.Info);
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        _notifyIcon.Visible = false;
        _notifyIcon.Dispose();
        _menu.Dispose();
        _icon?.Dispose();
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
