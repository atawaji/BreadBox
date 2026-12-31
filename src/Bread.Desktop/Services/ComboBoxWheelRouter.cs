namespace Bread.Desktop.Services;

using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;

/// <summary>
/// Sends the mouse wheel over a closed <see cref="ComboBox"/> to the surrounding
/// <see cref="ScrollViewer"/> instead of letting the ComboBox silently cycle its selection.
/// WPF's stock ComboBox handles <c>MouseWheel</c> even while the dropdown is closed, which makes
/// pages feel unscrollable whenever the pointer crosses a selector and can change a setting by
/// accident. An open dropdown keeps normal wheel behavior so its item list scrolls.
/// </summary>
public static class ComboBoxWheelRouter
{
    private static int _registered;

    /// <summary>Installs the process-wide class handler. Safe to call more than once.</summary>
    public static void Register()
    {
        if (Interlocked.Exchange(ref _registered, 1) == 1)
        {
            return;
        }

        EventManager.RegisterClassHandler(
            typeof(ComboBox),
            UIElement.PreviewMouseWheelEvent,
            new MouseWheelEventHandler(OnPreviewMouseWheel));
    }

    private static void OnPreviewMouseWheel(object sender, MouseWheelEventArgs e)
    {
        if (sender is not ComboBox comboBox || comboBox.IsDropDownOpen || e.Delta == 0)
        {
            return;
        }

        // Swallow the preview so the ComboBox's own class handler never sees the wheel, then
        // scroll the closest ancestor that can actually move.
        e.Handled = true;
        ScrollAncestor(comboBox, e.Delta);
    }

    /// <summary>
    /// Routes one wheel notch away from a closed ComboBox. Returns true when the wheel was
    /// consumed (even if no ancestor could scroll), false when the dropdown is open and should
    /// keep native behavior.
    /// </summary>
    public static bool Route(ComboBox comboBox, int delta)
    {
        ArgumentNullException.ThrowIfNull(comboBox);
        if (comboBox.IsDropDownOpen || delta == 0)
        {
            return false;
        }

        ScrollAncestor(comboBox, delta);
        return true;
    }

    private static void ScrollAncestor(DependencyObject start, int delta)
    {
        for (DependencyObject? current = VisualTreeHelper.GetParent(start); current is not null; current = VisualTreeHelper.GetParent(current))
        {
            // Skip viewers that have no room left in the wheel direction, so a ComboBox inside a
            // nested scroll area chains to the page at the boundary like any other wheel input.
            if (current is not ScrollViewer viewer
                || !viewer.IsEnabled
                || !ScrollViewerWheelChaining.CanScroll(viewer, delta))
            {
                continue;
            }

            var step = Math.Max(48d, Math.Max(viewer.ViewportHeight, 0) * 0.12);
            viewer.ScrollToVerticalOffset(viewer.VerticalOffset - (Math.Sign(delta) * step));
            return;
        }
    }
}
