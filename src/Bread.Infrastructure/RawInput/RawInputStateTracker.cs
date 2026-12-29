namespace Bread.Infrastructure.RawInput;

using Bread.Core.Domain;

/// <summary>
/// Tracks per-device physical key state and filters duplicate/repeated notifications.
/// </summary>
/// <remarks>
/// Keyboard auto-repeat and duplicate device notifications deliver the same make/break
/// transition repeatedly. Those repeats are ignored so downstream mapping sees each
/// transition once. Auto-release pulses (wheel ticks and relative movement directions) are
/// intentional repeated events and are always forwarded so their release timer restarts.
/// </remarks>
internal sealed class RawInputStateTracker
{
    private readonly Dictionary<string, Dictionary<InputKey, bool>> _states =
        new(StringComparer.Ordinal);

    /// <summary>
    /// Applies <paramref name="keyInfo"/> to the device state and returns whether the event
    /// is a new transition (or intentional auto-release pulse) that should be raised.
    /// </summary>
    public bool TryAccept(string deviceStrongName, RawInputKeyEvent keyInfo)
    {
        if (!_states.TryGetValue(deviceStrongName, out var states))
        {
            states = new Dictionary<InputKey, bool>();
            _states[deviceStrongName] = states;
        }

        var wasDown = states.TryGetValue(keyInfo.Key, out var state) && state;
        if (keyInfo.IsDown == wasDown && !keyInfo.AutoRelease)
        {
            return false;
        }

        states[keyInfo.Key] = keyInfo.IsDown;
        return true;
    }

    public bool IsDown(string deviceStrongName, InputKey key)
    {
        return _states.TryGetValue(deviceStrongName, out var states)
            && states.TryGetValue(key, out var isDown)
            && isDown;
    }

    public void RemoveDevice(string deviceStrongName) => _states.Remove(deviceStrongName);

    public void Clear() => _states.Clear();
}
