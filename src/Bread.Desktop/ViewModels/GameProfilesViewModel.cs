namespace Bread.Desktop.ViewModels;

using System.Collections.ObjectModel;
using Bread.Application;
using Bread.Core.Common;
using Bread.Core.Profiles;
using Bread.Desktop.Commands;

/// <summary>
/// Editable wrapper around a <see cref="GameProfile"/>. Property changes are written
/// straight into the model so applying or saving uses the latest values.
/// </summary>
public sealed class GameProfileViewModel : ObservableObject
{
    private readonly GameProfilesViewModel _owner;
    private readonly GameProfile _model;

    public GameProfileViewModel(GameProfilesViewModel owner, GameProfile model)
    {
        _owner = owner ?? throw new ArgumentNullException(nameof(owner));
        _model = model ?? throw new ArgumentNullException(nameof(model));
    }

    public GameProfile Model => _model;

    public string DisplayName => string.IsNullOrWhiteSpace(_model.Name) ? "(unnamed profile)" : _model.Name.Trim();

    public string Name
    {
        get => _model.Name;
        set
        {
            var next = value ?? string.Empty;
            if (string.Equals(_model.Name, next, StringComparison.Ordinal))
            {
                return;
            }

            _model.Name = next;
            OnPropertyChanged();
            OnPropertyChanged(nameof(DisplayName));
            _owner.RefreshDiagnostics();
        }
    }

    public int Priority
    {
        get => _model.Priority;
        set
        {
            if (_model.Priority == value)
            {
                return;
            }

            _model.Priority = value;
            OnPropertyChanged();
            OnPropertyChanged(nameof(PrioritySummary));
            _owner.RefreshDiagnostics();
        }
    }

    public string PrioritySummary => $"Priority {_model.Priority}";

    public string ProcessesText
    {
        get => string.Join(Environment.NewLine, _model.Processes);
        set
        {
            _model.Processes = ParseEntries(value, GameProfile.NormalizeProcessName);
            OnPropertyChanged(nameof(ProcessesSummary));
            _owner.RefreshDiagnostics();
        }
    }

    public string ProcessesSummary => _model.Processes.Count == 0
        ? "No processes configured"
        : string.Join(", ", _model.Processes);

    public string ExecutablesText
    {
        get => string.Join(Environment.NewLine, _model.Executables);
        set
        {
            _model.Executables = ParseEntries(value, GameProfile.NormalizeExecutable);
            OnPropertyChanged(nameof(ExecutablesSummary));
            _owner.RefreshDiagnostics();
        }
    }

    public string ExecutablesSummary => _model.Executables.Count == 0
        ? "No executable paths configured"
        : string.Join(", ", _model.Executables);

    public string LaunchersText
    {
        get => string.Join(Environment.NewLine, _model.Launchers);
        set
        {
            _model.Launchers = ParseEntries(value, GameProfile.NormalizeExecutable);
            OnPropertyChanged(nameof(LaunchersSummary));
            _owner.RefreshDiagnostics();
        }
    }

    public string LaunchersSummary => _model.Launchers.Count == 0
        ? "No launchers configured"
        : string.Join(", ", _model.Launchers);

    public string SlotsText
    {
        get => string.Join(", ", _model.SlotNumbers);
        set
        {
            var slots = new List<uint>();
            if (!string.IsNullOrWhiteSpace(value))
            {
                foreach (var token in value.Split(new[] { ',', ';', ' ', '\r', '\n', '\t' }, StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
                {
                    if (uint.TryParse(token, System.Globalization.NumberStyles.Integer, System.Globalization.CultureInfo.InvariantCulture, out var slot)
                        && !slots.Contains(slot))
                    {
                        slots.Add(slot);
                    }
                }
            }

            if (_model.SlotNumbers.SequenceEqual(slots))
            {
                return;
            }

            _model.SlotNumbers = slots;
            OnPropertyChanged();
            OnPropertyChanged(nameof(SlotsSummary));
            _owner.RefreshDiagnostics();
        }
    }

    public string SlotsSummary => _model.SlotNumbers.Count == 0
        ? "All slots"
        : $"Slots: {string.Join(", ", _model.SlotNumbers)}";

    public string SelectedPresetName
    {
        get => string.IsNullOrWhiteSpace(_model.PresetName)
            ? GameProfilesViewModel.NoPresetOption
            : _model.PresetName!;
        set
        {
            // ComboBox pushes null while its ItemsSource is rebuilt; never wipe the model for that.
            if (value is null)
            {
                return;
            }

            var next = string.IsNullOrWhiteSpace(value) || value == GameProfilesViewModel.NoPresetOption
                ? null
                : value.Trim();
            if (string.Equals(_model.PresetName, next, StringComparison.Ordinal))
            {
                return;
            }

            _model.PresetName = next;
            OnPropertyChanged();
            OnPropertyChanged(nameof(PresetSummary));
            _owner.RefreshDiagnostics();
        }
    }

    public string PresetFile
    {
        get => _model.PresetFile ?? string.Empty;
        set
        {
            var next = string.IsNullOrWhiteSpace(value) ? null : value.Trim();
            if (string.Equals(_model.PresetFile, next, StringComparison.Ordinal))
            {
                return;
            }

            _model.PresetFile = next;
            OnPropertyChanged();
            OnPropertyChanged(nameof(PresetSummary));
            _owner.RefreshDiagnostics();
        }
    }

    public bool Enabled
    {
        get => _model.Enabled;
        set
        {
            if (_model.Enabled == value)
            {
                return;
            }

            _model.Enabled = value;
            OnPropertyChanged();
            OnPropertyChanged(nameof(PresetSummary));
            _owner.RefreshDiagnostics();
        }
    }

    public bool IsActive => _owner.IsActive(_model);

    public string PresetSummary
    {
        get
        {
            if (!string.IsNullOrWhiteSpace(_model.PresetFile))
            {
                return $"Preset file: {_model.PresetFile}";
            }

            return string.IsNullOrWhiteSpace(_model.PresetName)
                ? "Uses the current slot preset"
                : $"Preset: {_model.PresetName}";
        }
    }

    public void RefreshActiveState() => OnPropertyChanged(nameof(IsActive));

    public void RefreshPresetOptions()
    {
        OnPropertyChanged(nameof(SelectedPresetName));
        OnPropertyChanged(nameof(PresetSummary));
    }

    /// <summary>Pushes pending text edits (Name, processes) and notifies summary bindings.</summary>
    public void RefreshSummary()
    {
        OnPropertyChanged(nameof(DisplayName));
        OnPropertyChanged(nameof(ProcessesSummary));
        OnPropertyChanged(nameof(ExecutablesSummary));
        OnPropertyChanged(nameof(LaunchersSummary));
        OnPropertyChanged(nameof(SlotsSummary));
        OnPropertyChanged(nameof(PrioritySummary));
        OnPropertyChanged(nameof(PresetSummary));
    }

    private static List<string> ParseEntries(string? text, Func<string, string> normalize)
    {
        var result = new List<string>();
        if (string.IsNullOrWhiteSpace(text))
        {
            return result;
        }

        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var token in text.Split(new[] { '\r', '\n', ',', ';' }, StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            if (token.Length == 0)
            {
                continue;
            }

            var key = normalize(token);
            if (key.Length > 0 && seen.Add(key))
            {
                result.Add(token);
            }
        }

        return result;
    }
}

/// <summary>
/// View model for the Game Profiles tab. Profiles are edited in place and applied to the
/// running host; the host watches running processes and switches automatically.
/// </summary>
public sealed class GameProfilesViewModel : ObservableObject
{
    public const string NoPresetOption = "(none - keep slot preset)";

    private readonly BreadHost _host;
    private readonly StatusReporter _setStatus;
    private GameProfileViewModel? _selectedProfile;

    public GameProfilesViewModel(BreadHost host, StatusReporter setStatus)
    {
        _host = host ?? throw new ArgumentNullException(nameof(host));
        _setStatus = setStatus ?? throw new ArgumentNullException(nameof(setStatus));

        AddProfileCommand = new RelayCommand(AddProfile);
        RemoveProfileCommand = new RelayCommand(RemoveProfile, () => SelectedProfile is not null);
        ApplyProfileCommand = new RelayCommand(ApplyProfile, () => SelectedProfile is not null);
        DeactivateProfileCommand = new RelayCommand(DeactivateProfile, () => _host.ActiveGameProfile is not null);
        ReloadProfilesCommand = new RelayCommand(ReloadProfiles);
        SaveProfilesCommand = new RelayCommand(SaveProfiles);

        RefreshFromHost();
    }

    public ObservableCollection<GameProfileViewModel> Profiles { get; } = new();

    public ObservableCollection<string> PresetNameOptions { get; } = new();

    public ObservableCollection<string> ValidationErrors { get; } = new();

    public ObservableCollection<string> ValidationWarnings { get; } = new();

    public bool HasValidationErrors => ValidationErrors.Count > 0;

    public bool HasValidationWarnings => ValidationWarnings.Count > 0;

    public string ValidationSummary => ValidationErrors.Count == 0 && ValidationWarnings.Count == 0
        ? "Profiles are valid."
        : $"{ValidationErrors.Count} error(s), {ValidationWarnings.Count} warning(s).";

    public RelayCommand AddProfileCommand { get; }

    public RelayCommand RemoveProfileCommand { get; }

    public RelayCommand ApplyProfileCommand { get; }

    public RelayCommand DeactivateProfileCommand { get; }

    public RelayCommand ReloadProfilesCommand { get; }

    public RelayCommand SaveProfilesCommand { get; }

    public string ProfilesFilePath => _host.Options.GameProfilesFilePath;

    public GameProfileViewModel? SelectedProfile
    {
        get => _selectedProfile;
        set
        {
            if (SetProperty(ref _selectedProfile, value))
            {
                OnPropertyChanged(nameof(HasSelectedProfile));
                OnPropertyChanged(nameof(SelectedProfileActiveHint));
                RaiseCommandStates();
            }
        }
    }

    public bool HasSelectedProfile => _selectedProfile is not null;

    public string SelectedProfileActiveHint => _selectedProfile?.IsActive == true
        ? "This profile is currently active."
        : string.Empty;

    public string ActiveProfileText => _host.ActiveGameProfile?.Name is { Length: > 0 } name ? name : "None";

    public bool HasActiveProfile => _host.ActiveGameProfile is not null;

    public string ProfileErrorText => _host.LastProfileError ?? string.Empty;

    public bool HasProfileError => !string.IsNullOrWhiteSpace(ProfileErrorText);

    public bool IsActive(GameProfile profile) => ReferenceEquals(_host.ActiveGameProfile, profile);

    /// <summary>Reloads the wrapper list from <see cref="BreadHost.GameProfiles"/>.</summary>
    public void RefreshFromHost(GameProfile? select = null)
    {
        var previousModel = select ?? _selectedProfile?.Model;
        var previousName = previousModel?.Name ?? _selectedProfile?.Name;

        Profiles.Clear();
        foreach (var profile in _host.GameProfiles.Profiles)
        {
            Profiles.Add(new GameProfileViewModel(this, profile));
        }

        var next = select is not null
            ? Profiles.FirstOrDefault(item => ReferenceEquals(item.Model, select))
            : null;
        next ??= previousModel is not null
            ? Profiles.FirstOrDefault(item => ReferenceEquals(item.Model, previousModel))
            : null;
        next ??= previousName is not null
            ? Profiles.FirstOrDefault(item => string.Equals(item.Model.Name, previousName, StringComparison.OrdinalIgnoreCase))
            : null;

        SelectedProfile = next ?? Profiles.FirstOrDefault();
        RefreshPresetOptions();
        RefreshActiveState();
        RefreshDiagnostics();
    }

    /// <summary>Recomputes validation diagnostics for the current profile list.</summary>
    public void RefreshDiagnostics()
    {
        var result = GameProfileValidator.Validate(_host.GameProfiles.Profiles);
        Sync(ValidationErrors, result.Errors);
        Sync(ValidationWarnings, result.Warnings);
        OnPropertyChanged(nameof(HasValidationErrors));
        OnPropertyChanged(nameof(HasValidationWarnings));
        OnPropertyChanged(nameof(ValidationSummary));
    }

    private static void Sync(ObservableCollection<string> target, IReadOnlyList<string> items)
    {
        if (target.SequenceEqual(items, StringComparer.Ordinal))
        {
            return;
        }

        target.Clear();
        foreach (var item in items)
        {
            target.Add(item);
        }
    }

    /// <summary>Rebuilds the preset name choice list without touching the selected wrapper.</summary>
    public void RefreshPresetOptions()
    {
        var options = new List<string> { NoPresetOption };
        foreach (var preset in _host.PresetManager.Presets)
        {
            if (!string.IsNullOrWhiteSpace(preset.Name) && !options.Contains(preset.Name, StringComparer.OrdinalIgnoreCase))
            {
                options.Add(preset.Name);
            }
        }

        foreach (var profile in _host.GameProfiles.Profiles)
        {
            if (!string.IsNullOrWhiteSpace(profile.PresetName) && !options.Contains(profile.PresetName, StringComparer.OrdinalIgnoreCase))
            {
                options.Add(profile.PresetName);
            }
        }

        if (options.SequenceEqual(PresetNameOptions, StringComparer.Ordinal))
        {
            return;
        }

        PresetNameOptions.Clear();
        foreach (var option in options)
        {
            PresetNameOptions.Add(option);
        }

        foreach (var profile in Profiles)
        {
            profile.RefreshPresetOptions();
        }
    }

    /// <summary>Refreshes active badges, error text and command states from the host.</summary>
    public void RefreshActiveState()
    {
        foreach (var profile in Profiles)
        {
            profile.RefreshActiveState();
            profile.RefreshSummary();
        }

        OnPropertyChanged(nameof(ActiveProfileText));
        OnPropertyChanged(nameof(HasActiveProfile));
        OnPropertyChanged(nameof(ProfileErrorText));
        OnPropertyChanged(nameof(HasProfileError));
        OnPropertyChanged(nameof(SelectedProfileActiveHint));
        RaiseCommandStates();
    }

    private void AddProfile()
    {
        try
        {
            var profile = new GameProfile
            {
                Name = MakeProfileName(),
                Enabled = true
            };
            _host.GameProfiles.Profiles.Add(profile);
            RefreshFromHost(profile);
            _setStatus($"Profile '{profile.Name}' added. Configure its processes and save the profiles file.");
        }
        catch (Exception exception)
        {
            _setStatus($"Adding the game profile failed: {exception.Message}", true);
        }
    }

    private void RemoveProfile()
    {
        if (SelectedProfile is not { } selected)
        {
            return;
        }

        try
        {
            var name = selected.DisplayName;
            if (!_host.GameProfiles.Profiles.Remove(selected.Model))
            {
                return;
            }

            RefreshFromHost();
            _host.RefreshActiveGameProfile();
            RefreshActiveState();
            RefreshDiagnostics();
            _setStatus($"Profile '{name}' removed. Save the profiles file to persist the change.");
        }
        catch (Exception exception)
        {
            _setStatus($"Removing the game profile failed: {exception.Message}", true);
        }
    }

    private void ApplyProfile()
    {
        if (SelectedProfile is not { } selected)
        {
            return;
        }

        try
        {
            _host.ApplyGameProfile(selected.Model);
            RefreshActiveState();
            if (_host.LastProfileError is { Length: > 0 } error)
            {
                _setStatus(error, true);
            }
            else
            {
                _setStatus($"Profile '{selected.DisplayName}' applied.");
            }
        }
        catch (Exception exception)
        {
            _setStatus($"Applying the profile failed: {exception.Message}", true);
        }
    }

    private void DeactivateProfile()
    {
        try
        {
            _host.ApplyGameProfile(null);
            RefreshActiveState();
            _setStatus("Active game profile cleared; slots use their own presets.");
        }
        catch (Exception exception)
        {
            _setStatus($"Clearing the active profile failed: {exception.Message}", true);
        }
    }

    private void ReloadProfiles()
    {
        try
        {
            _host.ReloadProfiles();
            RefreshFromHost();
            RefreshActiveState();
            if (_host.LastProfileError is { Length: > 0 } error)
            {
                _setStatus($"Reloading profiles failed: {error}", true);
            }
            else
            {
                _setStatus($"Game profiles reloaded from {ProfilesFilePath}.");
            }
        }
        catch (Exception exception)
        {
            _setStatus($"Reloading profiles failed: {exception.Message}", true);
        }
    }

    private void SaveProfiles()
    {
        try
        {
            // Make sure profiles typed in the editor are normalized before writing.
            foreach (var profile in Profiles)
            {
                profile.Name = profile.Name.Trim();
                profile.PresetFile = profile.PresetFile;
                var processes = profile.ProcessesText;
                if (!string.IsNullOrEmpty(processes))
                {
                    profile.ProcessesText = processes;
                }
            }

            RefreshDiagnostics();
            if (HasValidationErrors)
            {
                _setStatus(
                    $"Saving game profiles failed: {string.Join("; ", ValidationErrors)}",
                    true);
                return;
            }

            _host.SaveProfiles();
            RefreshActiveState();
            _setStatus($"Game profiles saved to {ProfilesFilePath}.");
        }
        catch (Exception exception)
        {
            _setStatus($"Saving game profiles failed: {exception.Message}", true);
        }
    }

    private string MakeProfileName()
    {
        const string baseName = "New profile";
        var candidate = baseName;
        for (var suffix = 2; _host.GameProfiles.Profiles.Any(p => string.Equals(p.Name, candidate, StringComparison.OrdinalIgnoreCase)); suffix++)
        {
            candidate = $"{baseName} {suffix}";
        }

        return candidate;
    }

    private void RaiseCommandStates()
    {
        RemoveProfileCommand.RaiseCanExecuteChanged();
        ApplyProfileCommand.RaiseCanExecuteChanged();
        DeactivateProfileCommand.RaiseCanExecuteChanged();
    }
}
