namespace Bread.Core.Diagnostics;

using System.Diagnostics;

/// <summary>
/// Bounded, opt-in diagnostic event recorder. Live events are always published to
/// <see cref="LiveEventPublished"/> for the on-screen live monitor, but nothing is retained in
/// the bounded history until <see cref="StartRecording"/> is called. Every stored string is
/// passed through <see cref="DiagnosticRedactor"/> first. All public members are thread-safe;
/// capture threads publish while the UI thread samples and exports.
/// </summary>
public sealed class DiagnosticRecorder
{
    private readonly object _sync = new();
    private readonly DiagnosticRedactor _redactor;
    private readonly DiagnosticRecordingLimits _limits;
    private readonly Func<long> _timestampProvider;
    private readonly Queue<DiagnosticEvent> _events = new();
    private readonly Queue<QueueSample> _queueSamples = new();
    private readonly Queue<LatencySample> _latencySamples = new();
    private readonly Queue<MacroExecutionRecord> _macroHistory = new();
    private readonly Queue<ProfileSwitchRecord> _profileSwitches = new();
    private long _sequence;
    private bool _isRecording;

    public DiagnosticRecorder(
        DiagnosticRedactor? redactor = null,
        DiagnosticRecordingLimits? limits = null,
        Func<long>? timestampProvider = null)
    {
        _redactor = redactor ?? new DiagnosticRedactor();
        _limits = limits ?? DiagnosticRecordingLimits.Default;
        _limits.Validate();
        _timestampProvider = timestampProvider ?? Stopwatch.GetTimestamp;
    }

    /// <summary>Raised when recording is started or stopped (may fire from any thread).</summary>
    public event EventHandler? RecordingStateChanged;

    /// <summary>Raised for every published event, recorded or not, for the live monitor.</summary>
    public event EventHandler<DiagnosticEvent>? LiveEventPublished;

    public DiagnosticRecorderLimitsView Limits => new(
        _limits.MaxEvents,
        _limits.MaxSamples,
        _limits.MaxHistory);

    /// <summary>The redactor applied to every stored or published diagnostic string.</summary>
    public DiagnosticRedactor Redactor => _redactor;

    public bool IsRecording
    {
        get
        {
            lock (_sync)
            {
                return _isRecording;
            }
        }
    }

    /// <summary>Starts retaining bounded, redacted history. Existing retained history is kept.</summary>
    public void StartRecording()
    {
        var changed = false;
        lock (_sync)
        {
            if (!_isRecording)
            {
                _isRecording = true;
                changed = true;
            }
        }

        if (changed)
        {
            RecordingStateChanged?.Invoke(this, EventArgs.Empty);
        }
    }

    /// <summary>Stops retaining history. History already recorded stays available for export.</summary>
    public void StopRecording()
    {
        var changed = false;
        lock (_sync)
        {
            if (_isRecording)
            {
                _isRecording = false;
                changed = true;
            }
        }

        if (changed)
        {
            RecordingStateChanged?.Invoke(this, EventArgs.Empty);
        }
    }

    /// <summary>Discards all retained history. Does not change the recording state.</summary>
    public void Clear()
    {
        lock (_sync)
        {
            _events.Clear();
            _queueSamples.Clear();
            _latencySamples.Clear();
            _macroHistory.Clear();
            _profileSwitches.Clear();
        }
    }

    /// <summary>
    /// Publishes a live event and, while recording, stores a redacted copy in the bounded event
    /// history. Returns the sanitized event that was published.
    /// </summary>
    public DiagnosticEvent Publish(
        DiagnosticCategory category,
        DiagnosticSeverity severity,
        string source,
        string control,
        string detail,
        long? timestampTicks = null)
    {
        DiagnosticEvent published;
        lock (_sync)
        {
            published = new DiagnosticEvent(
                ++_sequence,
                timestampTicks ?? _timestampProvider(),
                category,
                severity,
                _redactor.Redact(source),
                _redactor.Redact(control),
                _redactor.Redact(detail));
            if (_isRecording)
            {
                _events.Enqueue(published);
                TrimTo(_events, _limits.MaxEvents);
            }
        }

        LiveEventPublished?.Invoke(this, published);
        return published;
    }

    /// <summary>Stores a queue/latency observation when recording is active.</summary>
    public void RecordQueueSample(QueueSample sample)
    {
        lock (_sync)
        {
            if (!_isRecording)
            {
                return;
            }

            _queueSamples.Enqueue(sample);
            TrimTo(_queueSamples, _limits.MaxSamples);
        }
    }

    /// <summary>Stores a latency observation when recording is active.</summary>
    public void RecordLatencySample(LatencySample sample)
    {
        lock (_sync)
        {
            if (!_isRecording)
            {
                return;
            }

            _latencySamples.Enqueue(sample);
            TrimTo(_latencySamples, _limits.MaxSamples);
        }
    }

    /// <summary>Stores a macro execution transition when recording is active.</summary>
    public void RecordMacroExecution(MacroExecutionRecord record)
    {
        lock (_sync)
        {
            if (!_isRecording)
            {
                return;
            }

            _macroHistory.Enqueue(record with
            {
                MacroId = _redactor.Redact(record.MacroId),
                Name = _redactor.Redact(record.Name),
                Reason = record.Reason is null ? null : _redactor.Redact(record.Reason),
            });
            TrimTo(_macroHistory, _limits.MaxHistory);
        }
    }

    /// <summary>Stores a profile switch when recording is active.</summary>
    public void RecordProfileSwitch(ProfileSwitchRecord record)
    {
        lock (_sync)
        {
            if (!_isRecording)
            {
                return;
            }

            _profileSwitches.Enqueue(record with
            {
                FromProfileId = _redactor.Redact(record.FromProfileId),
                FromProfileName = _redactor.Redact(record.FromProfileName),
                ToProfileId = _redactor.Redact(record.ToProfileId),
                ToProfileName = _redactor.Redact(record.ToProfileName),
                Source = _redactor.Redact(record.Source),
            });
            TrimTo(_profileSwitches, _limits.MaxHistory);
        }
    }

    /// <summary>Captures a bounded, immutable copy of everything currently retained.</summary>
    public DiagnosticsRecordingSnapshot Snapshot()
    {
        lock (_sync)
        {
            return new DiagnosticsRecordingSnapshot(
                _isRecording,
                _limits.MaxEvents,
                _limits.MaxSamples,
                _limits.MaxHistory,
                _events.ToArray(),
                _queueSamples.ToArray(),
                _latencySamples.ToArray(),
                _macroHistory.ToArray(),
                _profileSwitches.ToArray());
        }
    }

    private static void TrimTo<T>(Queue<T> queue, int capacity)
    {
        while (queue.Count > capacity)
        {
            queue.Dequeue();
        }
    }
}

/// <summary>Read-only view of the configured recorder capacities.</summary>
public sealed record DiagnosticRecorderLimitsView(int MaxEvents, int MaxSamples, int MaxHistory);
