namespace Bread.Core.Emulation;

using Bread.Core.Domain;
using Bread.Core.Input;

/// <summary>
/// Translates a physical gamepad snapshot produced by the semantic gamepad mapper
/// (<c>Pad.FaceSouth</c>, <c>Pad.LeftTrigger</c>, ...) into the matching virtual controller
/// controls under <see cref="ControllerOutputService.GamepadPassthroughContributor"/>.
/// </summary>
/// <remarks>
/// The mapping is one-to-one: buttons and D-pad directions OR into the slot output,
/// triggers take the highest contributor value, sticks take the largest magnitude. The
/// virtual controller therefore still preserves keyboard/mouse mappings and overlay
/// contributors; passthrough does not bypass the contributor merge.
/// </remarks>
public static class GamepadPassthrough
{
    private static readonly (string SemanticId, XboxButton Button)[] Buttons =
    {
        ("Pad.FaceSouth", XboxButton.A),
        ("Pad.FaceEast", XboxButton.B),
        ("Pad.FaceWest", XboxButton.X),
        ("Pad.FaceNorth", XboxButton.Y),
        ("Pad.LeftShoulder", XboxButton.LeftBumper),
        ("Pad.RightShoulder", XboxButton.RightBumper),
        ("Pad.MenuBack", XboxButton.Back),
        ("Pad.MenuStart", XboxButton.Start),
        ("Pad.SystemGuide", XboxButton.Guide),
        ("Pad.LeftStickClick", XboxButton.LeftThumb),
        ("Pad.RightStickClick", XboxButton.RightThumb),
    };

    private static readonly (string SemanticId, XboxDpadDirection Direction)[] DpadDirections =
    {
        ("Pad.DPadUp", XboxDpadDirection.Up),
        ("Pad.DPadDown", XboxDpadDirection.Down),
        ("Pad.DPadLeft", XboxDpadDirection.Left),
        ("Pad.DPadRight", XboxDpadDirection.Right),
    };

    private static readonly (string SemanticId, XboxTrigger Trigger)[] Triggers =
    {
        ("Pad.LeftTrigger", XboxTrigger.Left),
        ("Pad.RightTrigger", XboxTrigger.Right),
    };

    private static readonly (string SemanticId, XboxAxis Axis)[] Axes =
    {
        ("Pad.LeftStickX", XboxAxis.X),
        ("Pad.LeftStickY", XboxAxis.Y),
        ("Pad.RightStickX", XboxAxis.Rx),
        ("Pad.RightStickY", XboxAxis.Ry),
    };

    /// <summary>
    /// Applies a gamepad snapshot to <paramref name="output"/> under the passthrough
    /// contributor. Readings missing from the snapshot are treated as released so a partial
    /// snapshot can never leave a control stuck from an earlier frame.
    /// </summary>
    public static void Apply(ControllerOutputService output, IReadOnlyList<GamepadInputReading> readings) =>
        Apply(output, ControllerOutputService.GamepadPassthroughContributor, readings);

    /// <summary>
    /// Applies a gamepad snapshot to <paramref name="output"/> under an explicit
    /// <paramref name="contributor"/> so independent clients (for example an integration
    /// bridge) can be applied and released without touching passthrough state. Readings
    /// missing from the snapshot are treated as released so a partial snapshot can never
    /// leave a control stuck from an earlier frame.
    /// </summary>
    public static void Apply(
        ControllerOutputService output,
        string contributor,
        IEnumerable<GamepadInputReading> readings)
    {
        ArgumentNullException.ThrowIfNull(output);
        ArgumentException.ThrowIfNullOrWhiteSpace(contributor);
        ArgumentNullException.ThrowIfNull(readings);

        var bySemanticId = new Dictionary<string, GamepadInputReading>(StringComparer.Ordinal);
        foreach (var reading in readings)
        {
            if (reading.InputId.SemanticId is { Length: > 0 } semanticId)
            {
                bySemanticId[semanticId] = reading;
            }
        }

        foreach (var (semanticId, button) in Buttons)
        {
            var pressed = bySemanticId.TryGetValue(semanticId, out var reading) && reading.IsPressed;
            output.SetButton(contributor, (uint)button, pressed);
        }

        var dpadMask = 0;
        foreach (var (semanticId, direction) in DpadDirections)
        {
            if (bySemanticId.TryGetValue(semanticId, out var reading) && reading.IsPressed)
            {
                dpadMask |= (int)direction;
            }
        }

        output.SetDpadMask(contributor, dpadMask);

        foreach (var (semanticId, trigger) in Triggers)
        {
            // Gate on IsPressed so the XInput mapper's press threshold also applies here:
            // resting raw values below the threshold must not drive the virtual trigger.
            var condition = bySemanticId.TryGetValue(semanticId, out var reading) && reading.IsPressed
                ? reading.AnalogValue
                : 0.0;
            output.SetTrigger(contributor, (uint)trigger, NormalizeTrigger(condition));
        }

        foreach (var (semanticId, axis) in Axes)
        {
            var condition = bySemanticId.TryGetValue(semanticId, out var reading)
                ? reading.AnalogValue
                : 0.0;
            output.SetAxis(contributor, (uint)axis, NormalizeAxis(condition));
        }
    }

    private static byte NormalizeTrigger(double condition)
    {
        if (double.IsNaN(condition))
        {
            return 0;
        }

        return (byte)Math.Round(Math.Clamp(condition, 0.0, 1.0) * byte.MaxValue, MidpointRounding.AwayFromZero);
    }

    private static short NormalizeAxis(double condition)
    {
        if (double.IsNaN(condition))
        {
            return 0;
        }

        return (short)Math.Round(Math.Clamp(condition, -1.0, 1.0) * short.MaxValue, MidpointRounding.AwayFromZero);
    }

    /// <summary>Releases the passthrough contribution from one virtual controller output.</summary>
    public static void Release(ControllerOutputService output) =>
        Release(output, ControllerOutputService.GamepadPassthroughContributor);

    /// <summary>
    /// Releases the contribution owned by an explicit <paramref name="contributor"/> from
    /// one virtual controller output, leaving every other contributor intact.
    /// </summary>
    public static void Release(ControllerOutputService output, string contributor)
    {
        ArgumentNullException.ThrowIfNull(output);
        ArgumentException.ThrowIfNullOrWhiteSpace(contributor);
        output.ReleaseContributor(contributor);
    }
}
