namespace Bread.Core.Input;

using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Linq;
using Bread.Core.Domain;

/// <summary>
/// The kind of visual highlight applied to a controller or keyboard element.
/// </summary>
public enum ControllerVisualHighlightKind
{
    None,
    Hover,
    Selected,
    Pressed,
    Mapped,
    ChordSecondary,
}

/// <summary>
/// The state of a single visual element in a controller or keyboard diagram.
/// </summary>
public sealed class VisualElementState
{
    public VisualElementState(string elementId)
    {
        ElementId = elementId ?? throw new ArgumentNullException(nameof(elementId));
    }

    public string ElementId { get; }

    public ControllerVisualHighlightKind Highlight { get; set; } = ControllerVisualHighlightKind.None;

    public bool IsDimmed { get; set; }

    public bool IsChordPart => Highlight == ControllerVisualHighlightKind.ChordSecondary;
}

/// <summary>
/// A point-in-time snapshot of the visual scene for a controller or keyboard diagram.
/// </summary>
public sealed class VisualSceneState
{
    public VisualSceneState()
    {
        Elements = new ObservableCollection<VisualElementState>();
    }

    public ObservableCollection<VisualElementState> Elements { get; }

    public VisualElementState? GetElement(string elementId) =>
        Elements.FirstOrDefault(e => e.ElementId == elementId);

    public void SetElement(string elementId, ControllerVisualHighlightKind highlight, bool isDimmed = false)
    {
        var el = GetElement(elementId);
        if (el is null)
        {
            el = new VisualElementState(elementId);
            Elements.Add(el);
        }

        el.Highlight = highlight;
        el.IsDimmed = isDimmed;
    }

    public void Clear()
    {
        Elements.Clear();
    }
}

/// <summary>
/// Describes a controller visual layout: the SVG file, element positions, and mapping
/// between SVG element IDs and semantic control IDs.
/// </summary>
public sealed class ControllerVisualLayoutDescriptor
{
    public ControllerVisualLayoutDescriptor(
        string layoutId,
        string displayName,
        string controllerFamily,
        string svgFileName,
        double viewBoxWidth,
        double viewBoxHeight,
        IReadOnlyList<ControllerVisualControlDefinition> controls)
    {
        LayoutId = layoutId ?? throw new ArgumentNullException(nameof(layoutId));
        DisplayName = displayName ?? throw new ArgumentNullException(nameof(displayName));
        ControllerFamily = controllerFamily ?? throw new ArgumentNullException(nameof(controllerFamily));
        SvgFileName = svgFileName ?? throw new ArgumentNullException(nameof(svgFileName));
        ViewBoxWidth = viewBoxWidth;
        ViewBoxHeight = viewBoxHeight;
        Controls = controls ?? throw new ArgumentNullException(nameof(controls));
    }

    public string LayoutId { get; }

    public string DisplayName { get; }

    public string ControllerFamily { get; }

    /// <summary>SVG resource path for the controller artwork.</summary>
    public string SvgFileName { get; }

    public double ViewBoxWidth { get; }

    public double ViewBoxHeight { get; }

    public IReadOnlyList<ControllerVisualControlDefinition> Controls { get; }

    public ControllerVisualControlDefinition? FindByControlId(string controlId) =>
        Controls.FirstOrDefault(c => c.ControlId == controlId);

    public ControllerVisualControlDefinition? FindByElementId(string elementId) =>
        Controls.FirstOrDefault(c => c.ElementId == elementId);
}

/// <summary>
/// A single control definition in a controller visual layout.
/// </summary>
public sealed class ControllerVisualControlDefinition
{
    public ControllerVisualControlDefinition(
        string controlId,
        string elementId,
        string semanticId,
        string displayLabel,
        ControllerControlType controlType,
        double centerX,
        double centerY,
        double radiusX,
        double radiusY,
        ControllerControl? axisPair = null,
        ControllerControl? axisPairY = null,
        bool isLeftSide = false)
    {
        ControlId = controlId ?? throw new ArgumentNullException(nameof(controlId));
        ElementId = elementId ?? throw new ArgumentNullException(nameof(elementId));
        SemanticId = semanticId ?? throw new ArgumentNullException(nameof(semanticId));
        DisplayLabel = displayLabel ?? throw new ArgumentNullException(nameof(displayLabel));
        ControlType = controlType;
        CenterX = centerX;
        CenterY = centerY;
        RadiusX = radiusX;
        RadiusY = radiusY;
        AxisPair = axisPair;
        AxisPairY = axisPairY;
        IsLeftSide = isLeftSide;
    }

    public string ControlId { get; }

    /// <summary>SVG element ID for hit-testing.</summary>
    public string ElementId { get; }

    public string SemanticId { get; }

    public string DisplayLabel { get; }

    public ControllerControlType ControlType { get; }

    public double CenterX { get; }

    public double CenterY { get; }

    public double RadiusX { get; }

    public double RadiusY { get; }

    /// <summary>Optional horizontal (X) axis for stick controls.</summary>
    public ControllerControl? AxisPair { get; }

    /// <summary>Optional vertical (Y) axis for stick controls.</summary>
    public ControllerControl? AxisPairY { get; }

    /// <summary>Gets the horizontal or vertical axis control for a stick definition.</summary>
    public ControllerControl? GetAxisControl(bool yAxis) => yAxis ? AxisPairY : AxisPair;

    /// <summary>Gets every axis semantic id owned by this control (both axes for a stick).</summary>
    public IEnumerable<string> GetOwnedTargetSemanticIds()
    {
        if (AxisPair is not null)
        {
            yield return AxisPair.SemanticId;
        }

        if (AxisPairY is not null)
        {
            yield return AxisPairY.SemanticId;
        }
    }

    /// <summary>Gets every axis control id owned by this control.</summary>
    public IEnumerable<string> GetOwnedAxisControlIds()
    {
        if (AxisPair is not null)
        {
            yield return AxisPair.ControlId;
        }

        if (AxisPairY is not null)
        {
            yield return AxisPairY.ControlId;
        }
    }

    public bool IsLeftSide { get; }

    /// <summary>Creates the normalized <see cref="PhysicalInputId"/> for a button press.</summary>
    public PhysicalInputId ToButtonInputId(string deviceId, int nativeCode) =>
        new(deviceId, InputKind.Button, nativeCode, semanticId: SemanticId);

    /// <summary>Creates the normalized <see cref="PhysicalInputId"/> for an axis value.</summary>
    public PhysicalInputId ToAxisInputId(string deviceId, int nativeCode) =>
        new(deviceId, InputKind.Axis, nativeCode, semanticId: SemanticId);
}

/// <summary>
/// A single overlay label item for a mapped controller or keyboard element.
/// </summary>
public sealed class VisualMappingOverlayItem
{
    public VisualMappingOverlayItem(string elementId)
    {
        ElementId = elementId ?? throw new ArgumentNullException(nameof(elementId));
    }

    public string ElementId { get; }

    public string? PrimaryLabel { get; set; }

    public string? SecondaryLabel { get; set; }

    public bool StackPrimaryAndSecondary { get; set; }

    public bool HasExtraMappings { get; set; }

    public string? OverlayToolTip { get; set; }

    public bool IsCombination { get; set; }

    public bool IsLeaderLineVisible { get; set; }

    public double X { get; set; }

    public double Y { get; set; }

    public double EstimatedWidth { get; set; }

    public double EstimatedHeight { get; set; }

    public double LabelX { get; set; }

    public double LabelY { get; set; }

    public bool IsHovered { get; set; }

    public bool IsSelected { get; set; }

    public bool IsDimmed { get; set; }

    public bool IsLeftColumn { get; set; }
}

/// <summary>
/// The label mode for overlay labels (action summary vs physical control vs both).
/// </summary>
public enum ControllerMappingOverlayLabelMode
{
    ActionSummary,
    PhysicalControl,
    ActionAndPhysical,
}

/// <summary>
/// A snapshot of a composed overlay label for a mapped element.
/// </summary>
public sealed class VisualMappingOverlayLabelSnapshot
{
    public VisualMappingOverlayLabelSnapshot(
        string primaryLabel,
        string? secondaryLabel,
        bool stackPrimaryAndSecondary,
        bool hasExtraMappings,
        string? overlayToolTip,
        bool isCombination,
        bool isLeftColumn)
    {
        PrimaryLabel = primaryLabel ?? throw new ArgumentNullException(nameof(primaryLabel));
        SecondaryLabel = secondaryLabel;
        StackPrimaryAndSecondary = stackPrimaryAndSecondary;
        HasExtraMappings = hasExtraMappings;
        OverlayToolTip = overlayToolTip;
        IsCombination = isCombination;
        IsLeftColumn = isLeftColumn;
    }

    public string PrimaryLabel { get; }

    public string? SecondaryLabel { get; }

    public bool StackPrimaryAndSecondary { get; }

    public bool HasExtraMappings { get; }

    public string? OverlayToolTip { get; }

    public bool IsCombination { get; }

    public bool IsLeftColumn { get; }
}

/// <summary>
/// Composes overlay label snapshots from mapping entries.
/// </summary>
public interface IVisualMappingOverlayLabelComposer
{
    VisualMappingOverlayLabelSnapshot Compose(
        string elementId,
        IReadOnlyList<InputMapping> elementMappings,
        IReadOnlyList<InputMapping> allMappings,
        string? selectedElementName,
        ControllerMappingOverlayLabelMode mode,
        bool showSecondary);
}

/// <summary>
/// Default implementation of <see cref="IVisualMappingOverlayLabelComposer"/>.
/// </summary>
public sealed class DefaultVisualMappingOverlayLabelComposer : IVisualMappingOverlayLabelComposer
{
    public VisualMappingOverlayLabelSnapshot Compose(
        string elementId,
        IReadOnlyList<InputMapping> elementMappings,
        IReadOnlyList<InputMapping> allMappings,
        string? selectedElementName,
        ControllerMappingOverlayLabelMode mode,
        bool showSecondary)
    {
        var primary = elementMappings.Count > 0
            ? FormatPrimaryLabel(elementMappings[0], mode)
            : string.Empty;

        var secondary = showSecondary && elementMappings.Count > 1
            ? FormatSecondaryLabel(elementMappings, mode)
            : null;

        var isCombination = elementMappings.Count > 1;
        var isLeftColumn = IsLeftColumnElement(elementId);

        return new VisualMappingOverlayLabelSnapshot(
            primaryLabel: primary,
            secondaryLabel: secondary,
            stackPrimaryAndSecondary: isCombination && showSecondary,
            hasExtraMappings: elementMappings.Count > 2,
            overlayToolTip: BuildToolTip(elementMappings, mode),
            isCombination: isCombination,
            isLeftColumn: isLeftColumn);
    }

    private static string FormatPrimaryLabel(InputMapping mapping, ControllerMappingOverlayLabelMode mode)
    {
        return mode switch
        {
            ControllerMappingOverlayLabelMode.PhysicalControl => mapping.SourceInputId.SemanticId ?? mapping.SourceInputId.NativeCode.ToString(),
            ControllerMappingOverlayLabelMode.ActionAndPhysical => mapping.TargetAction.ControlId.ToString(),
            _ => mapping.TargetAction.Label ?? mapping.TargetAction.ControlId.ToString(),
        };
    }

    private static string? FormatSecondaryLabel(IReadOnlyList<InputMapping> mappings, ControllerMappingOverlayLabelMode mode)
    {
        if (mappings.Count <= 1) return null;

        var labels = mappings
            .Skip(1)
            .Take(2)
            .Select(m => FormatPrimaryLabel(m, mode));

        return string.Join(" + ", labels);
    }

    private static string BuildToolTip(IReadOnlyList<InputMapping> mappings, ControllerMappingOverlayLabelMode mode)
    {
        var lines = new List<string>();
        foreach (var m in mappings)
        {
            lines.Add($"{m.SourceInputId} -> {m.TargetAction}");
        }
        return string.Join("\n", lines);
    }

    private static bool IsLeftColumnElement(string elementId)
    {
        var id = elementId.ToLowerInvariant();
        return id.Contains("left") || id.Contains("l_") || id.Contains("lt") || id.Contains("lb") || id.Contains("dpad_left");
    }
}

/// <summary>
/// Service for loading controller visual layouts (SVG files, element positions).
/// </summary>
public interface IControllerVisualLayoutSource
{
    ControllerVisualLayoutDescriptor GetActiveLayout();

    IReadOnlyList<ControllerVisualLayoutDescriptor> GetAvailableLayouts();
}

/// <summary>
/// Default implementation of <see cref="IControllerVisualLayoutSource"/>.
/// </summary>
public sealed class DefaultControllerVisualLayoutSource : IControllerVisualLayoutSource
{
    private readonly List<ControllerVisualLayoutDescriptor> _layouts = new();

    public DefaultControllerVisualLayoutSource()
    {
        // Register default layouts
        _layouts.Add(CreateXboxLayout());
        _layouts.Add(CreateDualSenseLayout());
    }

    public ControllerVisualLayoutDescriptor GetActiveLayout() =>
        _layouts.Count > 0 ? _layouts[0] : throw new InvalidOperationException("No controller visual layouts available.");

    public IReadOnlyList<ControllerVisualLayoutDescriptor> GetAvailableLayouts() => _layouts;

    private static ControllerVisualLayoutDescriptor CreateXboxLayout()
    {
        var controls = new List<ControllerVisualControlDefinition>
        {
            new("dpad_up", "dpad_up", "Pad.DPadUp", "D-Up", ControllerControlType.DpadDirection, 2.75, 5.5, 0.6, 0.6),
            new("dpad_down", "dpad_down", "Pad.DPadDown", "D-Down", ControllerControlType.DpadDirection, 2.75, 7.25, 0.6, 0.6),
            new("dpad_left", "dpad_left", "Pad.DPadLeft", "D-Left", ControllerControlType.DpadDirection, 2.0, 6.375, 0.6, 0.6),
            new("dpad_right", "dpad_right", "Pad.DPadRight", "D-Right", ControllerControlType.DpadDirection, 3.5, 6.375, 0.6, 0.6),
            new("face_a", "face_a", "Pad.FaceSouth", "A", ControllerControlType.FaceButton, 6.25, 6.0, 0.65, 0.65),
            new("face_b", "face_b", "Pad.FaceEast", "B", ControllerControlType.FaceButton, 7.0, 6.75, 0.65, 0.65),
            new("face_x", "face_x", "Pad.FaceWest", "X", ControllerControlType.FaceButton, 5.5, 6.75, 0.65, 0.65),
            new("face_y", "face_y", "Pad.FaceNorth", "Y", ControllerControlType.FaceButton, 6.25, 7.5, 0.65, 0.65),
            new("left_bumper", "left_bumper", "Pad.LeftShoulder", "LB", ControllerControlType.ShoulderButton, 1.75, 1.5, 0.8, 0.45, isLeftSide: true),
            new("right_bumper", "right_bumper", "Pad.RightShoulder", "RB", ControllerControlType.ShoulderButton, 7.25, 1.5, 0.8, 0.45),
            new("left_trigger", "left_trigger", "Pad.LeftTrigger", "LT", ControllerControlType.Trigger, 1.0, 0.75, 1.1, 0.5, isLeftSide: true),
            new("right_trigger", "right_trigger", "Pad.RightTrigger", "RT", ControllerControlType.Trigger, 8.0, 0.75, 1.1, 0.5),
            new("view", "view", "Pad.MenuBack", "View", ControllerControlType.MenuButton, 3.5, 3.25, 0.5, 0.5),
            new("menu", "menu", "Pad.MenuStart", "Menu", ControllerControlType.MenuButton, 5.5, 3.25, 0.5, 0.5),
            new("guide", "guide", "Pad.SystemGuide", "Xbox", ControllerControlType.SystemButton, 5.5, 2.25, 0.6, 0.6),
            new("left_stick", "left_stick", "Pad.LeftStick", "LS", ControllerControlType.Stick, 3.25, 4.5, 1.1, 1.1),
            new("right_stick", "right_stick", "Pad.RightStick", "RS", ControllerControlType.Stick, 6.75, 6.375, 1.1, 1.1),
            new("left_stick_click", "left_stick_click", "Pad.LeftStickClick", "LS Click", ControllerControlType.StickClick, 3.25, 4.5, 1.1, 1.1),
            new("right_stick_click", "right_stick_click", "Pad.RightStickClick", "RS Click", ControllerControlType.StickClick, 6.75, 6.375, 1.1, 1.1),
        };

        return new ControllerVisualLayoutDescriptor(
            "xbox", "Xbox Controller", "Xbox",
            "xbox-controller.svg",
            viewBoxWidth: 10.0, viewBoxHeight: 9.0,
            controls);
    }

    private static ControllerVisualLayoutDescriptor CreateDualSenseLayout()
    {
        var controls = new List<ControllerVisualControlDefinition>
        {
            new("dpad_up", "dpad_up", "Pad.DPadUp", "▲", ControllerControlType.DpadDirection, 2.25, 5.75, 0.6, 0.6),
            new("dpad_down", "dpad_down", "Pad.DPadDown", "▼", ControllerControlType.DpadDirection, 2.25, 7.5, 0.6, 0.6),
            new("dpad_left", "dpad_left", "Pad.DPadLeft", "◀", ControllerControlType.DpadDirection, 1.5, 6.625, 0.6, 0.6),
            new("dpad_right", "dpad_right", "Pad.DPadRight", "▶", ControllerControlType.DpadDirection, 3.0, 6.625, 0.6, 0.6),
            new("face_cross", "face_cross", "Pad.FaceSouth", "×", ControllerControlType.FaceButton, 6.25, 6.25, 0.65, 0.65),
            new("face_circle", "face_circle", "Pad.FaceEast", "○", ControllerControlType.FaceButton, 7.0, 7.0, 0.65, 0.65),
            new("face_square", "face_square", "Pad.FaceWest", "□", ControllerControlType.FaceButton, 5.5, 7.0, 0.65, 0.65),
            new("face_triangle", "face_triangle", "Pad.FaceNorth", "△", ControllerControlType.FaceButton, 6.25, 7.75, 0.65, 0.65),
            new("left_bumper", "left_bumper", "Pad.LeftShoulder", "L1", ControllerControlType.ShoulderButton, 1.5, 1.5, 0.8, 0.45, isLeftSide: true),
            new("right_bumper", "right_bumper", "Pad.RightShoulder", "R1", ControllerControlType.ShoulderButton, 7.5, 1.5, 0.8, 0.45),
            new("left_trigger", "left_trigger", "Pad.LeftTrigger", "L2", ControllerControlType.Trigger, 0.75, 0.75, 1.1, 0.5, isLeftSide: true),
            new("right_trigger", "right_trigger", "Pad.RightTrigger", "R2", ControllerControlType.Trigger, 8.25, 0.75, 1.1, 0.5),
            new("create", "create", "Pad.MenuBack", "Create", ControllerControlType.MenuButton, 3.0, 3.5, 0.55, 0.55),
            new("options", "options", "Pad.MenuStart", "Options", ControllerControlType.MenuButton, 6.0, 3.5, 0.55, 0.55),
            new("ps_button", "ps_button", "Pad.SystemGuide", "PS", ControllerControlType.SystemButton, 5.5, 2.5, 0.6, 0.6),
            new("left_stick", "left_stick", "Pad.LeftStick", "L3", ControllerControlType.Stick, 2.75, 4.75, 1.1, 1.1),
            new("right_stick", "right_stick", "Pad.RightStick", "R3", ControllerControlType.Stick, 7.25, 6.625, 1.1, 1.1),
            new("left_stick_click", "left_stick_click", "Pad.LeftStickClick", "L3 Click", ControllerControlType.StickClick, 2.75, 4.75, 1.1, 1.1),
            new("right_stick_click", "right_stick_click", "Pad.RightStickClick", "R3 Click", ControllerControlType.StickClick, 7.25, 6.625, 1.1, 1.1),
            new("touchpad", "touchpad", "Pad.Touchpad", "Touchpad", ControllerControlType.Touchpad, 4.5, 1.5, 2.5, 0.9),
        };

        return new ControllerVisualLayoutDescriptor(
            "dualsense", "DualSense Controller", "PlayStation",
            "dualsense-controller.svg",
            viewBoxWidth: 10.0, viewBoxHeight: 9.0,
            controls);
    }
}

/// <summary>
/// Service for highlighting controller visual elements based on selection, hover, and mapping state.
/// </summary>
public interface IControllerVisualHighlightService
{
    VisualSceneState CurrentScene { get; }

    void UpdateContext(string? hoveredElementId, string? selectedElementName, IEnumerable<InputMapping> mappings);

    event PropertyChangedEventHandler? PropertyChanged;
}

/// <summary>
/// Default implementation of <see cref="IControllerVisualHighlightService"/>.
/// </summary>
public sealed class DefaultControllerVisualHighlightService : IControllerVisualHighlightService
{
    private readonly VisualSceneState _scene = new();

    public VisualSceneState CurrentScene => _scene;

    public event PropertyChangedEventHandler? PropertyChanged;

    public void UpdateContext(string? hoveredElementId, string? selectedElementName, IEnumerable<InputMapping> mappings)
    {
        _scene.Clear();

        var mappingDict = new Dictionary<string, InputMapping>(StringComparer.OrdinalIgnoreCase);
        foreach (var m in mappings)
        {
            mappingDict[m.SourceInputId.SemanticId ?? m.SourceInputId.NativeCode.ToString()] = m;
        }

        if (!string.IsNullOrEmpty(hoveredElementId))
        {
            _scene.SetElement(hoveredElementId, ControllerVisualHighlightKind.Hover);
        }

        if (!string.IsNullOrEmpty(selectedElementName))
        {
            _scene.SetElement(selectedElementName, ControllerVisualHighlightKind.Selected);
        }

        foreach (var kv in mappingDict)
        {
            if (_scene.GetElement(kv.Key) is { } el && el.Highlight == ControllerVisualHighlightKind.None)
            {
                _scene.SetElement(kv.Key, ControllerVisualHighlightKind.Mapped);
            }
        }

        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(CurrentScene)));
    }
}

/// <summary>
/// The category of a keyboard key, used for visual styling and layout grouping.
/// </summary>
public enum KeyCategory
{
    Alphanumeric,
    Modifier,
    Lock,
    Toggle,
    Navigation,
    Numpad,
    Function,
    Media,
    Space,
}

/// <summary>
/// Definition of a single key in a keyboard layout.
/// </summary>
public sealed class KeyboardKeyDefinition
{
    public KeyboardKeyDefinition(
        string keyId,
        InputKey inputKey,
        int scanCode,
        string displayLabel,
        string? secondaryLabel,
        double x,
        double y,
        double width,
        double height,
        int row,
        int column,
        KeyCategory category,
        bool isLeftSide = false)
    {
        KeyId = keyId ?? throw new ArgumentNullException(nameof(keyId));
        InputKey = inputKey;
        ScanCode = scanCode;
        DisplayLabel = displayLabel ?? throw new ArgumentNullException(nameof(displayLabel));
        SecondaryLabel = secondaryLabel;
        X = x;
        Y = y;
        Width = width;
        Height = height;
        Row = row;
        Column = column;
        Category = category;
        IsLeftSide = isLeftSide;
    }

    public string KeyId { get; }
    public InputKey InputKey { get; }
    public int ScanCode { get; }
    public string DisplayLabel { get; }
    public string? SecondaryLabel { get; }
    public double X { get; }
    public double Y { get; }
    public double Width { get; }
    public double Height { get; }
    public int Row { get; }
    public int Column { get; }
    public KeyCategory Category { get; }
    public bool IsLeftSide { get; }

    public PhysicalInputId ToPhysicalInputId(string deviceId) =>
        new(deviceId, InputKind.Key, ScanCode, semanticId: $"Key.{InputKey}");
}

/// <summary>
/// A complete keyboard layout definition.
/// </summary>
public sealed class KeyboardLayoutDefinition
{
    public KeyboardLayoutDefinition(
        string layoutId,
        string displayName,
        IReadOnlyList<KeyboardKeyDefinition> keys)
    {
        LayoutId = layoutId ?? throw new ArgumentNullException(nameof(layoutId));
        DisplayName = displayName ?? throw new ArgumentNullException(displayName);
        Keys = keys ?? throw new ArgumentNullException(nameof(keys));
    }

    public string LayoutId { get; }
    public string DisplayName { get; }
    public IReadOnlyList<KeyboardKeyDefinition> Keys { get; }

    public KeyboardKeyDefinition? FindByKeyId(string keyId) =>
        Keys.FirstOrDefault(k => k.KeyId == keyId);

    public KeyboardKeyDefinition? FindByInputKey(InputKey inputKey) =>
        Keys.FirstOrDefault(k => k.InputKey == inputKey);

    public KeyboardKeyDefinition? FindByScanCode(int scanCode) =>
        Keys.FirstOrDefault(k => k.ScanCode == scanCode);

    public IReadOnlyList<KeyboardKeyDefinition> FindByCategory(KeyCategory category) =>
        Keys.Where(k => k.Category == category).ToList();

    public double MaxX => Keys.Count > 0 ? Keys.Max(k => k.X + k.Width) : 0;
    public double MaxY => Keys.Count > 0 ? Keys.Max(k => k.Y + k.Height) : 0;
}

/// <summary>
/// The type of a controller control.
/// </summary>
public enum ControllerControlType
{
    FaceButton,
    DpadDirection,
    ShoulderButton,
    Trigger,
    Stick,
    StickClick,
    MenuButton,
    SystemButton,
    Touchpad,
    TouchpadClick,
    Other,
}

/// <summary>
/// Definition of a single control on a controller layout.
/// </summary>
public sealed class ControllerLayoutDefinition
{
    public ControllerLayoutDefinition(
        string layoutId,
        string displayName,
        string controllerFamily,
        string svgFileName,
        double viewBoxWidth,
        double viewBoxHeight,
        IReadOnlyList<ControllerVisualControlDefinition> controls)
    {
        LayoutId = layoutId ?? throw new ArgumentNullException(nameof(layoutId));
        DisplayName = displayName ?? throw new ArgumentNullException(displayName);
        ControllerFamily = controllerFamily ?? throw new ArgumentNullException(nameof(controllerFamily));
        SvgFileName = svgFileName ?? throw new ArgumentNullException(nameof(svgFileName));
        ViewBoxWidth = viewBoxWidth;
        ViewBoxHeight = viewBoxHeight;
        Controls = controls ?? throw new ArgumentNullException(nameof(controls));
    }

    public string LayoutId { get; }
    public string DisplayName { get; }
    public string ControllerFamily { get; }
    public string SvgFileName { get; }
    public double ViewBoxWidth { get; }
    public double ViewBoxHeight { get; }
    public IReadOnlyList<ControllerVisualControlDefinition> Controls { get; }

    public ControllerVisualControlDefinition? FindByControlId(string controlId) =>
        Controls.FirstOrDefault(c => c.ControlId == controlId);

    public ControllerVisualControlDefinition? FindBySemanticId(string semanticId) =>
        Controls.FirstOrDefault(c => c.SemanticId == semanticId);

    public IReadOnlyList<ControllerVisualControlDefinition> FindByType(ControllerControlType type) =>
        Controls.Where(c => c.ControlType == type).ToList();
}

/// <summary>
/// Registry of available keyboard and controller layouts.
/// </summary>
public sealed class VisualLayoutRegistry
{
    private readonly Dictionary<string, KeyboardLayoutDefinition> _keyboardLayouts = new();
    private readonly Dictionary<string, ControllerLayoutDefinition> _controllerLayouts = new();

    public void Register(KeyboardLayoutDefinition layout)
    {
        ArgumentNullException.ThrowIfNull(layout);
        _keyboardLayouts[layout.LayoutId] = layout;
    }

    public void Register(ControllerLayoutDefinition layout)
    {
        ArgumentNullException.ThrowIfNull(layout);
        _controllerLayouts[layout.LayoutId] = layout;
    }

    public KeyboardLayoutDefinition? GetKeyboardLayout(string layoutId) =>
        _keyboardLayouts.TryGetValue(layoutId, out var layout) ? layout : null;

    public ControllerLayoutDefinition? GetControllerLayout(string layoutId) =>
        _controllerLayouts.TryGetValue(layoutId, out var layout) ? layout : null;

    public IReadOnlyList<KeyboardLayoutDefinition> KeyboardLayouts =>
        _keyboardLayouts.Values.ToList();

    public IReadOnlyList<ControllerLayoutDefinition> ControllerLayouts =>
        _controllerLayouts.Values.ToList();

    public bool HasKeyboardLayout(string layoutId) => _keyboardLayouts.ContainsKey(layoutId);
    public bool HasControllerLayout(string layoutId) => _controllerLayouts.ContainsKey(layoutId);
}

/// <summary>
/// Represents an axis pair (X/Y) for a stick, where two controls share semantics.
/// </summary>
public sealed class ControllerControl
{
    public ControllerControl(string controlId, string semanticId, string displayLabel, ControllerControlType controlType)
    {
        ControlId = controlId;
        SemanticId = semanticId;
        DisplayLabel = displayLabel;
        ControlType = controlType;
    }

    public string ControlId { get; }
    public string SemanticId { get; }
    public string DisplayLabel { get; }
    public ControllerControlType ControlType { get; }
}
