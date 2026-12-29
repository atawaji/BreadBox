namespace Bread.Core.Input;

using Bread.Core.Domain;

/// <summary>
/// Describes one selectable mouse control. The catalog is the single source of truth shared by
/// validation, runtime routing and the visual mapper. Only controls that Windows Raw Input
/// actually reports for a standard mouse are listed as available by default.
/// </summary>
public sealed record MouseControlDefinition(
    string Id,
    string DisplayName,
    InputKey Key,
    bool IsMovement,
    bool IsAxis,
    bool IsWheel,
    bool IsHorizontalWheel,
    bool AvailableByDefault,
    string DefaultModelBinding,
    string DefaultPartFileName);

/// <summary>
/// Per-profile correction layer for the mouse model. The bundled 3D model binds its parts to
/// mouse controls through <c>info.json</c>; users can hide controls the selected mouse does
/// not expose and remap a control onto a different mesh part when detection is incomplete.
/// </summary>
public sealed class MouseLayoutProfile
{
    /// <summary>Control id (for example <c>Mouse.Left</c>) mapped to a mesh file name.</summary>
    public Dictionary<string, string> PartOverrides { get; } = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>Control ids hidden for this profile (the mouse does not expose them).</summary>
    public HashSet<string> HiddenControls { get; } = new(StringComparer.OrdinalIgnoreCase);

    public MouseLayoutProfile Clone()
    {
        var clone = new MouseLayoutProfile();
        foreach (var pair in PartOverrides)
        {
            clone.PartOverrides[pair.Key] = pair.Value;
        }

        foreach (var id in HiddenControls)
        {
            clone.HiddenControls.Add(id);
        }

        return clone;
    }

    public IReadOnlyList<string> Validate()
    {
        var errors = new List<string>();
        foreach (var pair in PartOverrides)
        {
            if (string.IsNullOrWhiteSpace(pair.Key))
            {
                errors.Add("A mouse layout override has an empty control id.");
            }
            else if (!MouseControls.TryGet(pair.Key, out _))
            {
                errors.Add($"Mouse layout override targets unknown mouse control '{pair.Key}'.");
            }

            if (string.IsNullOrWhiteSpace(pair.Value))
            {
                errors.Add($"Mouse layout override for '{pair.Key}' has an empty model part.");
            }
        }

        foreach (var id in HiddenControls)
        {
            if (!MouseControls.TryGet(id, out _))
            {
                errors.Add($"Mouse layout hides unknown mouse control '{id}'.");
            }
        }

        return errors;
    }
}

/// <summary>
/// Mouse control catalog and stable mouse identity helpers shared by Core, Application and Desktop.
/// </summary>
public static class MouseControls
{
    /// <summary>Wildcard device id used by mappings that apply to whichever mouse is active.</summary>
    public const string DeviceId = "mouse";

    public const string Left = "Mouse.Left";
    public const string Right = "Mouse.Right";
    public const string Middle = "Mouse.Middle";
    public const string Button4 = "Mouse.Button4";
    public const string Button5 = "Mouse.Button5";
    public const string WheelUp = "Mouse.WheelUp";
    public const string WheelDown = "Mouse.WheelDown";
    public const string WheelLeft = "Mouse.WheelLeft";
    public const string WheelRight = "Mouse.WheelRight";
    public const string MoveX = "Mouse.MoveX";
    public const string MoveY = "Mouse.MoveY";

    /// <summary>Pseudo-id used by the on-screen movement control; maps both relative axes.</summary>
    public const string Movement = "Mouse.Movement";

    private static readonly MouseControlDefinition[] Catalog =
    {
        new(Left, "Left button", InputKey.MouseLeftButton, false, false, false, false, true, "mouse:mouse_left", "left_click.obj"),
        new(Right, "Right button", InputKey.MouseRightButton, false, false, false, false, true, "mouse:mouse_right", "right_click.obj"),
        new(Middle, "Middle button", InputKey.MouseMiddleButton, false, false, false, false, true, "mouse:mouse_middle", "wheel_inner.obj"),
        new(Button4, "Side button 4", InputKey.MouseExtraLeft, false, false, false, false, true, "mouse:mouse_4", "button_4.obj"),
        new(Button5, "Side button 5", InputKey.MouseExtraRight, false, false, false, false, true, "mouse:mouse_5", "button_3.obj"),
        new(WheelUp, "Wheel up", InputKey.MouseWheelUp, false, false, true, false, true, "mouse:mouse_scroll_xy", "wheel_outer.obj"),
        new(WheelDown, "Wheel down", InputKey.MouseWheelDown, false, false, true, false, true, "mouse:mouse_scroll_xy", "wheel_outer.obj"),
        new(WheelLeft, "Wheel left", InputKey.MouseWheelLeft, false, false, true, true, false, "mouse:mouse_hscroll", string.Empty),
        new(WheelRight, "Wheel right", InputKey.MouseWheelRight, false, false, true, true, false, "mouse:mouse_hscroll", string.Empty),
        new(MoveX, "Mouse X movement", InputKey.None, true, true, false, false, true, "mouse:mouse_xy", "Touch_Point.obj"),
        new(MoveY, "Mouse Y movement", InputKey.None, true, true, false, false, true, "mouse:mouse_xy", "Touch_Point.obj"),
    };

    /// <summary>All catalog controls, including those unavailable by default (horizontal wheel).</summary>
    public static IReadOnlyList<MouseControlDefinition> All => Catalog;

    public static bool TryGet(string? id, out MouseControlDefinition definition)
    {
        if (!string.IsNullOrWhiteSpace(id))
        {
            foreach (var candidate in Catalog)
            {
                if (string.Equals(candidate.Id, id, StringComparison.OrdinalIgnoreCase))
                {
                    definition = candidate;
                    return true;
                }
            }
        }

        definition = null!;
        return false;
    }

    public static bool IsKnownControlId(string? id) =>
        string.Equals(id, Movement, StringComparison.OrdinalIgnoreCase) || TryGet(id, out _);

    public static bool IsMovementSource(PhysicalInputId source) =>
        MouseControls.IsMouseDevice(source.DeviceId)
        && (string.Equals(source.SemanticId, MoveX, StringComparison.OrdinalIgnoreCase)
            || string.Equals(source.SemanticId, MoveY, StringComparison.OrdinalIgnoreCase));

    public static bool IsMouseDevice(string? deviceId) =>
        !string.IsNullOrEmpty(deviceId)
        && (string.Equals(deviceId, DeviceId, StringComparison.OrdinalIgnoreCase)
            || deviceId.StartsWith("mouse:", StringComparison.OrdinalIgnoreCase));

    /// <summary>Stable per-device key derived from the Raw Input device path / hardware id.</summary>
    public static string GetDeviceKey(Mouse mouse) => GetDeviceKey((InputDevice)mouse);

    /// <summary>Stable per-device key for any device-shaped input (movement events carry the base type).</summary>
    public static string GetDeviceKey(InputDevice device)
    {
        ArgumentNullException.ThrowIfNull(device);
        if (!string.IsNullOrWhiteSpace(device.HardwareID))
        {
            return device.HardwareID;
        }

        if (!string.IsNullOrWhiteSpace(device.StrongName))
        {
            return "mouse:" + device.StrongName;
        }

        return "mouse:unidentified";
    }

    /// <summary>Stable state-store device id for a physical mouse.</summary>
    public static string GetStateDeviceId(Mouse mouse) => "mouse:" + GetDeviceKey(mouse);

    public static PhysicalInputId ToPhysicalInputId(MouseControlDefinition definition, string? deviceId = null)
    {
        ArgumentNullException.ThrowIfNull(definition);
        var id = string.IsNullOrWhiteSpace(deviceId) ? DeviceId : deviceId;
        return new PhysicalInputId(id, definition.IsAxis ? InputKind.Axis : InputKind.Button, (int)definition.Key, definition.Id);
    }

    /// <summary>Builds the source identity for a discrete mouse input reported through <see cref="InputKey"/>.</summary>
    public static PhysicalInputId ButtonSource(InputKey key, string? deviceId = null)
    {
        var id = string.IsNullOrWhiteSpace(deviceId) ? DeviceId : deviceId;
        var semantic = SemanticFromInputKey(key);
        return new PhysicalInputId(id, InputKind.Button, (int)key, semantic);
    }

    /// <summary>Maps Raw Input mouse <see cref="InputKey"/> values onto catalog semantic ids.</summary>
    public static string? SemanticFromInputKey(InputKey key) => key switch
    {
        InputKey.MouseLeftButton => Left,
        InputKey.MouseRightButton => Right,
        InputKey.MouseMiddleButton => Middle,
        InputKey.MouseExtraLeft => Button4,
        InputKey.MouseExtraRight => Button5,
        InputKey.MouseWheelUp => WheelUp,
        InputKey.MouseWheelDown => WheelDown,
        InputKey.MouseWheelLeft => WheelLeft,
        InputKey.MouseWheelRight => WheelRight,
        InputKey.MouseMoveLeft => "Mouse.MoveLeft",
        InputKey.MouseMoveRight => "Mouse.MoveRight",
        InputKey.MouseMoveUp => "Mouse.MoveUp",
        InputKey.MouseMoveDown => "Mouse.MoveDown",
        _ => null,
    };

    /// <summary>Resolves the catalog definition for a source semantic id, if it is a discrete control.</summary>
    public static bool TryGetBySemantic(string? semanticId, out MouseControlDefinition definition)
    {
        if (TryGet(semanticId, out definition))
        {
            return true;
        }

        definition = null!;
        return false;
    }
}
