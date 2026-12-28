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
