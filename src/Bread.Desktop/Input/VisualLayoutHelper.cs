namespace Bread.Desktop.Input;

using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Media;
using System.Xml.Linq;
using Bread.Core.Input;

/// <summary>
/// Helper for laying out overlay items around controller elements.
/// </summary>
public interface IControllerVisualLayoutHelper
{
    void ArrangeOverlayItems(
        IEnumerable<Bread.Core.Input.VisualMappingOverlayItem> items,
        List<(double Width, double Height)> labelSizes,
        (double X, double Y, double Width, double Height) viewport);
}

/// <summary>
/// Default implementation of <see cref="IControllerVisualLayoutHelper"/>.
/// </summary>
public sealed class DefaultControllerVisualLayoutHelper : IControllerVisualLayoutHelper
{
    public void ArrangeOverlayItems(
        IEnumerable<Bread.Core.Input.VisualMappingOverlayItem> items,
        List<(double Width, double Height)> labelSizes,
        (double X, double Y, double Width, double Height) viewport)
    {
        // Simple left/right column layout: left elements go to left column, right elements to right column
        var leftItems = items.Where(i => i.IsLeftColumn).ToList();
        var rightItems = items.Where(i => !i.IsLeftColumn).ToList();

        ArrangeColumn(leftItems, labelSizes, viewport, isLeft: true);
        ArrangeColumn(rightItems, labelSizes, viewport, isLeft: false);
    }

    private static void ArrangeColumn(
        List<Bread.Core.Input.VisualMappingOverlayItem> items,
        List<(double Width, double Height)> labelSizes,
        (double X, double Y, double Width, double Height) viewport,
        bool isLeft)
    {
        var y = viewport.Y + 20;
        var x = isLeft ? viewport.X + 10 : viewport.X + viewport.Width - 10 - 200;

        for (var i = 0; i < items.Count; i++)
        {
            var item = items[i];
            var size = labelSizes[i];

            item.X = isLeft ? viewport.X + 10 : viewport.X + viewport.Width - 10 - size.Width;
            item.Y = y;

            y += size.Height + 12;
        }
    }
}

/// <summary>
/// Computes overlay anchor positions from interaction points.
/// </summary>
public static class ControllerVisualAnchorPositions
{
    public static Dictionary<string, (double X, double Y)> FromInteractionPoints(
        IEnumerable<(string Id, double X, double Y)> points)
    {
        var result = new Dictionary<string, (double X, double Y)>(StringComparer.OrdinalIgnoreCase);
        foreach (var (id, x, y) in points)
        {
            result[id] = (x, y);
        }
        return result;
    }
}

/// <summary>
/// Service for loading controller visual SVG files.
/// </summary>
public interface IControllerVisualLoader
{
    bool TryLoad(Bread.Core.Input.ControllerVisualLayoutDescriptor layout, out AlignedVisualLayout aligned);
}

/// <summary>
/// Result of loading a controller visual layout.
/// </summary>
public sealed class AlignedVisualLayout
{
    public ImageSource Image { get; set; } = null!;
    public Size Viewport { get; set; }
    public Transform? InteractionLayerTransform { get; set; }
    public XElement? SvgRoot { get; set; }
}
