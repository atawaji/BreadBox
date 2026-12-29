namespace Bread.Desktop.ViewModels;

using System.Collections.ObjectModel;
using System.Globalization;
using System.IO;
using Bread.Application;
using Bread.Core.Analog;
using Bread.Core.Common;
using Bread.Core.Domain;
using Bread.Core.Input;
using Bread.Desktop.Commands;

/// <summary>Choice in the parent-profile selector; empty id means no parent.</summary>
public sealed record ParentProfileOption(string? ProfileId, string DisplayName)
{
    public override string ToString() => DisplayName;
}

/// <summary>Choice in the analogue-config selector; empty id keeps the inline calibration.</summary>
public sealed record AnalogConfigOption(string? ConfigId, string DisplayName)
{
    public override string ToString() => DisplayName;
}

/// <summary>One mapping row inside a reusable mapping group draft.</summary>
public sealed class MappingGroupMappingRowViewModel : ObservableObject
{
    private readonly MappingCompositionViewModel _owner;
    private readonly MappingGroupRowViewModel _group;

    public MappingGroupMappingRowViewModel(MappingCompositionViewModel owner, MappingGroupRowViewModel group, InputMapping mapping)
    {
        _owner = owner ?? throw new ArgumentNullException(nameof(owner));
        _group = group ?? throw new ArgumentNullException(nameof(group));
        Mapping = mapping ?? throw new ArgumentNullException(nameof(mapping));
        RemoveCommand = new RelayCommand(() => _owner.RemoveGroupMapping(_group, Mapping));
    }

    public InputMapping Mapping { get; }

    public string SourceLabel => _owner.SourceLabel(Mapping);

    public string TargetLabel => _owner.TargetLabel(Mapping);

    public bool Enabled
    {
        get => Mapping.Enabled;
        set
        {
            if (Mapping.Enabled == value)
            {
                return;
            }

            Mapping.Enabled = value;
            OnPropertyChanged();
            _owner.InvalidateGroupDraft();
        }
    }

    public RelayCommand RemoveCommand { get; }
}

/// <summary>Editable draft of one reusable mapping group. Saved explicitly to the host library.</summary>
public sealed class MappingGroupRowViewModel : ObservableObject
{
    private readonly MappingCompositionViewModel _owner;
    private string _name;
    private bool _hasUnsavedChanges;

    public MappingGroupRowViewModel(MappingCompositionViewModel owner, MappingGroup group, bool isSaved)
    {
        _owner = owner ?? throw new ArgumentNullException(nameof(owner));
        Group = group ?? throw new ArgumentNullException(nameof(group));
        _name = group.Name;
        _hasUnsavedChanges = !isSaved;
        RefreshMappings();
    }

    public MappingGroup Group { get; }

    public ObservableCollection<MappingGroupMappingRowViewModel> Mappings { get; } = new();

    public string Id => Group.Id;

    public string DisplayName => string.IsNullOrWhiteSpace(Group.Name) ? Group.Id : Group.Name;

    public string Name
    {
        get => _name;
        set
        {
            if (!SetProperty(ref _name, value ?? string.Empty))
            {
                return;
            }

            Group.Name = _name;
            _hasUnsavedChanges = true;
            OnPropertyChanged(nameof(DisplayName));
            OnPropertyChanged(nameof(HasUnsavedChanges));
            OnPropertyChanged(nameof(Summary));
            OnPropertyChanged(nameof(StatusLabel));
            _owner.OnGroupDraftChanged(this);
        }
    }

    public bool HasUnsavedChanges
    {
        get => _hasUnsavedChanges;
        set
        {
            if (SetProperty(ref _hasUnsavedChanges, value))
            {
                OnPropertyChanged(nameof(StatusLabel));
            }
        }
    }

    public string StatusLabel => HasUnsavedChanges ? "Unsaved group edits" : "Saved";

    public string Summary
    {
        get
        {
            var count = Group.Mappings.Count;
            return $"{count} {(count == 1 ? "mapping" : "mappings")} · {(HasUnsavedChanges ? "unsaved" : "saved")}";
        }
    }

    public void RefreshMappings()
    {
        Mappings.Clear();
        foreach (var mapping in Group.Mappings)
        {
            Mappings.Add(new MappingGroupMappingRowViewModel(_owner, this, mapping));
        }

        OnPropertyChanged(nameof(Summary));
    }

    public void MarkDirty()
    {
        _hasUnsavedChanges = true;
        OnPropertyChanged(nameof(HasUnsavedChanges));
        OnPropertyChanged(nameof(StatusLabel));
        OnPropertyChanged(nameof(Summary));
    }
}

/// <summary>Editable draft of one reusable software analogue configuration.</summary>
public sealed class AnalogConfigRowViewModel : ObservableObject
{
    private readonly MappingCompositionViewModel _owner;
    private string _name;
    private string _leftDeadzoneText;
    private string _leftAntiDeadzoneText;
    private string _rightDeadzoneText;
    private string _rightAntiDeadzoneText;
    private string _leftTriggerThresholdText;
    private string _rightTriggerThresholdText;
    private double _leftDeadzone;
    private double _leftAntiDeadzone;
    private double _rightDeadzone;
    private double _rightAntiDeadzone;
    private double _leftTriggerThreshold;
    private double _rightTriggerThreshold;
    private bool _hasUnsavedChanges;

    public AnalogConfigRowViewModel(MappingCompositionViewModel owner, AnalogConfigDefinition config, bool isSaved)
    {
        _owner = owner ?? throw new ArgumentNullException(nameof(owner));
        Config = config ?? throw new ArgumentNullException(nameof(config));
        _hasUnsavedChanges = !isSaved;
        var calibration = config.Calibration ?? new AnalogCalibrationProfile();
        _name = config.Name;
        _leftDeadzone = calibration.LeftStick?.RadialDeadzone ?? 0.05;
        _leftAntiDeadzone = calibration.LeftStick?.RadialAntiDeadzone ?? 0;
        _rightDeadzone = calibration.RightStick?.RadialDeadzone ?? 0.05;
        _rightAntiDeadzone = calibration.RightStick?.RadialAntiDeadzone ?? 0;
        _leftTriggerThreshold = calibration.LeftTrigger?.Threshold ?? 0;
        _rightTriggerThreshold = calibration.RightTrigger?.Threshold ?? 0;
        _leftDeadzoneText = Format(_leftDeadzone);
        _leftAntiDeadzoneText = Format(_leftAntiDeadzone);
        _rightDeadzoneText = Format(_rightDeadzone);
        _rightAntiDeadzoneText = Format(_rightAntiDeadzone);
        _leftTriggerThresholdText = Format(_leftTriggerThreshold);
        _rightTriggerThresholdText = Format(_rightTriggerThreshold);
    }

    public AnalogConfigDefinition Config { get; }

    public string Id => Config.Id;

    public string DisplayName => string.IsNullOrWhiteSpace(Config.Name) ? Config.Id : Config.Name;

    public string Name
    {
        get => _name;
        set
        {
            if (!SetProperty(ref _name, value ?? string.Empty))
            {
                return;
            }

            Config.Name = _name;
            MarkDirty();
        }
    }

    public double LeftDeadzone => _leftDeadzone;

    public double LeftAntiDeadzone => _leftAntiDeadzone;

    public double RightDeadzone => _rightDeadzone;

    public double RightAntiDeadzone => _rightAntiDeadzone;

    public double LeftTriggerThreshold => _leftTriggerThreshold;

    public double RightTriggerThreshold => _rightTriggerThreshold;

    public string LeftDeadzoneText
    {
        get => _leftDeadzoneText;
        set
        {
            var text = value ?? string.Empty;
            if (SetProperty(ref _leftDeadzoneText, text) && TryParse(text, out var parsed))
            {
                _leftDeadzone = parsed;
                MarkDirty();
                _owner.NotifyDraftEdited();
            }
        }
    }

    public string LeftAntiDeadzoneText
    {
        get => _leftAntiDeadzoneText;
        set
        {
            var text = value ?? string.Empty;
            if (SetProperty(ref _leftAntiDeadzoneText, text) && TryParse(text, out var parsed))
            {
                _leftAntiDeadzone = parsed;
                MarkDirty();
                _owner.NotifyDraftEdited();
            }
        }
    }

    public string RightDeadzoneText
    {
        get => _rightDeadzoneText;
        set
        {
            var text = value ?? string.Empty;
            if (SetProperty(ref _rightDeadzoneText, text) && TryParse(text, out var parsed))
            {
                _rightDeadzone = parsed;
                MarkDirty();
                _owner.NotifyDraftEdited();
            }
        }
    }

    public string RightAntiDeadzoneText
    {
        get => _rightAntiDeadzoneText;
        set
        {
            var text = value ?? string.Empty;
            if (SetProperty(ref _rightAntiDeadzoneText, text) && TryParse(text, out var parsed))
            {
                _rightAntiDeadzone = parsed;
                MarkDirty();
                _owner.NotifyDraftEdited();
            }
        }
    }

    public string LeftTriggerThresholdText
    {
        get => _leftTriggerThresholdText;
        set
        {
            var text = value ?? string.Empty;
            if (SetProperty(ref _leftTriggerThresholdText, text) && TryParse(text, out var parsed))
            {
                _leftTriggerThreshold = parsed;
                MarkDirty();
                _owner.NotifyDraftEdited();
            }
        }
    }

    public string RightTriggerThresholdText
    {
        get => _rightTriggerThresholdText;
        set
        {
            var text = value ?? string.Empty;
            if (SetProperty(ref _rightTriggerThresholdText, text) && TryParse(text, out var parsed))
            {
                _rightTriggerThreshold = parsed;
                MarkDirty();
                _owner.NotifyDraftEdited();
            }
        }
    }

    public bool HasUnsavedChanges
    {
        get => _hasUnsavedChanges;
        set
        {
            if (SetProperty(ref _hasUnsavedChanges, value))
            {
                OnPropertyChanged(nameof(StatusLabel));
                OnPropertyChanged(nameof(Summary));
            }
        }
    }

    public string StatusLabel => HasUnsavedChanges ? "Unsaved calibration edits" : "Saved";

    public string Summary =>
        $"L deadzone {Format(_leftDeadzone)} · R deadzone {Format(_rightDeadzone)} · {(HasUnsavedChanges ? "unsaved" : "saved")}";

    /// <summary>
    /// Builds a fresh calibration object from the current numeric fields. Init-only model
    /// properties are recreated rather than mutated so the row draft stays isolated.
    /// </summary>
    public AnalogCalibrationProfile BuildCalibration()
    {
        var template = Config.Calibration ?? new AnalogCalibrationProfile();
        return new AnalogCalibrationProfile
        {
            LeftStick = BuildStick(template.LeftStick, _leftDeadzone, _leftAntiDeadzone),
            RightStick = BuildStick(template.RightStick, _rightDeadzone, _rightAntiDeadzone),
            LeftTrigger = BuildTrigger(template.LeftTrigger, _leftTriggerThreshold),
            RightTrigger = BuildTrigger(template.RightTrigger, _rightTriggerThreshold),
        };
    }

    public void MarkDirty()
    {
        _hasUnsavedChanges = true;
        OnPropertyChanged(nameof(DisplayName));
        OnPropertyChanged(nameof(HasUnsavedChanges));
        OnPropertyChanged(nameof(StatusLabel));
        OnPropertyChanged(nameof(Summary));
    }

    private static bool TryParse(string text, out double value) =>
        double.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out value);

    private static AnalogStickCalibration BuildStick(AnalogStickCalibration? template, double deadzone, double antiDeadzone)
    {
        template ??= new AnalogStickCalibration();
        return new AnalogStickCalibration
        {
            X = TemplateAxis(template.X),
            Y = TemplateAxis(template.Y),
            RadialDeadzone = deadzone,
            RadialAntiDeadzone = antiDeadzone,
            BoundaryMode = template.BoundaryMode,
        };
    }

    private static TriggerCalibration BuildTrigger(TriggerCalibration? template, double threshold)
    {
        template ??= new TriggerCalibration();
        return new TriggerCalibration
        {
            Center = template.Center,
            RangeMin = template.RangeMin,
            RangeMax = template.RangeMax,
            Invert = template.Invert,
            Threshold = threshold,
            Deadzone = template.Deadzone,
            AntiDeadzone = template.AntiDeadzone,
            Sensitivity = template.Sensitivity,
            Saturation = template.Saturation,
            ResponseCurve = template.ResponseCurve,
        };
    }

    private static AnalogAxisCalibration TemplateAxis(AnalogAxisCalibration? axis) => axis ?? new AnalogAxisCalibration();

    private static string Format(double value) => value.ToString("0.###", CultureInfo.InvariantCulture);
}

/// <summary>One group assigned to the active profile, with ordering and removal commands.</summary>
public sealed class AssignedGroupRowViewModel : ObservableObject
{
    private readonly MappingCompositionViewModel _owner;

    public AssignedGroupRowViewModel(MappingCompositionViewModel owner, string groupId, string name, int mappingCount)
    {
        _owner = owner;
        GroupId = groupId;
        Name = name;
        MappingCount = mappingCount;
        MoveUpCommand = new RelayCommand(() => _owner.MoveAssignedGroup(this, -1));
        MoveDownCommand = new RelayCommand(() => _owner.MoveAssignedGroup(this, 1));
        RemoveCommand = new RelayCommand(() => _owner.RemoveAssignedGroup(this));
    }

    public string GroupId { get; }

    public string Name { get; }

    public int MappingCount { get; }

    public string Summary => $"{(string.IsNullOrWhiteSpace(Name) ? "(unnamed)" : Name)} ({GroupId}) · {MappingCount} mappings";

    public RelayCommand MoveUpCommand { get; }

    public RelayCommand MoveDownCommand { get; }

    public RelayCommand RemoveCommand { get; }
}

/// <summary>
/// Full composition editor for profiles, groups and analogue configs: library CRUD, parent
/// and group assignment, resolution preview and diagnostics, and file exchange with backup.
/// </summary>
public sealed class MappingCompositionViewModel : ObservableObject
{
    private readonly BreadHost _host;
    private readonly Func<MappingProfile> _profileProvider;
    private readonly Action<string> _profileEdited;
    private readonly Action _profileSaved;

    private MappingGroupRowViewModel? _selectedGroup;
    private AnalogConfigRowViewModel? _selectedAnalogConfig;
    private ParentProfileOption? _selectedParent;
    private AnalogConfigOption? _selectedAnalogConfigOption;
    private InputKey? _newGroupSourceKey;
    private ContextTargetOption? _newGroupTargetOption;
    private string _newGroupName = "New group";
    private string _newAnalogConfigName = "New analogue config";
    private string _compositionFilePath;
    private string _statusMessage = "Ready.";
    private string _previewSummary = string.Empty;
    private string _resolvedChainText = string.Empty;
    private string _resolvedAnalogText = string.Empty;
    private bool _hasPreviewErrors;
    private bool _hasPreviewWarnings;
    private bool _suppressSelectionWrites;

    public MappingCompositionViewModel(
        BreadHost host,
        StatusReporter setStatus,
        Func<MappingProfile> profileProvider,
        Action<string> profileEdited,
        Action profileSaved,
        IReadOnlyList<InputKey> sourceKeyOptions,
        Func<IReadOnlyList<ContextTargetOption>> targetOptionsProvider,
        string? defaultCompositionFilePath = null)
    {
        _host = host ?? throw new ArgumentNullException(nameof(host));
        ArgumentNullException.ThrowIfNull(setStatus);
        _profileProvider = profileProvider ?? throw new ArgumentNullException(nameof(profileProvider));
        _profileEdited = profileEdited ?? throw new ArgumentNullException(nameof(profileEdited));
        _profileSaved = profileSaved ?? throw new ArgumentNullException(nameof(profileSaved));
        SourceKeyOptions = sourceKeyOptions ?? throw new ArgumentNullException(nameof(sourceKeyOptions));
        _targetOptionsProvider = targetOptionsProvider ?? throw new ArgumentNullException(nameof(targetOptionsProvider));
        _compositionFilePath = string.IsNullOrWhiteSpace(defaultCompositionFilePath)
            ? Path.Combine(
                Path.GetDirectoryName(host.MappingProfileStore.FilePath) ?? Environment.CurrentDirectory,
                "mapping_composition_export.json")
            : defaultCompositionFilePath;

        _newGroupSourceKey = SourceKeyOptions.FirstOrDefault(key => key == InputKey.K);
        if (_newGroupSourceKey == InputKey.None)
        {
            _newGroupSourceKey = SourceKeyOptions.FirstOrDefault();
        }

        NewGroupCommand = new RelayCommand(NewGroup);
        SaveGroupCommand = new RelayCommand(SaveSelectedGroup, () => SelectedGroup is not null);
        RemoveGroupCommand = new RelayCommand(RemoveSelectedGroup, () => SelectedGroup is not null);
        AddGroupMappingCommand = new RelayCommand(AddGroupMapping, CanAddGroupMapping);
        AssignGroupCommand = new RelayCommand(AssignSelectedGroup, () => SelectedGroup is not null);
        NewAnalogConfigCommand = new RelayCommand(NewAnalogConfig);
        SaveAnalogConfigCommand = new RelayCommand(SaveSelectedAnalogConfig, () => SelectedAnalogConfig is not null);
        RemoveAnalogConfigCommand = new RelayCommand(RemoveSelectedAnalogConfig, () => SelectedAnalogConfig is not null);
        CaptureAnalogConfigCommand = new RelayCommand(CaptureSelectedAnalogConfig, () => SelectedAnalogConfig is not null);
        ExportCompositionCommand = new RelayCommand(ExportComposition);
        ImportCompositionCommand = new RelayCommand(ImportComposition);
        CompareCompositionCommand = new RelayCommand(CompareComposition);
        BackupMappingProfilesCommand = new RelayCommand(BackupMappingProfiles);
        RefreshPreviewCommand = new RelayCommand(() => RefreshPreview(rebuildLibraries: true));

        RebuildAll(rebuildLibraries: true);
    }

    private readonly Func<IReadOnlyList<ContextTargetOption>> _targetOptionsProvider;

    public IReadOnlyList<InputKey> SourceKeyOptions { get; }

    public ObservableCollection<ContextTargetOption> NewGroupTargetOptions { get; } = new();

    public ObservableCollection<MappingGroupRowViewModel> Groups { get; } = new();

    public ObservableCollection<AnalogConfigRowViewModel> AnalogConfigs { get; } = new();

    public ObservableCollection<AssignedGroupRowViewModel> AssignedGroups { get; } = new();

    public ObservableCollection<ParentProfileOption> ParentOptions { get; } = new();

    public ObservableCollection<AnalogConfigOption> AnalogConfigOptions { get; } = new();

    public ObservableCollection<string> PreviewMappings { get; } = new();

    public ObservableCollection<string> PreviewDiagnostics { get; } = new();

    public MappingGroupRowViewModel? SelectedGroup
    {
        get => _selectedGroup;
        set
        {
            if (SetProperty(ref _selectedGroup, value))
            {
                OnPropertyChanged(nameof(HasSelectedGroup));
                OnPropertyChanged(nameof(GroupEditorTitle));
                SaveGroupCommand?.RaiseCanExecuteChanged();
                RemoveGroupCommand?.RaiseCanExecuteChanged();
                AssignGroupCommand?.RaiseCanExecuteChanged();
                AddGroupMappingCommand?.RaiseCanExecuteChanged();
            }
        }
    }

    public bool HasSelectedGroup => SelectedGroup is not null;

    public string GroupEditorTitle => SelectedGroup is null ? "No group selected" : $"Editing group '{SelectedGroup.DisplayName}'";

    public AnalogConfigRowViewModel? SelectedAnalogConfig
    {
        get => _selectedAnalogConfig;
        set
        {
            if (SetProperty(ref _selectedAnalogConfig, value))
            {
                OnPropertyChanged(nameof(HasSelectedAnalogConfig));
                OnPropertyChanged(nameof(AnalogEditorTitle));
                SaveAnalogConfigCommand?.RaiseCanExecuteChanged();
                RemoveAnalogConfigCommand?.RaiseCanExecuteChanged();
                CaptureAnalogConfigCommand?.RaiseCanExecuteChanged();
            }
        }
    }

    public bool HasSelectedAnalogConfig => SelectedAnalogConfig is not null;

    public string AnalogEditorTitle => SelectedAnalogConfig is null ? "No analogue configuration selected" : $"Editing '{SelectedAnalogConfig.DisplayName}'";

    public ParentProfileOption? SelectedParent
    {
        get => _selectedParent;
        set
        {
            if (_suppressSelectionWrites || !SetProperty(ref _selectedParent, value) || value is null)
            {
                return;
            }

            var profile = _profileProvider();
            var normalized = string.IsNullOrWhiteSpace(value.ProfileId) ? null : value.ProfileId;
            if (string.Equals(profile.ParentProfileId, normalized, StringComparison.OrdinalIgnoreCase))
            {
                return;
            }

            profile.ParentProfileId = normalized;
            ProfileEdited("Parent profile updated.");
        }
    }

    public AnalogConfigOption? SelectedAnalogConfigOption
    {
        get => _selectedAnalogConfigOption;
        set
        {
            if (_suppressSelectionWrites || !SetProperty(ref _selectedAnalogConfigOption, value) || value is null)
            {
                return;
            }

            var profile = _profileProvider();
            var normalized = string.IsNullOrWhiteSpace(value.ConfigId) ? null : value.ConfigId;
            if (string.Equals(profile.AnalogConfigId, normalized, StringComparison.OrdinalIgnoreCase))
            {
                return;
            }

            profile.AnalogConfigId = normalized;
            ProfileEdited("Analogue configuration selection updated.");
        }
    }

    public InputKey? NewGroupSourceKey
    {
        get => _newGroupSourceKey;
        set
        {
            if (SetProperty(ref _newGroupSourceKey, value))
            {
                AddGroupMappingCommand?.RaiseCanExecuteChanged();
            }
        }
    }

    public ContextTargetOption? NewGroupTargetOption
    {
        get => _newGroupTargetOption;
        set
        {
            if (SetProperty(ref _newGroupTargetOption, value))
            {
                AddGroupMappingCommand?.RaiseCanExecuteChanged();
            }
        }
    }

    public string NewGroupName
    {
        get => _newGroupName;
        set => SetProperty(ref _newGroupName, value ?? string.Empty);
    }

    public string NewAnalogConfigName
    {
        get => _newAnalogConfigName;
        set => SetProperty(ref _newAnalogConfigName, value ?? string.Empty);
    }

    public string CompositionFilePath
    {
        get => _compositionFilePath;
        set => SetProperty(ref _compositionFilePath, value ?? string.Empty);
    }

    public string StatusMessage
    {
        get => _statusMessage;
        private set => SetProperty(ref _statusMessage, value);
    }

    public string PreviewSummary
    {
        get => _previewSummary;
        private set => SetProperty(ref _previewSummary, value);
    }

    public string ResolvedChainText
    {
        get => _resolvedChainText;
        private set => SetProperty(ref _resolvedChainText, value);
    }

    public string ResolvedAnalogText
    {
        get => _resolvedAnalogText;
        private set => SetProperty(ref _resolvedAnalogText, value);
    }

    public bool HasPreviewErrors
    {
        get => _hasPreviewErrors;
        private set => SetProperty(ref _hasPreviewErrors, value);
    }

    public bool HasPreviewWarnings
    {
        get => _hasPreviewWarnings;
        private set => SetProperty(ref _hasPreviewWarnings, value);
    }

    public bool HasPreviewDiagnostics => PreviewDiagnostics.Count > 0;

    public RelayCommand NewGroupCommand { get; }
    public RelayCommand SaveGroupCommand { get; }
    public RelayCommand RemoveGroupCommand { get; }
    public RelayCommand AddGroupMappingCommand { get; }
    public RelayCommand AssignGroupCommand { get; }
    public RelayCommand NewAnalogConfigCommand { get; }
    public RelayCommand SaveAnalogConfigCommand { get; }
    public RelayCommand RemoveAnalogConfigCommand { get; }
    public RelayCommand CaptureAnalogConfigCommand { get; }
    public RelayCommand ExportCompositionCommand { get; }
    public RelayCommand ImportCompositionCommand { get; }
    public RelayCommand CompareCompositionCommand { get; }
    public RelayCommand BackupMappingProfilesCommand { get; }
    public RelayCommand RefreshPreviewCommand { get; }

    /// <summary>
    /// Rebuilds rows from the host libraries and the current active profile. Called after
    /// profile switches, resets or external refreshes.
    /// </summary>
    public void RefreshFromHost(bool rebuildLibraries = true)
    {
        if (rebuildLibraries)
        {
            var selectedGroupId = _selectedGroup?.Id;
            var selectedAnalogId = _selectedAnalogConfig?.Id;
            Groups.Clear();
            foreach (var group in _host.MappingGroups)
            {
                Groups.Add(new MappingGroupRowViewModel(this, group, isSaved: true));
            }

            SelectedGroup = selectedGroupId is null
                ? null
                : Groups.FirstOrDefault(row => string.Equals(row.Id, selectedGroupId, StringComparison.OrdinalIgnoreCase));

            AnalogConfigs.Clear();
            foreach (var config in _host.AnalogConfigs)
            {
                AnalogConfigs.Add(new AnalogConfigRowViewModel(this, config, isSaved: true));
            }

            SelectedAnalogConfig = selectedAnalogId is null
                ? null
                : AnalogConfigs.FirstOrDefault(row => string.Equals(row.Id, selectedAnalogId, StringComparison.OrdinalIgnoreCase));
        }

        RefreshTargetOptions();
        RefreshAssignedGroups();
        RefreshSelectors();
        RefreshPreview();
    }

    public void NotifyProfileAdopted()
    {
        RefreshAssignedGroups();
        RefreshSelectors();
        RefreshPreview();
    }

    private void RebuildAll(bool rebuildLibraries)
    {
        RefreshFromHost(rebuildLibraries);
    }

    private void RefreshTargetOptions()
    {
        var previousLabel = _newGroupTargetOption?.Label;
        NewGroupTargetOptions.Clear();
        foreach (var option in _targetOptionsProvider())
        {
            NewGroupTargetOptions.Add(option);
        }

        _newGroupTargetOption = NewGroupTargetOptions.FirstOrDefault(option => option.Label == previousLabel)
            ?? NewGroupTargetOptions.FirstOrDefault();
        OnPropertyChanged(nameof(NewGroupTargetOption));
        AddGroupMappingCommand?.RaiseCanExecuteChanged();
    }

    private void RefreshAssignedGroups()
    {
        var profile = _profileProvider();
        AssignedGroups.Clear();
        foreach (var groupId in profile.MappingGroupIds)
        {
            var definition = _host.MappingGroups.FirstOrDefault(candidate =>
                string.Equals(candidate.Id, groupId, StringComparison.OrdinalIgnoreCase));
            var draft = Groups.FirstOrDefault(candidate =>
                string.Equals(candidate.Id, groupId, StringComparison.OrdinalIgnoreCase));
            var name = draft?.Name ?? definition?.Name ?? string.Empty;
            var count = draft?.Group.Mappings.Count ?? definition?.Mappings.Count ?? 0;
            AssignedGroups.Add(new AssignedGroupRowViewModel(this, groupId, name, count));
        }

        OnPropertyChanged(nameof(AssignedGroupsSummary));
        AssignGroupCommand?.RaiseCanExecuteChanged();
    }

    public string AssignedGroupsSummary => AssignedGroups.Count switch
    {
        0 => "No groups assigned to this profile",
        1 => "1 group assigned (applied before own mappings)",
        var count => $"{count} groups assigned (applied in order before own mappings)",
    };

    private void RefreshSelectors()
    {
        _suppressSelectionWrites = true;
        try
        {
            var profile = _profileProvider();
            ParentOptions.Clear();
            ParentOptions.Add(new ParentProfileOption(null, "(none)"));
            foreach (var candidate in _host.MappingProfiles)
            {
                if (string.Equals(candidate.ProfileId, profile.ProfileId, StringComparison.OrdinalIgnoreCase))
                {
                    continue;
                }

                ParentOptions.Add(new ParentProfileOption(
                    candidate.ProfileId,
                    string.IsNullOrWhiteSpace(candidate.Name) ? candidate.ProfileId : $"{candidate.Name} ({candidate.ProfileId})"));
            }

            _selectedParent = ParentOptions.FirstOrDefault(option =>
                string.Equals(option.ProfileId, profile.ParentProfileId, StringComparison.OrdinalIgnoreCase))
                ?? ParentOptions[0];
            OnPropertyChanged(nameof(SelectedParent));

            AnalogConfigOptions.Clear();
            AnalogConfigOptions.Add(new AnalogConfigOption(null, "(none - use inline calibration)"));
            foreach (var config in _host.AnalogConfigs)
            {
                AnalogConfigOptions.Add(new AnalogConfigOption(
                    config.Id,
                    string.IsNullOrWhiteSpace(config.Name) ? config.Id : $"{config.Name} ({config.Id})"));
            }

            foreach (var draft in AnalogConfigs)
            {
                if (!AnalogConfigOptions.Any(option =>
                    string.Equals(option.ConfigId, draft.Id, StringComparison.OrdinalIgnoreCase)))
                {
                    AnalogConfigOptions.Add(new AnalogConfigOption(draft.Id, $"{draft.DisplayName} ({draft.Id}, unsaved)"));
                }
            }

            _selectedAnalogConfigOption = AnalogConfigOptions.FirstOrDefault(option =>
                string.Equals(option.ConfigId, profile.AnalogConfigId, StringComparison.OrdinalIgnoreCase))
                ?? AnalogConfigOptions[0];
            OnPropertyChanged(nameof(SelectedAnalogConfigOption));
        }
        finally
        {
            _suppressSelectionWrites = false;
        }
    }

    private void NewGroup()
    {
        var ids = new HashSet<string>(
            _host.MappingGroups.Select(group => group.Id).Concat(Groups.Select(group => group.Id)),
            StringComparer.OrdinalIgnoreCase);
        var index = 1;
        string id;
        do
        {
            id = $"group-{index++}";
        }
        while (ids.Contains(id));

        var name = string.IsNullOrWhiteSpace(_newGroupName) ? "New group" : _newGroupName.Trim();
        var draft = new MappingGroup { Id = id, Name = name };
        var row = new MappingGroupRowViewModel(this, draft, isSaved: false);
        Groups.Add(row);
        SelectedGroup = row;
        NotifyDraftEdited();
        StatusMessage = $"Created draft group '{name}' ({id}). Save it to persist in the composition library.";
    }

    private void SaveSelectedGroup()
    {
        if (SelectedGroup is null)
        {
            return;
        }

        try
        {
            _host.SaveMappingGroup(SelectedGroup.Group);
        }
        catch (InvalidOperationException exception)
        {
            StatusMessage = $"Group not saved: {exception.Message}";
            return;
        }

        SelectedGroup.HasUnsavedChanges = false;
        SelectedGroup.RefreshMappings();
        RefreshAfterLibraryChange(SelectedGroup.Id, selectGroup: true);
        StatusMessage = $"Saved mapping group '{SelectedGroup.DisplayName}'.";
    }

    private void RemoveSelectedGroup()
    {
        if (SelectedGroup is null)
        {
            return;
        }

        var id = SelectedGroup.Id;
        var existed = _host.RemoveMappingGroup(id);
        if (existed)
        {
            var draftProfile = _profileProvider();
            if (draftProfile.MappingGroupIds.RemoveAll(groupId =>
                string.Equals(groupId, id, StringComparison.OrdinalIgnoreCase)) > 0)
            {
                ProfileEdited($"Removed missing group '{id}' from the active profile.");
            }
        }

        RefreshAfterLibraryChange(null, selectGroup: false);
        StatusMessage = existed
            ? $"Removed mapping group '{id}'. Profiles referencing it now report a composition diagnostic."
            : $"Discarded unsaved group draft '{id}'.";
    }

    private bool CanAddGroupMapping() =>
        SelectedGroup is not null && NewGroupSourceKey is not null && NewGroupTargetOption is not null;

    private void AddGroupMapping()
    {
        if (SelectedGroup is null || NewGroupSourceKey is not { } key || NewGroupTargetOption is null)
        {
            return;
        }

        var source = new PhysicalInputId("keyboard", InputKind.Key, (int)key, $"Key.{key}");
        var existingIndex = SelectedGroup.Group.Mappings.FindIndex(mapping => mapping.SourceInputId.Equals(source));
        var mappingId = existingIndex >= 0
            ? SelectedGroup.Group.Mappings[existingIndex].MappingId
            : Guid.NewGuid().ToString("N");
        var mapping = new InputMapping(
            mappingId,
            source,
            NewGroupTargetOption.Action,
            MappingDirection.KeyboardToGamepad);
        if (existingIndex >= 0)
        {
            SelectedGroup.Group.Mappings[existingIndex] = mapping;
        }
        else
        {
            SelectedGroup.Group.Mappings.Add(mapping);
        }

        SelectedGroup.MarkDirty();
        SelectedGroup.RefreshMappings();
        NotifyDraftEdited();
        StatusMessage = $"Group '{SelectedGroup.DisplayName}': mapped {key} -> {NewGroupTargetOption.Label}. Save the group to persist.";
    }

    internal void RemoveGroupMapping(MappingGroupRowViewModel group, InputMapping mapping)
    {
        if (!group.Group.Mappings.Remove(mapping))
        {
            return;
        }

        group.MarkDirty();
        group.RefreshMappings();
        NotifyDraftEdited();
    }

    internal void InvalidateGroupDraft() { }

    internal void OnGroupDraftChanged(MappingGroupRowViewModel row)
    {
        RefreshAssignedGroups();
        RefreshPreview();
        NotifyDraftEdited();
    }

    private void AssignSelectedGroup()
    {
        if (SelectedGroup is null)
        {
            return;
        }

        var profile = _profileProvider();
        if (profile.MappingGroupIds.Any(groupId =>
            string.Equals(groupId, SelectedGroup.Id, StringComparison.OrdinalIgnoreCase)))
        {
            StatusMessage = $"Group '{SelectedGroup.Id}' is already assigned to this profile.";
            return;
        }

        profile.MappingGroupIds.Add(SelectedGroup.Id);
        RefreshAssignedGroups();
        ProfileEdited($"Assigned group '{SelectedGroup.DisplayName}' to the active profile. Save the profile to persist.");
    }

    internal void MoveAssignedGroup(AssignedGroupRowViewModel row, int delta)
    {
        var profile = _profileProvider();
        var index = profile.MappingGroupIds.FindIndex(groupId =>
            string.Equals(groupId, row.GroupId, StringComparison.OrdinalIgnoreCase));
        var target = index + delta;
        if (index < 0 || target < 0 || target >= profile.MappingGroupIds.Count)
        {
            return;
        }

        (profile.MappingGroupIds[index], profile.MappingGroupIds[target]) =
            (profile.MappingGroupIds[target], profile.MappingGroupIds[index]);
        RefreshAssignedGroups();
        ProfileEdited("Reordered profile mapping groups.");
    }

    internal void RemoveAssignedGroup(AssignedGroupRowViewModel row)
    {
        var profile = _profileProvider();
        if (profile.MappingGroupIds.RemoveAll(groupId =>
            string.Equals(groupId, row.GroupId, StringComparison.OrdinalIgnoreCase)) > 0)
        {
            RefreshAssignedGroups();
            ProfileEdited($"Removed group '{row.GroupId}' from the active profile.");
        }
    }

    private void NewAnalogConfig()
    {
        var ids = new HashSet<string>(
            _host.AnalogConfigs.Select(config => config.Id).Concat(AnalogConfigs.Select(config => config.Id)),
            StringComparer.OrdinalIgnoreCase);
        var index = 1;
        string id;
        do
        {
            id = $"analog-config-{index++}";
        }
        while (ids.Contains(id));

        var name = string.IsNullOrWhiteSpace(_newAnalogConfigName) ? "New analogue config" : _newAnalogConfigName.Trim();
        var config = new AnalogConfigDefinition
        {
            Id = id,
            Name = name,
            Calibration = AnalogCalibrationCloning.Clone(_profileProvider().AnalogCalibration),
        };
        var row = new AnalogConfigRowViewModel(this, config, isSaved: false);
        AnalogConfigs.Add(row);
        SelectedAnalogConfig = row;
        NotifyDraftEdited();
        StatusMessage = $"Created draft analogue configuration '{name}' ({id}) from the active profile calibration.";
    }

    private void SaveSelectedAnalogConfig()
    {
        if (SelectedAnalogConfig is null)
        {
            return;
        }

        var draft = SelectedAnalogConfig;
        var calibration = draft.BuildCalibration();
        var validation = calibration.Validate();
        if (validation.Count > 0)
        {
            StatusMessage = $"Analogue configuration not saved: {string.Join("; ", validation)}";
            return;
        }

        var update = new AnalogConfigDefinition
        {
            Id = draft.Id,
            Name = draft.Name,
            Calibration = calibration,
        };
        try
        {
            _host.SaveAnalogConfig(update);
        }
        catch (InvalidOperationException exception)
        {
            StatusMessage = $"Analogue configuration not saved: {exception.Message}";
            return;
        }

        draft.Config.Calibration = calibration;
        draft.HasUnsavedChanges = false;
        RefreshAfterLibraryChange(SelectedGroup?.Id, selectGroup: false);
        StatusMessage = $"Saved analogue configuration '{draft.DisplayName}'.";
    }

    private void RemoveSelectedAnalogConfig()
    {
        if (SelectedAnalogConfig is null)
        {
            return;
        }

        var id = SelectedAnalogConfig.Id;
        var existed = _host.RemoveAnalogConfig(id);
        if (existed)
        {
            var profile = _profileProvider();
            if (string.Equals(profile.AnalogConfigId, id, StringComparison.OrdinalIgnoreCase))
            {
                profile.AnalogConfigId = null;
                ProfileEdited($"Cleared removed analogue configuration '{id}' from the active profile.");
            }
        }

        RefreshAfterLibraryChange(SelectedGroup?.Id, selectGroup: false);
        StatusMessage = existed
            ? $"Removed analogue configuration '{id}'."
            : $"Discarded unsaved analogue configuration draft '{id}'.";
    }

    private void CaptureSelectedAnalogConfig()
    {
        if (SelectedAnalogConfig is null)
        {
            return;
        }

        var calibration = AnalogCalibrationCloning.Clone(_profileProvider().AnalogCalibration);
        SelectedAnalogConfig.Config.Calibration = calibration;
        var replacement = new AnalogConfigRowViewModel(this, SelectedAnalogConfig.Config, isSaved: false);
        var index = AnalogConfigs.IndexOf(SelectedAnalogConfig);
        AnalogConfigs[index] = replacement;
        SelectedAnalogConfig = replacement;
        NotifyDraftEdited();
        StatusMessage = "Captured the active profile's inline calibration into the draft analogue configuration.";
    }

    private void RefreshAfterLibraryChange(string? selectGroupId, bool selectGroup)
    {
        RefreshFromHost(rebuildLibraries: true);
        SelectedGroup = selectGroupId is null
            ? null
            : Groups.FirstOrDefault(row => string.Equals(row.Id, selectGroupId, StringComparison.OrdinalIgnoreCase));
        if (!selectGroup)
        {
            SelectedGroup = Groups.FirstOrDefault(row =>
                string.Equals(row.Id, selectGroupId, StringComparison.OrdinalIgnoreCase));
        }
    }

    private void ExportComposition()
    {
        var path = CompositionFilePath?.Trim();
        if (string.IsNullOrEmpty(path))
        {
            StatusMessage = "Export failed: enter a file path first.";
            return;
        }

        try
        {
            EnsureSupportedExtension(path);
            _host.ExportMappingCompositionFile(path);
            StatusMessage = $"Exported mapping composition to {path}.";
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or InvalidOperationException or ArgumentException)
        {
            StatusMessage = $"Export failed: {exception.Message}";
        }
    }

    private void ImportComposition()
    {
        var path = CompositionFilePath?.Trim();
        if (string.IsNullOrEmpty(path))
        {
            StatusMessage = "Import failed: enter a file path first.";
            return;
        }

        try
        {
            var result = _host.ImportMappingCompositionFile(path);
            _profileSaved();
            RefreshFromHost(rebuildLibraries: true);
            StatusMessage = $"Imported {result.Profiles.Count} profiles, {result.MappingGroups.Count} groups and {result.AnalogConfigs.Count} analogue configs from {Path.GetFileName(path)}.";
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or InvalidOperationException or InvalidDataException or ArgumentException)
        {
            StatusMessage = $"Import failed: {exception.Message}";
        }
    }

    private void CompareComposition()
    {
        var path = CompositionFilePath?.Trim();
        if (string.IsNullOrEmpty(path))
        {
            StatusMessage = "Compare failed: enter a file path first.";
            return;
        }

        try
        {
            var comparison = _host.CompareMappingCompositionFile(path);
            StatusMessage = comparison.HasDifferences
                ? $"Comparison found {comparison.Differences.Count} differences: {comparison.Differences[0]}"
                : "Composition matches the current file with no differences.";
            if (comparison.HasDifferences)
            {
                PreviewDiagnostics.Clear();
                foreach (var difference in comparison.Differences)
                {
                    PreviewDiagnostics.Add($"Compare: {difference}");
                }

                OnPropertyChanged(nameof(HasPreviewDiagnostics));
            }
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or InvalidOperationException or InvalidDataException or ArgumentException)
        {
            StatusMessage = $"Compare failed: {exception.Message}";
        }
    }

    private void BackupMappingProfiles()
    {
        try
        {
            var created = _host.BackupMappingProfiles();
            StatusMessage = created
                ? $"Backed up mapping profiles to {MappingProfileStore.GetBackupPath(_host.MappingProfileStore.FilePath)}."
                : "Backup not written because the mapping profiles file does not exist or could not be copied.";
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or InvalidOperationException)
        {
            StatusMessage = $"Backup failed: {exception.Message}";
        }
    }

    private static void EnsureSupportedExtension(string path)
    {
        var extension = Path.GetExtension(path);
        if (!string.Equals(extension, ".json", StringComparison.OrdinalIgnoreCase))
        {
            throw new InvalidOperationException("Use a .json file extension for composition export.");
        }
    }

    private void RefreshPreview(bool rebuildLibraries = false)
    {
        if (rebuildLibraries)
        {
            RefreshAfterLibraryChange(SelectedGroup?.Id, selectGroup: true);
            return;
        }

        RefreshPreview();
    }

    private void RefreshPreview()
    {
        var profile = _profileProvider();
        var resolution = _host.PreviewMappingComposition(profile);
        _previewSummary =
            $"{resolution.ResolvedProfile.Mappings.Count} resolved mappings from {resolution.InheritanceChain.Count} profile layer(s), {resolution.AppliedGroupIds.Count} group(s)"
            + (resolution.HasErrors ? " · composition has errors, runtime falls back to authored profile" : string.Empty);
        _resolvedChainText = resolution.InheritanceChain.Count == 0
            ? "(none)"
            : string.Join(" -> ", resolution.InheritanceChain);
        _resolvedAnalogText = resolution.AppliedAnalogConfigId is { } configId
            ? $"Reusable config '{configId}'"
            : "Inline profile calibration";
        _hasPreviewErrors = resolution.HasErrors;
        _hasPreviewWarnings = resolution.HasWarnings;

        PreviewDiagnostics.Clear();
        foreach (var error in resolution.Errors)
        {
            PreviewDiagnostics.Add($"Error: {error}");
        }

        foreach (var warning in resolution.Warnings)
        {
            PreviewDiagnostics.Add($"Warning: {warning}");
        }

        PreviewMappings.Clear();
        foreach (var mapping in resolution.ResolvedProfile.Mappings)
        {
            PreviewMappings.Add($"{SourceLabel(mapping)} -> {TargetLabel(mapping)} ({mapping.MappingId})");
        }

        PreviewSummary = _previewSummary;
        ResolvedChainText = _resolvedChainText;
        ResolvedAnalogText = _resolvedAnalogText;
        HasPreviewErrors = _hasPreviewErrors;
        HasPreviewWarnings = _hasPreviewWarnings;
        OnPropertyChanged(nameof(HasPreviewDiagnostics));
        OnPropertyChanged(nameof(AssignedGroupsSummary));
    }

    internal void NotifyDraftEdited()
    {
        ProfileEdited("Composition draft changed.");
    }

    private void ProfileEdited(string message)
    {
        RefreshPreview();
        _profileEdited(message);
    }

    internal string SourceLabel(InputMapping mapping) =>
        mapping.SourceInputId.SemanticId ?? $"{mapping.SourceInputId.DeviceId}:{mapping.SourceInputId.InputKind}:{mapping.SourceInputId.NativeCode}";

    internal string TargetLabel(InputMapping mapping) =>
        mapping.TargetAction.SemanticId ?? mapping.TargetAction.Label ?? mapping.TargetAction.ControlId.ToString(CultureInfo.InvariantCulture);
}
