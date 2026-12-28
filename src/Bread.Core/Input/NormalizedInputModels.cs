namespace Bread.Core.Input;

using System.Diagnostics;

/// <summary>
/// Describes a physical input device.
/// </summary>
public sealed class DeviceDescriptor
{
    public DeviceDescriptor(
        string deviceId,
        string displayName,
        DeviceKind deviceKind,
        BackendKind backendKind,
        uint? vendorId = null,
        uint? productId = null,
        IReadOnlyList<string>? capabilities = null)
    {
        DeviceId = deviceId ?? throw new ArgumentNullException(nameof(deviceId));
        DisplayName = displayName ?? throw new ArgumentNullException(nameof(displayName));
        DeviceKind = deviceKind;
        BackendKind = backendKind;
        VendorId = vendorId;
        ProductId = productId;
        Capabilities = capabilities ?? new List<string>();
        IsConnected = true;
    }

    public string DeviceId { get; }

    public string DisplayName { get; }

    public DeviceKind DeviceKind { get; }

    public BackendKind BackendKind { get; }

    public uint? VendorId { get; }

    public uint? ProductId { get; }

    public IReadOnlyList<string> Capabilities { get; }

    public bool IsConnected { get; set; }

    /// <summary>Timestamp when the device was last seen connected.</summary>
    public long LastSeenTimestamp { get; set; }

    public override string ToString() => $"{DisplayName} ({DeviceKind})";
}

/// <summary>
/// The kind of a physical input device.
/// </summary>
public enum DeviceKind
{
    Keyboard,
    Gamepad,
    Mouse,
    Other,
}

/// <summary>
/// The backend used to read from a physical device.
/// </summary>
public enum BackendKind
{
    RawInput,
    XInput,
    Hid,
    Other,
}

/// <summary>
/// A stable, backend-independent identity for a physical input control.
/// </summary>
public readonly record struct PhysicalInputId
{
    public PhysicalInputId(
        string deviceId,
        InputKind inputKind,
        int nativeCode,
        string? semanticId = null,
        int subIndex = 0)
    {
        DeviceId = deviceId ?? throw new ArgumentNullException(nameof(deviceId));
        InputKind = inputKind;
        NativeCode = nativeCode;
        SemanticId = semanticId;
        SubIndex = subIndex;
    }

    public string DeviceId { get; }

    public InputKind InputKind { get; }

    public int NativeCode { get; }

    /// <summary>
    /// Normalized semantic identity (e.g. <c>Key.LeftShift</c>, <c>Pad.FaceSouth</c>,
    /// <c>Pad.DPadUp</c>, <c>Pad.LeftStickX</c>). May be null for unknown controls.
    /// </summary>
    public string? SemanticId { get; }

    public int SubIndex { get; }

    /// <summary>Whether this input is an axis/trigger (continuous value).</summary>
    public bool IsAnalog =>
        InputKind is InputKind.Axis or InputKind.Trigger or InputKind.Hat;

    public override string ToString() =>
        SemanticId is { } s
            ? $"{DeviceId}:{s}"
            : $"{DeviceId}:{InputKind}:{NativeCode}";
}

/// <summary>
/// The kind of a physical input.
/// </summary>
public enum InputKind
{
    Key,
    Button,
    Axis,
    Trigger,
    Hat,
    Touch,
}

/// <summary>
/// The current value of a physical input.
/// </summary>
public readonly record struct InputValue
{
    public InputValue(
        PhysicalInputId inputId,
        bool isPressed,
        double analogValue,
        long timestampTicks)
    {
        InputId = inputId;
        IsPressed = isPressed;
        AnalogValue = analogValue;
        TimestampTicks = timestampTicks;
    }

    public PhysicalInputId InputId { get; }

    public bool IsPressed { get; }

    public double AnalogValue { get; }

    public long TimestampTicks { get; }

    /// <summary>Timestamp as milliseconds since process start (monotonic).</summary>
    public double TimestampMs => TimestampTicks * (1000.0 / Stopwatch.Frequency);

    /// <summary>Whether this input represents a digital press.</summary>
    public bool IsDigital => !InputId.IsAnalog;

    public override string ToString() =>
        InputId.IsAnalog
            ? $"{InputId} = {AnalogValue:F3} ({(IsPressed ? "pressed" : "released")})"
            : $"{InputId} = {(IsPressed ? "pressed" : "released")}";
}
