namespace Bread.Desktop.Services;

using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.VisualTree;

/// <summary>
/// Sends the mouse wheel over a closed <see cref="ComboBox"/> to the surrounding
/// <see cref="ScrollViewer"/> instead of letting the ComboBox silently cycle its selection.
/// An open dropdown keeps normal wheel behavior so its item list scrolls.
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

        InputElement.PointerWheelChangedEvent.AddClassHandler<ComboBox>(
            OnPreviewWheel,
            RoutingStrategies.Tunnel,
            handledEventsToo: false);
    }

    private static void OnPreviewWheel(ComboBox comboBox, PointerWheelEventArgs e)
    {
        if (comboBox.IsDropDownOpen || e.Delta.Y == 0)
        {
            return;
        }

        e.Handled = true;
        ScrollAncestor(comboBox, (int)Math.Round(e.Delta.Y * 120.0));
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

    private static void ScrollAncestor(Visual start, int delta)
    {
        for (var current = start.GetVisualParent(); current is not null; current = current.GetVisualParent())
        {
            if (current is not ScrollViewer viewer
                || !viewer.IsEnabled
                || !ScrollViewerWheelChaining.CanScroll(viewer, delta))
            {
                continue;
            }

            var step = Math.Max(48d, Math.Max(viewer.Viewport.Height, 0) * 0.12);
            ScrollViewerWheelChaining.ScrollBy(viewer, delta, step);
            return;
        }
    }
}
