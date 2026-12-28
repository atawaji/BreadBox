namespace Bread.Infrastructure.XInput;

using Bread.Core.Input;

/// <summary>
/// Maps raw XInput gamepad states onto Bread's normalized, semantic
/// <see cref="PhysicalInputId"/> readings. Pure and deterministic for easy testing.
/// </summary>
public static class XInputGamepadMapper
{
    public const string DefaultDeviceId = "controller";

    public const int LeftStickDeadzone = 7849;
    public const int RightStickDeadzone = 8689;
    public const byte TriggerPressedThreshold = 30;

    /// <summary>
    /// Converts an XInput state into readings for every button, D-pad direction, trigger
    /// and stick control that the visual mapper and mapping engine understand.
    /// </summary>
    public static IReadOnlyList<GamepadInputReading> Map(
        XInputState state,
        string deviceId = DefaultDeviceId)
    {
        var pad = state.Gamepad;
        var readings = new List<GamepadInputReading>(24);

        AddButton(readings, deviceId, XInputButtonFlags.A, "Pad.FaceSouth", pad.Buttons);
        AddButton(readings, deviceId, XInputButtonFlags.B, "Pad.FaceEast", pad.Buttons);
        AddButton(readings, deviceId, XInputButtonFlags.X, "Pad.FaceWest", pad.Buttons);
        AddButton(readings, deviceId, XInputButtonFlags.Y, "Pad.FaceNorth", pad.Buttons);
        AddButton(readings, deviceId, XInputButtonFlags.LeftShoulder, "Pad.LeftShoulder", pad.Buttons);
        AddButton(readings, deviceId, XInputButtonFlags.RightShoulder, "Pad.RightShoulder", pad.Buttons);
        AddButton(readings, deviceId, XInputButtonFlags.Back, "Pad.MenuBack", pad.Buttons);
        AddButton(readings, deviceId, XInputButtonFlags.Start, "Pad.MenuStart", pad.Buttons);
        AddButton(readings, deviceId, XInputButtonFlags.LeftThumb, "Pad.LeftStickClick", pad.Buttons);
        AddButton(readings, deviceId, XInputButtonFlags.RightThumb, "Pad.RightStickClick", pad.Buttons);
        AddButton(readings, deviceId, XInputButtonFlags.DPadUp, "Pad.DPadUp", pad.Buttons);
        AddButton(readings, deviceId, XInputButtonFlags.DPadDown, "Pad.DPadDown", pad.Buttons);
        AddButton(readings, deviceId, XInputButtonFlags.DPadLeft, "Pad.DPadLeft", pad.Buttons);
        AddButton(readings, deviceId, XInputButtonFlags.DPadRight, "Pad.DPadRight", pad.Buttons);

        AddTrigger(readings, deviceId, pad.LeftTrigger, "Pad.LeftTrigger");
        AddTrigger(readings, deviceId, pad.RightTrigger, "Pad.RightTrigger");

        AddStick(
            readings,
            deviceId,
            "Pad.LeftStick",
            "Pad.LeftStickX",
            "Pad.LeftStickY",
            pad.ThumbLX,
            pad.ThumbLY,
            LeftStickDeadzone);
        AddStick(
            readings,
            deviceId,
            "Pad.RightStick",
            "Pad.RightStickX",
            "Pad.RightStickY",
            pad.ThumbRX,
            pad.ThumbRY,
            RightStickDeadzone);

        return readings;
    }

    private static void AddButton(
        List<GamepadInputReading> readings,
        string deviceId,
        ushort flag,
        string semanticId,
        ushort buttons)
    {
        var pressed = (buttons & flag) != 0;
        readings.Add(new GamepadInputReading(CreateInputId(deviceId, InputKind.Button, semanticId), pressed, 0));
    }

    private static void AddTrigger(
        List<GamepadInputReading> readings,
        string deviceId,
        byte rawValue,
        string semanticId)
    {
        var analog = rawValue / 255.0;
        readings.Add(new GamepadInputReading(
            CreateInputId(deviceId, InputKind.Trigger, semanticId),
            rawValue >= TriggerPressedThreshold,
            analog));
    }

    private static void AddStick(
        List<GamepadInputReading> readings,
        string deviceId,
        string stickSemanticId,
        string xSemanticId,
        string ySemanticId,
        short rawX,
        short rawY,
        int deadzone)
    {
        var (normalizedX, normalizedY, magnitude) = NormalizeStick(rawX, rawY, deadzone);
        readings.Add(new GamepadInputReading(
            CreateInputId(deviceId, InputKind.Axis, stickSemanticId),
            magnitude > 0,
            magnitude));
        readings.Add(new GamepadInputReading(
            CreateInputId(deviceId, InputKind.Axis, xSemanticId),
            normalizedX != 0,
            normalizedX));
        readings.Add(new GamepadInputReading(
            CreateInputId(deviceId, InputKind.Axis, ySemanticId),
            normalizedY != 0,
            normalizedY));
    }

    private static (double X, double Y, double Magnitude) NormalizeStick(short rawX, short rawY, int deadzone)
    {
        var magnitude = Math.Sqrt((rawX * (double)rawX) + (rawY * (double)rawY));
        if (magnitude <= deadzone || magnitude <= 0)
        {
            return (0, 0, 0);
        }

        var normalizedMagnitude = Math.Clamp((magnitude - deadzone) / (32767.0 - deadzone), 0.0, 1.0);
        var scale = normalizedMagnitude / magnitude;
        return (rawX * scale, rawY * scale, normalizedMagnitude);
    }

    private static PhysicalInputId CreateInputId(string deviceId, InputKind kind, string semanticId) =>
        new(deviceId, kind, unchecked((int)ComputeStableCode(semanticId)), semanticId);

    /// <summary>
    /// Stable FNV-1a 32-bit numeric code used as the native code for semantic controls.
    /// </summary>
    public static uint ComputeStableCode(string text)
    {
        const uint offsetBasis = 2166136261;
        const uint prime = 16777619;
        var hash = offsetBasis;
        foreach (var character in text)
        {
            hash ^= character;
            hash *= prime;
        }

        return hash == 0 ? 1u : hash;
    }
}
