namespace Bread.Core.Input;

/// <summary>
/// A single normalized reading from a physical gamepad control.
/// </summary>
public readonly record struct GamepadInputReading
{
    public GamepadInputReading(PhysicalInputId inputId, bool isPressed, double analogValue)
    {
        InputId = inputId;
        IsPressed = isPressed;
        AnalogValue = analogValue;
    }

    public PhysicalInputId InputId { get; }

    public bool IsPressed { get; }

    public double AnalogValue { get; }
}

/// <summary>
/// A point-in-time snapshot of a physical gamepad's controls.
/// </summary>
public sealed class GamepadInputSnapshot
{
    public GamepadInputSnapshot(
        int deviceIndex,
        string deviceId,
        bool isConnected,
        IReadOnlyList<GamepadInputReading>? readings = null)
    {
        DeviceIndex = deviceIndex;
        DeviceId = deviceId ?? throw new ArgumentNullException(nameof(deviceId));
        IsConnected = isConnected;
        Readings = readings ?? Array.Empty<GamepadInputReading>();
    }

    public int DeviceIndex { get; }

    public string DeviceId { get; }

    public bool IsConnected { get; }

    public IReadOnlyList<GamepadInputReading> Readings { get; }

    public static GamepadInputSnapshot Disconnected(int deviceIndex, string deviceId) =>
        new(deviceIndex, deviceId, isConnected: false);
}

/// <summary>
/// Event arguments carrying a <see cref="GamepadInputSnapshot"/>.
/// </summary>
public sealed class GamepadInputSnapshotEventArgs : EventArgs
{
    public GamepadInputSnapshotEventArgs(GamepadInputSnapshot snapshot)
    {
        Snapshot = snapshot ?? throw new ArgumentNullException(nameof(snapshot));
    }

    public GamepadInputSnapshot Snapshot { get; }
}

/// <summary>
/// Platform-level source of physical gamepad input (XInput on Windows).
/// </summary>
public interface IGamepadInputSource : IDisposable
{
    /// <summary>
    /// Raised when the active gamepad's state changes or the controller connects/disconnects.
    /// </summary>
    event EventHandler<GamepadInputSnapshotEventArgs>? SnapshotAvailable;

    /// <summary>
    /// Gets whether polling is currently active.
    /// </summary>
    bool IsRunning { get; }

    /// <summary>
    /// Gets the device identifier used for the currently active physical controller, if any.
    /// </summary>
    string? ActiveDeviceId { get; }

    /// <summary>
    /// Starts polling physical controllers.
    /// </summary>
    void Start();

    /// <summary>
    /// Stops polling physical controllers.
    /// </summary>
    void Stop();
}
