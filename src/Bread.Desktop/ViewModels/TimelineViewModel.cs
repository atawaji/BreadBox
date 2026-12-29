namespace Bread.Desktop.ViewModels;

using System.Collections.ObjectModel;
using System.Globalization;
using System.IO;
using Bread.Application;
using Bread.Core.Common;
using Bread.Core.Diagnostics;
using Bread.Desktop.Commands;

/// <summary>Selectable category filter option; a null value means all categories.</summary>
public sealed record TimelineCategoryOption(TimelineCategory? Value, string Label);

/// <summary>One event row shown in the motion timeline grid.</summary>
public sealed class TimelineEventRow
{
    public TimelineEventRow(TimelineEvent source, double timeSeconds)
    {
        Source = source ?? throw new ArgumentNullException(nameof(source));
        TimeSeconds = timeSeconds;
    }

    public TimelineEvent Source { get; }

    public long Sequence => Source.Sequence;

    public double TimeSeconds { get; }

    public string TimeText => TimeSeconds.ToString("0.000", CultureInfo.InvariantCulture) + " s";

    public string CategoryText => Source.Category.ToString();

    public string Device => Source.Device;

    public string Input => Source.Input;

    public string VirtualControl => Source.VirtualControl;

    public string ProfileId => Source.ProfileId;

    public string Detail => Source.Detail;

    public string Phase => Source.TransitionPhase ?? string.Empty;

    public bool HasAnalogComparison =>
        Source.RequestedX.HasValue || Source.RequestedY.HasValue || Source.EmittedX.HasValue || Source.EmittedY.HasValue;

    public string AnalogComparisonText => HasAnalogComparison
        ? string.Format(
            CultureInfo.InvariantCulture,
            "requested ({0:0.###}, {1:0.###}) -> emitted ({2:0.###}, {3:0.###})",
            Source.RequestedX ?? 0,
            Source.RequestedY ?? 0,
            Source.EmittedX ?? 0,
            Source.EmittedY ?? 0)
        : string.Empty;

    public string SummaryText =>
        $"#{Sequence}  {TimeText}  [{CategoryText}]  {Device}  {Input}  {VirtualControl}  {Detail}";
}

/// <summary>
/// Motion timeline view model: explicit start/stop recording, bounded live grid, filters over
/// category/device/input/virtual control/profile plus text search, and JSON export with device
/// identifiers redacted by default. Recording itself lives in <see cref="BreadHost"/> and Core;
/// the page calls <see cref="RefreshNow()"/> on a dispatcher timer.
/// </summary>
public sealed class TimelineViewModel : ObservableObject, IDisposable
{
    private const string AllCategoriesLabel = "All categories";

    private readonly BreadHost _host;
    private readonly StatusReporter _setStatus;
    private readonly ObservableCollection<TimelineEventRow> _events = new();

    private TimelineCategoryOption _selectedCategory;
    private string _deviceFilter = string.Empty;
    private string _inputFilter = string.Empty;
    private string _virtualControlFilter = string.Empty;
    private string _profileFilter = string.Empty;
    private string _searchText = string.Empty;
    private TimelineEventRow? _selectedEvent;
    private string _exportPath = DefaultExportPath();
    private bool _includeDeviceIdentifiers;
    private bool _isRecording;
    private bool _hasEvents;
    private int _visibleEvents;
    private int _totalRecorded;
    private long _droppedEvents;
    private long _evictedEvents;
    private string _durationText = "0.000 s";
    private string _statusMessage = "Timeline idle. Start recording to capture events.";
    private bool _isStatusError;
    private string _lastSignature = string.Empty;
    private bool _disposed;

    public TimelineViewModel(
        BreadHost host,
        StatusReporter setStatus)
    {
        _host = host ?? throw new ArgumentNullException(nameof(host));
        _setStatus = setStatus ?? throw new ArgumentNullException(nameof(setStatus));

        CategoryOptions = new[]
        {
            new TimelineCategoryOption(null, AllCategoriesLabel),
            new TimelineCategoryOption(TimelineCategory.Input, "Input"),
            new TimelineCategoryOption(TimelineCategory.MouseMovement, "Mouse movement"),
            new TimelineCategoryOption(TimelineCategory.MappingDecision, "Mapping decision"),
            new TimelineCategoryOption(TimelineCategory.AnalogPosition, "Analog position"),
            new TimelineCategoryOption(TimelineCategory.ControllerOutput, "Controller output"),
            new TimelineCategoryOption(TimelineCategory.TrajectoryTransition, "Trajectory transition"),
        };
        _selectedCategory = CategoryOptions[0];

        StartCommand = new RelayCommand(StartRecording, () => !_disposed && !_isRecording);
        StopCommand = new RelayCommand(StopRecording, () => !_disposed && _isRecording);
        ClearCommand = new RelayCommand(ClearEvents, () => !_disposed);
        ExportCommand = new RelayCommand(Export, () => !_disposed);
        RefreshCommand = new RelayCommand(() => RefreshNow(force: true));

        CapacityText = string.Format(
            CultureInfo.InvariantCulture,
            "Bounded buffer: {0} events, max {1:0} s recording. Oldest events are evicted first; input processing is never blocked.",
            _host.Timeline.MaxEvents,
            _host.Timeline.MaxDuration.TotalSeconds);
        RefreshNow(force: true);
    }

    public IReadOnlyList<TimelineCategoryOption> CategoryOptions { get; }

    public ObservableCollection<TimelineEventRow> Events => _events;

    public string CapacityText { get; }

    public RelayCommand StartCommand { get; }

    public RelayCommand StopCommand { get; }

    public RelayCommand ClearCommand { get; }

    public RelayCommand ExportCommand { get; }

    public RelayCommand RefreshCommand { get; }

    public bool IsRecording
    {
        get => _isRecording;
        private set
        {
            if (SetProperty(ref _isRecording, value))
            {
                OnPropertyChanged(nameof(RecordingStateText));
                OnPropertyChanged(nameof(RecordingBadgeText));
                StartCommand.RaiseCanExecuteChanged();
                StopCommand.RaiseCanExecuteChanged();
            }
        }
    }

    public string RecordingStateText => IsRecording ? "Recording" : "Stopped";

    public string RecordingBadgeText => IsRecording ? "REC" : "IDLE";

    public bool HasEvents
    {
        get => _hasEvents;
        private set => SetProperty(ref _hasEvents, value);
    }

    public TimelineCategoryOption SelectedCategory
    {
        get => _selectedCategory;
        set
        {
            if (value is null || !SetProperty(ref _selectedCategory, value))
            {
                return;
            }

            RefreshNow(force: true);
        }
    }

    public string DeviceFilter
    {
        get => _deviceFilter;
        set
        {
            if (SetProperty(ref _deviceFilter, value ?? string.Empty))
            {
                RefreshNow(force: true);
            }
        }
    }

    public string InputFilter
    {
        get => _inputFilter;
        set
        {
            if (SetProperty(ref _inputFilter, value ?? string.Empty))
            {
                RefreshNow(force: true);
            }
        }
    }

    public string VirtualControlFilter
    {
        get => _virtualControlFilter;
        set
        {
            if (SetProperty(ref _virtualControlFilter, value ?? string.Empty))
            {
                RefreshNow(force: true);
            }
        }
    }

    public string ProfileFilter
    {
        get => _profileFilter;
        set
        {
            if (SetProperty(ref _profileFilter, value ?? string.Empty))
            {
                RefreshNow(force: true);
            }
        }
    }

    public string SearchText
    {
        get => _searchText;
        set
        {
            if (SetProperty(ref _searchText, value ?? string.Empty))
            {
                RefreshNow(force: true);
            }
        }
    }

    public TimelineEventRow? SelectedEvent
    {
        get => _selectedEvent;
        set
        {
            if (SetProperty(ref _selectedEvent, value))
            {
                OnPropertyChanged(nameof(SelectedEventDetail));
                OnPropertyChanged(nameof(HasSelectedEvent));
            }
        }
    }

    public bool HasSelectedEvent => SelectedEvent is not null;

    public string SelectedEventDetail => SelectedEvent is not { } row
        ? "Select an event to inspect its detail."
        : string.Join(
            Environment.NewLine,
            $"#{row.Sequence} at {row.TimeText} | {row.CategoryText}" +
            (string.IsNullOrEmpty(row.Phase) ? string.Empty : $" | phase {row.Phase}"),
            $"Device: {row.Device}",
            $"Input: {row.Input}",
            $"Virtual control: {(string.IsNullOrEmpty(row.VirtualControl) ? "-" : row.VirtualControl)}",
            $"Profile: {(string.IsNullOrEmpty(row.ProfileId) ? "-" : row.ProfileId)}",
            $"Detail: {row.Detail}" +
            (row.HasAnalogComparison ? Environment.NewLine + "Analog: " + row.AnalogComparisonText : string.Empty));

    public int VisibleEvents
    {
        get => _visibleEvents;
        private set
        {
            if (SetProperty(ref _visibleEvents, value))
            {
                OnPropertyChanged(nameof(StatsText));
            }
        }
    }

    public int TotalRecorded
    {
        get => _totalRecorded;
        private set
        {
            if (SetProperty(ref _totalRecorded, value))
            {
                OnPropertyChanged(nameof(StatsText));
            }
        }
    }

    public long DroppedEvents
    {
        get => _droppedEvents;
        private set
        {
            if (SetProperty(ref _droppedEvents, value))
            {
                OnPropertyChanged(nameof(StatsText));
            }
        }
    }

    public long EvictedEvents
    {
        get => _evictedEvents;
        private set
        {
            if (SetProperty(ref _evictedEvents, value))
            {
                OnPropertyChanged(nameof(StatsText));
            }
        }
    }

    public string DurationText
    {
        get => _durationText;
        private set
        {
            if (SetProperty(ref _durationText, value))
            {
                OnPropertyChanged(nameof(StatsText));
            }
        }
    }

    public string StatsText =>
        $"{VisibleEvents} shown | {TotalRecorded} buffered | duration {DurationText} | dropped {DroppedEvents} | evicted {EvictedEvents}";

    public string ExportPath
    {
        get => _exportPath;
        set => SetProperty(ref _exportPath, value ?? string.Empty);
    }

    public bool IncludeDeviceIdentifiers
    {
        get => _includeDeviceIdentifiers;
        set
        {
            if (SetProperty(ref _includeDeviceIdentifiers, value))
            {
                OnPropertyChanged(nameof(ExportRedactionText));
            }
        }
    }

    public string ExportRedactionText => IncludeDeviceIdentifiers
        ? "Raw export: device identifiers are written unchanged."
        : "Redacted export (default): device names and ids become device-1, device-2, ...";

    public string StatusMessage
    {
        get => _statusMessage;
        private set => SetProperty(ref _statusMessage, value);
    }

    public bool IsStatusError
    {
        get => _isStatusError;
        private set => SetProperty(ref _isStatusError, value);
    }

    /// <summary>Rebuilds the filtered snapshot from the host recorder.</summary>
    public void RefreshNow() => RefreshNow(force: false);

    public void RefreshNow(bool force)
    {
        if (_disposed)
        {
            return;
        }

        var snapshot = _host.Timeline.GetSnapshot(BuildFilter());
        var signature = BuildSignature(snapshot);
        if (!force && string.Equals(signature, _lastSignature, StringComparison.Ordinal))
        {
            return;
        }

        _lastSignature = signature;
        var selectedSequence = SelectedEvent?.Sequence;
        var rows = new List<TimelineEventRow>(snapshot.Events.Count);
        foreach (var timelineEvent in snapshot.Events)
        {
            var seconds = Math.Max(
                0.0,
                (timelineEvent.TimestampTicks - snapshot.StartTimestampTicks) / (double)System.Diagnostics.Stopwatch.Frequency);
            rows.Add(new TimelineEventRow(timelineEvent, seconds));
        }

        _events.Clear();
        foreach (var row in rows)
        {
            _events.Add(row);
        }

        SelectedEvent = selectedSequence is { } sequence
            ? _events.FirstOrDefault(row => row.Sequence == sequence)
            : null;
        IsRecording = snapshot.IsRecording;
        HasEvents = _events.Count > 0;
        VisibleEvents = snapshot.ReturnedCount;
        TotalRecorded = snapshot.TotalRecorded;
        DroppedEvents = snapshot.DroppedEvents;
        EvictedEvents = snapshot.EvictedEvents;
        DurationText = snapshot.Duration.TotalSeconds.ToString("0.000", CultureInfo.InvariantCulture) + " s";
    }

    /// <summary>Builds the filter currently entered in the timeline controls.</summary>
    public TimelineFilter BuildFilter() => new(
        SelectedCategory?.Value,
        NullIfBlank(DeviceFilter),
        NullIfBlank(InputFilter),
        NullIfBlank(VirtualControlFilter),
        NullIfBlank(ProfileFilter),
        NullIfBlank(SearchText));

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        StartCommand.RaiseCanExecuteChanged();
        StopCommand.RaiseCanExecuteChanged();
        ClearCommand.RaiseCanExecuteChanged();
        ExportCommand.RaiseCanExecuteChanged();
        RefreshCommand.RaiseCanExecuteChanged();
    }

    private static string DefaultExportPath()
    {
        var documents = Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments);
        if (string.IsNullOrWhiteSpace(documents))
        {
            documents = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        }

        return Path.Combine(documents, "bread-timeline.json");
    }

    private static string? NullIfBlank(string? value) =>
        string.IsNullOrWhiteSpace(value) ? null : value.Trim();

    private static string BuildSignature(TimelineSnapshot snapshot)
    {
        var first = snapshot.Events.Count > 0 ? snapshot.Events[0].Sequence : -1;
        var last = snapshot.Events.Count > 0 ? snapshot.Events[^1].Sequence : -1;
        return string.Join(
            "|",
            snapshot.IsRecording,
            snapshot.TotalRecorded,
            snapshot.ReturnedCount,
            snapshot.DroppedEvents,
            snapshot.EvictedEvents,
            first,
            last,
            snapshot.LatestTimestampTicks,
            snapshot.StartTimestampTicks);
    }

    private void StartRecording()
    {
        try
        {
            _host.StartTimelineRecording();
        }
        catch (Exception exception)
        {
            SetLocalStatus($"The timeline could not start recording: {exception.Message}", isError: true);
            return;
        }

        SetLocalStatus("Started timeline recording. Capture/mapping events are recorded until you press Stop.");
        RefreshNow(force: true);
    }

    private void StopRecording()
    {
        try
        {
            _host.StopTimelineRecording();
        }
        catch (Exception exception)
        {
            SetLocalStatus($"The timeline could not stop recording: {exception.Message}", isError: true);
            return;
        }

        RefreshNow(force: true);
        SetLocalStatus($"Stopped timeline recording. {TotalRecorded} event(s) captured (kept for inspection/export).");
    }

    private void ClearEvents()
    {
        try
        {
            _host.ClearTimeline();
        }
        catch (Exception exception)
        {
            SetLocalStatus($"The timeline could not be cleared: {exception.Message}", isError: true);
            return;
        }

        _lastSignature = string.Empty;
        RefreshNow(force: true);
        SetLocalStatus("Cleared all captured timeline events.");
    }

    private void Export()
    {
        var path = ExportPath;
        if (string.IsNullOrWhiteSpace(path))
        {
            SetLocalStatus("Enter an export path before exporting the timeline.", isError: true);
            return;
        }

        var filter = BuildFilter();
        var includeDevices = IncludeDeviceIdentifiers;
        if (!_host.TryExportTimeline(path, filter, includeDevices, out var error))
        {
            SetLocalStatus(error, isError: true);
            return;
        }

        var count = _host.Timeline.GetSnapshot(filter).ReturnedCount;
        var mode = includeDevices ? "raw device identifiers" : "device identifiers redacted";
        SetLocalStatus($"Exported {count} timeline event(s) to '{path}' ({mode}).");
    }

    private void SetLocalStatus(string message, bool isError = false)
    {
        StatusMessage = message;
        IsStatusError = isError;
        _setStatus(message, isError);
    }
}
