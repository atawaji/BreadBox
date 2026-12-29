namespace Bread.Core.Testing;

using Bread.Core.Domain;
using Bread.Core.Emulation;
using Bread.Core.Input;
using Bread.Core.Preset;

/// <summary>One physical input reading captured for the controller tester.</summary>
public sealed record PhysicalInputReading(
    string InputId,
    string DeviceId,
    string SemanticId,
    bool IsPressed,
    double AnalogValue,
    bool IsAnalog)
{
    public string DisplayName => ControllerTestFormatting.DescribePhysicalInput(SemanticId, InputId);
}

/// <summary>Physical input state routed to one virtual controller slot.</summary>
public sealed record ControllerPhysicalState(
    string PhysicalGamepadId,
    IReadOnlyList<PhysicalInputReading> Inputs)
{
    public static ControllerPhysicalState Empty { get; } =
        new(string.Empty, Array.Empty<PhysicalInputReading>());

    public bool HasPressedInput => Inputs.Any(input => input.IsPressed || input.AnalogValue != 0);
}

/// <summary>
/// Complete virtual controller output for one slot. Raw values match the XInput/virtual bus
/// contract; normalized helpers expose the same values on a -1..1 or 0..1 scale.
/// </summary>
public sealed record ControllerVirtualState(
    uint ButtonsMask,
    int DpadMask,
    byte LeftTrigger,
    byte RightTrigger,
    short LeftStickX,
    short LeftStickY,
    short RightStickX,
    short RightStickY)
{
    public static ControllerVirtualState Neutral { get; } = new(0, 0, 0, 0, 0, 0, 0, 0);

    public bool IsButtonPressed(XboxButton button) => (ButtonsMask & (uint)button) != 0;

    public bool IsDpadPressed(XboxDpadDirection direction) => (DpadMask & (int)direction) != 0;

    public double NormalizedLeftTrigger => LeftTrigger / 255.0;

    public double NormalizedRightTrigger => RightTrigger / 255.0;

    public double NormalizedLeftStickX => NormalizeAxis(LeftStickX);

    public double NormalizedLeftStickY => NormalizeAxis(LeftStickY);

    public double NormalizedRightStickX => NormalizeAxis(RightStickX);

    public double NormalizedRightStickY => NormalizeAxis(RightStickY);

    /// <summary>Maps a signed 16-bit stick axis onto the -1..1 normalized range.</summary>
    public static double NormalizeAxis(short raw) =>
        raw < 0 ? Math.Max(-1.0, raw / 32768.0) : Math.Min(1.0, raw / 32767.0);
}

/// <summary>Attribution of one active virtual control to the physical input that drove it.</summary>
public sealed record ControllerInputAttribution(
    string VirtualControlId,
    string VirtualControlLabel,
    string Source,
    string SourceId,
    string DeviceKey,
    string PhysicalInputId,
    string PhysicalInputLabel);

/// <summary>One live test sample for a virtual controller slot.</summary>
public sealed record ControllerTestFrame(
    uint SlotNumber,
    long Sequence,
    long TimestampTicks,
    string ControllerName,
    string ControllerIdentity,
    string ControllerLayoutId,
    string ControllerLayoutName,
    bool IsEmulationStarted,
    bool IsVirtualControllerConnected,
    bool IsSimulated,
    ControllerPhysicalState Physical,
    ControllerVirtualState Virtual,
    IReadOnlyList<ControllerInputAttribution> Attribution);

/// <summary>One recorded event in a controller test recording.</summary>
/// <param name="OffsetMs">Offset from the start of the recording in milliseconds.</param>
/// <param name="Frame">Captured frame state at the time of the event.</param>
public sealed record ControllerTestEvent(double OffsetMs, ControllerTestFrame Frame);

/// <summary>
/// A bounded controller test recording. Recordings live only in memory and are replayed in
/// <see cref="SimulatedReplayPlayer"/>; replay never writes to real virtual controllers.
/// </summary>
public sealed record ControllerTestRecording(
    uint SlotNumber,
    long StartTimestampTicks,
    double DurationMs,
    long TicksPerSecond,
    bool IsTruncated,
    IReadOnlyList<ControllerTestEvent> Events);

/// <summary>Latest view of one slot for the testing UI.</summary>
public sealed record ControllerTestSlotSnapshot(
    uint SlotNumber,
    ControllerTestFrame? Frame,
    double UpdateRateHz);

/// <summary>Formats control and input identities consistently across host, UI and reports.</summary>
public static class ControllerTestFormatting
{
    private static readonly Dictionary<string, string> ButtonSemantics = new(StringComparer.OrdinalIgnoreCase)
    {
        ["Pad.FaceSouth"] = "A",
        ["Pad.FaceEast"] = "B",
        ["Pad.FaceWest"] = "X",
        ["Pad.FaceNorth"] = "Y",
        ["Pad.LeftShoulder"] = "LB",
        ["Pad.RightShoulder"] = "RB",
        ["Pad.LeftTrigger"] = "LT",
        ["Pad.RightTrigger"] = "RT",
        ["Pad.MenuBack"] = "View",
        ["Pad.MenuStart"] = "Menu",
        ["Pad.SystemGuide"] = "Xbox",
        ["Pad.LeftStick"] = "Left Stick",
        ["Pad.RightStick"] = "Right Stick",
        ["Pad.LeftStickClick"] = "LS",
        ["Pad.RightStickClick"] = "RS",
        ["Pad.DPadUp"] = "D-pad Up",
        ["Pad.DPadDown"] = "D-pad Down",
        ["Pad.DPadLeft"] = "D-pad Left",
        ["Pad.DPadRight"] = "D-pad Right",
        ["Pad.LeftStickX"] = "Left Stick X",
        ["Pad.LeftStickY"] = "Left Stick Y",
        ["Pad.RightStickX"] = "Right Stick X",
        ["Pad.RightStickY"] = "Right Stick Y",
    };

    public static string DescribeVirtualControl(string semanticId) =>
        ButtonSemantics.TryGetValue(semanticId, out var label) ? label : semanticId;

    public static string DescribePhysicalInput(string? semanticId, string fallback)
    {
        if (string.IsNullOrWhiteSpace(semanticId))
        {
            return fallback;
        }

        if (semanticId.StartsWith("Key.", StringComparison.OrdinalIgnoreCase))
        {
            return semanticId["Key.".Length..];
        }

        if (semanticId.StartsWith("Pad.", StringComparison.OrdinalIgnoreCase))
        {
            return DescribeVirtualControl(semanticId);
        }

        if (semanticId.StartsWith("Mouse.", StringComparison.OrdinalIgnoreCase)
            && MouseControls.TryGet(semanticId, out var mouse))
        {
            return mouse.DisplayName;
        }

        return semanticId;
    }

    internal static string FormatSourceInput(PhysicalInputId source)
    {
        var semantic = string.IsNullOrWhiteSpace(source.SemanticId)
            ? $"{source.InputKind}:{source.NativeCode}"
            : source.SemanticId;
        var device = string.IsNullOrWhiteSpace(source.DeviceId) ? string.Empty : $" @ {source.DeviceId}";
        return semantic + device;
    }

    internal static string DescribeSourceLabel(PhysicalInputId source) =>
        DescribePhysicalInput(source.SemanticId, $"{source.InputKind}:{source.NativeCode}");
}

/// <summary>Stable semantic ids and labels for virtual controller controls.</summary>
public static class VirtualControlCatalog
{
    public const string ButtonPrefix = "Pad.";
    public const string PhysicalKeyPrefix = "Key.";

    public static string? FromButton(XboxButton button) => button switch
    {
        XboxButton.A => "Pad.FaceSouth",
        XboxButton.B => "Pad.FaceEast",
        XboxButton.X => "Pad.FaceWest",
        XboxButton.Y => "Pad.FaceNorth",
        XboxButton.LeftBumper => "Pad.LeftShoulder",
        XboxButton.RightBumper => "Pad.RightShoulder",
        XboxButton.Back => "Pad.MenuBack",
        XboxButton.Start => "Pad.MenuStart",
        XboxButton.Guide => "Pad.SystemGuide",
        XboxButton.LeftThumb => "Pad.LeftStickClick",
        XboxButton.RightThumb => "Pad.RightStickClick",
        _ => null,
    };

    public static string FromTrigger(XboxTrigger trigger) => trigger switch
    {
        XboxTrigger.Left => "Pad.LeftTrigger",
        XboxTrigger.Right => "Pad.RightTrigger",
        _ => $"Trigger:{(uint)trigger}",
    };

    public static string FromAxis(XboxAxis axis) => axis switch
    {
        XboxAxis.X => "Pad.LeftStickX",
        XboxAxis.Y => "Pad.LeftStickY",
        XboxAxis.Rx => "Pad.RightStickX",
        XboxAxis.Ry => "Pad.RightStickY",
        _ => $"Axis:{(uint)axis}",
    };

    public static string FromDpad(XboxDpadDirection direction) => direction switch
    {
        XboxDpadDirection.Up => "Pad.DPadUp",
        XboxDpadDirection.Down => "Pad.DPadDown",
        XboxDpadDirection.Left => "Pad.DPadLeft",
        XboxDpadDirection.Right => "Pad.DPadRight",
        _ => $"DPad:{(int)direction}",
    };

    public static string FromTargetAction(TargetAction action)
    {
        if (!string.IsNullOrWhiteSpace(action.SemanticId))
        {
            return action.SemanticId;
        }

        return action.Type switch
        {
            TargetActionType.VirtualGamepadButton when Enum.IsDefined(typeof(XboxButton), action.ControlId) =>
                FromButton((XboxButton)action.ControlId) ?? $"Pad.Button:{action.ControlId}",
            TargetActionType.VirtualGamepadTrigger when Enum.IsDefined(typeof(XboxTrigger), action.ControlId) =>
                FromTrigger((XboxTrigger)action.ControlId),
            TargetActionType.VirtualGamepadAxis when Enum.IsDefined(typeof(XboxAxis), action.ControlId) =>
                FromAxis((XboxAxis)action.ControlId),
            TargetActionType.VirtualGamepadDpad when Enum.IsDefined(typeof(XboxDpadDirection), (int)action.ControlId) =>
                FromDpad((XboxDpadDirection)action.ControlId),
            TargetActionType.KeyboardKey => $"Key.{(InputKey)action.ControlId}",
            _ => $"{action.Type}:{action.ControlId}",
        };
    }

    public static string LabelFor(string virtualControlId, string? preferred = null)
    {
        if (!string.IsNullOrWhiteSpace(preferred))
        {
            return preferred;
        }

        return DescribeVirtualControl(virtualControlId);
    }

    public static string PhysicalInputIdForKey(InputKey key)
    {
        if (key == InputKey.None)
        {
            return "Key.None";
        }

        var mouseSemantic = MouseControls.SemanticFromInputKey(key);
        return mouseSemantic ?? $"Key.{key}";
    }

    public static string PhysicalInputIdForSource(PhysicalInputId source) =>
        ControllerTestFormatting.FormatSourceInput(source);

    public static string DescribeVirtualControl(string virtualControlId) =>
        ControllerTestFormatting.DescribeVirtualControl(virtualControlId);
}
