namespace Bread.Desktop.ViewModels;

using System.Collections.ObjectModel;
using System.Globalization;
using System.IO;
using System.Windows;
using System.Windows.Media;
using Bread.Application.Diagnostics;
using Bread.Core.Common;
using Bread.Core.Diagnostics;
using Bread.Desktop.Commands;

/// <summary>One row in the live input event monitor (session-only, never exported).</summary>
public sealed record LiveEventRow(long Sequence, string Category, string Severity, string Text);

/// <summary>
/// Diagnostics Laboratory view model. It renders bounded, redacted snapshots produced by
/// <see cref="DiagnosticsLabService"/>. Recording and the live monitor are both explicit
/// opt-ins; both are visible in the UI, and the service clears retained history on request.
/// </summary>
public sealed class DiagnosticsLabViewModel : ObservableObject, IDisposable
{
    public const int MaxLiveEvents = 100;
    public const double GraphWidth = 260;
    public const double GraphHeight = 56;

    private readonly DiagnosticsLabService _service;
    private readonly Action<Action> _dispatch;
    private readonly Func<bool> _developerModeProvider;
    private DiagnosticsLabSnapshot? _snapshot;
    private bool _isLiveMonitorEnabled;
    private string _bundlePath;
    private string _exportStatus = "No bundle exported yet.";
    private bool _isExportError;
    private bool _hasLiveEvents;
    private bool _hasMacroHistory;
    private bool _hasProfileHistory;
    private bool _hasErrors;
    private bool _hasCompatibilityFindings;
    private bool _hasDevices;
    private bool _hasControllerOutputs;
    private bool _hasHealthMonitors;
    private bool _hasPipelineStages;
    private bool _isRecording;
    private string _recordingStatusText = "Not recording — history is not retained until you start recording.";
    private PointCollection _queueGraphPoints = new();
    private PointCollection _latencyGraphPoints = new();
    private string _queueGraphSummary = "No queue samples recorded yet.";
    private string _latencyGraphSummary = "No latency samples recorded yet.";
    private string _rawInputSummary = "No snapshot yet.";
    private string _rawInputDetail = string.Empty;
    private string _sessionSummary = "No snapshot yet.";
    private string _pipelineSummaryText = "No snapshot yet.";
    private string _performanceWorkingSet = "-";
    private string _performanceManaged = "-";
    private string _performanceCpu = "-";
    private string _performanceUptime = "-";
    private string _performanceThreads = "-";
    private string _performanceEvents = "-";
    private string _performanceLatency = "-";
    private string _compatibilityOverall = "-";
    private string _compatibilitySummary = "No snapshot yet.";
    private string _lastUpdatedText = "No snapshot yet.";
    private string _developerEnvironmentText = string.Empty;
    private bool _developerMode;
    private bool _disposed;

    public DiagnosticsLabViewModel(
        DiagnosticsLabService service,
        Action<Action>? dispatch = null,
        Func<bool>? developerModeProvider = null)
    {
        _service = service ?? throw new ArgumentNullException(nameof(service));
        _dispatch = dispatch ?? DefaultDispatch;
        _developerModeProvider = developerModeProvider ?? (() => _developerMode);
        _bundlePath = DefaultBundlePath();

        ToggleRecordingCommand = new RelayCommand(ToggleRecording);
        ClearLiveCommand = new RelayCommand(ClearLiveEvents);
        ClearHistoryCommand = new RelayCommand(() =>
        {
            _service.ClearHistory();
            if (_snapshot is not null)
            {
                _snapshot = _snapshot with { Recording = _service.Recorder.Snapshot() };
            }

            RefreshFromSnapshot();
        });
        ExportBundleCommand = new RelayCommand(ExportBundle);
        OpenBundleFolderCommand = new RelayCommand(OpenBundleFolder);
        _service.Recorder.LiveEventPublished += OnLiveEventPublished;
    }

    public RelayCommand ToggleRecordingCommand { get; }

    public RelayCommand ClearLiveCommand { get; }

    public RelayCommand ClearHistoryCommand { get; }

    public RelayCommand ExportBundleCommand { get; }

    public RelayCommand OpenBundleFolderCommand { get; }

    public ObservableCollection<LiveEventRow> LiveEvents { get; } = new();

    public ObservableCollection<DiagnosticsDeviceInfo> Devices { get; } = new();

    public ObservableCollection<ControllerOutputSnapshot> ControllerOutputs { get; } = new();

    public ObservableCollection<PipelineStageReading> PipelineStages { get; } = new();

    public ObservableCollection<HealthMonitorReading> HealthMonitors { get; } = new();

    public ObservableCollection<ErrorHistoryRecord> Errors { get; } = new();

    public ObservableCollection<MacroExecutionRecord> MacroHistory { get; } = new();

    public ObservableCollection<ProfileSwitchRecord> ProfileHistory { get; } = new();

    public ObservableCollection<HardwareCompatibilityFinding> CompatibilityFindings { get; } = new();

    public DiagnosticsLabSnapshot? Snapshot => _snapshot;

    public bool IsLiveMonitorEnabled
    {
        get => _isLiveMonitorEnabled;
        set
        {
            if (!SetProperty(ref _isLiveMonitorEnabled, value))
            {
                return;
            }

            if (!value)
            {
                _dispatch(() =>
                {
                    LiveEvents.Clear();
                    HasLiveEvents = false;
                });
            }
        }
    }

    public bool IsRecording
    {
        get => _isRecording;
        private set
        {
            if (SetProperty(ref _isRecording, value))
            {
                OnPropertyChanged(nameof(RecordingToggleText));
            }
        }
    }

    public string RecordingStatusText
    {
        get => _recordingStatusText;
        private set => SetProperty(ref _recordingStatusText, value);
    }

    public string RecordingToggleText => IsRecording ? "Stop recording" : "Start recording";

    public string BundlePath
    {
        get => _bundlePath;
        set => SetProperty(ref _bundlePath, value ?? string.Empty);
    }

    public string ExportStatus
    {
        get => _exportStatus;
        private set => SetProperty(ref _exportStatus, value);
    }

    public bool IsExportError
    {
        get => _isExportError;
        private set => SetProperty(ref _isExportError, value);
    }

    public bool HasLiveEvents
    {
        get => _hasLiveEvents;
        private set => SetProperty(ref _hasLiveEvents, value);
    }

    public bool HasMacroHistory
    {
        get => _hasMacroHistory;
        private set => SetProperty(ref _hasMacroHistory, value);
    }

    public bool HasProfileHistory
    {
        get => _hasProfileHistory;
        private set => SetProperty(ref _hasProfileHistory, value);
    }

    public bool HasErrors
    {
        get => _hasErrors;
        private set => SetProperty(ref _hasErrors, value);
    }

    public bool HasCompatibilityFindings
    {
        get => _hasCompatibilityFindings;
        private set => SetProperty(ref _hasCompatibilityFindings, value);
    }

    public bool HasDevices
    {
        get => _hasDevices;
        private set => SetProperty(ref _hasDevices, value);
    }

    public bool HasControllerOutputs
    {
        get => _hasControllerOutputs;
        private set => SetProperty(ref _hasControllerOutputs, value);
    }

    public bool HasHealthMonitors
    {
        get => _hasHealthMonitors;
        private set => SetProperty(ref _hasHealthMonitors, value);
    }

    public bool HasPipelineStages
    {
        get => _hasPipelineStages;
        private set => SetProperty(ref _hasPipelineStages, value);
    }

    public PointCollection QueueGraphPoints
    {
        get => _queueGraphPoints;
        private set => SetProperty(ref _queueGraphPoints, value);
    }

    public PointCollection LatencyGraphPoints
    {
        get => _latencyGraphPoints;
        private set => SetProperty(ref _latencyGraphPoints, value);
    }

    public string QueueGraphSummary
    {
        get => _queueGraphSummary;
        private set => SetProperty(ref _queueGraphSummary, value);
    }

    public string LatencyGraphSummary
    {
        get => _latencyGraphSummary;
        private set => SetProperty(ref _latencyGraphSummary, value);
    }

    public string RawInputSummary
    {
        get => _rawInputSummary;
        private set => SetProperty(ref _rawInputSummary, value);
    }

    public string RawInputDetail
    {
        get => _rawInputDetail;
        private set => SetProperty(ref _rawInputDetail, value);
    }

    public string SessionSummary
    {
        get => _sessionSummary;
        private set => SetProperty(ref _sessionSummary, value);
    }

    public string PipelineSummaryText
    {
        get => _pipelineSummaryText;
        private set => SetProperty(ref _pipelineSummaryText, value);
    }

    public string PerformanceWorkingSet
    {
        get => _performanceWorkingSet;
        private set => SetProperty(ref _performanceWorkingSet, value);
    }

    public string PerformanceManaged
    {
        get => _performanceManaged;
        private set => SetProperty(ref _performanceManaged, value);
    }

    public string PerformanceCpu
    {
        get => _performanceCpu;
        private set => SetProperty(ref _performanceCpu, value);
    }

    public string PerformanceUptime
    {
        get => _performanceUptime;
        private set => SetProperty(ref _performanceUptime, value);
    }

    public string PerformanceThreads
    {
        get => _performanceThreads;
        private set => SetProperty(ref _performanceThreads, value);
    }

    public string PerformanceEvents
    {
        get => _performanceEvents;
        private set => SetProperty(ref _performanceEvents, value);
    }

    public string PerformanceLatency
    {
        get => _performanceLatency;
        private set => SetProperty(ref _performanceLatency, value);
    }

    public string CompatibilityOverall
    {
        get => _compatibilityOverall;
        private set => SetProperty(ref _compatibilityOverall, value);
    }

    public string CompatibilitySummary
    {
        get => _compatibilitySummary;
        private set => SetProperty(ref _compatibilitySummary, value);
    }

    public string LastUpdatedText
    {
        get => _lastUpdatedText;
        private set => SetProperty(ref _lastUpdatedText, value);
    }

    public string DeveloperEnvironmentText
    {
        get => _developerEnvironmentText;
        private set => SetProperty(ref _developerEnvironmentText, value);
    }

    public bool DeveloperMode
    {
        get => _developerMode;
        private set => SetProperty(ref _developerMode, value);
    }

    /// <summary>Default export path under the user's Documents folder.</summary>
    public static string DefaultBundlePath()
    {
        var documents = Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments);
        if (string.IsNullOrWhiteSpace(documents))
        {
            documents = Path.GetTempPath();
        }

        return Path.Combine(
            documents,
            "Bread Diagnostics",
            $"bread-diagnostics-{DateTime.Now:yyyyMMdd-HHmmss}.zip");
    }

    /// <summary>Formats Stopwatch ticks as a monotonic mm:ss.fff readout for live rows.</summary>
    public static string FormatTicks(long timestampTicks)
    {
        var seconds = timestampTicks / (double)System.Diagnostics.Stopwatch.Frequency;
        return TimeSpan.FromSeconds(seconds).ToString(@"mm\:ss\.fff", CultureInfo.InvariantCulture);
    }

    /// <summary>Applies a fresh snapshot to every bound collection and readout.</summary>
    public void Update(DiagnosticsLabSnapshot snapshot)
    {
        ArgumentNullException.ThrowIfNull(snapshot);
        _snapshot = snapshot;
        DeveloperMode = snapshot.DeveloperMode;

        _dispatch(() =>
        {
            Replace(Devices, snapshot.Devices);
            HasDevices = Devices.Count > 0;
            Replace(ControllerOutputs, snapshot.ControllerOutputs);
            HasControllerOutputs = ControllerOutputs.Count > 0;
            Replace(PipelineStages, snapshot.PipelineStages);
            HasPipelineStages = PipelineStages.Count > 0;
            Replace(HealthMonitors, snapshot.HealthMonitors);
            HasHealthMonitors = HealthMonitors.Count > 0;
            Replace(Errors, snapshot.Errors);
            HasErrors = Errors.Count > 0;
            Replace(CompatibilityFindings, snapshot.Compatibility.Findings);
            HasCompatibilityFindings = CompatibilityFindings.Count > 0;
            RefreshFromSnapshot();
        });
    }

    /// <summary>Starts or stops opt-in recording.</summary>
    public void ToggleRecording()
    {
        if (_service.IsRecording)
        {
            _service.StopRecording();
        }
        else
        {
            _service.StartRecording();
        }

        IsRecording = _service.IsRecording;
        RefreshFromSnapshot();
    }

    /// <summary>Exports the latest snapshot (or a fresh sample) to <see cref="BundlePath"/>.</summary>
    public void ExportBundle()
    {
        try
        {
            var snapshot = _service.Sample(DeveloperMode);
            var result = DiagnosticBundleExporter.Export(snapshot, BundlePath);
            IsExportError = false;
            ExportStatus =
                $"Exported {result.EntryCount} entries ({result.EventCount} recorded event(s), {result.ErrorCount} warning/error row(s), {result.SizeBytes} bytes) to {result.Path} — redacted.";
        }
        catch (Exception exception)
        {
            IsExportError = true;
            ExportStatus = $"Bundle export failed: {exception.Message}";
        }
    }

    /// <summary>Opens the folder that contains the bundle path in Explorer.</summary>
    public void OpenBundleFolder()
    {
        try
        {
            var directory = Path.GetDirectoryName(Path.GetFullPath(BundlePath));
            if (string.IsNullOrWhiteSpace(directory))
            {
                IsExportError = true;
                ExportStatus = "Bundle path has no folder.";
                return;
            }

            Directory.CreateDirectory(directory);
            System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo
            {
                FileName = directory,
                UseShellExecute = true,
            });
        }
        catch (Exception exception)
        {
            IsExportError = true;
            ExportStatus = $"Could not open the bundle folder: {exception.Message}";
        }
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        _service.Recorder.LiveEventPublished -= OnLiveEventPublished;
    }

    private void OnLiveEventPublished(object? sender, DiagnosticEvent e)
    {
        if (_disposed)
        {
            return;
        }

        _dispatch(() =>
        {
            if (_isLiveMonitorEnabled)
            {
                LiveEvents.Add(new LiveEventRow(
                    e.Sequence,
                    e.Category.ToString(),
                    e.Severity.ToString(),
                    $"{FormatTicks(e.TimestampTicks)} [{e.Category}] {e.Source} · {e.Control} · {e.Detail}"));
                while (LiveEvents.Count > MaxLiveEvents)
                {
                    LiveEvents.RemoveAt(0);
                }

                HasLiveEvents = LiveEvents.Count > 0;
            }

            if (_service.IsRecording && _snapshot is not null)
            {
                // Keep the retention readouts current between timer ticks while recording.
                RefreshRecordingReadout();
            }
        });
    }

    private void ClearLiveEvents()
    {
        _dispatch(() =>
        {
            LiveEvents.Clear();
            HasLiveEvents = false;
        });
    }

    private void RefreshFromSnapshot()
    {
        IsRecording = _service.IsRecording;
        RefreshRecordingReadout();
        if (_snapshot is null)
        {
            return;
        }

        var snapshot = _snapshot;
        Replace(MacroHistory, snapshot.Recording.MacroHistory);
        HasMacroHistory = MacroHistory.Count > 0;
        Replace(ProfileHistory, snapshot.Recording.ProfileSwitchHistory);
        HasProfileHistory = ProfileHistory.Count > 0;

        RawInputSummary = snapshot.RawInput.Summary;
        RawInputDetail = snapshot.RawInput.IsAvailable
            ? $"{snapshot.RawInput.KeyboardEvents} key event(s), {snapshot.RawInput.MouseEvents} mouse event(s), {snapshot.RawInput.DeviceChangeEvents} device change(s), {snapshot.RawInput.DuplicateEventsFiltered} duplicate(s) filtered, {snapshot.RawInput.MalformedPackets} malformed, {snapshot.RawInput.MouseMovementSamples} movement sample(s)."
            : "The active input monitor does not expose Raw Input counters.";
        SessionSummary =
            $"Capture {(snapshot.InputCaptureRunning ? "running" : "stopped")} · Emulation {(snapshot.EmulationStarted ? "started" : "stopped")} · {snapshot.SlotCount} slot(s) · Driver {(snapshot.DriverReady ? "ready" : "missing")} · Profile {snapshot.ActiveGameProfile ?? "(none)"}";

        var pipeline = snapshot.Pipeline;
        PipelineSummaryText =
            $"{(pipeline.IsAsyncPipeline ? "Asynchronous" : "Synchronous")} pipeline · queued {pipeline.QueuedEvents}, processed {pipeline.ProcessedEvents}, dropped {pipeline.DroppedEvents}, high water {pipeline.QueueHighWaterMark}/{pipeline.InputQueueCapacity + pipeline.MovementQueueCapacity}, backpressure {pipeline.BackpressureDrops}, movement drops {pipeline.MovementDrops}, reconciled {pipeline.ReconciledEvents}";

        var performance = snapshot.Performance;
        PerformanceWorkingSet = performance.WorkingSetText;
        PerformanceManaged = performance.ManagedMemoryText;
        PerformanceCpu = performance.CpuTimeText;
        PerformanceUptime = performance.UptimeText;
        PerformanceThreads = performance.ThreadCount.ToString(CultureInfo.InvariantCulture);
        PerformanceEvents = $"{performance.ProcessedEvents} processed, {performance.DroppedEvents} dropped, {performance.StuckKeyReleases} stuck-key release(s)";
        PerformanceLatency =
            $"Capture → translation avg {performance.AverageCaptureToTranslationMs:F2} ms, p95 {performance.P95CaptureToTranslationMs:F2} ms · Translation → output avg {performance.AverageTranslationToOutputMs:F2} ms, p95 {performance.P95TranslationToOutputMs:F2} ms";

        CompatibilityOverall = snapshot.Compatibility.OverallStatus;
        CompatibilitySummary = snapshot.Compatibility.Summary;
        LastUpdatedText = $"Updated {snapshot.CapturedUtc.ToLocalTime().ToString("HH:mm:ss", CultureInfo.InvariantCulture)} · Bread {snapshot.AppVersion}";
        DeveloperEnvironmentText =
            $"{snapshot.RuntimeDescription} · {snapshot.OperatingSystemDescription} · {snapshot.ProcessArchitecture} · Developer mode {(snapshot.DeveloperMode ? "on" : "off")}";

        BuildGraphs(snapshot.Recording);
    }

    private void RefreshRecordingReadout()
    {
        var recording = _service.Recorder.Snapshot();
        IsRecording = recording.IsRecording;
        RecordingStatusText = recording.IsRecording
            ? $"REC — recording {recording.Events.Count}/{recording.EventCapacity} event(s), {recording.QueueSamples.Count}/{recording.SampleCapacity} sample(s), {recording.MacroHistory.Count} macro transition(s), {recording.ProfileSwitchHistory.Count} profile switch(es) retained (bounded, redacted, session only)."
            : recording.Events.Count > 0 || recording.QueueSamples.Count > 0 || recording.MacroHistory.Count > 0 || recording.ProfileSwitchHistory.Count > 0
                ? $"Not recording — {recording.Events.Count} event(s), {recording.QueueSamples.Count} sample(s), {recording.MacroHistory.Count} macro transition(s) and {recording.ProfileSwitchHistory.Count} profile switch(es) remain retained until Bread exits or you clear history."
                : "Not recording — history is not retained until you start recording.";
    }

    private void BuildGraphs(DiagnosticsRecordingSnapshot recording)
    {
        var queue = recording.QueueSamples;
        QueueGraphPoints = BuildQueuePoints(queue);
        QueueGraphSummary = queue.Count == 0
            ? "No queue samples recorded yet."
            : $"Last {queue.Count} sample(s) · peak {queue.Max(sample => sample.Utilization) * 100.0:F1}% of {queue[^1].TotalCapacity} slots · dropped {queue[^1].DroppedEvents}, backpressure {queue[^1].BackpressureDrops}";

        var latency = recording.LatencySamples;
        LatencyGraphPoints = BuildLatencyPoints(latency);
        LatencyGraphSummary = latency.Count == 0
            ? "No latency samples recorded yet."
            : $"Last {latency.Count} sample(s) · capture p95 peak {latency.Max(sample => sample.CaptureP95Ms):F2} ms · output p95 peak {latency.Max(sample => sample.OutputP95Ms):F2} ms";
    }

    private static PointCollection BuildQueuePoints(IReadOnlyList<QueueSample> samples)
    {
        var points = new PointCollection();
        if (samples.Count == 0)
        {
            return points;
        }

        var count = samples.Count;
        for (var index = 0; index < count; index++)
        {
            var x = count == 1 ? GraphWidth / 2.0 : index * (GraphWidth / (count - 1));
            var y = GraphHeight - (Math.Clamp(samples[index].Utilization, 0d, 1d) * (GraphHeight - 2));
            points.Add(new Point(x, y));
        }

        return points;
    }

    private static PointCollection BuildLatencyPoints(IReadOnlyList<LatencySample> samples)
    {
        var points = new PointCollection();
        if (samples.Count == 0)
        {
            return points;
        }

        var peak = samples.Max(sample => Math.Max(sample.CaptureP95Ms, Math.Max(sample.CaptureAverageMs, Math.Max(sample.OutputP95Ms, sample.OutputAverageMs))));
        var scale = peak <= 0.0001 ? 1d : peak;
        var count = samples.Count;
        for (var index = 0; index < count; index++)
        {
            var x = count == 1 ? GraphWidth / 2.0 : index * (GraphWidth / (count - 1));
            var value = Math.Max(samples[index].CaptureP95Ms, samples[index].OutputP95Ms);
            var y = GraphHeight - (Math.Clamp(value / scale, 0d, 1d) * (GraphHeight - 2));
            points.Add(new Point(x, y));
        }

        return points;
    }

    private void Replace<T>(ObservableCollection<T> target, IReadOnlyList<T> source)
    {
        target.Clear();
        foreach (var item in source)
        {
            target.Add(item);
        }
    }

    private static void DefaultDispatch(Action action)
    {
        var dispatcher = Application.Current?.Dispatcher;
        if (dispatcher is null || dispatcher.CheckAccess())
        {
            action();
        }
        else
        {
            dispatcher.BeginInvoke(action);
        }
    }
}
