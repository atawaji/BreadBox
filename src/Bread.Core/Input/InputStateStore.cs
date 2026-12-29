namespace Bread.Core.Input;

using System.Collections.Concurrent;
using System.Collections.Immutable;
using System.Diagnostics;

/// <summary>
/// An immutable snapshot of current physical input state.
/// </summary>
public readonly record struct InputSnapshot
{
    public InputSnapshot(
        IReadOnlyDictionary<PhysicalInputId, InputValue> keyboardState,
        IReadOnlyDictionary<PhysicalInputId, InputValue> gamepadState,
        long timestampTicks,
        IReadOnlyDictionary<PhysicalInputId, InputValue>? mouseState = null)
    {
        KeyboardState = keyboardState;
        GamepadState = gamepadState;
        TimestampTicks = timestampTicks;
        MouseState = mouseState ?? new Dictionary<PhysicalInputId, InputValue>();
    }

    public IReadOnlyDictionary<PhysicalInputId, InputValue> KeyboardState { get; }

    public IReadOnlyDictionary<PhysicalInputId, InputValue> GamepadState { get; }

    /// <summary>Current mouse button / wheel state keyed by stable per-mouse device id.</summary>
    public IReadOnlyDictionary<PhysicalInputId, InputValue> MouseState { get; }

    public long TimestampTicks { get; }

    public double TimestampMs => TimestampTicks * (1000.0 / Stopwatch.Frequency);

    /// <summary>Gets whether the given input is currently pressed.</summary>
    public bool IsPressed(PhysicalInputId inputId) =>
        (KeyboardState.TryGetValue(inputId, out var kv) && kv.IsPressed)
        || (GamepadState.TryGetValue(inputId, out var gv) && gv.IsPressed)
        || (MouseState.TryGetValue(inputId, out var mv) && mv.IsPressed);

    /// <summary>Gets the current analog value, or 0 if not pressed/not present.</summary>
    public double GetAnalogValue(PhysicalInputId inputId)
    {
        if (KeyboardState.TryGetValue(inputId, out var kv) && kv.IsDigital == false)
        {
            return kv.AnalogValue;
        }

        if (GamepadState.TryGetValue(inputId, out var gv) && gv.IsDigital == false)
        {
            return gv.AnalogValue;
        }

        if (MouseState.TryGetValue(inputId, out var mv) && mv.IsDigital == false)
        {
            return mv.AnalogValue;
        }

        return 0;
    }

    /// <summary>
    /// Looks up a mouse reading by semantic control id (for example <c>Mouse.Left</c>). A
    /// concrete <c>mouse:...</c> device id only matches that device; wildcard <c>mouse</c> or a
    /// null/empty id matches the first mouse reporting the control.
    /// </summary>
    public bool TryGetMouseValue(string? deviceId, string? semanticId, out InputValue value)
    {
        if (!string.IsNullOrEmpty(semanticId) && TryFindMouseValue(MouseState, deviceId, semanticId, out value))
        {
            return true;
        }

        value = default;
        return false;
    }

    internal static bool TryFindMouseValue(
        IReadOnlyDictionary<PhysicalInputId, InputValue> state,
        string? deviceId,
        string semanticId,
        out InputValue value)
    {
        var wildcard = string.IsNullOrEmpty(deviceId)
            || string.Equals(deviceId, MouseControls.DeviceId, StringComparison.OrdinalIgnoreCase);
        foreach (var pair in state)
        {
            if (!string.Equals(pair.Key.SemanticId, semanticId, StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            if (!wildcard && !string.Equals(pair.Key.DeviceId, deviceId, StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            value = pair.Value;
            return true;
        }

        value = default;
        return false;
    }

    /// <summary>
    /// Looks up a keyboard reading by semantic key id (for example <c>Key.S</c>) regardless
    /// of the layout-specific native scan code or device id.
    /// </summary>
    public bool TryGetKeyboardValue(string semanticId, out InputValue value)
    {
        if (!string.IsNullOrEmpty(semanticId))
        {
            foreach (var pair in KeyboardState)
            {
                if (string.Equals(pair.Key.SemanticId, semanticId, StringComparison.OrdinalIgnoreCase))
                {
                    value = pair.Value;
                    return true;
                }
            }
        }

        value = default;
        return false;
    }

    /// <summary>
    /// Looks up a gamepad reading by semantic control id (for example <c>Pad.FaceSouth</c>)
    /// regardless of the layout-specific native control code or device id.
    /// </summary>
    public bool TryGetGamepadValue(string semanticId, out InputValue value)
    {
        if (!string.IsNullOrEmpty(semanticId))
        {
            foreach (var pair in GamepadState)
            {
                if (string.Equals(pair.Key.SemanticId, semanticId, StringComparison.OrdinalIgnoreCase))
                {
                    value = pair.Value;
                    return true;
                }
            }
        }

        value = default;
        return false;
    }

    /// <summary>Gets whether a gamepad control with the given semantic id is currently pressed.</summary>
    public bool IsGamepadPressed(string semanticId) =>
        TryGetGamepadValue(semanticId, out var value) && value.IsPressed;

    /// <summary>Gets the analog value of a gamepad control by semantic id, or 0 when unavailable.</summary>
    public double GetGamepadAnalog(string semanticId) =>
        TryGetGamepadValue(semanticId, out var value) && !value.IsDigital ? value.AnalogValue : 0;
}

/// <summary>
/// Stores current physical input state and publishes snapshots to subscribers.
/// </summary>
/// <remarks>
/// Thread-safe for concurrent readers and writers. UI layers subscribe to
/// <see cref="StateChanged"/> and receive snapshots on their own thread.
/// </remarks>
public sealed class InputStateStore : IDisposable
{
    private readonly ConcurrentDictionary<PhysicalInputId, InputValue> _keyboardState = new();
    private readonly ConcurrentDictionary<PhysicalInputId, InputValue> _gamepadState = new();
    private readonly ConcurrentDictionary<PhysicalInputId, InputValue> _mouseState = new();
    private readonly object _sync = new();
    private long _timestampTicks;
    private bool _disposed;

    public event EventHandler<InputSnapshot>? StateChanged;

    public void UpdateKeyboard(PhysicalInputId inputId, bool isPressed, double analogValue = 0, long? timestampTicks = null)
    {
        if (_disposed)
        {
            return;
        }

        // Prefer the event timestamp captured by the input thread so a host running on an
        // injected clock keeps one monotonic timeline across snapshots and schedulers.
        var now = timestampTicks ?? Stopwatch.GetTimestamp();
        var value = new InputValue(inputId, isPressed, analogValue, now);
        _keyboardState[inputId] = value;

        lock (_sync)
        {
            _timestampTicks = now;
        }

        StateChanged?.Invoke(this, CreateSnapshot());
    }

    public void UpdateGamepad(PhysicalInputId inputId, bool isPressed, double analogValue = 0)
    {
        if (_disposed)
        {
            return;
        }

        var now = Stopwatch.GetTimestamp();
        var value = new InputValue(inputId, isPressed, analogValue, now);
        _gamepadState[inputId] = value;

        lock (_sync)
        {
            _timestampTicks = now;
        }

        StateChanged?.Invoke(this, CreateSnapshot());
    }

    /// <summary>Updates a discrete mouse control (button or wheel) for one physical mouse.</summary>
    public void UpdateMouse(PhysicalInputId inputId, bool isPressed, double analogValue = 0, long? timestampTicks = null)
    {
        if (_disposed)
        {
            return;
        }

        var now = timestampTicks ?? Stopwatch.GetTimestamp();
        _mouseState[inputId] = new InputValue(inputId, isPressed, analogValue, now);

        lock (_sync)
        {
            _timestampTicks = now;
        }

        StateChanged?.Invoke(this, CreateSnapshot());
    }

    /// <summary>
    /// Replaces all gamepad state for <paramref name="deviceId"/> with a complete snapshot of
    /// readings and publishes a single <see cref="StateChanged"/> notification.
    /// </summary>
    public void ApplyGamepadSnapshot(string deviceId, IReadOnlyList<GamepadInputReading> readings)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(deviceId);
        ArgumentNullException.ThrowIfNull(readings);

        if (_disposed)
        {
            return;
        }

        var now = Stopwatch.GetTimestamp();
        lock (_sync)
        {
            foreach (var existing in _gamepadState.Keys.Where(k => k.DeviceId == deviceId).ToList())
            {
                _gamepadState.TryRemove(existing, out _);
            }

            foreach (var reading in readings)
            {
                _gamepadState[reading.InputId] = new InputValue(
                    reading.InputId,
                    reading.IsPressed,
                    reading.AnalogValue,
                    now);
            }

            _timestampTicks = now;
        }

        StateChanged?.Invoke(this, CreateSnapshot());
    }

    /// <summary>Clears all state for a disconnected device.</summary>
    public void ClearDevice(string deviceId)
    {
        if (_disposed)
        {
            return;
        }

        var now = Stopwatch.GetTimestamp();
        var changed = false;

        foreach (var id in _keyboardState.Keys.Where(k => k.DeviceId == deviceId).ToList())
        {
            _keyboardState.TryRemove(id, out _);
            changed = true;
        }

        foreach (var id in _gamepadState.Keys.Where(k => k.DeviceId == deviceId).ToList())
        {
            _gamepadState.TryRemove(id, out _);
            changed = true;
        }

        // Mouse state keys are "mouse:" + device key; the device key itself may already carry a
        // "mouse:" prefix (StrongName fallback), so compare after stripping every prefix.
        var normalizedRequested = NormalizeMouseDeviceId(deviceId);
        foreach (var id in _mouseState.Keys.Where(k =>
                     string.Equals(k.DeviceId, deviceId, StringComparison.OrdinalIgnoreCase)
                     || string.Equals(NormalizeMouseDeviceId(k.DeviceId), normalizedRequested, StringComparison.OrdinalIgnoreCase)).ToList())
        {
            _mouseState.TryRemove(id, out _);
            changed = true;
        }

        if (changed)
        {
            lock (_sync)
            {
                _timestampTicks = now;
            }

            StateChanged?.Invoke(this, CreateSnapshot());
        }
    }

    private static string NormalizeMouseDeviceId(string deviceId)
    {
        var value = deviceId;
        while (value.StartsWith("mouse:", StringComparison.OrdinalIgnoreCase))
        {
            value = value[6..];
        }

        return value;
    }

    /// <summary>Gets whether the given input is currently pressed.</summary>
    public bool IsPressed(PhysicalInputId inputId) =>
        (_keyboardState.TryGetValue(inputId, out var kv) && kv.IsPressed)
        || (_gamepadState.TryGetValue(inputId, out var gv) && gv.IsPressed)
        || (_mouseState.TryGetValue(inputId, out var mv) && mv.IsPressed);

    /// <summary>Looks up a keyboard reading by semantic key id (for example <c>Key.S</c>).</summary>
    public bool TryGetKeyboardValue(string semanticId, out InputValue value)
    {
        if (!string.IsNullOrEmpty(semanticId))
        {
            foreach (var pair in _keyboardState)
            {
                if (string.Equals(pair.Key.SemanticId, semanticId, StringComparison.OrdinalIgnoreCase))
                {
                    value = pair.Value;
                    return true;
                }
            }
        }

        value = default;
        return false;
    }

    /// <summary>Looks up a gamepad reading by semantic control id (for example <c>Pad.FaceSouth</c>).</summary>
    public bool TryGetGamepadValue(string semanticId, out InputValue value)
    {
        if (!string.IsNullOrEmpty(semanticId))
        {
            foreach (var pair in _gamepadState)
            {
                if (string.Equals(pair.Key.SemanticId, semanticId, StringComparison.OrdinalIgnoreCase))
                {
                    value = pair.Value;
                    return true;
                }
            }
        }

        value = default;
        return false;
    }

    /// <summary>Gets whether a keyboard key with the given semantic id is currently pressed.</summary>
    public bool IsKeyboardPressed(string semanticId) =>
        TryGetKeyboardValue(semanticId, out var value) && value.IsPressed;

    /// <summary>Gets whether a gamepad control with the given semantic id is currently pressed.</summary>
    public bool IsGamepadPressed(string semanticId) =>
        TryGetGamepadValue(semanticId, out var value) && value.IsPressed;

    /// <summary>Gets the analog value of a gamepad control by semantic id, or 0 when unavailable.</summary>
    public double GetGamepadAnalog(string semanticId) =>
        TryGetGamepadValue(semanticId, out var value) && !value.IsDigital ? value.AnalogValue : 0;

    /// <summary>Gets the current analog value for an input, or 0 if not present.</summary>
    public double GetAnalogValue(PhysicalInputId inputId)
    {
        if (_keyboardState.TryGetValue(inputId, out var kv) && kv.IsDigital == false)
        {
            return kv.AnalogValue;
        }

        if (_gamepadState.TryGetValue(inputId, out var gv) && gv.IsDigital == false)
        {
            return gv.AnalogValue;
        }

        if (_mouseState.TryGetValue(inputId, out var mv) && mv.IsDigital == false)
        {
            return mv.AnalogValue;
        }

        return 0;
    }

    /// <summary>
    /// Looks up a mouse reading by semantic control id (for example <c>Mouse.Left</c>). A
    /// concrete <c>mouse:...</c> device id only matches that device; wildcard <c>mouse</c> or a
    /// null/empty id matches the first mouse reporting the control.
    /// </summary>
    public bool TryGetMouseValue(string? deviceId, string? semanticId, out InputValue value)
    {
        if (!string.IsNullOrEmpty(semanticId)
            && InputSnapshot.TryFindMouseValue(_mouseState, deviceId, semanticId, out value))
        {
            return true;
        }

        value = default;
        return false;
    }

    /// <summary>Gets whether a mouse control with the given semantic id is currently pressed.</summary>
    public bool IsMousePressed(string? semanticId, string? deviceId = null) =>
        TryGetMouseValue(deviceId, semanticId, out var value) && value.IsPressed;

    /// <summary>Creates an immutable snapshot of current state.</summary>
    public InputSnapshot CreateSnapshot()
    {
        lock (_sync)
        {
            var ts = _timestampTicks;
            return new InputSnapshot(
                _keyboardState.ToImmutableDictionary(),
                _gamepadState.ToImmutableDictionary(),
                ts,
                _mouseState.ToImmutableDictionary());
        }
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        _keyboardState.Clear();
        _gamepadState.Clear();
        _mouseState.Clear();
    }
}
