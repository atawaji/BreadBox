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
        long timestampTicks)
    {
        KeyboardState = keyboardState;
        GamepadState = gamepadState;
        TimestampTicks = timestampTicks;
    }

    public IReadOnlyDictionary<PhysicalInputId, InputValue> KeyboardState { get; }

    public IReadOnlyDictionary<PhysicalInputId, InputValue> GamepadState { get; }

    public long TimestampTicks { get; }

    public double TimestampMs => TimestampTicks * (1000.0 / Stopwatch.Frequency);

    /// <summary>Gets whether the given input is currently pressed.</summary>
    public bool IsPressed(PhysicalInputId inputId) =>
        (KeyboardState.TryGetValue(inputId, out var kv) && kv.IsPressed)
        || (GamepadState.TryGetValue(inputId, out var gv) && gv.IsPressed);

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

        return 0;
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
    private readonly object _sync = new();
    private long _timestampTicks;
    private bool _disposed;

    public event EventHandler<InputSnapshot>? StateChanged;

    public void UpdateKeyboard(PhysicalInputId inputId, bool isPressed, double analogValue = 0)
    {
        if (_disposed)
        {
            return;
        }

        var now = Stopwatch.GetTimestamp();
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

        if (changed)
        {
            lock (_sync)
            {
                _timestampTicks = now;
            }

            StateChanged?.Invoke(this, CreateSnapshot());
        }
    }

    /// <summary>Gets whether the given input is currently pressed.</summary>
    public bool IsPressed(PhysicalInputId inputId) =>
        (_keyboardState.TryGetValue(inputId, out var kv) && kv.IsPressed)
        || (_gamepadState.TryGetValue(inputId, out var gv) && gv.IsPressed);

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

        return 0;
    }

    /// <summary>Creates an immutable snapshot of current state.</summary>
    public InputSnapshot CreateSnapshot()
    {
        lock (_sync)
        {
            var ts = _timestampTicks;
            return new InputSnapshot(
                _keyboardState.ToImmutableDictionary(),
                _gamepadState.ToImmutableDictionary(),
                ts);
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
    }
}
