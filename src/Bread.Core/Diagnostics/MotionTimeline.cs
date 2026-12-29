namespace Bread.Core.Diagnostics;

using System.Text.Json;
using System.Text.Json.Serialization;

/// <summary>Logical kind of an entry in the motion timeline.</summary>
public enum TimelineCategory
{
    /// <summary>Keyboard or mouse-button press/release transition.</summary>
    Input,

    /// <summary>Coalesced or raw relative mouse movement.</summary>
    MouseMovement,

    /// <summary>Mapping evaluation decision (activated mappings and context).</summary>
    MappingDecision,

    /// <summary>Requested versus emitted analogue stick position.</summary>
    AnalogPosition,

    /// <summary>Digital controller output change (buttons, triggers, d-pad).</summary>
    ControllerOutput,

    /// <summary>Scripted trajectory start, progress, completion, interruption or cancellation.</summary>
    TrajectoryTransition,
}

/// <summary>One bounded event recorded by <see cref="MotionTimelineRecorder"/>.</summary>
public sealed record TimelineEvent(
    long Sequence,
    long TimestampTicks,
    TimelineCategory Category,
    string Device,
    string Input,
    string VirtualControl,
    string ProfileId,
    string Detail,
    double? RequestedX = null,
    double? RequestedY = null,
    double? EmittedX = null,
    double? EmittedY = null,
    string? TransitionPhase = null);

/// <summary>Filter applied to a timeline snapshot or export. Null/blank fields match everything.</summary>
public sealed record TimelineFilter(
    TimelineCategory? Category = null,
    string? Device = null,
    string? Input = null,
    string? VirtualControl = null,
    string? Profile = null,
    string? Search = null);

/// <summary>Immutable bounded view of the recorder at one instant.</summary>
public sealed record TimelineSnapshot(
    bool IsRecording,
    bool HasData,
    long StartTimestampTicks,
    long LatestTimestampTicks,
    int TotalRecorded,
    int ReturnedCount,
    long DroppedEvents,
    long EvictedEvents,
    IReadOnlyList<TimelineEvent> Events)
{
    public TimeSpan Duration =>
        HasData && LatestTimestampTicks >= StartTimestampTicks
            ? TimeSpan.FromSeconds((LatestTimestampTicks - StartTimestampTicks) / (double)System.Diagnostics.Stopwatch.Frequency)
            : TimeSpan.Zero;
}

/// <summary>
/// Bounded, opt-in recorder for input, mapping, analog and trajectory events. Recording only
/// collects while <see cref="Start"/> was called explicitly. <see cref="TryRecord"/> never
/// blocks callers: if another thread holds the recorder gate the event is counted as dropped
/// and input processing continues untouched. Memory is bounded by both an event cap and a
/// maximum recording duration; the oldest events are evicted when either bound is reached.
/// </summary>
public sealed class MotionTimelineRecorder
{
    public const int DefaultMaxEvents = 4096;
    public const int MaxExportEvents = 8192;
    public const int MaxDetailLength = 320;

    private static readonly JsonSerializerOptions ExportJsonOptions = new()
    {
        WriteIndented = true,
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
    };

    private readonly object _sync = new();
    private readonly Queue<TimelineEvent> _events;
    private readonly int _maxEvents;
    private readonly TimeSpan _maxDuration;

    private long _nextSequence;
    private long _startTimestampTicks;
    private long _latestTimestampTicks;
    private long _recordedCount;
    private long _droppedEvents;
    private long _evictedEvents;
    private bool _recording;

    public MotionTimelineRecorder(int maxEvents = DefaultMaxEvents, TimeSpan? maxDuration = null)
    {
        if (maxEvents < 16)
        {
            throw new ArgumentOutOfRangeException(nameof(maxEvents), "The timeline needs room for at least 16 events.");
        }

        if (maxEvents > MaxExportEvents)
        {
            throw new ArgumentOutOfRangeException(nameof(maxEvents), $"The timeline supports at most {MaxExportEvents} events.");
        }

        var duration = maxDuration ?? TimeSpan.FromSeconds(300);
        if (duration <= TimeSpan.Zero || duration > TimeSpan.FromHours(1))
        {
            throw new ArgumentOutOfRangeException(nameof(maxDuration), "Timeline duration must be between 0 and 1 hour.");
        }

        _maxEvents = maxEvents;
        _maxDuration = duration;
        _events = new Queue<TimelineEvent>(Math.Min(maxEvents, 256));
    }

    public int MaxEvents => _maxEvents;

    public TimeSpan MaxDuration => _maxDuration;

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

    public int Count
    {
        get
        {
            lock (_sync)
            {
                return _events.Count;
            }
        }
    }

    /// <summary>Starts a fresh recording. Calling while already recording is a no-op.</summary>
    public void Start(long timestampTicks)
    {
        lock (_sync)
        {
            if (_recording)
            {
                return;
            }

            _events.Clear();
            _nextSequence = 0;
            _startTimestampTicks = timestampTicks;
            _latestTimestampTicks = timestampTicks;
            _recordedCount = 0;
            _droppedEvents = 0;
            _evictedEvents = 0;
            _recording = true;
        }
    }

    /// <summary>Stops collecting but keeps the captured events available for inspection/export.</summary>
    public void Stop()
    {
        lock (_sync)
        {
            _recording = false;
        }
    }

    /// <summary>Clears captured events and counters. Does not change the recording flag.</summary>
    public void Clear()
    {
        lock (_sync)
        {
            _events.Clear();
            _nextSequence = 0;
            _recordedCount = 0;
            _droppedEvents = 0;
            _evictedEvents = 0;
            _latestTimestampTicks = _startTimestampTicks;
        }
    }

    /// <summary>
    /// Attempts to append an event without blocking. Returns false when recording is off or
    /// the recorder gate is contended; contended callers are counted in <c>DroppedEvents</c>.
    /// </summary>
    public bool TryRecord(TimelineEvent timelineEvent)
    {
        ArgumentNullException.ThrowIfNull(timelineEvent);
        if (!Monitor.TryEnter(_sync))
        {
            Interlocked.Increment(ref _droppedEvents);
            return false;
        }

        try
        {
            if (!_recording)
            {
                return false;
            }

            var timestamp = timelineEvent.TimestampTicks;
            if (timestamp > _latestTimestampTicks)
            {
                _latestTimestampTicks = timestamp;
            }

            var stamped = timelineEvent with
            {
                Sequence = _nextSequence++,
                Detail = Truncate(timelineEvent.Detail, MaxDetailLength),
            };
            _events.Enqueue(stamped);
            _recordedCount++;

            while (_events.Count > _maxEvents)
            {
                _events.Dequeue();
                _evictedEvents++;
            }

            var maxDurationTicks = (long)(_maxDuration.TotalSeconds * System.Diagnostics.Stopwatch.Frequency);
            var cutoff = _latestTimestampTicks - maxDurationTicks;
            while (_events.Count > 0 && _events.Peek().TimestampTicks < cutoff)
            {
                _events.Dequeue();
                _evictedEvents++;
            }

            return true;
        }
        finally
        {
            Monitor.Exit(_sync);
        }
    }

    /// <summary>Returns a filtered snapshot of the bounded buffer.</summary>
    public TimelineSnapshot GetSnapshot(TimelineFilter? filter = null)
    {
        lock (_sync)
        {
            var events = new List<TimelineEvent>(_events.Count);
            foreach (var timelineEvent in _events)
            {
                if (Matches(timelineEvent, filter))
                {
                    events.Add(timelineEvent);
                }
            }

            return new TimelineSnapshot(
                _recording,
                _recordedCount > 0 || _events.Count > 0,
                _startTimestampTicks,
                _latestTimestampTicks,
                _events.Count,
                events.Count,
                _droppedEvents,
                _evictedEvents,
                events);
        }
    }

    /// <summary>
    /// Serializes the filtered timeline as versioned JSON. Device identifiers are replaced by
    /// stable aliases (<c>device-1</c>, <c>device-2</c>, ...) unless
    /// <paramref name="includeDeviceIdentifiers"/> is explicitly true.
    /// </summary>
    public string ExportJson(TimelineFilter? filter = null, bool includeDeviceIdentifiers = false)
    {
        var snapshot = GetSnapshot(filter);
        var deviceAliases = new Dictionary<string, string>(StringComparer.Ordinal);
        var exportStart = snapshot.Events.Count > 0
            ? snapshot.Events[0].TimestampTicks
            : snapshot.StartTimestampTicks;
        var exported = new List<TimelineExportEvent>(snapshot.Events.Count);
        foreach (var timelineEvent in snapshot.Events)
        {
            var device = timelineEvent.Device;
            if (!includeDeviceIdentifiers && !string.IsNullOrWhiteSpace(device))
            {
                if (!deviceAliases.TryGetValue(device, out var alias))
                {
                    alias = $"device-{deviceAliases.Count + 1}";
                    deviceAliases[device] = alias;
                }

                device = alias;
            }

            exported.Add(new TimelineExportEvent(
                timelineEvent.Sequence,
                Math.Round((timelineEvent.TimestampTicks - exportStart) / (double)System.Diagnostics.Stopwatch.Frequency, 6),
                timelineEvent.Category.ToString(),
                device,
                timelineEvent.Input,
                timelineEvent.VirtualControl,
                timelineEvent.ProfileId,
                timelineEvent.Detail,
                timelineEvent.RequestedX,
                timelineEvent.RequestedY,
                timelineEvent.EmittedX,
                timelineEvent.EmittedY,
                timelineEvent.TransitionPhase));
        }

        var document = new TimelineExportDocument(
            SchemaVersion: 1,
            RedactedDeviceIdentifiers: !includeDeviceIdentifiers,
            EventCount: exported.Count,
            DroppedEvents: snapshot.DroppedEvents,
            EvictedEvents: snapshot.EvictedEvents,
            Events: exported);
        return JsonSerializer.Serialize(document, ExportJsonOptions);
    }

    private static bool Matches(TimelineEvent timelineEvent, TimelineFilter? filter)
    {
        if (filter is null)
        {
            return true;
        }

        if (filter.Category is { } category && timelineEvent.Category != category)
        {
            return false;
        }

        return MatchesField(timelineEvent.Device, filter.Device)
            && MatchesField(timelineEvent.Input, filter.Input)
            && MatchesField(timelineEvent.VirtualControl, filter.VirtualControl)
            && MatchesField(timelineEvent.ProfileId, filter.Profile)
            && (string.IsNullOrWhiteSpace(filter.Search)
                || Contains(timelineEvent.Detail, filter.Search)
                || Contains(timelineEvent.TransitionPhase, filter.Search)
                || Contains(timelineEvent.Input, filter.Search)
                || Contains(timelineEvent.VirtualControl, filter.Search));
    }

    private static bool MatchesField(string value, string? expected) =>
        string.IsNullOrWhiteSpace(expected) || Contains(value, expected);

    private static bool Contains(string? value, string? expected) =>
        value is not null && expected is not null && value.Contains(expected.Trim(), StringComparison.OrdinalIgnoreCase);

    private static string Truncate(string value, int maxLength)
    {
        if (string.IsNullOrEmpty(value) || value.Length <= maxLength)
        {
            return value ?? string.Empty;
        }

        return value[..(maxLength - 3)] + "...";
    }

    public sealed record TimelineExportDocument(
        int SchemaVersion,
        bool RedactedDeviceIdentifiers,
        int EventCount,
        long DroppedEvents,
        long EvictedEvents,
        IReadOnlyList<TimelineExportEvent> Events);

    public sealed record TimelineExportEvent(
        long Sequence,
        double TimeSeconds,
        string Category,
        string Device,
        string Input,
        string VirtualControl,
        string ProfileId,
        string Detail,
        double? RequestedX,
        double? RequestedY,
        double? EmittedX,
        double? EmittedY,
        string? TransitionPhase);
}
