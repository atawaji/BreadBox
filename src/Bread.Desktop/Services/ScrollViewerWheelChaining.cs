namespace Bread.Desktop.Services;

using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;

/// <summary>
/// Lets the mouse wheel keep moving the page when a nested scroll area (a capped list, a
/// multiline text box, a column editor) has reached its end. Stock WPF stops the wheel at the
/// inner ScrollViewer, so pages with inner lists appeared to ignore the wheel.
/// </summary>
public static class ScrollViewerWheelChaining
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
            typeof(ScrollViewer),
            UIElement.PreviewMouseWheelEvent,
            new MouseWheelEventHandler(OnPreviewMouseWheel));
    }

    private static void OnPreviewMouseWheel(object sender, MouseWheelEventArgs e)
    {
        if (e.Handled || sender is not ScrollViewer viewer || e.Delta == 0)
        {
            return;
        }

        // The focused viewer still has room in the wheel direction: leave the event alone so
        // its own MouseWheel handling scrolls it by the standard amount.
        if (CanScroll(viewer, e.Delta))
        {
            return;
        }

        // At the boundary: hand the notch to the nearest ancestor ScrollViewer that can move.
        for (DependencyObject? current = VisualTreeHelper.GetParent(viewer); current is not null; current = VisualTreeHelper.GetParent(current))
        {
            if (current is ScrollViewer ancestor && CanScroll(ancestor, e.Delta))
            {
                var step = Math.Max(48d, ancestor.ViewportHeight * 0.12);
                ancestor.ScrollToVerticalOffset(ancestor.VerticalOffset - (Math.Sign(e.Delta) * step));
                e.Handled = true;
                return;
            }
        }
    }

    /// <summary>True when the viewer can move vertically in the direction of <paramref name="delta"/>.</summary>
    public static bool CanScroll(ScrollViewer viewer, int delta)
    {
        ArgumentNullException.ThrowIfNull(viewer);
        if (viewer.ScrollableHeight <= 0)
        {
            return false;
        }

        // Sub-pixel slack: ScrollToVerticalOffset(ScrollableHeight) can leave the offset a tiny
        // fraction below the extent, which would otherwise keep swallowing the wheel at the end.
        const double tolerance = 0.5;
        return delta < 0
            ? viewer.VerticalOffset < viewer.ScrollableHeight - tolerance
            : viewer.VerticalOffset > tolerance;
    }
}
