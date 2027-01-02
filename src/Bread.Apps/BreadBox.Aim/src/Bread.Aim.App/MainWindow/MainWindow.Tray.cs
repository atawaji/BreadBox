using System.ComponentModel;
using System.IO;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Interop;
using Bread.Aim.Config;
using Bread.Aim.Localization;
using Nextended.Core.Extensions;

namespace Bread.Aim;

/// <summary>
///     Tray icon. With <c>ToggleState.CloseToTray</c> on, closing the window only hides it here (and switches
///     Global Active off); the icon's menu offers Global Active, model, config and the real exit.
/// </summary>
public partial class MainWindow
{
    [DllImport("user32.dll")] private static extern bool SetForegroundWindow(IntPtr hWnd);

    private System.Windows.Forms.NotifyIcon? _tray;
    private ContextMenu? _trayMenu;
    private bool _exiting;

    private void InitTray()
    {
        _tray = new System.Windows.Forms.NotifyIcon
        {
            Text = Title,
            Icon = Environment.ProcessPath is { } exe ? System.Drawing.Icon.ExtractAssociatedIcon(exe) : null,
            Visible = true,
        };
        _tray.MouseClick += (_, e) =>
        {
            if (e.Button == System.Windows.Forms.MouseButtons.Left) ShowFromTray();
            else if (e.Button == System.Windows.Forms.MouseButtons.Right) OpenTrayMenu();
        };
    }

    /// <summary>Closes the app for real, whatever the close-to-tray setting says.</summary>
    internal void ExitApp()
    {
        _exiting = true;
        Close();
    }

    internal void ShowFromTray()
    {
        Show();
        if (WindowState == WindowState.Minimized) WindowState = WindowState.Normal;
        Activate();
    }

    private void Window_Closing(object sender, CancelEventArgs e)
    {
        if (_exiting || !AppConfig.Current.ToggleState.CloseToTray || _tray is null) return;
        e.Cancel = true;
        SetActive(false);
        AppConfig.Current.Save();
        Dispatcher.BeginInvoke(Hide);
    }

    private void OpenTrayMenu()
    {
        var config = AppConfig.Current;
        if (_trayMenu is { IsOpen: true } open)
        {
            open.IsOpen = false;
            return;
        }
        var menu = _trayMenu = new ContextMenu { Placement = PlacementMode.MousePoint };
        menu.Items.Add(Item(Locale.TrayOpen, ShowFromTray));
        menu.Items.Add(Item(Locale.GlobalActive, () => SetActive(!AppConfig.Current.ToggleState.GlobalActive), config.ToggleState.GlobalActive));
        menu.Items.Add(new Separator());
        var models = _fileManager?.Models.Select(m => m).ToList() ?? new List<string>();
        menu.Items.Add(Choice(Locale.Models, models, m => m,
            config.LastLoadedModel, m => LoadModel(m)));
        var configs = _fileManager?.Configs.Select(c => c).ToList() ?? new List<string>();
        menu.Items.Add(Choice(Locale.Configs, configs, c => c,
            Path.GetFileName(config.Path ?? AppConfig.DefaultConfigPath),
            c => LoadConfig(Path.Combine(Path.GetDirectoryName(AppConfig.DefaultConfigPath)!, c))));
        menu.Items.Add(new Separator());
        menu.Items.Add(Item(Locale.TrayExit, ExitApp));
        menu.IsOpen = true;
        if (PresentationSource.FromVisual(menu) is HwndSource source) SetForegroundWindow(source.Handle);
    }

    private static MenuItem Item(string header, Action onClick, bool? isChecked = null)
    {
        var item = new MenuItem { Header = header, IsCheckable = isChecked.HasValue, IsChecked = isChecked == true };
        item.Click += (_, _) => onClick();
        return item;
    }

    /// <summary>A submenu with one entry per value; the current one is ticked.</summary>
    private static MenuItem Choice<T>(string header, IEnumerable<T> values, Func<T, string> name, T? current, Action<T> pick)
    {
        var parent = new MenuItem { Header = header };
        foreach (var value in values)
            parent.Items.Add(Item(name(value), () => pick(value), EqualityComparer<T>.Default.Equals(value, current)));
        parent.IsEnabled = parent.Items.Count > 0;
        return parent;
    }
}
