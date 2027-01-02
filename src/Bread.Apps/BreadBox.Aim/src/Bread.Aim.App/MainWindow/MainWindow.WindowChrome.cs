using System.Security.Principal;
using System.Windows;
using System.Windows.Input;
using Bread.Aim.Localization;
using Bread.Aim.UI.UILibrary;
using Bread.Aim.UI.Visuality;
using Nextended.Core.Extensions;

namespace Bread.Aim;

public partial class MainWindow
{
    private void Window_Loaded(object sender, RoutedEventArgs e)
    {
        UpdateAdminButton();
    }

    private void Window_Closed(object? sender, EventArgs e)
    {
        // Cleanup is wired in the constructor's Closed handler.
    }

    private void Window_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        // Skip DragMove for interactive controls — DragMove blocks the message loop synchronously,
        // so inner controls never see their MouseUp and Click never fires.
        if (e.OriginalSource is DependencyObject d && IsInsideInteractiveControl(d))
            return;
        try { DragMove(); }
        catch { /* DragMove can throw if mouse-state shifted under us; nothing actionable */ }
    }

    private static bool IsInsideInteractiveControl(DependencyObject node)
    {
        for (int i = 0; i < 32 && node is not null; i++)
        {
            switch (node)
            {
                case AKeyChanger:
                case System.Windows.Controls.Primitives.ButtonBase:
                case System.Windows.Controls.Primitives.Thumb:
                case System.Windows.Controls.Primitives.Popup:
                case System.Windows.Controls.Primitives.TextBoxBase:
                case System.Windows.Controls.Slider:
                case System.Windows.Controls.ComboBox:
                case System.Windows.Controls.ComboBoxItem:
                case System.Windows.Controls.ListBox:
                case System.Windows.Controls.ListBoxItem:
                case System.Windows.Controls.MenuItem:
                case System.Windows.Controls.PasswordBox:
                case System.Windows.Controls.Primitives.ScrollBar:
                    return true;
            }
            node = (node is System.Windows.Media.Visual or System.Windows.Media.Media3D.Visual3D)
                ? System.Windows.Media.VisualTreeHelper.GetParent(node)
                : System.Windows.LogicalTreeHelper.GetParent(node);
        }
        return false;
    }

    private void Minimize_Click(object sender, RoutedEventArgs e)
    {
        WindowState = WindowState.Minimized;
    }

    private void Exit_Click(object sender, RoutedEventArgs e)
    {
        ExitApp();
    }

    /// <summary>
    ///     Relaunches BreadBox Aim with admin rights via ShellExecute "runas". Visible in the
    ///     topbar only when the current process isn't already elevated.
    /// </summary>
    private void RestartAsAdminButton_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            var exe = Environment.ProcessPath ?? System.Diagnostics.Process.GetCurrentProcess().MainModule?.FileName;
            if (string.IsNullOrEmpty(exe))
            {
                new NoticeBar(Locale.ResolveExePathFailed, 4000).Show();
                return;
            }
            var psi = new System.Diagnostics.ProcessStartInfo
            {
                FileName = exe,
                Arguments = App.RestartArgument,
                UseShellExecute = true,
                Verb = "runas",
            };
            System.Diagnostics.Process.Start(psi);
            ExitApp();
        }
        catch (System.ComponentModel.Win32Exception)
        {
            new NoticeBar(Locale.UacDeclined, 3000).Show();
        }
        catch (Exception ex)
        {
            new NoticeBar(Locale.RestartAsAdminFailedFormat.FormatWith(ex.Message), 5000).Show();
        }
    }

    private static bool IsElevated()
    {
        try
        {
            using var identity = WindowsIdentity.GetCurrent();
            return new WindowsPrincipal(identity).IsInRole(WindowsBuiltInRole.Administrator);
        }
        catch
        {
            return false;
        }
    }

    private void UpdateAdminButton()
    {
        if (RestartAsAdminButton is null) return;
        RestartAsAdminButton.Visibility = IsElevated() ? Visibility.Collapsed : Visibility.Visible;
    }
}
