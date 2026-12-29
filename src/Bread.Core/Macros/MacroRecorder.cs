namespace Bread.Core.Macros;

using System.Diagnostics;
using Bread.Core.Domain;

/// <summary>
/// Bounded, opt-in macro recorder. Nothing is captured until <see cref="Start"/> is called and
/// every call to <see cref="Stop"/> or <see cref="Cancel"/> clears the in-memory buffer. Inputs
/// are folded into self-contained steps (press durations, click durations, movement segments)
/// so a recorded timeline can never leave a key or button synthetically stuck.
/// </summary>
public sealed class MacroRecorder
{
    /// <summary>Maximum accepted timeline steps in one recording.</summary>
    public const int MaxSteps = MacroDefinition.MaxSteps;

    /// <summary>Maximum recording wall-clock length in milliseconds; later events are dropped.</summary>
    public const double MaxRecordingDurationMs = 30_000;

    /// <summary>Gap after which consecutive mouse movement samples become separate steps.</summary>
    public const double MovementGapMs = 60;

    private readonly object _sync = new();
    private readonly Dictionary<InputKey, PressState> _pressed = new();
    private readonly List<PendingStep> _pending = new();

    private bool _recording;
    private bool _moveActive;
    private long _startTicks;
    private long _lastTicks;
    private long _moveStartTicks;
    private long _moveLastTicks;
    private double _moveDx;
    private double _moveDy;
    private long _sequence;
    private int _droppedEvents;
    private int _lastDroppedEvents;

    public bool IsRecording
    {
        get
        {
            lock (_sync)
            {
                return _recording;
            }
        }
    }

    /// <summary>Gets the number of events rejected because a recording limit was reached.</summary>
    public int DroppedEvents
    {
        get
        {
            lock (_sync)
            {
                return _droppedEvents;
            }
        }
    }

    /// <summary>Gets the number of events dropped during the most recently completed recording.</summary>
    public int LastDroppedEvents
    {
        get
        {
            lock (_sync)
            {
                return _lastDroppedEvents;
            }
        }
    }

    /// <summary>Gets the number of discrete steps accepted so far in the active recording.</summary>
    public int RecordedStepCount
    {
        get
        {
            lock (_sync)
            {
                return _pending.Count + (_moveActive && (_moveDx != 0 || _moveDy != 0) ? 1 : 0);
            }
        }
    }

    /// <summary>Gets the elapsed recording time in milliseconds, or zero when idle.</summary>
    public double ElapsedMs
    {
        get
        {
            lock (_sync)
            {
                return _recording
                    ? Math.Max(0, (_lastTicks - _startTicks) * 1000.0 / Stopwatch.Frequency)
                    : 0;
            }
        }
    }

    /// <summary>Starts a fresh explicit recording. Returns false when already recording.</summary>
    public bool Start(long timestampTicks)
    {
        lock (_sync)
        {
            if (_recording)
            {
                return false;
            }

            ResetCore();
            _lastDroppedEvents = 0;
            _recording = true;
            _startTicks = timestampTicks;
            _lastTicks = timestampTicks;
            return true;
        }
    }

    /// <summary>Records a keyboard key press or release while a recording is active.</summary>
    public void RecordKey(InputKey key, bool isDown, long timestampTicks)
    {
        if (!MacroInputKeys.IsKeyboardKey(key))
        {
            return;
        }

        lock (_sync)
        {
            RecordDiscreteCore(key, InputKeyKind.Keyboard, isDown, timestampTicks);
        }
    }

    /// <summary>Records a mouse button or wheel press/release while a recording is active.</summary>
    public void RecordMouseButton(InputKey key, bool isDown, long timestampTicks)
    {
        if (!MacroInputKeys.IsMouseControl(key))
        {
            return;
        }

        lock (_sync)
        {
            RecordDiscreteCore(key, InputKeyKind.Mouse, isDown, timestampTicks);
        }
    }

    /// <summary>Records one relative mouse movement sample, folded into timed movement steps.</summary>
    public void RecordMouseMovement(double deltaX, double deltaY, long timestampTicks)
    {
        if (!double.IsFinite(deltaX) || !double.IsFinite(deltaY))
        {
            return;
        }

        lock (_sync)
        {
            if (!_recording)
            {
                return;
            }

            var capTicks = CapTicks();
            if (timestampTicks > capTicks)
            {
                _droppedEvents++;
                FlushMovementCore(capTicks);
                return;
            }

            if (_moveActive
                && (timestampTicks - _moveLastTicks) * 1000.0 / Stopwatch.Frequency > MovementGapMs)
            {
                FlushMovementCore(_moveLastTicks);
            }

            if (!_moveActive)
            {
                _moveActive = true;
                _moveStartTicks = Math.Max(timestampTicks, _startTicks);
                _moveLastTicks = _moveStartTicks;
                _moveDx = 0;
                _moveDy = 0;
            }

            _moveDx = Math.Clamp(_moveDx + deltaX, -MacroStep.MaxMoveDelta, MacroStep.MaxMoveDelta);
            _moveDy = Math.Clamp(_moveDy + deltaY, -MacroStep.MaxMoveDelta, MacroStep.MaxMoveDelta);
            _moveLastTicks = Math.Max(_moveLastTicks, timestampTicks);
            _lastTicks = Math.Max(_lastTicks, timestampTicks);
        }
    }

    /// <summary>
    /// Finishes the recording, synthesises releases for anything still held, and returns the
    /// captured macro. Returns null when idle or when no input was captured.
    /// </summary>
    public MacroDefinition? Stop(long timestampTicks, string? name = null)
    {
        lock (_sync)
        {
            if (!_recording)
            {
                return null;
            }

            var capTicks = CapTicks();
            var stopTicks = Math.Clamp(timestampTicks, _startTicks, capTicks);
            FlushMovementCore(_moveLastTicks);

            foreach (var pair in _pressed.OrderBy(pair => pair.Value.Sequence))
            {
                var end = Math.Max(pair.Value.StartTicks, stopTicks);
                _pending.Add(new PendingStep(
                    pair.Value.Kind == InputKeyKind.Mouse
                        ? MacroStepKind.MouseButtonClick
                        : MacroStepKind.KeyPress,
                    pair.Key,
                    pair.Value.StartTicks,
                    end,
                    pair.Value.Sequence));
            }

            _pressed.Clear();
            _recording = false;

            var steps = BuildStepsCore();
            if (steps.Count == 0)
            {
                _lastDroppedEvents = _droppedEvents;
                ResetCore();
                return null;
            }

            var definition = new MacroDefinition
            {
                Id = MacroDefinition.NewId(),
                Name = string.IsNullOrWhiteSpace(name)
                    ? $"Recorded macro {DateTime.Now:HH:mm:ss}"
                    : name.Trim(),
                Steps = steps,
                RepeatCount = 1,
                MaxRepetitions = 10,
            };
            _lastDroppedEvents = _droppedEvents;
            ResetCore();
            return definition;
        }
    }

    /// <summary>Abandons the active recording without producing a macro.</summary>
    public void Cancel()
    {
        lock (_sync)
        {
            _lastDroppedEvents = 0;
            ResetCore();
        }
    }

    private void RecordDiscreteCore(InputKey key, InputKeyKind kind, bool isDown, long timestampTicks)
    {
        if (!_recording)
        {
            return;
        }

        var capTicks = CapTicks();
        if (isDown)
        {
            if (timestampTicks > capTicks)
            {
                _droppedEvents++;
                return;
            }

            if (_pressed.ContainsKey(key))
            {
                return;
            }

            // Close the current movement segment so the press follows it on the timeline.
            FlushMovementCore(_moveLastTicks);
            _pressed[key] = new PressState(kind, Math.Max(timestampTicks, _startTicks), _sequence++);
            _lastTicks = Math.Max(_lastTicks, timestampTicks);
            return;
        }

        if (!_pressed.Remove(key, out var press))
        {
            return;
        }

        var start = press.StartTicks;
        var end = Math.Clamp(timestampTicks, start, capTicks);
        _pending.Add(new PendingStep(
            press.Kind == InputKeyKind.Mouse ? MacroStepKind.MouseButtonClick : MacroStepKind.KeyPress,
            key,
            start,
            end,
            press.Sequence));
        _lastTicks = Math.Max(_lastTicks, timestampTicks);
    }

    private void FlushMovementCore(long segmentEndTicks)
    {
        if (!_moveActive)
        {
            return;
        }

        _moveActive = false;
        var start = _moveStartTicks;
        var end = Math.Max(start, segmentEndTicks);
        var dx = _moveDx;
        var dy = _moveDy;
        _moveDx = 0;
        _moveDy = 0;
        if (dx == 0 && dy == 0)
        {
            return;
        }

        if (_pending.Count >= MaxSteps)
        {
            _droppedEvents++;
            return;
        }

        _pending.Add(new PendingStep(
            MacroStepKind.MouseMove,
            InputKey.None,
            start,
            end,
            _sequence++,
            dx,
            dy));
        _lastTicks = Math.Max(_lastTicks, end);
    }

    private List<MacroStep> BuildStepsCore()
    {
        var steps = new List<MacroStep>();
        var cursorMs = 0.0;
        var ordered = _pending
            .OrderBy(step => step.StartTicks)
            .ThenBy(step => step.Sequence)
            .ToList();
        var dropped = 0;
        for (var i = 0; i < ordered.Count; i++)
        {
            var pending = ordered[i];
            if (steps.Count >= MaxSteps)
            {
                dropped += ordered.Count - i;
                break;
            }

            var startMs = Math.Max(0, (pending.StartTicks - _startTicks) * 1000.0 / Stopwatch.Frequency);
            var endMs = Math.Max(startMs, (pending.EndTicks - _startTicks) * 1000.0 / Stopwatch.Frequency);
            endMs = Math.Min(endMs, MaxRecordingDurationMs);
            startMs = Math.Min(startMs, MaxRecordingDurationMs);
            var gap = startMs - cursorMs;
            if (gap > 0.5)
            {
                if (steps.Count == 0)
                {
                    steps.Add(new MacroStep
                    {
                        Kind = MacroStepKind.Delay,
                        DurationMs = Math.Min(gap, MacroStep.MaxDurationMs),
                    });
                }
                else
                {
                    steps[^1].DelayMs = Math.Min(MacroStep.MaxDelayMs, steps[^1].DelayMs + gap);
                }
            }

            var duration = Math.Clamp(endMs - startMs, 0, MacroStep.MaxDurationMs);
            var step = new MacroStep
            {
                Kind = pending.Kind,
                Key = pending.Key,
                DurationMs = duration,
                DelayMs = 0,
            };
            if (pending.Kind == MacroStepKind.MouseMove)
            {
                step.DeltaX = Math.Clamp(pending.DeltaX, -MacroStep.MaxMoveDelta, MacroStep.MaxMoveDelta);
                step.DeltaY = Math.Clamp(pending.DeltaY, -MacroStep.MaxMoveDelta, MacroStep.MaxMoveDelta);
            }

            steps.Add(step);
            cursorMs = Math.Max(cursorMs, endMs);
        }

        if (dropped > 0)
        {
            _droppedEvents += dropped;
        }

        // A trailing zero-duration delay is noise; drop it.
        while (steps.Count > 0
            && steps[^1].Kind == MacroStepKind.Delay
            && steps[^1].DurationMs <= 0)
        {
            steps.RemoveAt(steps.Count - 1);
        }

        return steps;
    }

    private long CapTicks() =>
        _startTicks + (long)(Stopwatch.Frequency * (MaxRecordingDurationMs / 1000.0));

    private void ResetCore()
    {
        _recording = false;
        _moveActive = false;
        _pressed.Clear();
        _pending.Clear();
        _moveDx = 0;
        _moveDy = 0;
        _moveStartTicks = 0;
        _moveLastTicks = 0;
        _lastTicks = 0;
        _sequence = 0;
        _droppedEvents = 0;
    }

    private enum InputKeyKind
    {
        Keyboard,
        Mouse,
    }

    private readonly record struct PressState(InputKeyKind Kind, long StartTicks, long Sequence);

    private readonly record struct PendingStep(
        MacroStepKind Kind,
        InputKey Key,
        long StartTicks,
        long EndTicks,
        long Sequence,
        double DeltaX = 0,
        double DeltaY = 0);
}
