namespace Bread.Desktop.ViewModels;

using System.Collections.ObjectModel;
using System.Globalization;
using System.IO;
using System.Text;
using Bread.Application;
using Bread.Core.Common;
using Bread.Core.Domain;
using Bread.Core.Macros;
using Bread.Desktop.Commands;

/// <summary>One saved macro in the library list with a compact one-line summary.</summary>
public sealed class MacroListItem
{
    private MacroListItem(MacroDefinition definition, string summary)
    {
        Definition = definition;
        DefinitionId = definition.Id;
        Name = definition.Name;
        Summary = summary;
    }

    public string DefinitionId { get; }

    public string Name { get; }

    public string Summary { get; }

    internal MacroDefinition Definition { get; }

    public static MacroListItem From(MacroDefinition definition)
    {
        ArgumentNullException.ThrowIfNull(definition);
        var trigger = definition.TriggerKey == InputKey.None
            ? "manual"
            : $"{definition.TriggerKey} {definition.TriggerMode}";
        var slot = definition.SlotNumber == MacroDefinition.AnySlot
            ? "any slot"
            : $"slot {definition.SlotNumber}";
        var profile = string.IsNullOrWhiteSpace(definition.ProfileId)
            ? "any profile"
            : $"profile {definition.ProfileId}";
        var summary =
            $"{definition.Steps.Count} step{(definition.Steps.Count == 1 ? string.Empty : "s")} | " +
            $"{definition.RepeatCount}x (max {definition.MaxRepetitions}) | " +
            $"{definition.TotalDurationMs.ToString("0.#", CultureInfo.InvariantCulture)} ms | " +
            $"{trigger} | {slot} | {profile}";
        return new MacroListItem(definition.Clone(), summary);
    }
}

/// <summary>Selectable physical key or mouse control for ComboBox bindings.</summary>
public sealed record MacroKeyOption(InputKey Value, string Label);

/// <summary>Selectable slot binding; value 0 means any slot.</summary>
public sealed record MacroSlotOption(uint Value, string Label);

/// <summary>Editable grid row for a single macro step.</summary>
public sealed class MacroStepRowViewModel : ObservableObject
{
    private readonly Action _changed;
    private int _index;
    private MacroStepKind _kind;
    private InputKey _key;
    private double _durationMs;
    private double _delayMs;
    private double _deltaX;
    private double _deltaY;

    public MacroStepRowViewModel(MacroStep source, int index, Action changed)
    {
        ArgumentNullException.ThrowIfNull(source);
        _changed = changed ?? throw new ArgumentNullException(nameof(changed));
        Id = string.IsNullOrWhiteSpace(source.Id) ? MacroStep.NewId() : source.Id;
        _index = index;
        _kind = source.Kind;
        _key = source.Key;
        _durationMs = source.DurationMs;
        _delayMs = source.DelayMs;
        _deltaX = source.DeltaX;
        _deltaY = source.DeltaY;
    }

    public string Id { get; }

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

    public string Header => $"Step {Index + 1}";

    public MacroStepKind Kind
    {
        get => _kind;
        set
        {
            if (!SetProperty(ref _kind, value))
            {
                return;
            }

            // Switching kind picks a representative key for the new kind so a fresh row is
            // immediately valid; the user can still pick any key and validation reports mismatches.
            if (value == MacroStepKind.MouseButtonClick && !MacroInputKeys.IsMouseControl(_key))
            {
                _key = InputKey.MouseLeftButton;
                OnPropertyChanged(nameof(Key));
            }
            else if (value == MacroStepKind.KeyPress && !MacroInputKeys.IsKeyboardKey(_key))
            {
                _key = InputKey.A;
                OnPropertyChanged(nameof(Key));
            }

            _changed();
        }
    }

    public InputKey Key
    {
        get => _key;
        set
        {
            if (SetProperty(ref _key, value))
            {
                _changed();
            }
        }
    }

    public double DurationMs
    {
        get => _durationMs;
        set
        {
            if (SetProperty(ref _durationMs, value))
            {
                _changed();
            }
        }
    }

    public double DelayMs
    {
        get => _delayMs;
        set
        {
            if (SetProperty(ref _delayMs, value))
            {
                _changed();
            }
        }
    }

    public double DeltaX
    {
        get => _deltaX;
        set
        {
            if (SetProperty(ref _deltaX, value))
            {
                _changed();
            }
        }
    }

    public double DeltaY
    {
        get => _deltaY;
        set
        {
            if (SetProperty(ref _deltaY, value))
            {
                _changed();
            }
        }
    }

    public MacroStep ToStep() => new()
    {
        Id = Id,
        Kind = Kind,
        Key = Key,
        DurationMs = DurationMs,
        DelayMs = DelayMs,
        DeltaX = DeltaX,
        DeltaY = DeltaY,
    };
}

/// <summary>Read-only row snapshot of one macro currently owned by the scheduler.</summary>
public sealed class ActiveMacroRowViewModel
{
    public ActiveMacroRowViewModel(ActiveMacroState state)
    {
        ArgumentNullException.ThrowIfNull(state);
        MacroId = state.MacroId;
        Name = state.Name;
        StepIndex = state.StepIndex;
        StepCount = state.StepCount;
        RepeatIndex = state.RepeatIndex;
        RepeatCount = state.RepeatCount;
        IsPaused = state.IsPaused;
        TriggerMode = state.TriggerMode;
        IsManual = state.IsManual;
        StepKind = state.StepKind;
    }

    public string MacroId { get; }

    public string Name { get; }

    public int StepIndex { get; }

    public int StepCount { get; }

    public int RepeatIndex { get; }

    public int RepeatCount { get; }

    public bool IsPaused { get; }

    public MacroTriggerMode TriggerMode { get; }

    public bool IsManual { get; }

    public MacroStepKind StepKind { get; }

    public bool CanPause => !IsPaused;

    public bool CanResume => IsPaused;

    public string StateBadge => IsPaused ? "PAUSED" : "RUNNING";

    public string Summary =>
        $"{Name} | {(IsManual ? "manual" : TriggerMode.ToString())} | " +
        $"step {StepIndex + 1}/{StepCount} ({StepKind}) | repeat {RepeatIndex + 1}/{RepeatCount}";
}

/// <summary>
/// Macro studio view model: saved library, editable macro draft with step rows, opt-in
/// recording, active run controls (run, pause, resume, cancel), validation and library
/// import/export. Validation, recording, scheduling and persistence live in Core and
/// <see cref="BreadHost"/>; the page polls <see cref="RefreshNow"/> on a dispatcher timer.
/// </summary>
public sealed class MacroStudioViewModel : ObservableObject, IDisposable
{
    private readonly BreadHost _host;
    private readonly StatusReporter _setStatus;
    private readonly Func<string, bool> _confirmDiscard;
    private readonly Action<Action> _dispatch;
    private readonly ObservableCollection<MacroListItem> _savedMacros = new();
    private readonly ObservableCollection<MacroStepRowViewModel> _steps = new();
    private readonly ObservableCollection<string> _validationErrors = new();
    private readonly ObservableCollection<ActiveMacroRowViewModel> _activeMacros = new();

    private string _draftId = MacroDefinition.NewId();
    private string _draftName = "New macro";
    private int _repeatCount = 1;
    private int _maxRepetitions = 10;
    private string _profileBindingText = string.Empty;
    private uint _selectedSlotNumber = MacroDefinition.AnySlot;
    private InputKey _selectedTriggerKey = InputKey.None;
    private MacroTriggerMode _selectedTriggerMode = MacroTriggerMode.Press;
    private bool _hasUnsavedChanges;
    private bool _isDraftValid = true;
    private string _validationSummary = "Macro is valid.";
    private string _draftDurationText = "0 ms";
    private string _statusMessage = "Ready.";
    private bool _isStatusError;
    private MacroListItem? _selectedSaved;
    private bool _suppressSelection;
    private bool _loadingDraft;
    private bool _disposed;

    private bool _isEmulationStarted;
    private bool _isRecording;
    private int _recordingStepCount;
    private string _recordingElapsedText = "0.00 s";
    private bool _hasActiveMacros;
    private string _activeMacrosSummary = "No macros running.";
    private string _activeSignature = string.Empty;
    private string _scopeText = string.Empty;

    private string _exportPath = DefaultLibraryPath();
    private string _importPath = DefaultLibraryPath();
    private bool _replaceExistingOnImport;

    public MacroStudioViewModel(
        BreadHost host,
        StatusReporter setStatus,
        Func<string, bool>? confirmDiscard = null,
        Action<Action>? dispatch = null)
    {
        _host = host ?? throw new ArgumentNullException(nameof(host));
        _setStatus = setStatus ?? throw new ArgumentNullException(nameof(setStatus));
        _confirmDiscard = confirmDiscard ?? (_ => true);
        _dispatch = dispatch ?? (action => action());

        var keys = Enum.GetValues<InputKey>()
            .Where(key => key != InputKey.None && (MacroInputKeys.IsKeyboardKey(key) || MacroInputKeys.IsMouseControl(key)))
            .ToList();
        KeyOptions = keys.Select(key => new MacroKeyOption(key, key.ToString())).ToList();
        TriggerKeyOptions = new[] { new MacroKeyOption(InputKey.None, "None (manual only)") }
            .Concat(keys
                .Where(MacroInputKeys.IsKeyboardKey)
                .Select(key => new MacroKeyOption(key, key.ToString())))
            .ToList();
        SlotOptions = Enumerable.Range(0, (int)MacroDefinition.MaxSlotNumber + 1)
            .Select(value => new MacroSlotOption(
                (uint)value,
                value == MacroDefinition.AnySlot ? "Any slot" : $"Slot {value}"))
            .ToList();

        LimitsText = string.Format(
            CultureInfo.InvariantCulture,
            "Limits: {0} steps | up to {1} repetitions per run (max {2} per macro) | {3:0} ms total duration | {4} concurrent macros | {5:0} s recording cap.",
            MacroDefinition.MaxSteps,
            MacroDefinition.MaxRepetitionsLimit,
            MacroDefinition.MaxRepetitionsLimit,
            MacroDefinition.MaxTotalDurationMs,
            _host.MaxConcurrentMacros,
            MacroRecorder.MaxRecordingDurationMs / 1000.0);
        LibraryPathText = _host.Options.MacrosFilePath;
        _exportPath = DefaultLibraryPath();
        _importPath = DefaultLibraryPath();

        NewCommand = new RelayCommand(NewDraft, () => !_disposed);
        DuplicateCommand = new RelayCommand(DuplicateDraft, () => !_disposed);
        SaveCommand = new RelayCommand(SaveDraft, () => !_disposed);
        DeleteCommand = new RelayCommand(DeleteDraft, () => !_disposed);
        AddStepCommand = new RelayCommand(AddStep, () => !_disposed);
        RemoveStepCommand = new RelayCommand<MacroStepRowViewModel>(RemoveStep, _ => !_disposed);
        MoveStepUpCommand = new RelayCommand<MacroStepRowViewModel>(row => MoveStep(row, -1), _ => !_disposed);
        MoveStepDownCommand = new RelayCommand<MacroStepRowViewModel>(row => MoveStep(row, 1), _ => !_disposed);
        DuplicateStepCommand = new RelayCommand<MacroStepRowViewModel>(DuplicateStep, _ => !_disposed);
        StartRecordingCommand = new RelayCommand(StartRecording, () => !_disposed && !IsRecording && !IsEmulationStarted);
        StopRecordingCommand = new RelayCommand(StopRecording, () => !_disposed && IsRecording);
        CancelRecordingCommand = new RelayCommand(CancelRecording, () => !_disposed && IsRecording);
        RunCommand = new RelayCommand(RunSelected, () => !_disposed && SelectedSaved is not null);
        PauseMacroCommand = new RelayCommand<ActiveMacroRowViewModel>(PauseActive, _ => !_disposed);
        ResumeMacroCommand = new RelayCommand<ActiveMacroRowViewModel>(ResumeActive, _ => !_disposed);
        CancelMacroCommand = new RelayCommand<ActiveMacroRowViewModel>(CancelActive, _ => !_disposed);
        CancelAllMacrosCommand = new RelayCommand(CancelAllActive, () => !_disposed && HasActiveMacros);
        ExportCommand = new RelayCommand(Export, () => !_disposed);
        ImportCommand = new RelayCommand(Import, () => !_disposed);

        _host.MacrosChanged += OnHostMacrosChanged;
        _host.MacroRunChanged += OnHostMacroRunChanged;
        _host.MacroRecordingChanged += OnHostMacroRecordingChanged;

        RefreshSavedList(selectId: null);
        if (_savedMacros.Count > 0)
        {
            RefreshSavedList(_savedMacros[0].DefinitionId);
            LoadDraft(_savedMacros[0].Definition.Clone(), markSaved: true);
            _statusMessage = $"Editing saved macro '{_savedMacros[0].Name}'.";
        }
        else
        {
            LoadDraft(CreateDefaultDefinition(), markSaved: true);
        }

        RefreshNow();
    }

    public IReadOnlyList<MacroKeyOption> KeyOptions { get; }

    public IReadOnlyList<MacroKeyOption> TriggerKeyOptions { get; }

    public IReadOnlyList<MacroSlotOption> SlotOptions { get; }

    public IReadOnlyList<MacroTriggerMode> TriggerModeOptions { get; } = Enum.GetValues<MacroTriggerMode>();

    public IReadOnlyList<MacroStepKind> StepKindOptions { get; } = Enum.GetValues<MacroStepKind>();

    public ObservableCollection<MacroListItem> SavedMacros => _savedMacros;

    public ObservableCollection<MacroStepRowViewModel> Steps => _steps;

    public ObservableCollection<string> ValidationErrors => _validationErrors;

    public ObservableCollection<ActiveMacroRowViewModel> ActiveMacros => _activeMacros;

    public RelayCommand NewCommand { get; }

    public RelayCommand DuplicateCommand { get; }

    public RelayCommand SaveCommand { get; }

    public RelayCommand DeleteCommand { get; }

    public RelayCommand AddStepCommand { get; }

    public RelayCommand<MacroStepRowViewModel> RemoveStepCommand { get; }

    public RelayCommand<MacroStepRowViewModel> MoveStepUpCommand { get; }

    public RelayCommand<MacroStepRowViewModel> MoveStepDownCommand { get; }

    public RelayCommand<MacroStepRowViewModel> DuplicateStepCommand { get; }

    public RelayCommand StartRecordingCommand { get; }

    public RelayCommand StopRecordingCommand { get; }

    public RelayCommand CancelRecordingCommand { get; }

    public RelayCommand RunCommand { get; }

    public RelayCommand<ActiveMacroRowViewModel> PauseMacroCommand { get; }

    public RelayCommand<ActiveMacroRowViewModel> ResumeMacroCommand { get; }

    public RelayCommand<ActiveMacroRowViewModel> CancelMacroCommand { get; }

    public RelayCommand CancelAllMacrosCommand { get; }

    public RelayCommand ExportCommand { get; }

    public RelayCommand ImportCommand { get; }

    public string LimitsText { get; }

    public string LibraryPathText { get; }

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

    public int RepeatCount
    {
        get => _repeatCount;
        set
        {
            if (SetProperty(ref _repeatCount, value))
            {
                MarkDirtyFromEdit();
            }
        }
    }

    public int MaxRepetitions
    {
        get => _maxRepetitions;
        set
        {
            if (SetProperty(ref _maxRepetitions, value))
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

    public uint SelectedSlotNumber
    {
        get => _selectedSlotNumber;
        set
        {
            if (SetProperty(ref _selectedSlotNumber, value))
            {
                MarkDirtyFromEdit();
            }
        }
    }

    public InputKey SelectedTriggerKey
    {
        get => _selectedTriggerKey;
        set
        {
            if (SetProperty(ref _selectedTriggerKey, value))
            {
                MarkDirtyFromEdit();
            }
        }
    }

    public MacroTriggerMode SelectedTriggerMode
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

    public string DraftDurationText
    {
        get => _draftDurationText;
        private set => SetProperty(ref _draftDurationText, value);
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
        get => _libraryStatusText;
        private set => SetProperty(ref _libraryStatusText, value);
    }

    private string _libraryStatusText = "No saved macros yet.";

    public bool IsEmulationStarted
    {
        get => _isEmulationStarted;
        private set
        {
            if (SetProperty(ref _isEmulationStarted, value))
            {
                OnPropertyChanged(nameof(RecordingHintText));
                StartRecordingCommand.RaiseCanExecuteChanged();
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
                OnPropertyChanged(nameof(RecordingBadgeText));
                OnPropertyChanged(nameof(RecordingStateText));
                OnPropertyChanged(nameof(RecordingHintText));
                StartRecordingCommand.RaiseCanExecuteChanged();
                StopRecordingCommand.RaiseCanExecuteChanged();
                CancelRecordingCommand.RaiseCanExecuteChanged();
                RunCommand.RaiseCanExecuteChanged();
            }
        }
    }

    public string RecordingBadgeText => IsRecording ? "REC" : "IDLE";

    public string RecordingStateText => IsRecording
        ? $"Recording: {RecordingStepCount} step{(RecordingStepCount == 1 ? string.Empty : "s")} | {RecordingElapsedText} elapsed"
        : "Recording idle";

    public string RecordingHintText => IsRecording
        ? "Capturing physical keyboard, mouse buttons and mouse movement for the selected slot. Press Stop recording to load the captured steps into the draft."
        : IsEmulationStarted
            ? "Stop emulation before recording a macro."
            : "Recording is opt-in. Press Start recording, then press keys, click mouse buttons or move the mouse; Stop recording loads the captured steps into the draft.";

    public int RecordingStepCount
    {
        get => _recordingStepCount;
        private set
        {
            if (SetProperty(ref _recordingStepCount, value))
            {
                OnPropertyChanged(nameof(RecordingStateText));
            }
        }
    }

    public string RecordingElapsedText
    {
        get => _recordingElapsedText;
        private set
        {
            if (SetProperty(ref _recordingElapsedText, value))
            {
                OnPropertyChanged(nameof(RecordingStateText));
            }
        }
    }

    public bool HasActiveMacros
    {
        get => _hasActiveMacros;
        private set
        {
            if (SetProperty(ref _hasActiveMacros, value))
            {
                CancelAllMacrosCommand.RaiseCanExecuteChanged();
            }
        }
    }

    public string ActiveMacrosSummary
    {
        get => _activeMacrosSummary;
        private set => SetProperty(ref _activeMacrosSummary, value);
    }

    public string ScopeText
    {
        get => _scopeText;
        private set => SetProperty(ref _scopeText, value);
    }

    public string ExportPath
    {
        get => _exportPath;
        set => SetProperty(ref _exportPath, value ?? string.Empty);
    }

    public string ImportPath
    {
        get => _importPath;
        set => SetProperty(ref _importPath, value ?? string.Empty);
    }

    public bool ReplaceExistingOnImport
    {
        get => _replaceExistingOnImport;
        set => SetProperty(ref _replaceExistingOnImport, value);
    }

    public MacroListItem? SelectedSaved
    {
        get => _selectedSaved;
        set
        {
            if (_suppressSelection)
            {
                if (SetProperty(ref _selectedSaved, value))
                {
                    RunCommand.RaiseCanExecuteChanged();
                }

                return;
            }

            if (ReferenceEquals(_selectedSaved, value))
            {
                return;
            }

            if (value is null)
            {
                if (SetProperty(ref _selectedSaved, null))
                {
                    RunCommand.RaiseCanExecuteChanged();
                }

                return;
            }

            if (HasUnsavedChanges
                && !_confirmDiscard($"Discard unsaved changes to macro '{DraftName}' before loading '{value.Name}'?"))
            {
                OnPropertyChanged();
                return;
            }

            if (SetProperty(ref _selectedSaved, value))
            {
                RunCommand.RaiseCanExecuteChanged();
                LoadDraft(value.Definition.Clone(), markSaved: true);
                SetLocalStatus($"Editing saved macro '{value.Name}'.");
            }
        }
    }

    /// <summary>Builds a fresh definition from the current editor draft.</summary>
    public MacroDefinition BuildDraftDefinition() => new()
    {
        Id = string.IsNullOrWhiteSpace(_draftId) ? MacroDefinition.NewId() : _draftId,
        Name = _draftName ?? string.Empty,
        Steps = _steps.Select(row => row.ToStep()).ToList(),
        RepeatCount = _repeatCount,
        MaxRepetitions = _maxRepetitions,
        ProfileId = string.IsNullOrWhiteSpace(_profileBindingText) ? null : _profileBindingText.Trim(),
        SlotNumber = _selectedSlotNumber,
        TriggerKey = _selectedTriggerKey,
        TriggerMode = _selectedTriggerMode,
    };

    /// <summary>
    /// Refreshes active macro rows, recording counters and the current scope hint from the host.
    /// The page timer calls this every 150 ms; tests call it directly.
    /// </summary>
    public void RefreshNow()
    {
        if (_disposed)
        {
            return;
        }

        IsEmulationStarted = _host.IsEmulationStarted;
        IsRecording = _host.IsMacroRecording;
        RecordingStepCount = _host.IsMacroRecording ? _host.MacroRecordingStepCount : 0;
        var elapsedMs = _host.IsMacroRecording ? _host.MacroRecordingElapsedMs : 0;
        RecordingElapsedText =
            (Math.Max(0, elapsedMs) / 1000.0).ToString("0.00", CultureInfo.InvariantCulture) + " s";

        var active = _host.ActiveMacros;
        var signature = string.Join(
            "|",
            active.Select(state =>
                $"{state.MacroId}:{state.StartedTimestampTicks}:{state.StepIndex}:{state.RepeatIndex}:{state.IsPaused}:{state.StepKind}"));
        if (!string.Equals(signature, _activeSignature, StringComparison.Ordinal))
        {
            _activeSignature = signature;
            _activeMacros.Clear();
            foreach (var state in active)
            {
                _activeMacros.Add(new ActiveMacroRowViewModel(state));
            }

            HasActiveMacros = _activeMacros.Count > 0;
            ActiveMacrosSummary = _activeMacros.Count == 0
                ? $"No macros running (limit {_host.MaxConcurrentMacros} concurrent)."
                : $"{_activeMacros.Count} running of {_host.MaxConcurrentMacros} max concurrent.";
        }

        ScopeText = $"Current scope: profile '{_host.ActiveMappingProfile.ProfileId}', slot {_host.SelectedSlot}.";
    }

    private static string DefaultLibraryPath()
    {
        var documents = Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments);
        if (string.IsNullOrWhiteSpace(documents))
        {
            documents = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        }

        return Path.Combine(documents, "bread-macros.json");
    }

    private static MacroDefinition CreateDefaultDefinition() => new()
    {
        Id = MacroDefinition.NewId(),
        Name = "New macro",
        Steps = new List<MacroStep>
        {
            new() { Kind = MacroStepKind.KeyPress, Key = InputKey.A, DurationMs = 50 },
        },
    };

    private void OnHostMacrosChanged(object? sender, EventArgs e)
    {
        _dispatch(() =>
        {
            if (!_disposed)
            {
                RefreshSavedList(selectId: null);
            }
        });
    }

    private void OnHostMacroRunChanged(object? sender, MacroRunChangedEventArgs e)
    {
        _dispatch(() =>
        {
            if (!_disposed)
            {
                RefreshNow();
            }
        });
    }

    private void OnHostMacroRecordingChanged(object? sender, EventArgs e)
    {
        _dispatch(() =>
        {
            if (!_disposed)
            {
                RefreshNow();
            }
        });
    }

    private void RefreshSavedList(string? selectId)
    {
        var wantedId = selectId ?? _selectedSaved?.DefinitionId ?? _draftId;
        _suppressSelection = true;
        try
        {
            var items = _host.Macros.Select(MacroListItem.From).ToList();
            _savedMacros.Clear();
            foreach (var item in items)
            {
                _savedMacros.Add(item);
            }

            _selectedSaved = items.FirstOrDefault(item =>
                string.Equals(item.DefinitionId, wantedId, StringComparison.OrdinalIgnoreCase));
            OnPropertyChanged(nameof(SelectedSaved));
        }
        finally
        {
            _suppressSelection = false;
        }

        LibraryStatusText = _savedMacros.Count == 0
            ? "No saved macros yet."
            : $"{_savedMacros.Count} saved macro{(_savedMacros.Count == 1 ? string.Empty : "s")}"
              + (_host.MacrosRecoveredFromBackup ? " (recovered from backup)" : string.Empty);
        DeleteCommand.RaiseCanExecuteChanged();
        RunCommand.RaiseCanExecuteChanged();
    }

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

        RunCommand.RaiseCanExecuteChanged();
    }

    private void LoadDraft(MacroDefinition definition, bool markSaved)
    {
        _loadingDraft = true;
        try
        {
            DraftId = definition.Id;
            DraftName = definition.Name;
            RepeatCount = definition.RepeatCount;
            MaxRepetitions = definition.MaxRepetitions;
            ProfileBindingText = definition.ProfileId ?? string.Empty;
            SelectedSlotNumber = definition.SlotNumber;
            SelectedTriggerKey = definition.TriggerKey;
            SelectedTriggerMode = definition.TriggerMode;
            _steps.Clear();
            for (var i = 0; i < definition.Steps.Count; i++)
            {
                _steps.Add(new MacroStepRowViewModel(definition.Steps[i], i, OnStepRowChanged));
            }
        }
        finally
        {
            _loadingDraft = false;
        }

        HasUnsavedChanges = !markSaved;
        RefreshDraftDerived();
    }

    private void MarkDirtyFromEdit()
    {
        if (_loadingDraft)
        {
            return;
        }

        HasUnsavedChanges = true;
        RefreshDraftDerived();
    }

    private void OnStepRowChanged() => MarkDirtyFromEdit();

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
            ? "Macro is valid."
            : $"{_validationErrors.Count} validation issue{(_validationErrors.Count == 1 ? string.Empty : "s")}";
        DraftDurationText = definition.TotalDurationMs.ToString("0.#", CultureInfo.InvariantCulture) + " ms";
    }

    private void SetLocalStatus(string message, bool isError = false)
    {
        StatusMessage = message;
        IsStatusError = isError;
        _setStatus(message, isError);
    }

    private bool ConfirmDiscard(string prompt) => !HasUnsavedChanges || _confirmDiscard(prompt);

    private void ReindexSteps()
    {
        for (var i = 0; i < _steps.Count; i++)
        {
            _steps[i].Index = i;
        }
    }

    private void NewDraft()
    {
        if (!ConfirmDiscard("Discard the current draft and create a new macro?"))
        {
            return;
        }

        ClearSelection();
        LoadDraft(CreateDefaultDefinition(), markSaved: false);
        HasUnsavedChanges = true;
        SetLocalStatus("New unsaved macro draft.");
    }

    private void DuplicateDraft()
    {
        if (!ConfirmDiscard("Discard the current draft and duplicate the edited macro?"))
        {
            return;
        }

        var copy = BuildDraftDefinition().Clone();
        copy.Id = MacroDefinition.NewId();
        copy.Name = copy.Name.Length >= MacroDefinition.MaxNameLength
            ? copy.Name
            : $"{copy.Name} copy";
        ClearSelection();
        LoadDraft(copy, markSaved: false);
        HasUnsavedChanges = true;
        SetLocalStatus($"Duplicated as unsaved draft '{copy.Name}'.");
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

        if (!_host.TrySaveMacro(definition, out var error))
        {
            SetLocalStatus(error, isError: true);
            return;
        }

        var saved = _host.Macros.FirstOrDefault(item =>
            string.Equals(item.Id, definition.Id, StringComparison.OrdinalIgnoreCase));
        RefreshSavedList(saved?.Id ?? definition.Id);
        if (saved is not null)
        {
            LoadDraft(saved.Clone(), markSaved: true);
        }

        SetLocalStatus($"Saved macro '{definition.Name}'.");
    }

    private void DeleteDraft()
    {
        var saved = _host.Macros.FirstOrDefault(item =>
            string.Equals(item.Id, _draftId, StringComparison.OrdinalIgnoreCase));
        if (saved is null)
        {
            SetLocalStatus("This draft has not been saved yet.", isError: true);
            return;
        }

        var prompt = HasUnsavedChanges
            ? $"Discard unsaved changes and delete macro '{saved.Name}' from the library?"
            : $"Delete macro '{saved.Name}' from the library?";
        if (!_confirmDiscard(prompt))
        {
            return;
        }

        if (!_host.TryDeleteMacro(saved.Id, out var error))
        {
            SetLocalStatus(error, isError: true);
            return;
        }

        RefreshSavedList(selectId: null);
        if (_savedMacros.Count > 0)
        {
            var next = _savedMacros[0];
            RefreshSavedList(next.DefinitionId);
            LoadDraft(next.Definition.Clone(), markSaved: true);
        }
        else
        {
            ClearSelection();
            LoadDraft(CreateDefaultDefinition(), markSaved: true);
        }

        SetLocalStatus($"Deleted macro '{saved.Name}'.");
    }

    private void AddStep()
    {
        if (_steps.Count >= MacroDefinition.MaxSteps)
        {
            SetLocalStatus(
                $"A macro supports at most {MacroDefinition.MaxSteps} steps.",
                isError: true);
            return;
        }

        var step = new MacroStep
        {
            Kind = MacroStepKind.KeyPress,
            Key = InputKey.A,
            DurationMs = 50,
        };
        _steps.Add(new MacroStepRowViewModel(step, _steps.Count, OnStepRowChanged));
        MarkDirtyFromEdit();
        SetLocalStatus($"Added step {_steps.Count}.");
    }

    private void RemoveStep(MacroStepRowViewModel? row)
    {
        if (row is null)
        {
            return;
        }

        if (_steps.Count <= 1)
        {
            SetLocalStatus("A macro needs at least one step while editing.", isError: true);
            return;
        }

        if (!_steps.Remove(row))
        {
            return;
        }

        ReindexSteps();
        MarkDirtyFromEdit();
        SetLocalStatus($"Removed step; {_steps.Count} remaining.");
    }

    private void MoveStep(MacroStepRowViewModel? row, int delta)
    {
        if (row is null)
        {
            return;
        }

        var index = _steps.IndexOf(row);
        var target = index + delta;
        if (index < 0 || target < 0 || target >= _steps.Count)
        {
            return;
        }

        _steps.Move(index, target);
        ReindexSteps();
        MarkDirtyFromEdit();
        SetLocalStatus($"Moved step to position {target + 1}.");
    }

    private void DuplicateStep(MacroStepRowViewModel? row)
    {
        if (row is null)
        {
            return;
        }

        if (_steps.Count >= MacroDefinition.MaxSteps)
        {
            SetLocalStatus(
                $"A macro supports at most {MacroDefinition.MaxSteps} steps.",
                isError: true);
            return;
        }

        var index = _steps.IndexOf(row);
        if (index < 0)
        {
            return;
        }

        var copy = row.ToStep();
        copy.Id = MacroStep.NewId();
        _steps.Insert(index + 1, new MacroStepRowViewModel(copy, index + 1, OnStepRowChanged));
        ReindexSteps();
        MarkDirtyFromEdit();
        SetLocalStatus($"Duplicated step {index + 1}; {_steps.Count} steps total.");
    }

    private void StartRecording()
    {
        if (!_host.TryStartMacroRecording(out var error))
        {
            SetLocalStatus(error, isError: true);
            RefreshNow();
            return;
        }

        SetLocalStatus("Started macro recording. Press Stop recording to load the captured steps into the draft.");
        RefreshNow();
    }

    private void StopRecording()
    {
        var draft = _host.StopMacroRecording();
        if (draft is null)
        {
            SetLocalStatus("Macro recording stopped without capturing any input steps.");
            RefreshNow();
            return;
        }

        ClearSelection();
        LoadDraft(draft.Clone(), markSaved: false);
        HasUnsavedChanges = true;
        var dropped = _host.LastMacroRecordingDroppedEvents;
        var suffix = dropped > 0 ? $" ({dropped} event(s) dropped at a recording limit)" : string.Empty;
        SetLocalStatus($"Recorded {draft.Steps.Count} step(s) into the draft{suffix}. Review and save when ready.");
        RefreshNow();
    }

    private void CancelRecording()
    {
        var cancelled = _host.CancelMacroRecording();
        SetLocalStatus(cancelled
            ? "Cancelled macro recording; captured steps were discarded."
            : "No macro recording was active.");
        RefreshNow();
    }

    private void RunSelected()
    {
        var saved = SelectedSaved;
        if (saved is null)
        {
            SetLocalStatus("Select a saved macro to run.", isError: true);
            return;
        }

        if (!_host.TryStartMacro(saved.DefinitionId, out var error))
        {
            SetLocalStatus(error, isError: true);
            RefreshNow();
            return;
        }

        var note = HasUnsavedChanges ? " (last saved version; save to run edits)" : string.Empty;
        SetLocalStatus($"Started macro '{saved.Name}'{note}.");
        RefreshNow();
    }

    private void PauseActive(ActiveMacroRowViewModel? row)
    {
        if (row is null)
        {
            return;
        }

        if (!_host.TryPauseMacro(row.MacroId, out var error))
        {
            SetLocalStatus(error, isError: true);
            RefreshNow();
            return;
        }

        SetLocalStatus($"Paused macro '{row.Name}'.");
        RefreshNow();
    }

    private void ResumeActive(ActiveMacroRowViewModel? row)
    {
        if (row is null)
        {
            return;
        }

        if (!_host.TryResumeMacro(row.MacroId, out var error))
        {
            SetLocalStatus(error, isError: true);
            RefreshNow();
            return;
        }

        SetLocalStatus($"Resumed macro '{row.Name}'.");
        RefreshNow();
    }

    private void CancelActive(ActiveMacroRowViewModel? row)
    {
        if (row is null)
        {
            return;
        }

        var cancelled = _host.CancelActiveMacro(row.MacroId);
        SetLocalStatus(cancelled
            ? $"Cancelled macro '{row.Name}'."
            : $"Macro '{row.Name}' is no longer running.");
        RefreshNow();
    }

    private void CancelAllActive()
    {
        var stopped = _host.CancelActiveMacro(null);
        SetLocalStatus(stopped
            ? "Cancelled all running macros."
            : "No macros are running.");
        RefreshNow();
    }

    private void Export()
    {
        var path = ExportPath;
        if (string.IsNullOrWhiteSpace(path))
        {
            SetLocalStatus("Enter an export path before exporting the macro library.", isError: true);
            return;
        }

        if (!_host.TryExportMacros(out var json, out var error))
        {
            SetLocalStatus(error, isError: true);
            return;
        }

        try
        {
            var fullPath = Path.GetFullPath(path);
            var directory = Path.GetDirectoryName(fullPath);
            if (!string.IsNullOrEmpty(directory))
            {
                Directory.CreateDirectory(directory);
            }

            File.WriteAllText(fullPath, json, new UTF8Encoding(encoderShouldEmitUTF8Identifier: false));
        }
        catch (Exception exception) when (exception is IOException
            or UnauthorizedAccessException
            or ArgumentException
            or NotSupportedException)
        {
            SetLocalStatus($"The macro library could not be exported: {exception.Message}", isError: true);
            return;
        }

        SetLocalStatus($"Exported {_host.Macros.Count} macro(s) to '{path}'.");
    }

    private void Import()
    {
        var path = ImportPath;
        if (string.IsNullOrWhiteSpace(path))
        {
            SetLocalStatus("Enter an import path before importing a macro library.", isError: true);
            return;
        }

        if (!File.Exists(path))
        {
            SetLocalStatus($"The macro library file '{path}' does not exist.", isError: true);
            return;
        }

        if (ReplaceExistingOnImport
            && HasUnsavedChanges
            && !_confirmDiscard("Replace the macro library and discard unsaved changes to the current draft?"))
        {
            return;
        }

        string json;
        try
        {
            json = File.ReadAllText(path);
        }
        catch (Exception exception) when (exception is IOException
            or UnauthorizedAccessException
            or ArgumentException
            or NotSupportedException)
        {
            SetLocalStatus($"The macro library could not be read: {exception.Message}", isError: true);
            return;
        }

        if (!_host.TryImportMacros(json, ReplaceExistingOnImport, out var imported, out var error))
        {
            SetLocalStatus(error, isError: true);
            return;
        }

        RefreshSavedList(selectId: null);
        if (ReplaceExistingOnImport)
        {
            if (_savedMacros.Count > 0)
            {
                RefreshSavedList(_savedMacros[0].DefinitionId);
                LoadDraft(_savedMacros[0].Definition.Clone(), markSaved: true);
            }
            else
            {
                ClearSelection();
                LoadDraft(CreateDefaultDefinition(), markSaved: true);
            }
        }

        var mode = ReplaceExistingOnImport ? "replaced the library" : "upserted by id";
        SetLocalStatus($"Imported {imported} macro(s) from '{path}' ({mode}).");
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        _host.MacrosChanged -= OnHostMacrosChanged;
        _host.MacroRunChanged -= OnHostMacroRunChanged;
        _host.MacroRecordingChanged -= OnHostMacroRecordingChanged;
        NewCommand.RaiseCanExecuteChanged();
        DuplicateCommand.RaiseCanExecuteChanged();
        SaveCommand.RaiseCanExecuteChanged();
        DeleteCommand.RaiseCanExecuteChanged();
        AddStepCommand.RaiseCanExecuteChanged();
        RemoveStepCommand.RaiseCanExecuteChanged();
        MoveStepUpCommand.RaiseCanExecuteChanged();
        MoveStepDownCommand.RaiseCanExecuteChanged();
        DuplicateStepCommand.RaiseCanExecuteChanged();
        StartRecordingCommand.RaiseCanExecuteChanged();
        StopRecordingCommand.RaiseCanExecuteChanged();
        CancelRecordingCommand.RaiseCanExecuteChanged();
        RunCommand.RaiseCanExecuteChanged();
        PauseMacroCommand.RaiseCanExecuteChanged();
        ResumeMacroCommand.RaiseCanExecuteChanged();
        CancelMacroCommand.RaiseCanExecuteChanged();
        CancelAllMacrosCommand.RaiseCanExecuteChanged();
        ExportCommand.RaiseCanExecuteChanged();
        ImportCommand.RaiseCanExecuteChanged();
    }
}
