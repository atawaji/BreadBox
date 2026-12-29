namespace Bread.Core.Input;

using Bread.Core.Analog;
using Bread.Core.Domain;

/// <summary>The kind of controller control resolved from a mapping target.</summary>
public enum ResolvedTargetKind
{
    None,
    Button,
    Dpad,
    Trigger,
    Axis,
    Rotation,
}

/// <summary>The controller control resolved from a mapping target.</summary>
public readonly record struct ResolvedTarget(ResolvedTargetKind Kind, uint ControlId)
{
    public bool IsValid => Kind != ResolvedTargetKind.None;
}

/// <summary>
/// Single source of truth for translating layout-independent controller semantic ids
/// (for example <c>Pad.FaceSouth</c>) and legacy display labels into concrete Xbox
/// controls. Shared by mapping validation and runtime execution.
/// </summary>
public static class MappingTargetSemantics
{
    private static readonly Dictionary<string, XboxButton> ButtonBySemantic = new(StringComparer.OrdinalIgnoreCase)
    {
        ["Pad.FaceSouth"] = XboxButton.A,
        ["Pad.FaceEast"] = XboxButton.B,
        ["Pad.FaceWest"] = XboxButton.X,
        ["Pad.FaceNorth"] = XboxButton.Y,
        ["Pad.LeftShoulder"] = XboxButton.LeftBumper,
        ["Pad.RightShoulder"] = XboxButton.RightBumper,
        ["Pad.MenuBack"] = XboxButton.Back,
        ["Pad.MenuStart"] = XboxButton.Start,
        ["Pad.SystemGuide"] = XboxButton.Guide,
        ["Pad.LeftStickClick"] = XboxButton.LeftThumb,
        ["Pad.RightStickClick"] = XboxButton.RightThumb,
    };

    private static readonly Dictionary<string, XboxDpadDirection> DpadBySemantic = new(StringComparer.OrdinalIgnoreCase)
    {
        ["Pad.DPadUp"] = XboxDpadDirection.Up,
        ["Pad.DPadDown"] = XboxDpadDirection.Down,
        ["Pad.DPadLeft"] = XboxDpadDirection.Left,
        ["Pad.DPadRight"] = XboxDpadDirection.Right,
    };

    private static readonly Dictionary<string, XboxTrigger> TriggerBySemantic = new(StringComparer.OrdinalIgnoreCase)
    {
        ["Pad.LeftTrigger"] = XboxTrigger.Left,
        ["Pad.RightTrigger"] = XboxTrigger.Right,
    };

    private static readonly Dictionary<string, XboxAxis> AxisBySemantic = new(StringComparer.OrdinalIgnoreCase)
    {
        ["Pad.LeftStickX"] = XboxAxis.X,
        ["Pad.LeftStickY"] = XboxAxis.Y,
        ["Pad.RightStickX"] = XboxAxis.Rx,
        ["Pad.RightStickY"] = XboxAxis.Ry,
    };

    private static readonly Dictionary<string, (uint Code, AnalogStickId Stick, FullRotationDirection Direction)> RotationBySemantic =
        new(StringComparer.OrdinalIgnoreCase)
        {
            ["Pad.LeftStickRotateClockwise"] = (1, AnalogStickId.Left, FullRotationDirection.Clockwise),
            ["Pad.LeftStickRotateCounterClockwise"] = (2, AnalogStickId.Left, FullRotationDirection.CounterClockwise),
            ["Pad.RightStickRotateClockwise"] = (3, AnalogStickId.Right, FullRotationDirection.Clockwise),
            ["Pad.RightStickRotateCounterClockwise"] = (4, AnalogStickId.Right, FullRotationDirection.CounterClockwise),
        };

    private static readonly Dictionary<uint, (AnalogStickId Stick, FullRotationDirection Direction)> RotationByCode =
        RotationBySemantic.Values.ToDictionary(value => value.Code, value => (value.Stick, value.Direction));

    private static readonly Dictionary<string, string> SemanticByLabel = new(StringComparer.OrdinalIgnoreCase)
    {
        ["A"] = "Pad.FaceSouth",
        ["×"] = "Pad.FaceSouth",
        ["B"] = "Pad.FaceEast",
        ["○"] = "Pad.FaceEast",
        ["X"] = "Pad.FaceWest",
        ["□"] = "Pad.FaceWest",
        ["Y"] = "Pad.FaceNorth",
        ["△"] = "Pad.FaceNorth",
        ["LB"] = "Pad.LeftShoulder",
        ["L1"] = "Pad.LeftShoulder",
        ["RB"] = "Pad.RightShoulder",
        ["R1"] = "Pad.RightShoulder",
        ["LT"] = "Pad.LeftTrigger",
        ["L2"] = "Pad.LeftTrigger",
        ["RT"] = "Pad.RightTrigger",
        ["R2"] = "Pad.RightTrigger",
        ["View"] = "Pad.MenuBack",
        ["Create"] = "Pad.MenuBack",
        ["Menu"] = "Pad.MenuStart",
        ["Options"] = "Pad.MenuStart",
        ["Xbox"] = "Pad.SystemGuide",
        ["PS"] = "Pad.SystemGuide",
        ["LS"] = "Pad.LeftStickClick",
        ["L3 Click"] = "Pad.LeftStickClick",
        ["RS"] = "Pad.RightStickClick",
        ["R3 Click"] = "Pad.RightStickClick",
        ["D-pad Up"] = "Pad.DPadUp",
        ["▲"] = "Pad.DPadUp",
        ["D-pad Down"] = "Pad.DPadDown",
        ["▼"] = "Pad.DPadDown",
        ["D-pad Left"] = "Pad.DPadLeft",
        ["◀"] = "Pad.DPadLeft",
        ["D-pad Right"] = "Pad.DPadRight",
        ["▶"] = "Pad.DPadRight",
        ["Left Stick X"] = "Pad.LeftStickX",
        ["Left Stick Y"] = "Pad.LeftStickY",
        ["Right Stick X"] = "Pad.RightStickX",
        ["Right Stick Y"] = "Pad.RightStickY",
        ["Left Stick Rotate Clockwise"] = "Pad.LeftStickRotateClockwise",
        ["Left Stick Rotate CounterClockwise"] = "Pad.LeftStickRotateCounterClockwise",
        ["Right Stick Rotate Clockwise"] = "Pad.RightStickRotateClockwise",
        ["Right Stick Rotate CounterClockwise"] = "Pad.RightStickRotateCounterClockwise",
    };

    /// <summary>Resolves the semantic id of <paramref name="action"/> from its semantic id or legacy label.</summary>
    public static string? ResolveSemanticId(TargetAction action)
    {
        if (!string.IsNullOrWhiteSpace(action.SemanticId))
        {
            return action.SemanticId.Trim();
        }

        if (!string.IsNullOrWhiteSpace(action.Label)
            && SemanticByLabel.TryGetValue(action.Label.Trim(), out var semantic))
        {
            return semantic;
        }

        return null;
    }

    /// <summary>Attempts to resolve <paramref name="action"/> into a concrete controller control.</summary>
    public static bool TryResolve(TargetAction action, out ResolvedTarget target)
    {
        target = default;
        var semantic = ResolveSemanticId(action);
        if (semantic is null)
        {
            return false;
        }

        if (ButtonBySemantic.TryGetValue(semantic, out var button))
        {
            target = new ResolvedTarget(ResolvedTargetKind.Button, (uint)button);
            return true;
        }

        if (DpadBySemantic.TryGetValue(semantic, out var dpad))
        {
            target = new ResolvedTarget(ResolvedTargetKind.Dpad, (uint)dpad);
            return true;
        }

        if (TriggerBySemantic.TryGetValue(semantic, out var trigger))
        {
            target = new ResolvedTarget(ResolvedTargetKind.Trigger, (uint)trigger);
            return true;
        }

        if (AxisBySemantic.TryGetValue(semantic, out var axis))
        {
            target = new ResolvedTarget(ResolvedTargetKind.Axis, (uint)axis);
            return true;
        }

        if (RotationBySemantic.TryGetValue(semantic, out var rotation))
        {
            target = new ResolvedTarget(ResolvedTargetKind.Rotation, rotation.Code);
            return true;
        }

        return false;
    }

    /// <summary>Decodes a full-rotation control code into its stick and direction.</summary>
    public static bool TryDecodeRotation(
        uint controlId,
        out AnalogStickId stick,
        out FullRotationDirection direction)
    {
        if (RotationByCode.TryGetValue(controlId, out var rotation))
        {
            stick = rotation.Stick;
            direction = rotation.Direction;
            return true;
        }

        stick = AnalogStickId.Left;
        direction = FullRotationDirection.Clockwise;
        return false;
    }

    /// <summary>Gets the stable control code for a stick rotation direction.</summary>
    public static uint GetRotationControlId(AnalogStickId stick, FullRotationDirection direction)
    {
        foreach (var pair in RotationBySemantic)
        {
            if (pair.Value.Stick == stick && pair.Value.Direction == direction)
            {
                return pair.Value.Code;
            }
        }

        return 1;
    }

    /// <summary>Gets whether <paramref name="semanticId"/> names a supported controller target.</summary>
    public static bool IsKnownSemanticId(string semanticId) =>
        ButtonBySemantic.ContainsKey(semanticId)
        || DpadBySemantic.ContainsKey(semanticId)
        || TriggerBySemantic.ContainsKey(semanticId)
        || AxisBySemantic.ContainsKey(semanticId)
        || RotationBySemantic.ContainsKey(semanticId);

    /// <summary>Gets the target action type expected for a resolved control kind.</summary>
    public static TargetActionType ToActionType(ResolvedTargetKind kind) => kind switch
    {
        ResolvedTargetKind.Button => TargetActionType.VirtualGamepadButton,
        ResolvedTargetKind.Dpad => TargetActionType.VirtualGamepadDpad,
        ResolvedTargetKind.Trigger => TargetActionType.VirtualGamepadTrigger,
        ResolvedTargetKind.Axis => TargetActionType.VirtualGamepadAxis,
        ResolvedTargetKind.Rotation => TargetActionType.VirtualGamepadFullRotation,
        _ => TargetActionType.KeyboardKey,
    };

    /// <summary>Gets the semantic ids for all supported targets of <paramref name="kind"/>.</summary>
    public static IEnumerable<string> GetSemanticIds(ResolvedTargetKind kind) => kind switch
    {
        ResolvedTargetKind.Button => ButtonBySemantic.Keys,
        ResolvedTargetKind.Dpad => DpadBySemantic.Keys,
        ResolvedTargetKind.Trigger => TriggerBySemantic.Keys,
        ResolvedTargetKind.Axis => AxisBySemantic.Keys,
        ResolvedTargetKind.Rotation => RotationBySemantic.Keys,
        _ => Array.Empty<string>(),
    };
}
