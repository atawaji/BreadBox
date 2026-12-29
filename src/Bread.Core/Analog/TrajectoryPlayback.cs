namespace Bread.Core.Analog;

using System.Diagnostics;
using Bread.Core.Domain;

/// <summary>Snapshot of one trajectory currently playing on a stick.</summary>
public sealed record ActiveTrajectoryState(
    string DefinitionId,
    string Name,
    AnalogStickId Stick,
    long StartedTimestampTicks,
    double DurationSeconds,
    bool Loop,
    TrajectoryTriggerMode TriggerMode,
    InputKey ActivationKey);

public enum TrajectoryPlaybackEventKind
{
    Started,
    Stopped,
}

/// <summary>One transition emitted by <see cref="TrajectoryPlaybackController"/>.</summary>
public sealed record TrajectoryPlaybackEvent(
    TrajectoryPlaybackEventKind Kind,
    AnalogTrajectoryDefinition Definition,
    AnalogStickId Stick,
    TrajectoryStopReason? Reason,
    long TimestampTicks);

/// <summary>Event payload describing one or more trajectory playback transitions.</summary>
public sealed class TrajectoryPlaybackChangedEventArgs : EventArgs
{
    public TrajectoryPlaybackChangedEventArgs(
        IReadOnlyList<TrajectoryPlaybackEvent> events,
        IReadOnlyList<ActiveTrajectoryState> active)
    {
        Events = events;
        Active = active;
    }

    public IReadOnlyList<TrajectoryPlaybackEvent> Events { get; }

    public IReadOnlyList<ActiveTrajectoryState> Active { get; }
}

/// <summary>
/// Pure playback state machine for one active trajectory per stick. It translates physical
/// activation/interruption/cancellation keys and elapsed time into start/stop events; the
/// composition root applies those events to <see cref="AnalogMotionEngine"/> and the runtime.
/// No clock or thread is owned here.
/// </summary>
public sealed class TrajectoryPlaybackController
{
    private readonly Dictionary<AnalogStickId, ActiveEntry> _active = new();

    public bool IsActive(AnalogStickId stick) => _active.ContainsKey(stick);

    public IReadOnlyList<ActiveTrajectoryState> ActiveStates =>
        _active.Values.Select(entry => entry.ToState()).OrderBy(state => state.Stick).ToList();

    public bool TryGetActive(AnalogStickId stick, out ActiveTrajectoryState? state)
    {
        if (_active.TryGetValue(stick, out var entry))
        {
            state = entry.ToState();
            return true;
        }

        state = null;
        return false;
    }

    /// <summary>
    /// Handles one physical key transition. Key-down evaluates interruption/cancellation keys
    /// first, then starts at most one matching trajectory per stick. Key-up stops Hold-mode
    /// playbacks whose activation key was released.
    /// </summary>
    public IReadOnlyList<TrajectoryPlaybackEvent> HandleKey(
        IReadOnlyList<AnalogTrajectoryDefinition>? definitions,
        InputKey key,
        bool isDown,
        long timestampTicks)
    {
        var events = new List<TrajectoryPlaybackEvent>();
        if (key == InputKey.None || !Enum.IsDefined(key))
        {
            return events;
        }

        if (!isDown)
        {
            foreach (var stick in _active.Keys.ToList())
            {
                var entry = _active[stick];
                if (entry.TriggerMode == TrajectoryTriggerMode.Hold && entry.Definition.ActivationKey == key)
                {
                    StopLocked(stick, TrajectoryStopReason.TriggerReleased, timestampTicks, events);
                }
            }

            return events;
        }

        foreach (var stick in _active.Keys.ToList())
        {
            var entry = _active[stick];
            if (entry.Definition.CancelKey == key)
            {
                StopLocked(stick, TrajectoryStopReason.Cancelled, timestampTicks, events);
            }
            else if (entry.Definition.InterruptKey == key)
            {
                StopLocked(stick, TrajectoryStopReason.Interrupted, timestampTicks, events);
            }
        }

        if (definitions is null)
        {
            return events;
        }

        var startedSticks = new HashSet<AnalogStickId>();
        foreach (var definition in definitions)
        {
            if (definition is null || definition.ActivationKey != key)
            {
                continue;
            }

            if (definition.Validate().Count > 0 || !Enum.IsDefined(definition.Stick))
            {
                continue;
            }

            var stick = definition.Stick;
            if (startedSticks.Contains(stick))
            {
                continue;
            }

            if (_active.TryGetValue(stick, out var existing))
            {
                if (string.Equals(existing.Definition.Id, definition.Id, StringComparison.OrdinalIgnoreCase))
                {
                    if (definition.TriggerMode == TrajectoryTriggerMode.Toggle)
                    {
                        StopLocked(stick, TrajectoryStopReason.ToggledOff, timestampTicks, events);
                        startedSticks.Add(stick);
                    }

                    continue;
                }

                StopLocked(stick, TrajectoryStopReason.Replaced, timestampTicks, events);
            }

            StartLocked(definition, timestampTicks, modeOverride: null, events);
            startedSticks.Add(stick);
        }

        return events;
    }

    /// <summary>Starts a trajectory immediately (manual test/preview), replacing any active playback on its stick.</summary>
    public IReadOnlyList<TrajectoryPlaybackEvent> Start(AnalogTrajectoryDefinition definition, long timestampTicks)
    {
        ArgumentNullException.ThrowIfNull(definition);
        var errors = definition.Validate();
        if (errors.Count > 0)
        {
            throw new InvalidOperationException($"Trajectory is invalid: {string.Join("; ", errors)}");
        }

        var events = new List<TrajectoryPlaybackEvent>();
        if (_active.ContainsKey(definition.Stick))
        {
            StopLocked(definition.Stick, TrajectoryStopReason.Replaced, timestampTicks, events);
        }

        StartLocked(definition, timestampTicks, TrajectoryTriggerMode.Press, events);
        return events;
    }

    /// <summary>Stops playbacks whose non-looping duration has elapsed as of <paramref name="timestampTicks"/>.</summary>
    public IReadOnlyList<TrajectoryPlaybackEvent> Update(long timestampTicks)
    {
        var events = new List<TrajectoryPlaybackEvent>();
        foreach (var stick in _active.Keys.ToList())
        {
            var entry = _active[stick];
            if (entry.Definition.Loop)
            {
                continue;
            }

            var elapsedSeconds = (timestampTicks - entry.StartedTimestampTicks) / (double)Stopwatch.Frequency;
            if (elapsedSeconds >= entry.DurationSeconds)
            {
                StopLocked(stick, TrajectoryStopReason.Completed, timestampTicks, events);
            }
        }

        return events;
    }

    /// <summary>Stops one stick or every active stick with the given reason.</summary>
    public IReadOnlyList<TrajectoryPlaybackEvent> Cancel(
        AnalogStickId? stick,
        TrajectoryStopReason reason,
        long timestampTicks)
    {
        var events = new List<TrajectoryPlaybackEvent>();
        if (stick is { } target)
        {
            StopLocked(target, reason, timestampTicks, events);
            return events;
        }

        foreach (var activeStick in _active.Keys.ToList())
        {
            StopLocked(activeStick, reason, timestampTicks, events);
        }

        return events;
    }

    private void StartLocked(
        AnalogTrajectoryDefinition definition,
        long timestampTicks,
        TrajectoryTriggerMode? modeOverride,
        List<TrajectoryPlaybackEvent> events)
    {
        var copy = definition.Clone();
        var entry = new ActiveEntry(copy, timestampTicks, modeOverride ?? copy.TriggerMode, copy.PlaybackDurationSeconds);
        _active[copy.Stick] = entry;
        events.Add(new TrajectoryPlaybackEvent(
            TrajectoryPlaybackEventKind.Started,
            copy,
            copy.Stick,
            null,
            timestampTicks));
    }

    private void StopLocked(
        AnalogStickId stick,
        TrajectoryStopReason reason,
        long timestampTicks,
        List<TrajectoryPlaybackEvent> events)
    {
        if (!_active.Remove(stick, out var entry))
        {
            return;
        }

        events.Add(new TrajectoryPlaybackEvent(
            TrajectoryPlaybackEventKind.Stopped,
            entry.Definition,
            stick,
            reason,
            timestampTicks));
    }

    private sealed record ActiveEntry(
        AnalogTrajectoryDefinition Definition,
        long StartedTimestampTicks,
        TrajectoryTriggerMode TriggerMode,
        double DurationSeconds)
    {
        public ActiveTrajectoryState ToState() => new(
            Definition.Id,
            Definition.Name,
            Definition.Stick,
            StartedTimestampTicks,
            DurationSeconds,
            Definition.Loop,
            TriggerMode,
            Definition.ActivationKey);
    }
}
