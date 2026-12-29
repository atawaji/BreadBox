namespace Bread.Desktop.ViewModels;

using System.Collections.ObjectModel;
using System.Globalization;
using System.Windows;
using System.Windows.Media;
using Bread.Application;
using Bread.Core.Analog;
using Bread.Core.Common;
using Bread.Core.Domain;
using Bread.Desktop.Commands;

/// <summary>One saved trajectory in the library list.</summary>
public sealed class TrajectoryListItem
{
    private TrajectoryListItem(AnalogTrajectoryDefinition definition, string summary)
    {
        Definition = definition;
        DefinitionId = definition.Id;
        Name = definition.Name;
        Summary = summary;
    }

    public string DefinitionId { get; }

    public string Name { get; }

    public string Summary { get; }

    internal AnalogTrajectoryDefinition Definition { get; }

    public static TrajectoryListItem From(AnalogTrajectoryDefinition definition)
    {
        ArgumentNullException.ThrowIfNull(definition);
        var key = definition.ActivationKey == InputKey.None
            ? "manual"
            : $"{definition.ActivationKey} {definition.TriggerMode}";
        var summary =
            $"{definition.Stick} stick | {definition.Waypoints.Count} points | " +
            $"{definition.PlaybackDurationSeconds.ToString("0.00", CultureInfo.InvariantCulture)} s | " +
            $"{definition.Direction} | {key}" +
            (definition.Loop ? " | loop" : string.Empty);
        return new TrajectoryListItem(definition.Clone(), summary);
    }
}

/// <summary>One template choice shown in the trajectory studio.</summary>
public sealed class TrajectoryTemplateOption
{
    private readonly AnalogTrajectoryDefinition _template;

    public TrajectoryTemplateOption(AnalogTrajectoryDefinition template, string description)
    {
        _template = template.Clone();
        Description = description;
    }

    public string Key => _template.Id;

    public string Name => _template.Name;

    public string Description { get; }

    public AnalogTrajectoryDefinition CreateDefinition()
    {
        var copy = _template.Clone();
        copy.Id = AnalogTrajectoryDefinition.NewId();
        copy.ProfileId = null;
        copy.ActivationKey = InputKey.None;
        return copy;
    }
}

/// <summary>Selectable physical key for ComboBox bindings.</summary>
public sealed record TrajectoryKeyOption(InputKey Value, string Label);

/// <summary>Editable grid row for a single trajectory waypoint.</summary>
public sealed class TrajectoryWaypointRowViewModel : ObservableObject
{
    private static readonly IReadOnlyList<TrajectorySegmentKind> SegmentKinds =
        Enum.GetValues<TrajectorySegmentKind>();

    private readonly Action _changed;
    private int _index;
    private double _timeSeconds;
    private double _x;
    private double _y;
    private TrajectorySegmentKind _segment;
    private double _inHandleX;
    private double _inHandleY;
    private double _outHandleX;
    private double _outHandleY;

    public TrajectoryWaypointRowViewModel(TrajectoryWaypoint source, int index, Action changed)
    {
        ArgumentNullException.ThrowIfNull(source);
        _changed = changed ?? throw new ArgumentNullException(nameof(changed));
        _index = index;
        _timeSeconds = source.TimeSeconds;
        _x = source.X;
        _y = source.Y;
        _segment = source.Segment;
        _inHandleX = source.InHandleX;
        _inHandleY = source.InHandleY;
        _outHandleX = source.OutHandleX;
        _outHandleY = source.OutHandleY;
    }

    public int Index
    {
        get => _index;
        set
        {
            if (SetProperty(ref _index, value))
            {
                OnPropertyChanged(nameof(Header));
            }
        }
    }

    public string Header => $"Waypoint {Index + 1}";

    public IReadOnlyList<TrajectorySegmentKind> SegmentOptions => SegmentKinds;

    public double TimeSeconds
    {
        get => _timeSeconds;
        set
        {
            if (SetProperty(ref _timeSeconds, value))
            {
                _changed();
            }
        }
    }

    public double X
    {
        get => _x;
        set
        {
            if (SetProperty(ref _x, value))
            {
                _changed();
            }
        }
    }

    public double Y
    {
        get => _y;
        set
        {
            if (SetProperty(ref _y, value))
            {
                _changed();
            }
        }
    }

    public TrajectorySegmentKind Segment
    {
        get => _segment;
        set
        {
            if (SetProperty(ref _segment, value))
            {
                _changed();
            }
        }
    }

    public double InHandleX
    {
        get => _inHandleX;
        set
        {
            if (SetProperty(ref _inHandleX, value))
            {
                _changed();
            }
        }
    }

    public double InHandleY
    {
        get => _inHandleY;
        set
        {
            if (SetProperty(ref _inHandleY, value))
            {
                _changed();
            }
        }
    }

    public double OutHandleX
    {
        get => _outHandleX;
        set
        {
            if (SetProperty(ref _outHandleX, value))
            {
                _changed();
            }
        }
    }

    public double OutHandleY
    {
        get => _outHandleY;
        set
        {
            if (SetProperty(ref _outHandleY, value))
            {
                _changed();
            }
        }
    }

    public TrajectoryWaypoint ToWaypoint() => new()
    {
        TimeSeconds = TimeSeconds,
        X = X,
        Y = Y,
        Segment = Segment,
        InHandleX = InHandleX,
        InHandleY = InHandleY,
        OutHandleX = OutHandleX,
        OutHandleY = OutHandleY,
    };
}

/// <summary>
/// View model for the trajectory editor / motion studio. Owns the in-memory draft, the saved
/// library selection, local canvas preview animation and host playback calls. All trajectory
/// validation, sampling, persistence and playback live in Core and <see cref="BreadHost"/>.
/// </summary>
public sealed class TrajectoryEditorViewModel : ObservableObject, IDisposable
{
    private const double CanvasSize = 200.0;
    private const double CanvasCenter = CanvasSize / 2.0;
    private const double CanvasRadius = 84.0;
    private const double ThumbRadius = 7.0;

    private readonly BreadHost _host;
    private readonly StatusReporter _setStatus;
    private readonly Func<string, bool> _confirmDiscard;
    private readonly Action<Action> _dispatch;
    private readonly ObservableCollection<TrajectoryWaypointRowViewModel> _waypoints = new();
    private readonly ObservableCollection<string> _validationErrors = new();
    private readonly ObservableCollection<TrajectoryListItem> _savedTrajectories = new();

    private string _draftId = AnalogTrajectoryDefinition.NewId();
    private string _draftName = "New trajectory";
    private AnalogStickId _selectedStick = AnalogStickId.Right;
    private TrajectoryPlaybackDirection _selectedDirection = TrajectoryPlaybackDirection.Forward;
    private TrajectoryTriggerMode _selectedTriggerMode = TrajectoryTriggerMode.Press;
    private InputKey _selectedActivationKey = InputKey.None;
    private InputKey _selectedInterruptKey = InputKey.None;
    private InputKey _selectedCancelKey = InputKey.None;
    private string _profileBindingText = string.Empty;
    private bool _loop;
    private bool _hasUnsavedChanges;
    private bool _isDraftValid = true;
    private string _validationSummary = "Trajectory is valid.";
    private string _statusMessage = "Ready.";
    private bool _isStatusError;
    private TrajectoryListItem? _selectedSaved;
    private bool _suppressSelection;
    private bool _loadingDraft;
    private bool _disposed;
    private string _savedSignature = string.Empty;
    private string libraryStatusText = string.Empty;
    private string _activePlaybackText = "No trajectory playing.";
    private bool _hasActivePlayback;

    private double _scaleX = 1.0;
    private double _scaleY = 1.0;
    private double _rotationDegrees;
    private double _targetDurationSeconds = 0.5;

    private PointCollection _previewPathPoints = new();
    private double _previewThumbX = CanvasCenter - ThumbRadius;
    private double _previewThumbY = CanvasCenter - ThumbRadius;
    private double _previewX;
    private double _previewY;
    private bool _isPreviewRunning;
    private double _previewElapsedSeconds;
    private double _previewDurationSeconds;
    private string _previewPositionText = "Preview idle.";
    private string _previewStatusText = "Preview idle.";
    private IReadOnlyList<AnalogTrajectoryPoint>? _previewPoints;
    private bool _previewLoop;

    public TrajectoryEditorViewModel(
        BreadHost host,
        StatusReporter setStatus,
        Func<string, bool>? confirmDiscard = null,
        Action<Action>? dispatch = null)
    {
        _host = host ?? throw new ArgumentNullException(nameof(host));
        _setStatus = setStatus ?? throw new ArgumentNullException(nameof(setStatus));
        _confirmDiscard = confirmDiscard ?? (_ => true);
        _dispatch = dispatch ?? (action => action());

        Templates = new[]
        {
            new TrajectoryTemplateOption(
                TrajectoryTemplates.Create(TrajectoryTemplates.CircleSweepKey)!,
                "Closed rounded orbit on the right stick (loops)."),
            new TrajectoryTemplateOption(
                TrajectoryTemplates.Create(TrajectoryTemplates.FigureEightKey)!,
                "Figure-eight sweep on the right stick (loops)."),
            new TrajectoryTemplateOption(
                TrajectoryTemplates.Create(TrajectoryTemplates.FlickAndBackKey)!,
                "Fast right flick with a short hold and return."),
            new TrajectoryTemplateOption(
                TrajectoryTemplates.Create(TrajectoryTemplates.SlowPanKey)!,
                "Three-second eased pan on the left stick."),
            new TrajectoryTemplateOption(
                TrajectoryTemplates.Create(TrajectoryTemplates.SlalomSweepKey)!,
                "Left-stick slalom from left to right."),
        };

        var noneOption = new TrajectoryKeyOption(InputKey.None, "None (manual only)");
        var optionalNone = new TrajectoryKeyOption(InputKey.None, "None");
        var keys = Enum.GetValues<InputKey>().Where(key => key != InputKey.None).ToArray();
        ActivationKeyOptions = new[] { noneOption }
            .Concat(keys.Select(key => new TrajectoryKeyOption(key, key.ToString())))
            .ToList();
        OptionalKeyOptions = new[] { optionalNone }
            .Concat(keys.Select(key => new TrajectoryKeyOption(key, key.ToString())))
            .ToList();

        NewCommand = new RelayCommand(NewDraft);
        DuplicateCommand = new RelayCommand(DuplicateDraft, () => !_disposed);
        ApplyTemplateCommand = new RelayCommand<TrajectoryTemplateOption>(ApplyTemplate);
        SaveCommand = new RelayCommand(SaveDraft);
        DeleteCommand = new RelayCommand(DeleteDraft);
        AddWaypointCommand = new RelayCommand(AddWaypoint);
        RemoveWaypointCommand = new RelayCommand<TrajectoryWaypointRowViewModel>(RemoveWaypoint);
        ApplyScaleCommand = new RelayCommand(ApplyScale);
        ApplyRotationCommand = new RelayCommand(ApplyRotation);
        MirrorXCommand = new RelayCommand(MirrorX);
        MirrorYCommand = new RelayCommand(MirrorY);
        SetDurationCommand = new RelayCommand(SetDuration);
        TestCommand = new RelayCommand(TestDraft);
        CancelCommand = new RelayCommand(CancelPlayback);

        _host.TrajectoriesChanged += OnHostTrajectoriesChanged;
        _host.TrajectoryPlaybackChanged += OnHostTrajectoryPlaybackChanged;

        RefreshSavedList(selectId: null);
        if (_savedTrajectories.Count > 0)
        {
            RefreshSavedList(_savedTrajectories[0].DefinitionId);
            LoadDraft(_savedTrajectories[0].Definition.Clone(), markSaved: true);
            _statusMessage = $"Editing saved trajectory '{_savedTrajectories[0].Name}'.";
        }
        else
        {
            LoadDraft(CreateDefaultDefinition(), markSaved: true);
            _savedSignature = ComputeDraftSignature();
            HasUnsavedChanges = false;
        }

        RefreshPlaybackState();
        OnPropertyChanged(nameof(LibraryStatusText));
    }

    public IReadOnlyList<TrajectoryTemplateOption> Templates { get; }

    public IReadOnlyList<TrajectoryKeyOption> ActivationKeyOptions { get; }

    public IReadOnlyList<TrajectoryKeyOption> OptionalKeyOptions { get; }

    public IReadOnlyList<AnalogStickId> StickOptions { get; } = Enum.GetValues<AnalogStickId>();

    public IReadOnlyList<TrajectoryPlaybackDirection> DirectionOptions { get; } =
        Enum.GetValues<TrajectoryPlaybackDirection>();

    public IReadOnlyList<TrajectoryTriggerMode> TriggerModeOptions { get; } =
        Enum.GetValues<TrajectoryTriggerMode>();

    public ObservableCollection<TrajectoryWaypointRowViewModel> Waypoints => _waypoints;

    public ObservableCollection<string> ValidationErrors => _validationErrors;

    public ObservableCollection<TrajectoryListItem> SavedTrajectories => _savedTrajectories;

    public RelayCommand NewCommand { get; }

    public RelayCommand DuplicateCommand { get; }

    public RelayCommand<TrajectoryTemplateOption> ApplyTemplateCommand { get; }

    public RelayCommand SaveCommand { get; }

    public RelayCommand DeleteCommand { get; }

    public RelayCommand AddWaypointCommand { get; }

    public RelayCommand<TrajectoryWaypointRowViewModel> RemoveWaypointCommand { get; }

    public RelayCommand ApplyScaleCommand { get; }

    public RelayCommand ApplyRotationCommand { get; }

    public RelayCommand MirrorXCommand { get; }

    public RelayCommand MirrorYCommand { get; }

    public RelayCommand SetDurationCommand { get; }

    public RelayCommand TestCommand { get; }

    public RelayCommand CancelCommand { get; }

    public string DraftId
    {
        get => _draftId;
        private set => SetProperty(ref _draftId, value);
    }

    public string DraftName
    {
        get => _draftName;
        set
        {
            if (SetProperty(ref _draftName, value ?? string.Empty))
            {
                MarkDirtyFromEdit();
            }
        }
    }

    public AnalogStickId SelectedStick
    {
        get => _selectedStick;
        set
        {
            if (SetProperty(ref _selectedStick, value))
            {
                MarkDirtyFromEdit();
            }
        }
    }

    public TrajectoryPlaybackDirection SelectedDirection
    {
        get => _selectedDirection;
        set
        {
            if (SetProperty(ref _selectedDirection, value))
            {
                MarkDirtyFromEdit();
            }
        }
    }

    public TrajectoryTriggerMode SelectedTriggerMode
    {
        get => _selectedTriggerMode;
        set
        {
            if (SetProperty(ref _selectedTriggerMode, value))
            {
                MarkDirtyFromEdit();
            }
        }
    }

    public InputKey SelectedActivationKey
    {
        get => _selectedActivationKey;
        set
        {
            if (SetProperty(ref _selectedActivationKey, value))
            {
                MarkDirtyFromEdit();
            }
        }
    }

    public InputKey SelectedInterruptKey
    {
        get => _selectedInterruptKey;
        set
        {
            if (SetProperty(ref _selectedInterruptKey, value))
            {
                MarkDirtyFromEdit();
            }
        }
    }

    public InputKey SelectedCancelKey
    {
        get => _selectedCancelKey;
        set
        {
            if (SetProperty(ref _selectedCancelKey, value))
            {
                MarkDirtyFromEdit();
            }
        }
    }

    public string ProfileBindingText
    {
        get => _profileBindingText;
        set
        {
            if (SetProperty(ref _profileBindingText, value ?? string.Empty))
            {
                MarkDirtyFromEdit();
            }
        }
    }

    public bool Loop
    {
        get => _loop;
        set
        {
            if (SetProperty(ref _loop, value))
            {
                MarkDirtyFromEdit();
            }
        }
    }

    public bool HasUnsavedChanges
    {
        get => _hasUnsavedChanges;
        private set => SetProperty(ref _hasUnsavedChanges, value);
    }

    public bool IsDraftValid
    {
        get => _isDraftValid;
        private set => SetProperty(ref _isDraftValid, value);
    }

    public string ValidationSummary
    {
        get => _validationSummary;
        private set => SetProperty(ref _validationSummary, value);
    }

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

    public string LibraryStatusText
    {
        get => libraryStatusText;
        private set => SetProperty(ref libraryStatusText, value);
    }

    public string ActivePlaybackText
    {
        get => _activePlaybackText;
        private set => SetProperty(ref _activePlaybackText, value);
    }

    public bool HasActivePlayback
    {
        get => _hasActivePlayback;
        private set => SetProperty(ref _hasActivePlayback, value);
    }

    public TrajectoryListItem? SelectedSaved
    {
        get => _selectedSaved;
        set
        {
            if (_suppressSelection)
            {
                if (SetProperty(ref _selectedSaved, value))
                {
                    OnPropertyChanged(nameof(DeleteCommand));
                }

                return;
            }

            if (ReferenceEquals(_selectedSaved, value))
            {
                return;
            }

            if (value is null)
            {
                SetProperty(ref _selectedSaved, null);
                return;
            }

            if (HasUnsavedChanges
                && !_confirmDiscard($"Discard unsaved changes to trajectory '{DraftName}' before loading '{value.Name}'?"))
            {
                OnPropertyChanged();
                return;
            }

            if (SetProperty(ref _selectedSaved, value))
            {
                LoadDraft(value.Definition.Clone(), markSaved: true);
                SetLocalStatus($"Editing saved trajectory '{value.Name}'.");
            }
        }
    }

    public double ScaleX
    {
        get => _scaleX;
        set => SetProperty(ref _scaleX, value);
    }

    public double ScaleY
    {
        get => _scaleY;
        set => SetProperty(ref _scaleY, value);
    }

    public double RotationDegrees
    {
        get => _rotationDegrees;
        set => SetProperty(ref _rotationDegrees, value);
    }

    public double TargetDurationSeconds
    {
        get => _targetDurationSeconds;
        set => SetProperty(ref _targetDurationSeconds, value);
    }

    public PointCollection PreviewPathPoints
    {
        get => _previewPathPoints;
        private set => SetProperty(ref _previewPathPoints, value);
    }

    public double PreviewThumbX
    {
        get => _previewThumbX;
        private set => SetProperty(ref _previewThumbX, value);
    }

    public double PreviewThumbY
    {
        get => _previewThumbY;
        private set => SetProperty(ref _previewThumbY, value);
    }

    public double PreviewX
    {
        get => _previewX;
        private set => SetProperty(ref _previewX, value);
    }

    public double PreviewY
    {
        get => _previewY;
        private set => SetProperty(ref _previewY, value);
    }

    public bool IsPreviewRunning
    {
        get => _isPreviewRunning;
        private set => SetProperty(ref _isPreviewRunning, value);
    }

    public double PreviewElapsedSeconds
    {
        get => _previewElapsedSeconds;
        private set => SetProperty(ref _previewElapsedSeconds, value);
    }

    public double PreviewDurationSeconds
    {
        get => _previewDurationSeconds;
        private set => SetProperty(ref _previewDurationSeconds, value);
    }

    public string PreviewPositionText
    {
        get => _previewPositionText;
        private set => SetProperty(ref _previewPositionText, value);
    }

    public string PreviewStatusText
    {
        get => _previewStatusText;
        private set => SetProperty(ref _previewStatusText, value);
    }

    /// <summary>Builds a fresh definition from the current editor draft.</summary>
    public AnalogTrajectoryDefinition BuildDraftDefinition() => new()
    {
        Id = string.IsNullOrWhiteSpace(_draftId) ? AnalogTrajectoryDefinition.NewId() : _draftId,
        Name = _draftName ?? string.Empty,
        Stick = _selectedStick,
        Waypoints = _waypoints.Select(row => row.ToWaypoint()).ToList(),
        Loop = _loop,
        Direction = _selectedDirection,
        ProfileId = string.IsNullOrWhiteSpace(_profileBindingText) ? null : _profileBindingText.Trim(),
        ActivationKey = _selectedActivationKey,
        TriggerMode = _selectedTriggerMode,
        InterruptKey = _selectedInterruptKey,
        CancelKey = _selectedCancelKey,
    };

    /// <summary>
    /// Advances the local canvas preview animation. The page timer calls this periodically;
    /// tests call it directly with deterministic deltas.
    /// </summary>
    public void AdvancePreview(TimeSpan delta)
    {
        if (!IsPreviewRunning || _previewPoints is null || _previewPoints.Count == 0 || delta <= TimeSpan.Zero)
        {
            return;
        }

        var duration = Math.Max(0.001, _previewDurationSeconds);
        var elapsed = _previewElapsedSeconds + delta.TotalSeconds;
        if (elapsed >= duration)
        {
            if (_previewLoop)
            {
                elapsed %= duration;
            }
            else
            {
                elapsed = duration;
                IsPreviewRunning = false;
                PreviewStatusText = "Preview idle (complete)";
            }
        }

        PreviewElapsedSeconds = elapsed;
        UpdatePreviewThumb();
    }

    private void OnHostTrajectoriesChanged(object? sender, EventArgs e)
    {
        _dispatch(() =>
        {
            if (!_disposed)
            {
                RefreshSavedList(selectId: null);
                RefreshPlaybackState();
            }
        });
    }

    private void OnHostTrajectoryPlaybackChanged(object? sender, TrajectoryPlaybackChangedEventArgs e)
    {
        _dispatch(() =>
        {
            if (!_disposed)
            {
                RefreshPlaybackState();
            }
        });
    }

    private void RefreshSavedList(string? selectId)
    {
        var wantedId = selectId ?? _selectedSaved?.DefinitionId ?? _draftId;
        _suppressSelection = true;
        try
        {
            var items = _host.Trajectories.Select(TrajectoryListItem.From).ToList();
            _savedTrajectories.Clear();
            foreach (var item in items)
            {
                _savedTrajectories.Add(item);
            }

            var target = items.FirstOrDefault(item =>
                string.Equals(item.DefinitionId, wantedId, StringComparison.OrdinalIgnoreCase));
            _selectedSaved = target;
            OnPropertyChanged(nameof(SelectedSaved));
        }
        finally
        {
            _suppressSelection = false;
        }

        LibraryStatusText = _savedTrajectories.Count == 0
            ? "No saved trajectories yet."
            : $"{_savedTrajectories.Count} saved trajector{(_savedTrajectories.Count == 1 ? "y" : "ies")}"
              + (_host.TrajectoriesRecoveredFromBackup ? " (recovered from backup)" : string.Empty);
        DeleteCommand.RaiseCanExecuteChanged();
    }

    private void RefreshPlaybackState()
    {
        var active = _host.ActiveTrajectories;
        HasActivePlayback = active.Count > 0;
        ActivePlaybackText = active.Count == 0
            ? "No trajectory playing."
            : string.Join(
                "; ",
                active.Select(state => $"{state.Name} on {state.Stick} stick ({state.TriggerMode})"));
        if (IsPreviewRunning && !_host.IsEmulationStarted)
        {
            StopLocalPreview();
        }
    }

    private static AnalogTrajectoryDefinition CreateDefaultDefinition() => new()
    {
        Id = AnalogTrajectoryDefinition.NewId(),
        Name = "New trajectory",
        Stick = AnalogStickId.Right,
        Waypoints = new List<TrajectoryWaypoint>
        {
            new() { TimeSeconds = 0.0, X = 0.0, Y = 0.0 },
            new() { TimeSeconds = 0.25, X = 0.0, Y = 0.6 },
            new() { TimeSeconds = 0.5, X = 0.0, Y = 0.0 },
        },
    };

    private bool ConfirmDiscard(string prompt) => !HasUnsavedChanges || _confirmDiscard(prompt);

    private void ClearSelection()
    {
        _suppressSelection = true;
        try
        {
            _selectedSaved = null;
            OnPropertyChanged(nameof(SelectedSaved));
        }
        finally
        {
            _suppressSelection = false;
        }
    }

    private void LoadDraft(AnalogTrajectoryDefinition definition, bool markSaved)
    {
        StopLocalPreview();
        _loadingDraft = true;
        try
        {
            DraftId = definition.Id;
            DraftName = definition.Name;
            SelectedStick = definition.Stick;
            SelectedDirection = definition.Direction;
            SelectedTriggerMode = definition.TriggerMode;
            SelectedActivationKey = definition.ActivationKey;
            SelectedInterruptKey = definition.InterruptKey;
            SelectedCancelKey = definition.CancelKey;
            ProfileBindingText = definition.ProfileId ?? string.Empty;
            Loop = definition.Loop;
            _waypoints.Clear();
            for (var i = 0; i < definition.Waypoints.Count; i++)
            {
                _waypoints.Add(new TrajectoryWaypointRowViewModel(
                    definition.Waypoints[i],
                    i,
                    OnWaypointRowChanged));
            }

            TargetDurationSeconds = Math.Max(
                AnalogTrajectoryDefinition.MinDurationSeconds,
                definition.ForwardDurationSeconds);
        }
        finally
        {
            _loadingDraft = false;
        }

        _savedSignature = markSaved ? ComputeDraftSignature() : string.Empty;
        HasUnsavedChanges = !markSaved;
        RefreshDraftDerived();
    }

    private string ComputeDraftSignature()
    {
        try
        {
            return TrajectoryLibraryStore.ToJson(new TrajectoryLibraryDocument
            {
                Trajectories = new List<AnalogTrajectoryDefinition> { BuildDraftDefinition() },
            });
        }
        catch (Exception)
        {
            return Guid.NewGuid().ToString("N");
        }
    }

    private void MarkDirtyFromEdit()
    {
        if (_loadingDraft)
        {
            return;
        }

        if (IsPreviewRunning)
        {
            StopLocalPreview();
        }

        HasUnsavedChanges = true;
        RefreshDraftDerived();
    }

    private void OnWaypointRowChanged() => MarkDirtyFromEdit();

    private void RefreshDraftDerived()
    {
        var definition = BuildDraftDefinition();
        var errors = definition.Validate();
        _validationErrors.Clear();
        foreach (var error in errors)
        {
            _validationErrors.Add(error);
        }

        IsDraftValid = _validationErrors.Count == 0;
        ValidationSummary = IsDraftValid
            ? "Trajectory is valid."
            : $"{_validationErrors.Count} validation issue{(_validationErrors.Count == 1 ? string.Empty : "s")}";
        OnPropertyChanged(nameof(IsDraftValid));
        OnPropertyChanged(nameof(ValidationSummary));
        RefreshPreviewPath(definition);
    }

    private void RefreshPreviewPath(AnalogTrajectoryDefinition definition)
    {
        var points = new List<(double X, double Y)>();
        try
        {
            if (definition.Validate().Count == 0)
            {
                foreach (var sample in definition.SampleForward(40))
                {
                    points.Add((sample.X, sample.Y));
                }
            }
        }
        catch (Exception)
        {
            points.Clear();
        }

        if (points.Count == 0)
        {
            foreach (var row in _waypoints)
            {
                points.Add((row.X, row.Y));
            }
        }

        if (points.Count == 0)
        {
            points.Add((0.0, 0.0));
        }

        var collection = new PointCollection(points.Count);
        foreach (var (x, y) in points)
        {
            collection.Add(ToCanvasPoint(x, y));
        }

        PreviewPathPoints = collection;
    }

    private static Point ToCanvasPoint(double x, double y) =>
        new(CanvasCenter + (ClampUnit(x) * CanvasRadius), CanvasCenter - (ClampUnit(y) * CanvasRadius));

    private static double ClampUnit(double value) =>
        double.IsFinite(value) ? Math.Clamp(value, -1.0, 1.0) : 0.0;

    private void SetLocalStatus(string message, bool isError = false)
    {
        StatusMessage = message;
        IsStatusError = isError;
        _setStatus(message, isError);
    }

    private void NewDraft()
    {
        if (!ConfirmDiscard("Discard the current draft and create a new trajectory?"))
        {
            return;
        }

        ClearSelection();
        LoadDraft(CreateDefaultDefinition(), markSaved: false);
        _savedSignature = string.Empty;
        HasUnsavedChanges = true;
        SetLocalStatus("New unsaved trajectory draft.");
    }

    private void DuplicateDraft()
    {
        if (!ConfirmDiscard("Discard the current draft and duplicate the edited trajectory?"))
        {
            return;
        }

        var copy = BuildDraftDefinition().Clone();
        copy.Id = AnalogTrajectoryDefinition.NewId();
        copy.Name = copy.Name.Length >= AnalogTrajectoryDefinition.MaxNameLength
            ? copy.Name
            : $"{copy.Name} copy";
        ClearSelection();
        LoadDraft(copy, markSaved: false);
        _savedSignature = string.Empty;
        HasUnsavedChanges = true;
        SetLocalStatus($"Duplicated as unsaved draft '{copy.Name}'.");
    }

    private void ApplyTemplate(TrajectoryTemplateOption? option)
    {
        if (option is null)
        {
            return;
        }

        if (!ConfirmDiscard($"Discard the current draft and load template '{option.Name}'?"))
        {
            return;
        }

        var definition = option.CreateDefinition();
        ClearSelection();
        LoadDraft(definition, markSaved: false);
        _savedSignature = string.Empty;
        HasUnsavedChanges = true;
        SetLocalStatus($"Loaded template '{option.Name}' as an unsaved draft.");
    }

    private void SaveDraft()
    {
        var definition = BuildDraftDefinition();
        RefreshDraftDerived();
        if (!IsDraftValid)
        {
            SetLocalStatus($"Cannot save: {ValidationSummary.ToLowerInvariant()}.", isError: true);
            return;
        }

        if (!_host.TrySaveTrajectory(definition, out var error))
        {
            SetLocalStatus(error, isError: true);
            return;
        }

        var saved = _host.Trajectories.FirstOrDefault(item =>
            string.Equals(item.Id, definition.Id, StringComparison.OrdinalIgnoreCase));
        RefreshSavedList(saved?.Id ?? definition.Id);
        if (saved is not null)
        {
            LoadDraft(saved.Clone(), markSaved: true);
        }

        SetLocalStatus($"Saved trajectory '{definition.Name}'.");
    }

    private void DeleteDraft()
    {
        var saved = _host.Trajectories.FirstOrDefault(item =>
            string.Equals(item.Id, _draftId, StringComparison.OrdinalIgnoreCase));
        if (saved is null)
        {
            SetLocalStatus("This draft has not been saved yet.", isError: true);
            return;
        }

        if (!_confirmDiscard($"Delete trajectory '{saved.Name}' from the library?"))
        {
            return;
        }

        if (!_host.TryDeleteTrajectory(saved.Id, out var error))
        {
            SetLocalStatus(error, isError: true);
            return;
        }

        RefreshSavedList(selectId: null);
        if (_savedTrajectories.Count > 0)
        {
            var next = _savedTrajectories[0];
            RefreshSavedList(next.DefinitionId);
            LoadDraft(next.Definition.Clone(), markSaved: true);
        }
        else
        {
            LoadDraft(CreateDefaultDefinition(), markSaved: true);
            _savedSignature = ComputeDraftSignature();
            HasUnsavedChanges = false;
        }

        SetLocalStatus($"Deleted trajectory '{saved.Name}'.");
    }

    private void AddWaypoint()
    {
        if (_waypoints.Count >= AnalogTrajectoryDefinition.MaxWaypoints)
        {
            SetLocalStatus(
                $"A trajectory supports at most {AnalogTrajectoryDefinition.MaxWaypoints} waypoints.",
                isError: true);
            return;
        }

        var last = _waypoints.Count > 0 ? _waypoints[^1] : null;
        var time = last is null ? 0.0 : last.TimeSeconds + 0.25;
        if (time > AnalogTrajectoryDefinition.MaxDurationSeconds)
        {
            SetLocalStatus(
                $"Adding a waypoint would exceed the {AnalogTrajectoryDefinition.MaxDurationSeconds} s duration limit.",
                isError: true);
            return;
        }

        var waypoint = new TrajectoryWaypoint
        {
            TimeSeconds = time,
            X = last?.X ?? 0.0,
            Y = last?.Y ?? 0.0,
        };
        _waypoints.Add(new TrajectoryWaypointRowViewModel(waypoint, _waypoints.Count, OnWaypointRowChanged));
        MarkDirtyFromEdit();
        SetLocalStatus($"Added waypoint {_waypoints.Count}.");
    }

    private void RemoveWaypoint(TrajectoryWaypointRowViewModel? row)
    {
        if (row is null)
        {
            return;
        }

        if (_waypoints.Count <= 1)
        {
            SetLocalStatus("A draft needs at least one waypoint while editing.", isError: true);
            return;
        }

        if (!_waypoints.Remove(row))
        {
            return;
        }

        if (_waypoints.Count > 0 && _waypoints[0].TimeSeconds != 0.0)
        {
            _waypoints[0].TimeSeconds = 0.0;
        }

        for (var i = 0; i < _waypoints.Count; i++)
        {
            _waypoints[i].Index = i;
        }

        MarkDirtyFromEdit();
        SetLocalStatus($"Removed waypoint; {_waypoints.Count} remaining.");
    }

    private bool TryLoadTransformed(AnalogTrajectoryDefinition transformed, string successMessage)
    {
        try
        {
            var errors = transformed.Validate();
            LoadDraft(transformed, markSaved: false);
            _savedSignature = string.Empty;
            HasUnsavedChanges = true;
            if (errors.Count > 0)
            {
                SetLocalStatus($"{successMessage} ({errors.Count} validation issue(s) to fix.)");
            }
            else
            {
                SetLocalStatus(successMessage);
            }

            return true;
        }
        catch (Exception exception)
        {
            SetLocalStatus($"Transform failed: {exception.Message}", isError: true);
            return false;
        }
    }

    private void ApplyScale()
    {
        try
        {
            var transformed = BuildDraftDefinition().Scale(ScaleX, ScaleY);
            TryLoadTransformed(
                transformed,
                $"Scaled draft by x{ScaleX.ToString("0.###", CultureInfo.InvariantCulture)}, " +
                $"y{ScaleY.ToString("0.###", CultureInfo.InvariantCulture)}.");
        }
        catch (Exception exception)
        {
            SetLocalStatus($"Scale failed: {exception.Message}", isError: true);
        }
    }

    private void ApplyRotation()
    {
        try
        {
            var transformed = BuildDraftDefinition().Rotate(RotationDegrees);
            TryLoadTransformed(
                transformed,
                $"Rotated draft by {RotationDegrees.ToString("0.###", CultureInfo.InvariantCulture)} degrees.");
        }
        catch (Exception exception)
        {
            SetLocalStatus($"Rotation failed: {exception.Message}", isError: true);
        }
    }

    private void MirrorX() =>
        TryLoadTransformed(BuildDraftDefinition().MirrorX(), "Mirrored draft horizontally.");

    private void MirrorY() =>
        TryLoadTransformed(BuildDraftDefinition().MirrorY(), "Mirrored draft vertically.");

    private void SetDuration()
    {
        try
        {
            var definition = BuildDraftDefinition();
            definition.SetDuration(TargetDurationSeconds);
            TryLoadTransformed(
                definition,
                $"Set forward duration to {TargetDurationSeconds.ToString("0.###", CultureInfo.InvariantCulture)} s.");
        }
        catch (Exception exception)
        {
            SetLocalStatus($"Duration change failed: {exception.Message}", isError: true);
        }
    }

    private void TestDraft()
    {
        var definition = BuildDraftDefinition();
        RefreshDraftDerived();
        if (!IsDraftValid)
        {
            SetLocalStatus($"Cannot play: {ValidationSummary.ToLowerInvariant()}.", isError: true);
            return;
        }

        if (!_host.TryPlayTrajectory(definition, out var error))
        {
            SetLocalStatus(error, isError: true);
            return;
        }

        StartLocalPreview(definition);
        RefreshPlaybackState();
        SetLocalStatus($"Playing '{definition.Name}' on the {definition.Stick} stick.");
    }

    private void CancelPlayback()
    {
        var stopped = _host.CancelActiveTrajectory();
        StopLocalPreview();
        RefreshPlaybackState();
        SetLocalStatus(stopped ? "Cancelled active trajectory playback." : "No active trajectory playback to cancel.");
    }

    private void StartLocalPreview(AnalogTrajectoryDefinition definition)
    {
        try
        {
            var points = definition.BuildPlaybackPoints();
            if (points.Count < 2)
            {
                return;
            }

            _previewPoints = points;
            _previewLoop = definition.Loop;
            PreviewDurationSeconds = Math.Max(0.001, points[^1].TimeSeconds);
            PreviewElapsedSeconds = 0;
            IsPreviewRunning = true;
            PreviewStatusText = definition.Loop ? "Preview running (loop)" : "Preview running";
            UpdatePreviewThumb();
        }
        catch (Exception exception)
        {
            StopLocalPreview();
            SetLocalStatus($"Preview failed: {exception.Message}", isError: true);
        }
    }

    private void StopLocalPreview()
    {
        _previewPoints = null;
        IsPreviewRunning = false;
        PreviewStatusText = "Preview idle";
        PreviewPositionText = "Preview idle.";
    }

    private void UpdatePreviewThumb()
    {
        if (_previewPoints is null || _previewPoints.Count == 0)
        {
            return;
        }

        var elapsed = Math.Max(0, _previewElapsedSeconds);
        var (x, y) = SamplePlayback(_previewPoints, elapsed);
        PreviewX = x;
        PreviewY = y;
        PreviewThumbX = CanvasCenter + (x * CanvasRadius) - ThumbRadius;
        PreviewThumbY = CanvasCenter - (y * CanvasRadius) - ThumbRadius;
        PreviewPositionText =
            $"t {elapsed.ToString("0.00", CultureInfo.InvariantCulture)} / " +
            $"{PreviewDurationSeconds.ToString("0.00", CultureInfo.InvariantCulture)} s | " +
            $"X {x.ToString("0.000", CultureInfo.InvariantCulture)} " +
            $"Y {y.ToString("0.000", CultureInfo.InvariantCulture)}";
    }

    private static (double X, double Y) SamplePlayback(IReadOnlyList<AnalogTrajectoryPoint> points, double time)
    {
        if (time <= points[0].TimeSeconds)
        {
            return (points[0].X, points[0].Y);
        }

        for (var i = 1; i < points.Count; i++)
        {
            var next = points[i];
            if (time <= next.TimeSeconds)
            {
                var previous = points[i - 1];
                var span = next.TimeSeconds - previous.TimeSeconds;
                var u = span <= 1e-9 ? 1.0 : (time - previous.TimeSeconds) / span;
                return (
                    previous.X + ((next.X - previous.X) * u),
                    previous.Y + ((next.Y - previous.Y) * u));
            }
        }

        return (points[^1].X, points[^1].Y);
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        _host.TrajectoriesChanged -= OnHostTrajectoriesChanged;
        _host.TrajectoryPlaybackChanged -= OnHostTrajectoryPlaybackChanged;
        StopLocalPreview();
    }
}
