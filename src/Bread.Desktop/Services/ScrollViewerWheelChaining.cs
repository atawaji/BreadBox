namespace Bread.Desktop.Services;

using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.VisualTree;

/// <summary>
/// Lets the mouse wheel keep moving the page when a nested scroll area (a capped list, a
/// multiline text box, a column editor) has reached its end. Stock behavior stops the wheel
/// at the inner ScrollViewer, so pages with inner lists appeared to ignore the wheel.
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

        InputElement.PointerWheelChangedEvent.AddClassHandler<ScrollViewer>(
            OnPreviewWheel,
            RoutingStrategies.Tunnel,
            handledEventsToo: false);
    }

    private static void OnPreviewWheel(ScrollViewer viewer, PointerWheelEventArgs e)
    {
        if (e.Handled || e.Delta.Y == 0)
        {
            return;
        }

        var delta = (int)Math.Round(e.Delta.Y * 120.0);
        if (CanScroll(viewer, delta))
        {
            return;
        }

        for (var current = viewer.GetVisualParent(); current is not null; current = current.GetVisualParent())
        {
            if (current is ScrollViewer ancestor && CanScroll(ancestor, delta))
            {
                var step = Math.Max(48d, ancestor.Viewport.Height * 0.12);
                ScrollBy(ancestor, delta, step);
                e.Handled = true;
                return;
            }
        }
    }

    /// <summary>True when the viewer can move vertically in the direction of <paramref name="delta"/>.</summary>
    public static bool CanScroll(ScrollViewer viewer, int delta)
    {
        ArgumentNullException.ThrowIfNull(viewer);
        var scrollableHeight = Math.Max(0, viewer.Extent.Height - viewer.Viewport.Height);
        if (scrollableHeight <= 0)
        {
            return false;
        }

        // Sub-pixel slack: scrolling to the end can leave the offset a tiny fraction below
        // the extent, which would otherwise keep swallowing the wheel at the end.
        const double tolerance = 0.5;
        return delta < 0
            ? viewer.Offset.Y < scrollableHeight - tolerance
            : viewer.Offset.Y > tolerance;
    }

    internal static void ScrollBy(ScrollViewer viewer, int delta, double step)
    {
        var scrollableHeight = Math.Max(0, viewer.Extent.Height - viewer.Viewport.Height);
        var target = Math.Clamp(
            viewer.Offset.Y - (Math.Sign(delta) * step),
            0,
            scrollableHeight);
        viewer.Offset = new Vector(viewer.Offset.X, target);
    }
}
