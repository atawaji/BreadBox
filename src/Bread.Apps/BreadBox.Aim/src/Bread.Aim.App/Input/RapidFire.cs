using System.Diagnostics;
using Bread.Aim.Config;
using Bread.Integrations.Protocol;
using Nextended.UI.Input;
using Nextended.UI.Input.Gamepad;

namespace Bread.Aim.Input;

/// <summary>One rapid-fire key: when it pulses and whether the output is down right now.</summary>
public sealed class RapidFirePulse
{
    private bool _wasHeld, _active;
    private double _startMs;

    /// <returns>true/false = the output must be down/up; null = hands off, the key is the user's again.</returns>
    public bool? Step(bool held, bool enabled, RapidFireMode mode, double shotsPerSecond, double nowMs)
    {
        bool pressed = held && !_wasHeld;
        _wasHeld = held;

        bool active = enabled && (mode == RapidFireMode.Hold ? held : _active ^ pressed);
        if (active && !_active) _startMs = nowMs;
        _active = active;
        if (!active) return null;

        double periodMs = 1000.0 / Math.Clamp(shotsPerSecond, 1, 50);
        return (nowMs - _startMs) % periodMs < periodMs / 2;
    }
}

/// <summary>
///     Pulses the configured inputs on the virtual pad while they are held (or toggled on by a tap). Runs on
///     its own thread, so the rate does not depend on the detection loop. Only while Rapid Fire AND Global
///     Active are on. Inputs that have no pad equivalent (keyboard) are ignored.
/// </summary>
public sealed class RapidFireService
{
    public static RapidFireService Instance { get; } = new();

    private sealed class Slot
    {
        public required StoredInputBinding Key;
        public readonly RapidFirePulse Pulse = new();
        public bool? Sent;
    }

    private readonly Dictionary<string, Slot> _slots = new();
    private readonly Stopwatch _clock = Stopwatch.StartNew();
    private Thread? _thread;
    private volatile bool _running;

    private static string Id(StoredInputBinding key) => $"{key.DeviceName}:{key.Key}";

    public void Start()
    {
        if (_thread != null) return;
        _running = true;
        _thread = new Thread(Loop) { IsBackground = true, Name = "RapidFire" };
        _thread.Start();
    }

    public void Stop()
    {
        _running = false;
        _thread?.Join(200);
        _thread = null;
        ReleaseAll();
    }

    private void Loop()
    {
        while (_running)
        {
            try { Tick(); }
            catch { /* a config being swapped mid-tick: next tick sees the new one */ }
            Thread.Sleep(1);
        }
    }

    private void Tick()
    {
        var config = AppConfig.Current;
        var settings = config?.RapidFireSettings;
        bool enabled = settings != null && config!.ToggleState is { RapidFire: true, GlobalActive: true };
        if (!enabled && _slots.Count == 0) return;

        var keys = enabled ? settings!.Keys.Where(k => k is { IsValid: true, IsCombo: false }).ToArray() : [];
        foreach (var id in _slots.Keys.Where(id => !keys.Any(k => Id(k) == id)).ToArray())
        {
            Apply(_slots[id], null);
            _slots.Remove(id);
        }

        double now = _clock.Elapsed.TotalMilliseconds;
        foreach (var key in keys)
        {
            string id = Id(key);
            if (!_slots.TryGetValue(id, out var slot)) _slots[id] = slot = new Slot { Key = key };
            slot.Key = key; // the press range may have been edited
            bool held = InputBindingManager.IsHoldingBindingFor(key, TimeSpan.Zero);
            Apply(slot, slot.Pulse.Step(held, true, settings!.Mode, settings.ShotsPerSecond, now));
        }
    }

    private void ReleaseAll()
    {
        foreach (var slot in _slots.Values) Apply(slot, null);
        _slots.Clear();
    }

    private static (string Control, bool IsTrigger)? Map(StoredInputBinding key)
    {
        if (key.MouseButton is { } mouse)
        {
            var control = BreadPadMap.FromMouseButton(mouse);
            return control == null ? null : (control, true);
        }

        if (key.ToGamepadEventArgs() is not { } args) return null;
        var mapped = BreadPadMap.FromGamepadEventArgs(args);
        if (mapped == null) return null;
        bool isTrigger = mapped is Pad.LeftTrigger or Pad.RightTrigger;
        return (mapped, isTrigger);
    }

    private void Apply(Slot slot, bool? want)
    {
        if (want == slot.Sent) return;
        var pad = BreadBridgeService.Pad;
        if (Map(slot.Key) is { } target)
        {
            if (target.IsTrigger) pad.SetControl(target.Control, want == true ? 1.0 : 0.0);
            else pad.SetControl(target.Control, want == true ? 1.0 : 0.0);
        }
        slot.Sent = want;
    }
}
