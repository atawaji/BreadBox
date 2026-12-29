namespace Bread.Core.Testing;

using System.Diagnostics;

/// <summary>
/// Sliding-window update-rate tracker for one virtual controller slot. Rates are computed
/// against the caller's current timestamp so a silent slot decays to 0 Hz instead of holding
/// its last value forever.
/// </summary>
public sealed class ControllerUpdateRateTracker
{
    private const int MaxSamples = 2048;

    private readonly Queue<long> _timestamps = new();
    private readonly long _windowTicks;
    private readonly double _windowSeconds;
    private long _lastTimestamp;

    public ControllerUpdateRateTracker(long windowTicks, double windowSeconds)
    {
        if (windowTicks <= 0)
        {
            throw new ArgumentOutOfRangeException(nameof(windowTicks));
        }

        if (windowSeconds <= 0)
        {
            throw new ArgumentOutOfRangeException(nameof(windowSeconds));
        }

        _windowTicks = windowTicks;
        _windowSeconds = windowSeconds;
    }

    public int SampleCount => _timestamps.Count;

    public void Record(long timestampTicks)
    {
        if (_timestamps.Count > 0 && timestampTicks < _lastTimestamp)
        {
            timestampTicks = _lastTimestamp;
        }

        _lastTimestamp = timestampTicks;
        _timestamps.Enqueue(timestampTicks);
        while (_timestamps.Count > MaxSamples)
        {
            _timestamps.Dequeue();
        }

        Prune(timestampTicks);
    }

    public double GetRateHz(long nowTicks)
    {
        Prune(nowTicks);
        return _timestamps.Count / _windowSeconds;
    }

    private void Prune(long nowTicks)
    {
        var cutoff = nowTicks - _windowTicks;
        while (_timestamps.Count > 0 && _timestamps.Peek() < cutoff)
        {
            _timestamps.Dequeue();
        }
    }
}

/// <summary>
/// Thread-safe live store for the Controller Testing Studio. It keeps the latest frame per
/// slot, computes update frequency, and records bounded in-memory event lists for simulation
/// replay and report export. Nothing in this class writes to a virtual controller.
/// </summary>
public sealed class ControllerTestStudio
{
    public const int MinSlot = 1;
    public const int MaxSlot = 4;
    public const int MaxRecordingEvents = 20_000;
    public const double MaxRecordingDurationMs = 120_000;
    public const double UpdateRateWindowSeconds = 1.0;

    private readonly object _sync = new();
    private readonly long _ticksPerSecond;
    private readonly Dictionary<uint, ControllerTestFrame> _latest = new();
    private readonly Dictionary<uint, ControllerUpdateRateTracker> _rates = new();
    private long _nextSequence;

    private bool _recording;
    private uint _recordingSlot;
    private long _recordingStartTicks;
    private bool _recordingTruncated;
    private double _recordingLastOffsetMs;
    private List<ControllerTestEvent> _recordingEvents = new();
    private ControllerTestRecording? _lastRecording;

    public ControllerTestStudio(long? ticksPerSecond = null)
    {
        var frequency = ticksPerSecond ?? Stopwatch.Frequency;
        if (frequency <= 0)
        {
            throw new ArgumentOutOfRangeException(nameof(ticksPerSecond));
        }

        _ticksPerSecond = frequency;
    }

    public long TicksPerSecond => _ticksPerSecond;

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

    public uint RecordingSlot
    {
        get
        {
            lock (_sync)
            {
                return _recording ? _recordingSlot : 0;
            }
        }
    }

    public int RecordingEventCount
    {
        get
        {
            lock (_sync)
            {
                return _recording ? _recordingEvents.Count : 0;
            }
        }
    }

    public bool RecordingTruncated
    {
        get
        {
            lock (_sync)
            {
                return _recording && _recordingTruncated;
            }
        }
    }

    public bool HasRecording
    {
        get
        {
            lock (_sync)
            {
                return _lastRecording is { Events.Count: > 0 };
            }
        }
    }

    public ControllerTestRecording? LastRecording
    {
        get
        {
            lock (_sync)
            {
                return CloneRecording(_lastRecording);
            }
        }
    }

    public long NextSequence() => Interlocked.Increment(ref _nextSequence);

    /// <summary>Publishes the latest frame for a slot and appends it to an active recording.</summary>
    public void Publish(ControllerTestFrame frame)
    {
        ArgumentNullException.ThrowIfNull(frame);
        if (frame.SlotNumber is < MinSlot or > MaxSlot)
        {
            throw new ArgumentOutOfRangeException(
                nameof(frame),
                $"Slot number {frame.SlotNumber} is outside the supported range {MinSlot}-{MaxSlot}.");
        }

        lock (_sync)
        {
            _latest[frame.SlotNumber] = frame;
            GetRateTrackerLocked(frame.SlotNumber).Record(frame.TimestampTicks);

            if (!_recording || frame.SlotNumber != _recordingSlot)
            {
                return;
            }

            if (_recordingStartTicks == 0)
            {
                _recordingStartTicks = frame.TimestampTicks;
            }

            var offsetMs = Math.Max(
                0,
                (frame.TimestampTicks - _recordingStartTicks) * 1000.0 / _ticksPerSecond);
            if (_recordingEvents.Count >= MaxRecordingEvents || offsetMs > MaxRecordingDurationMs)
            {
                _recordingTruncated = true;
                return;
            }

            _recordingEvents.Add(new ControllerTestEvent(offsetMs, frame));
            _recordingLastOffsetMs = Math.Max(_recordingLastOffsetMs, offsetMs);
        }
    }

    public ControllerTestFrame? GetLatest(uint slotNumber)
    {
        lock (_sync)
        {
            return _latest.TryGetValue(slotNumber, out var frame) ? frame : null;
        }
    }

    public IReadOnlyList<ControllerTestFrame> GetLatestFrames()
    {
        lock (_sync)
        {
            return _latest
                .OrderBy(pair => pair.Key)
                .Select(pair => pair.Value)
                .ToList();
        }
    }

    public IReadOnlyList<ControllerTestSlotSnapshot> GetSnapshots(long nowTicks)
    {
        lock (_sync)
        {
            var slots = _latest.Keys.Union(_rates.Keys).OrderBy(slot => slot).ToList();
            return slots
                .Select(slot =>
                {
                    _latest.TryGetValue(slot, out var frame);
                    var rate = _rates.TryGetValue(slot, out var tracker) ? tracker.GetRateHz(nowTicks) : 0;
                    return new ControllerTestSlotSnapshot(slot, frame, rate);
                })
                .ToList();
        }
    }

    public double GetUpdateRateHz(uint slotNumber, long nowTicks)
    {
        lock (_sync)
        {
            return _rates.TryGetValue(slotNumber, out var tracker) ? tracker.GetRateHz(nowTicks) : 0;
        }
    }

    /// <summary>Removes tracked state for a slot that no longer exists.</summary>
    public void RemoveSlot(uint slotNumber)
    {
        lock (_sync)
        {
            _latest.Remove(slotNumber);
            _rates.Remove(slotNumber);
            if (_recording && _recordingSlot == slotNumber)
            {
                _recording = false;
                _recordingEvents = new List<ControllerTestEvent>();
                _recordingTruncated = false;
            }
        }
    }

    /// <summary>Starts a fresh in-memory recording for one slot.</summary>
    /// <param name="slotNumber">Slot to record.</param>
    /// <param name="startTimestampTicks">
    /// Optional recording start timestamp; 0 anchors the first published frame as start.
    /// </param>
    public bool StartRecording(uint slotNumber, long startTimestampTicks = 0)
    {
        if (slotNumber is < MinSlot or > MaxSlot)
        {
            throw new ArgumentOutOfRangeException(nameof(slotNumber));
        }

        lock (_sync)
        {
            if (_recording)
            {
                return false;
            }

            _recording = true;
            _recordingSlot = slotNumber;
            _recordingStartTicks = Math.Max(0, startTimestampTicks);
            _recordingTruncated = false;
            _recordingLastOffsetMs = 0;
            _recordingEvents = new List<ControllerTestEvent>();
            return true;
        }
    }

    /// <summary>Stops the active recording and returns it; null when nothing is being recorded.</summary>
    public ControllerTestRecording? StopRecording()
    {
        lock (_sync)
        {
            if (!_recording)
            {
                return null;
            }

            var recording = new ControllerTestRecording(
                _recordingSlot,
                _recordingStartTicks,
                _recordingLastOffsetMs,
                _ticksPerSecond,
                _recordingTruncated,
                _recordingEvents.ToList());
            _lastRecording = recording;
            _recording = false;
            _recordingEvents = new List<ControllerTestEvent>();
            _recordingTruncated = false;
            return CloneRecording(recording);
        }
    }

    /// <summary>Discards the active recording without replacing the last completed one.</summary>
    public void CancelRecording()
    {
        lock (_sync)
        {
            _recording = false;
            _recordingEvents = new List<ControllerTestEvent>();
            _recordingTruncated = false;
            _recordingLastOffsetMs = 0;
        }
    }

    public void ClearLastRecording()
    {
        lock (_sync)
        {
            _lastRecording = null;
        }
    }

    private ControllerUpdateRateTracker GetRateTrackerLocked(uint slotNumber)
    {
        if (!_rates.TryGetValue(slotNumber, out var tracker))
        {
            tracker = new ControllerUpdateRateTracker(
                _ticksPerSecond,
                UpdateRateWindowSeconds);
            _rates[slotNumber] = tracker;
        }

        return tracker;
    }

    private static ControllerTestRecording? CloneRecording(ControllerTestRecording? recording) =>
        recording is null
            ? null
            : recording with { Events = recording.Events.ToList() };
}

/// <summary>
/// Deterministic simulation-only replay player. It samples a recording and returns frames
/// marked <see cref="ControllerTestFrame.IsSimulated"/>; it has no reference to a real virtual
/// gamepad and cannot change live output.
/// </summary>
public sealed class SimulatedReplayPlayer
{
    private readonly ControllerTestRecording _recording;

    public SimulatedReplayPlayer(ControllerTestRecording recording)
    {
        ArgumentNullException.ThrowIfNull(recording);
        _recording = recording;
    }

    public bool IsPlaying { get; private set; }

    public double PositionMs { get; private set; }

    public double DurationMs => _recording.DurationMs;

    public bool IsComplete => PositionMs >= DurationMs && DurationMs > 0;

    public void Start()
    {
        if (_recording.Events.Count == 0)
        {
            IsPlaying = false;
            PositionMs = 0;
            return;
        }

        PositionMs = 0;
        IsPlaying = true;
    }

    public void Stop()
    {
        IsPlaying = false;
        PositionMs = 0;
    }

    /// <summary>Advances playback by a delta in milliseconds, stopping at the recording end.</summary>
    public void Advance(double deltaMs)
    {
        if (!IsPlaying)
        {
            return;
        }

        PositionMs = Math.Min(DurationMs, PositionMs + Math.Max(0, deltaMs));
        if (PositionMs >= DurationMs)
        {
            IsPlaying = false;
        }
    }

    public ControllerTestFrame? Sample() => SampleAt(PositionMs);

    /// <summary>Returns the simulated frame at the given offset in milliseconds.</summary>
    public ControllerTestFrame? SampleAt(double positionMs)
    {
        if (_recording.Events.Count == 0)
        {
            return null;
        }

        var target = Math.Clamp(positionMs, 0, Math.Max(0, DurationMs));
        ControllerTestEvent? selected = null;
        foreach (var item in _recording.Events)
        {
            if (item.OffsetMs > target)
            {
                break;
            }

            selected = item;
        }

        selected ??= _recording.Events[0];
        var frame = selected.Frame;
        return frame with
        {
            TimestampTicks = _recording.StartTimestampTicks
                + (long)Math.Round(target * _recording.TicksPerSecond / 1000.0),
            IsSimulated = true,
        };
    }
}
