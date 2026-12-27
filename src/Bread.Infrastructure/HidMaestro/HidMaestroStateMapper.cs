namespace Bread.Infrastructure.HidMaestro;

using HIDMaestro;
using Bread.Core.Domain;

/// <summary>
/// Converts the logical Xbox 360 controller state into a HIDMaestro
/// <see cref="HMGamepadState"/> using the conventions of a profile's HID descriptor.
/// </summary>
public static class HidMaestroStateMapper
{
    private const float StickRange = 65535f;

    /// <summary>
    /// Builds a HIDMaestro state for the configured profile. Stick axes are normalized to
    /// <c>[0..1]</c> with 0 at left/top and 1 at right/bottom; triggers map to <c>[0..1]</c>.
    /// </summary>
    public static HMGamepadState CreateState(HMProfile profile, in HidMaestroGamepadSnapshot snapshot)
    {
        ArgumentNullException.ThrowIfNull(profile);

        var axes = HMGamepadStateHelpers.StandardAxes(
            profile,
            leftStickX: NormalizeStickX(snapshot.LeftX),
            leftStickY: NormalizeStickY(snapshot.LeftY),
            rightStickX: NormalizeStickX(snapshot.RightX),
            rightStickY: NormalizeStickY(snapshot.RightY),
            leftTrigger: NormalizeTrigger(snapshot.LeftTrigger),
            rightTrigger: NormalizeTrigger(snapshot.RightTrigger));

        return new HMGamepadState
        {
            Axes = axes,
            Buttons = MapButtons(snapshot.Buttons),
            Hat = MapHat(snapshot.Dpad)
        };
    }

    /// <summary>Normalizes a horizontal stick axis: -32768 → 0, 0 → 0.5, 32767 → 1.</summary>
    public static float NormalizeStickX(short value) => (value + 32768f) / StickRange;

    /// <summary>Normalizes a vertical stick axis: 32767 (up) → 1, -32768 (down) → 0.</summary>
    public static float NormalizeStickY(short value) => 1f - NormalizeStickX(value);

    /// <summary>Normalizes a trigger value to [0..1].</summary>
    public static float NormalizeTrigger(byte value) => value / 255f;

    /// <summary>Maps Xbox 360 button flags to HIDMaestro button flags.</summary>
    public static HMButton MapButtons(uint buttons)
    {
        var result = HMButton.None;
        foreach (var button in Enum.GetValues<XboxButton>())
        {
            if ((buttons & (uint)button) == 0)
            {
                continue;
            }

            result |= button switch
            {
                XboxButton.Start => HMButton.Start,
                XboxButton.Back => HMButton.Back,
                XboxButton.LeftThumb => HMButton.LeftStick,
                XboxButton.RightThumb => HMButton.RightStick,
                XboxButton.LeftBumper => HMButton.LeftBumper,
                XboxButton.RightBumper => HMButton.RightBumper,
                XboxButton.Guide => HMButton.Guide,
                XboxButton.A => HMButton.A,
                XboxButton.B => HMButton.B,
                XboxButton.X => HMButton.X,
                XboxButton.Y => HMButton.Y,
                _ => HMButton.None
            };
        }

        return result;
    }

    /// <summary>Maps the four Xbox D-pad direction flags to an 8-way HID hat.</summary>
    public static HMHat MapHat(int dpad)
    {
        var up = (dpad & (int)XboxDpadDirection.Up) != 0;
        var down = (dpad & (int)XboxDpadDirection.Down) != 0;
        var left = (dpad & (int)XboxDpadDirection.Left) != 0;
        var right = (dpad & (int)XboxDpadDirection.Right) != 0;

        if (up && down)
        {
            up = false;
            down = false;
        }

        if (left && right)
        {
            left = false;
            right = false;
        }

        return (up, down, left, right) switch
        {
            (true, false, false, false) => HMHat.North,
            (true, false, false, true) => HMHat.NorthEast,
            (false, false, false, true) => HMHat.East,
            (false, true, false, true) => HMHat.SouthEast,
            (false, true, false, false) => HMHat.South,
            (false, true, true, false) => HMHat.SouthWest,
            (false, false, true, false) => HMHat.West,
            (true, false, true, false) => HMHat.NorthWest,
            _ => HMHat.None
        };
    }
}
