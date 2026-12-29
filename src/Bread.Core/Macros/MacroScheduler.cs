namespace Bread.Core.Macros;

using System.Diagnostics;
using Bread.Core.Domain;

public enum MacroSchedulerEventKind
{
    Started,
    Paused,
    Resumed,
    Stopped,
}

/// <summary>One transition emitted by <see cref="MacroScheduler"/>.</summary>
public sealed record MacroSchedulerEvent(
    MacroSchedulerEventKind Kind,
    string MacroId,
    string Name,
    MacroStopReason? Reason,
    long TimestampTicks);

/// <summary>Snapshot of one macro currently owned by the scheduler.</summary>
public sealed record ActiveMacroState(
    string MacroId,
    string Name,
    int StepIndex,
    int StepCount,
    int RepeatIndex,
    int RepeatCount,
    bool IsPaused,
    MacroTriggerMode TriggerMode,
    bool IsManual,
    MacroStepKind StepKind,
    long StartedTimestampTicks);

/// <summary>Event arguments carrying scheduler transitions and the resulting active states.</summary>
public sealed class MacroRunChangedEventArgs : EventArgs
{
    public MacroRunChangedEventArgs(
        IReadOnlyList<MacroSchedulerEvent> events,
        IReadOnlyList<ActiveMacroState> activeStates)
    {
        Events = events ?? Array.Empty<MacroSchedulerEvent>();
        ActiveStates = activeStates ?? Array.Empty<ActiveMacroState>();
    }

    public IReadOnlyList<MacroSchedulerEvent> Events { get; }

    public IReadOnlyList<ActiveMacroState> ActiveStates { get; }
}

/// <summary>Input currently held by running macros.</summary>
public sealed record MacroOverlayFrame(
    IReadOnlyList<InputKey> Keys,
    IReadOnlyList<InputKey> MouseButtons)
{
    public static readonly MacroOverlayFrame Empty = new(Array.Empty<InputKey>(), Array.Empty<InputKey>());

    public bool IsEmpty => Keys.Count == 0 && MouseButtons.Count == 0;
}

/// <summary>
/// Deterministic, tick-driven macro scheduler. It owns no clock and no thread: the host feeds
/// physical timestamps through <see cref="Update"/> and <see cref="HandleKey"/>. It enforces
/// the concurrency limit, bounded repeats and guaranteed cancellation, and reports the input
/// overlay the host merges into its mapping snapshot.
/// </summary>
public sealed class MacroScheduler
{
    public const int MinConcurrentLimit = 1;
    public const int MaxConcurrentLimit = 8;

    private readonly Dictionary<string, ActiveMacro> _active = new(StringComparer.OrdinalIgnoreCase);
    private readonly HashSet<InputKey> _triggerKeysDown = new();

    private long _lastTimestampTicks;
    private bool _clockInitialized;
    private long _nextSequence;
    private double _pendingMouseX;
    private double _pendingMouseY;
    private int _overlayVersion;

    public MacroScheduler(int maxConcurrent = 2)
    {
        if (maxConcurrent is < MinConcurrentLimit or > MaxConcurrentLimit)
        {
            throw new ArgumentOutOfRangeException(
                nameof(maxConcurrent),
                $"Concurrent macro limit must be between {MinConcurrentLimit} and {MaxConcurrentLimit}.");
        }

        MaxConcurrent = maxConcurrent;
    }

    /// <summary>Gets the maximum number of macros that may run at the same time.</summary>
    public int MaxConcurrent { get; }

    public int ActiveCount => _active.Count;

    /// <summary>Gets a counter bumped whenever the held key/button overlay changes.</summary>
    public int OverlayVersion => _overlayVersion;

    public bool IsActive(string? id) =>
        !string.IsNullOrWhiteSpace(id) && _active.ContainsKey(id.Trim());

    public IReadOnlyList<ActiveMacroState> ActiveStates =>
        OrderedActive()
            .Select(entry => new ActiveMacroState(
                entry.Definition.Id,
                entry.Definition.Name,
                entry.StepIndex,
                entry.Definition.Steps.Count,
                entry.RepeatIndex,
                entry.Definition.RepeatCount,
                entry.IsPaused,
                entry.TriggerMode,
                entry.IsManual,
                entry.Definition.Steps[entry.StepIndex].Kind,
                entry.StartedTimestampTicks))
            .ToList();

    /// <summary>
    /// Advances every unpaused macro to <paramref name="timestampTicks"/> and returns the
    /// transitions that happened. Timestamps are clamped to be monotonic.
    /// </summary>
    public IReadOnlyList<MacroSchedulerEvent> Update(long timestampTicks)
    {
        var events = new List<MacroSchedulerEvent>();
        var deltaMs = AdvanceClock(timestampTicks);
        var overlayChanged = false;
        foreach (var entry in OrderedActive())
        {
            if (!_active.ContainsKey(entry.Definition.Id) || entry.IsPaused)
            {
                continue;
            }

            if (AdvanceEntry(entry, deltaMs, _lastTimestampTicks, events))
            {
                overlayChanged = true;
            }
        }

        if (overlayChanged)
        {
            _overlayVersion++;
        }

        return events;
    }

    /// <summary>
    /// Handles one physical keyboard trigger transition. <paramref name="definitions"/> is the
    /// set of currently valid macros in scope; an active triggered macro that is no longer in
    /// that set (removed, invalid, wrong profile/slot, changed key or mode) is cancelled as
    /// <see cref="MacroStopReason.InvalidTrigger"/>.
    /// </summary>
    public IReadOnlyList<MacroSchedulerEvent> HandleKey(
        IReadOnlyList<MacroDefinition>? definitions,
        InputKey key,
        bool isDown,
        long timestampTicks)
    {
        var events = new List<MacroSchedulerEvent>(Update(timestampTicks));
        if (!MacroInputKeys.IsKeyboardKey(key))
        {
            return events;
        }

        var now = _lastTimestampTicks;
        if (!isDown)
        {
            _triggerKeysDown.Remove(key);
            foreach (var entry in OrderedActive())
            {
                if (!entry.IsManual
                    && entry.TriggerMode == MacroTriggerMode.Hold
                    && entry.Definition.TriggerKey == key)
                {
                    StopEntry(entry, MacroStopReason.TriggerReleased, now, events);
                }
            }

            return events;
        }

        // Auto-repeat key-down must not re-fire a Press macro or double-toggle a Toggle macro.
        if (!_triggerKeysDown.Add(key))
        {
            return events;
        }

        var valid = new Dictionary<string, MacroDefinition>(StringComparer.OrdinalIgnoreCase);
        if (definitions is not null)
        {
            foreach (var definition in definitions)
            {
                if (definition is null || definition.TriggerKey != key)
                {
                    continue;
                }

                if (definition.Validate().Count > 0)
                {
                    continue;
                }

                valid[definition.Id.Trim()] = definition;
            }
        }

        var toggledOff = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var entry in OrderedActive())
        {
            if (entry.IsManual || entry.Definition.TriggerKey != key)
            {
                continue;
            }

            if (valid.TryGetValue(entry.Definition.Id, out var latest)
                && latest.TriggerMode == entry.TriggerMode
                && latest.TriggerMode == MacroTriggerMode.Toggle)
            {
                StopEntry(entry, MacroStopReason.ToggledOff, now, events);
                toggledOff.Add(entry.Definition.Id);
            }
            else if (!valid.TryGetValue(entry.Definition.Id, out latest)
                || latest.TriggerMode != entry.TriggerMode)
            {
                StopEntry(entry, MacroStopReason.InvalidTrigger, now, events);
            }
        }

        foreach (var definition in valid.Values)
        {
            var id = definition.Id.Trim();
            if (_active.ContainsKey(id) || toggledOff.Contains(id))
            {
                continue;
            }

            if (_active.Count >= MaxConcurrent)
            {
                break;
            }

            StartEntry(definition.Clone(), definition.TriggerMode, manual: false, now, events);
        }

        return events;
    }

    /// <summary>Starts a macro manually (one-shot Press semantics). The caller gates emulation.</summary>
    public IReadOnlyList<MacroSchedulerEvent> StartManual(
        MacroDefinition definition,
        long timestampTicks,
        out string error)
    {
        ArgumentNullException.ThrowIfNull(definition);
        var errors = definition.Validate();
        if (errors.Count > 0)
        {
            error = string.Join(" ", errors);
            return Array.Empty<MacroSchedulerEvent>();
        }

        var id = definition.Id.Trim();
        if (_active.ContainsKey(id))
        {
            error = $"Macro '{definition.Name}' is already running.";
            return Array.Empty<MacroSchedulerEvent>();
        }

        if (_active.Count >= MaxConcurrent)
        {
            error = $"Concurrent macro limit ({MaxConcurrent}) reached.";
            return Array.Empty<MacroSchedulerEvent>();
        }

        var events = new List<MacroSchedulerEvent>(Update(timestampTicks));
        var copy = definition.Clone();
        copy.Id = id;
        copy.Name = copy.Name.Trim();
        StartEntry(copy, MacroTriggerMode.Press, manual: true, _lastTimestampTicks, events);
        error = string.Empty;
        return events;
    }

    /// <summary>Pauses a running macro; its held overlay releases and its current step restarts on resume.</summary>
    public IReadOnlyList<MacroSchedulerEvent> Pause(string id, long timestampTicks)
    {
        var events = new List<MacroSchedulerEvent>(Update(timestampTicks));
        if (string.IsNullOrWhiteSpace(id)
            || !_active.TryGetValue(id.Trim(), out var entry)
            || entry.IsPaused)
        {
            return events;
        }

        entry.IsPaused = true;
        entry.PhaseElapsedMs = 0;
        entry.InDelay = false;
        entry.SentDx = 0;
        entry.SentDy = 0;
        events.Add(new MacroSchedulerEvent(
            MacroSchedulerEventKind.Paused,
            entry.Definition.Id,
            entry.Definition.Name,
            null,
            _lastTimestampTicks));
        _overlayVersion++;
        return events;
    }

    /// <summary>Resumes a paused macro from the start of its current step.</summary>
    public IReadOnlyList<MacroSchedulerEvent> Resume(string id, long timestampTicks)
    {
        var events = new List<MacroSchedulerEvent>(Update(timestampTicks));
        if (string.IsNullOrWhiteSpace(id)
            || !_active.TryGetValue(id.Trim(), out var entry)
            || !entry.IsPaused)
        {
            return events;
        }

        entry.IsPaused = false;
        events.Add(new MacroSchedulerEvent(
            MacroSchedulerEventKind.Resumed,
            entry.Definition.Id,
            entry.Definition.Name,
            null,
            _lastTimestampTicks));
        _overlayVersion++;
        return events;
    }

    /// <summary>Cancels one macro, or every macro when <paramref name="id"/> is null, with the given reason.</summary>
    public IReadOnlyList<MacroSchedulerEvent> Cancel(string? id, MacroStopReason reason, long timestampTicks)
    {
        var events = new List<MacroSchedulerEvent>(Update(timestampTicks));
        if (id is null)
        {
            // A full stop means emulation or scope is gone; physical releases may never arrive
            // while stopped, so drop cached trigger state instead of blocking future presses.
            _triggerKeysDown.Clear();
            foreach (var entry in OrderedActive())
            {
                StopEntry(entry, reason, _lastTimestampTicks, events);
            }

            return events;
        }

        if (!string.IsNullOrWhiteSpace(id) && _active.TryGetValue(id.Trim(), out var target))
        {
            StopEntry(target, reason, _lastTimestampTicks, events);
        }

        return events;
    }

    /// <summary>Gets the keyboard keys and mouse controls currently held by running macros.</summary>
    public MacroOverlayFrame GetOverlay()
    {
        if (_active.Count == 0)
        {
            return MacroOverlayFrame.Empty;
        }

        var keys = new HashSet<InputKey>();
        var mouseButtons = new HashSet<InputKey>();
        foreach (var entry in OrderedActive())
        {
            if (!TryGetHeldKey(entry, out var key))
            {
                continue;
            }

            var step = entry.Definition.Steps[entry.StepIndex];
            if (step.Kind == MacroStepKind.MouseButtonClick)
            {
                mouseButtons.Add(key);
            }
            else
            {
                keys.Add(key);
            }
        }

        return new MacroOverlayFrame(keys.ToList(), mouseButtons.ToList());
    }

    /// <summary>Reads and clears the mouse movement accumulated since the previous call.</summary>
    public void ConsumeMouseDelta(out double deltaX, out double deltaY)
    {
        deltaX = _pendingMouseX;
        deltaY = _pendingMouseY;
        _pendingMouseX = 0;
        _pendingMouseY = 0;
    }

    private double AdvanceClock(long timestampTicks)
    {
        if (!_clockInitialized)
        {
            _clockInitialized = true;
            _lastTimestampTicks = timestampTicks;
            return 0;
        }

        var now = Math.Max(timestampTicks, _lastTimestampTicks);
        var deltaMs = (now - _lastTimestampTicks) * 1000.0 / Stopwatch.Frequency;
        _lastTimestampTicks = now;
        return deltaMs;
    }

    private List<ActiveMacro> OrderedActive() =>
        _active.Values.OrderBy(entry => entry.Sequence).ToList();

    private void StartEntry(
        MacroDefinition definition,
        MacroTriggerMode triggerMode,
        bool manual,
        long timestampTicks,
        List<MacroSchedulerEvent> events)
    {
        var entry = new ActiveMacro
        {
            Definition = definition,
            TriggerMode = triggerMode,
            IsManual = manual,
            StartedTimestampTicks = timestampTicks,
            Sequence = _nextSequence++,
        };
        _active[definition.Id] = entry;
        events.Add(new MacroSchedulerEvent(
            MacroSchedulerEventKind.Started,
            definition.Id,
            definition.Name,
            null,
            timestampTicks));
        _overlayVersion++;
    }

    private void StopEntry(
        ActiveMacro entry,
        MacroStopReason reason,
        long timestampTicks,
        List<MacroSchedulerEvent> events)
    {
        if (!_active.Remove(entry.Definition.Id))
        {
            return;
        }

        events.Add(new MacroSchedulerEvent(
            MacroSchedulerEventKind.Stopped,
            entry.Definition.Id,
            entry.Definition.Name,
            reason,
            timestampTicks));
        _overlayVersion++;
    }

    private bool AdvanceEntry(
        ActiveMacro entry,
        double deltaMs,
        long timestampTicks,
        List<MacroSchedulerEvent> events)
    {
        var overlayChanged = false;
        var remaining = deltaMs;
        var steps = entry.Definition.Steps;
        var guard = 0;
        while (true)
        {
            if (entry.IsPaused || !_active.ContainsKey(entry.Definition.Id))
            {
                break;
            }

            if (++guard > 1_000_000)
            {
                break;
            }

            if (entry.StepIndex < 0 || entry.StepIndex >= steps.Count)
            {
                entry.StepIndex = 0;
            }

            var step = steps[entry.StepIndex];
            if (!entry.InDelay
                && step.Kind is MacroStepKind.KeyPress or MacroStepKind.MouseButtonClick)
            {
                if (step.DurationMs > 0)
                {
                    var need = step.DurationMs - entry.PhaseElapsedMs;
                    if (need > 0)
                    {
                        var use = Math.Min(remaining, need);
                        entry.PhaseElapsedMs += use;
                        remaining -= use;
                        if (entry.PhaseElapsedMs < step.DurationMs)
                        {
                            break;
                        }
                    }
                }

                entry.PhaseElapsedMs = 0;
                entry.InDelay = true;
                overlayChanged = true;
                continue;
            }

            if (!entry.InDelay && step.Kind == MacroStepKind.MouseMove)
            {
                if (step.DurationMs <= 0)
                {
                    _pendingMouseX += step.DeltaX - entry.SentDx;
                    _pendingMouseY += step.DeltaY - entry.SentDy;
                    entry.SentDx = 0;
                    entry.SentDy = 0;
                    entry.PhaseElapsedMs = 0;
                    entry.InDelay = true;
                    continue;
                }

                var need = step.DurationMs - entry.PhaseElapsedMs;
                if (need > 0)
                {
                    var use = Math.Min(remaining, need);
                    entry.PhaseElapsedMs += use;
                    remaining -= use;
                }

                var fraction = Math.Clamp(entry.PhaseElapsedMs / step.DurationMs, 0, 1);
                var targetX = step.DeltaX * fraction;
                var targetY = step.DeltaY * fraction;
                _pendingMouseX += targetX - entry.SentDx;
                _pendingMouseY += targetY - entry.SentDy;
                entry.SentDx = targetX;
                entry.SentDy = targetY;
                if (entry.PhaseElapsedMs < step.DurationMs)
                {
                    break;
                }

                entry.PhaseElapsedMs = 0;
                entry.SentDx = 0;
                entry.SentDy = 0;
                entry.InDelay = true;
                continue;
            }

            var delayNeed = (entry.InDelay ? step.DelayMs : step.DurationMs) - entry.PhaseElapsedMs;
            if (delayNeed > 0)
            {
                var use = Math.Min(remaining, delayNeed);
                entry.PhaseElapsedMs += use;
                remaining -= use;
                if (entry.PhaseElapsedMs < delayNeed)
                {
                    break;
                }
            }

            entry.PhaseElapsedMs = 0;
            entry.InDelay = false;
            entry.StepIndex++;
            overlayChanged = true;
            if (entry.StepIndex >= steps.Count)
            {
                entry.StepIndex = 0;
                entry.RepeatIndex++;
                if (entry.RepeatIndex >= entry.Definition.RepeatCount)
                {
                    StopEntry(entry, MacroStopReason.Completed, timestampTicks, events);
                    break;
                }
            }
        }

        return overlayChanged;
    }

    private static bool TryGetHeldKey(ActiveMacro entry, out InputKey key)
    {
        key = InputKey.None;
        if (entry.IsPaused || entry.InDelay)
        {
            return false;
        }

        var step = entry.Definition.Steps[entry.StepIndex];
        if (step.DurationMs <= 0
            || step.Kind is not (MacroStepKind.KeyPress or MacroStepKind.MouseButtonClick))
        {
            return false;
        }

        key = step.Key;
        return true;
    }

    private sealed class ActiveMacro
    {
        public required MacroDefinition Definition { get; init; }
        public MacroTriggerMode TriggerMode { get; init; }
        public bool IsManual { get; init; }
        public long StartedTimestampTicks { get; init; }
        public long Sequence { get; init; }
        public int StepIndex { get; set; }
        public int RepeatIndex { get; set; }
        public double PhaseElapsedMs { get; set; }
        public bool InDelay { get; set; }
        public bool IsPaused { get; set; }
        public double SentDx { get; set; }
        public double SentDy { get; set; }
    }
}
