namespace Bread.Desktop.ViewModels;

using System.Collections.ObjectModel;
using Bread.Application;
using Bread.Core.Common;
using Bread.Core.Domain;
using Bread.Core.Preset;
using Bread.Desktop.Commands;

/// <summary>
/// One row in the presets list; wraps the model so name edits and summaries update live.
/// </summary>
public sealed class PresetItemViewModel : ObservableObject
{
    private readonly PresetsViewModel _owner;

    public PresetItemViewModel(PresetsViewModel owner, Preset model)
    {
        _owner = owner ?? throw new ArgumentNullException(nameof(owner));
        Model = model ?? throw new ArgumentNullException(nameof(model));
    }

    public Preset Model { get; }

    public bool IsProtected => _owner.IsProtected(Model);

    public string BadgeText => IsProtected ? "Built-in" : "Custom";

    public string DisplayName => string.IsNullOrWhiteSpace(Model.Name) ? "(unnamed preset)" : Model.Name;

    public string Name
    {
        get => Model.Name;
        set
        {
            if (IsProtected)
            {
                // Built-in presets are read-only; bounce the editor back to the stored name.
                OnPropertyChanged();
                return;
            }

            var next = (value ?? string.Empty).Trim();
            if (next.Length == 0)
            {
                OnPropertyChanged();
                _owner.Report("A preset name cannot be blank.", true);
                return;
            }

            if (!string.Equals(Model.Name, next, StringComparison.Ordinal))
            {
                if (_owner.IsNameTaken(next, Model))
                {
                    OnPropertyChanged();
                    _owner.Report($"Another preset is already named '{next}'.", true);
                    return;
                }

                Model.Name = next;
                _owner.NotifyPresetsChanged();
            }

            OnPropertyChanged();
            OnPropertyChanged(nameof(DisplayName));
            OnPropertyChanged(nameof(Summary));
        }
    }

    public string Summary => PresetFormatting.Summary(Model);

    public string DetailSummary => PresetFormatting.DetailSummary(Model);

    public void Refresh()
    {
        OnPropertyChanged(nameof(Name));
        OnPropertyChanged(nameof(DisplayName));
        OnPropertyChanged(nameof(IsProtected));
        OnPropertyChanged(nameof(BadgeText));
        OnPropertyChanged(nameof(Summary));
        OnPropertyChanged(nameof(DetailSummary));
    }
}

/// <summary>
/// One editable button entry of the selected preset.
/// </summary>
public sealed class PresetButtonBindingViewModel
{
    public PresetButtonBindingViewModel(PresetButton model)
    {
        Model = model ?? throw new ArgumentNullException(nameof(model));
    }

    public PresetButton Model { get; }

    public string ButtonName => PresetFormatting.FormatButton(Model.Button);

    public string KeyName => PresetFormatting.FormatKey(Model.Key);

    public string Description => $"{ButtonName}  \u2190  {KeyName}  ({Model.Key})";
}

/// <summary>
/// One read-only mapping in a category that is preserved from the preset file.
/// </summary>
public sealed record PresetOtherBindingViewModel(string Category, string Description);

/// <summary>
/// View model for the Presets tab: browsing, renaming, duplicating, deleting and
/// editing button bindings (plus SOCD mode and persistence) of the loaded presets.
/// </summary>
public sealed class PresetsViewModel : ObservableObject
{
    private readonly BreadHost _host;
    private readonly StatusReporter _setStatus;
    private PresetItemViewModel? _selectedItem;
    private string _newPresetName = string.Empty;
    private XboxButton _newButton = XboxButton.A;
    private InputKey _newKey = InputKey.Space;

    public PresetsViewModel(BreadHost host, StatusReporter setStatus)
    {
        _host = host ?? throw new ArgumentNullException(nameof(host));
        _setStatus = setStatus ?? throw new ArgumentNullException(nameof(setStatus));

        AddPresetCommand = new RelayCommand(AddPreset, () => !string.IsNullOrWhiteSpace(NewPresetName));
        DuplicatePresetCommand = new RelayCommand(DuplicatePreset, () => SelectedPresetItem is not null);
        DeletePresetCommand = new RelayCommand(DeletePreset, () => CanEditSelectedPreset);
        AddButtonBindingCommand = new RelayCommand(AddButtonBinding, () => CanAddButtonBinding);
        RemoveButtonBindingCommand = new RelayCommand<PresetButtonBindingViewModel>(
            RemoveButtonBinding,
            binding => binding is not null && CanEditSelectedPreset);
        SavePresetsCommand = new RelayCommand(SavePresets);
        ReloadPresetsCommand = new RelayCommand(ReloadPresets);

        RefreshFromHost();
    }

    /// <summary>
    /// Raised after a preset is created, renamed, duplicated, deleted or reloaded so the
    /// rest of the window can refresh preset option lists without a host round-trip.
    /// </summary>
    public event EventHandler? PresetsChanged;

    public ObservableCollection<PresetItemViewModel> PresetItems { get; } = new();

    public ObservableCollection<PresetButtonBindingViewModel> ButtonBindings { get; } = new();

    public ObservableCollection<PresetOtherBindingViewModel> OtherBindings { get; } = new();

    public IReadOnlyList<SocdMode> SocdModes { get; } = Enum.GetValues<SocdMode>();

    public IReadOnlyList<XboxButton> XboxButtons { get; } = Enum.GetValues<XboxButton>();

    public IReadOnlyList<InputKey> InputKeys { get; } = Enum.GetValues<InputKey>();

    public string PresetsFilePath => _host.PresetManager.PresetsFilePath;

    public RelayCommand AddPresetCommand { get; }

    public RelayCommand DuplicatePresetCommand { get; }

    public RelayCommand DeletePresetCommand { get; }

    public RelayCommand AddButtonBindingCommand { get; }

    public RelayCommand<PresetButtonBindingViewModel> RemoveButtonBindingCommand { get; }

    public RelayCommand SavePresetsCommand { get; }

    public RelayCommand ReloadPresetsCommand { get; }

    public PresetItemViewModel? SelectedPresetItem
    {
        get => _selectedItem;
        set
        {
            if (!SetProperty(ref _selectedItem, value))
            {
                return;
            }

            OnPropertyChanged(nameof(SelectedPreset));
            OnPropertyChanged(nameof(HasSelectedPreset));
            OnPropertyChanged(nameof(CanEditSelectedPreset));
            OnPropertyChanged(nameof(SelectedPresetSocd));
            RefreshDetails();
            RaiseCommandStates();
        }
    }

    public Preset? SelectedPreset => _selectedItem?.Model;

    public bool HasSelectedPreset => _selectedItem is not null;

    public bool CanEditSelectedPreset => _selectedItem is not null && !_selectedItem.IsProtected;

    public bool CanAddButtonBinding => CanEditSelectedPreset && NewKey != InputKey.None;

    public SocdMode SelectedPresetSocd
    {
        get => _selectedItem?.Model.SocdMode ?? SocdMode.None;
        set
        {
            if (_selectedItem is null || _selectedItem.IsProtected)
            {
                OnPropertyChanged();
                return;
            }

            if (_selectedItem.Model.SocdMode == value)
            {
                return;
            }

            _selectedItem.Model.SocdMode = value;
            OnPropertyChanged();
            _selectedItem.Refresh();
        }
    }

    public string NewPresetName
    {
        get => _newPresetName;
        set
        {
            if (SetProperty(ref _newPresetName, value ?? string.Empty))
            {
                AddPresetCommand.RaiseCanExecuteChanged();
            }
        }
    }

    public XboxButton NewButton
    {
        get => _newButton;
        set
        {
            if (SetProperty(ref _newButton, value))
            {
                AddButtonBindingCommand.RaiseCanExecuteChanged();
            }
        }
    }

    public InputKey NewKey
    {
        get => _newKey;
        set
        {
            if (SetProperty(ref _newKey, value))
            {
                OnPropertyChanged(nameof(CanAddButtonBinding));
                AddButtonBindingCommand.RaiseCanExecuteChanged();
            }
        }
    }

    public bool HasOtherBindings => OtherBindings.Count > 0;

    internal bool IsProtected(Preset preset) => _host.PresetManager.IsProtectedPreset(preset.Name);

    internal bool IsNameTaken(string name, Preset except) =>
        _host.Presets.Any(other => !ReferenceEquals(other, except)
            && string.Equals(other.Name, name, StringComparison.OrdinalIgnoreCase));

    internal void Report(string message, bool isError) => _setStatus(message, isError);

    internal void NotifyPresetsChanged() => PresetsChanged?.Invoke(this, EventArgs.Empty);

    /// <summary>
    /// Rebuilds the list from the host's presets and selects <paramref name="select"/> when
    /// supplied, otherwise the previously selected preset when it still exists.
    /// </summary>
    public void RefreshFromHost(Preset? select = null)
    {
        var previousModel = select ?? _selectedItem?.Model;
        var previousName = previousModel?.Name ?? _selectedItem?.Name;

        PresetItems.Clear();
        foreach (var preset in _host.Presets)
        {
            PresetItems.Add(new PresetItemViewModel(this, preset));
        }

        var next = select is not null
            ? PresetItems.FirstOrDefault(item => ReferenceEquals(item.Model, select))
            : null;
        next ??= previousModel is not null
            ? PresetItems.FirstOrDefault(item => ReferenceEquals(item.Model, previousModel))
            : null;
        next ??= previousName is not null
            ? PresetItems.FirstOrDefault(item => string.Equals(item.Model.Name, previousName, StringComparison.OrdinalIgnoreCase))
            : null;

        SelectedPresetItem = next ?? PresetItems.FirstOrDefault();
    }

    private void RefreshDetails()
    {
        ButtonBindings.Clear();
        OtherBindings.Clear();

        if (SelectedPreset is { } preset)
        {
            foreach (var button in preset.Buttons)
            {
                ButtonBindings.Add(new PresetButtonBindingViewModel(button));
            }

            foreach (var trigger in preset.Triggers)
            {
                OtherBindings.Add(new PresetOtherBindingViewModel(
                    "Trigger",
                    $"{PresetFormatting.FormatTrigger(trigger.Trigger)}  \u2190  {PresetFormatting.FormatKey(trigger.Key)}"));
            }

            foreach (var axis in preset.Axes)
            {
                OtherBindings.Add(new PresetOtherBindingViewModel(
                    "Axis",
                    $"{PresetFormatting.FormatAxis(axis.Axis, axis.Value)}  \u2190  {PresetFormatting.FormatKey(axis.Key)}"));
            }

            foreach (var dpad in preset.Dpads)
            {
                OtherBindings.Add(new PresetOtherBindingViewModel(
                    "D-pad",
                    $"{PresetFormatting.FormatDpad(dpad.Direction)}  \u2190  {PresetFormatting.FormatKey(dpad.Key)}"));
            }

            foreach (var custom in preset.CustomFunctions)
            {
                OtherBindings.Add(new PresetOtherBindingViewModel(
                    "Custom",
                    $"{PresetFormatting.FormatCustom(custom.Function)}  \u2190  {PresetFormatting.FormatKey(custom.Key)}"));
            }

            foreach (var chord in preset.Chords)
            {
                var keys = chord.GetKeys().Select(PresetFormatting.FormatKey).ToArray();
                var chordKeys = keys.Length > 0 ? string.Join(" + ", keys) : chord.Keys;
                OtherBindings.Add(new PresetOtherBindingViewModel(
                    "Chord",
                    $"{PresetFormatting.FormatButton(chord.Button)}  \u2190  {chordKeys}"));
            }

            foreach (var toggle in preset.Toggles)
            {
                OtherBindings.Add(new PresetOtherBindingViewModel(
                    "Toggle",
                    $"{PresetFormatting.FormatButton(toggle.Button)}  on  {PresetFormatting.FormatKey(toggle.Key)}"));
            }

            foreach (var macro in preset.Macros)
            {
                var steps = string.Join(", ", macro.Steps.Take(4).Select(step =>
                    $"{PresetFormatting.FormatCustom((uint)step.Function)} {step.HoldMilliseconds}ms"));
                if (macro.Steps.Count > 4)
                {
                    steps += ", \u2026";
                }

                var toggle = macro.IsToggle ? " (toggle)" : string.Empty;
                OtherBindings.Add(new PresetOtherBindingViewModel(
                    "Macro",
                    $"{PresetFormatting.FormatKey(macro.Key)}  \u2192  {steps}{toggle}"));
            }
        }

        OnPropertyChanged(nameof(HasOtherBindings));
        OnPropertyChanged(nameof(SelectedPresetSocd));
        OnPropertyChanged(nameof(CanAddButtonBinding));
    }

    private void AddPreset()
    {
        var name = NewPresetName.Trim();
        if (name.Length == 0)
        {
            _setStatus("Enter a name for the new preset.", true);
            return;
        }

        if (_host.PresetManager.FindPreset(name) is not null)
        {
            _setStatus($"A preset named '{name}' already exists.", true);
            return;
        }

        try
        {
            var preset = new Preset { Name = name, SocdMode = SocdMode.None };
            _host.PresetManager.AddPreset(preset);
            NewPresetName = string.Empty;
            RefreshFromHost(preset);
            NotifyPresetsChanged();
            _setStatus($"Preset '{name}' created. Add button bindings and save the presets file.");
        }
        catch (Exception exception)
        {
            _setStatus($"Creating the preset failed: {exception.Message}", true);
        }
    }

    private void DuplicatePreset()
    {
        if (SelectedPresetItem is not { } item)
        {
            return;
        }

        try
        {
            var source = item.Model;
            var copy = PresetJsonSerializer.FromJson(PresetJsonSerializer.ToJson(source));
            var baseName = string.IsNullOrWhiteSpace(source.Name) ? "preset" : source.Name;
            copy.Name = MakeUniqueName($"{baseName} copy");
            copy.SocdMode = source.SocdMode;
            _host.PresetManager.AddPreset(copy);
            RefreshFromHost(copy);
            NotifyPresetsChanged();
            _setStatus($"Preset '{source.Name}' duplicated as '{copy.Name}'.");
        }
        catch (Exception exception)
        {
            _setStatus($"Duplicating the preset failed: {exception.Message}", true);
        }
    }

    private void DeletePreset()
    {
        if (SelectedPresetItem is not { } item)
        {
            return;
        }

        try
        {
            if (!_host.PresetManager.DeletePreset(item.Model))
            {
                _setStatus("Built-in presets cannot be deleted.", true);
                return;
            }

            RefreshFromHost();
            NotifyPresetsChanged();
            _setStatus($"Preset '{item.Model.Name}' deleted. Save presets to persist the change.");
        }
        catch (Exception exception)
        {
            _setStatus($"Deleting the preset failed: {exception.Message}", true);
        }
    }

    private void AddButtonBinding()
    {
        if (SelectedPresetItem is not { } item || !CanAddButtonBinding)
        {
            return;
        }

        try
        {
            var binding = new PresetButton((uint)NewButton, NewKey);
            item.Model.Buttons.Add(binding);
            item.Refresh();
            RefreshDetails();
            _setStatus($"Bound {PresetFormatting.FormatButton(binding.Button)} to {PresetFormatting.FormatKey(binding.Key)} in '{item.Model.Name}'.");
        }
        catch (Exception exception)
        {
            _setStatus($"Adding the button binding failed: {exception.Message}", true);
        }
    }

    private void RemoveButtonBinding(PresetButtonBindingViewModel? binding)
    {
        if (binding is null || SelectedPresetItem is not { } item || !CanEditSelectedPreset)
        {
            return;
        }

        try
        {
            if (item.Model.Buttons.Remove(binding.Model))
            {
                item.Refresh();
                RefreshDetails();
                _setStatus($"Removed {binding.Description} from '{item.Model.Name}'.");
            }
        }
        catch (Exception exception)
        {
            _setStatus($"Removing the button binding failed: {exception.Message}", true);
        }
    }

    private void SavePresets()
    {
        try
        {
            _host.SavePresets();
            _setStatus($"Presets saved to {PresetsFilePath}.");
        }
        catch (Exception exception)
        {
            _setStatus($"Saving presets failed: {exception.Message}", true);
        }
    }

    private void ReloadPresets()
    {
        try
        {
            if (_host.ReloadPresets())
            {
                RefreshFromHost();
                NotifyPresetsChanged();
                _setStatus($"Presets reloaded from {PresetsFilePath}.");
            }
            else
            {
                RefreshFromHost();
                NotifyPresetsChanged();
                _setStatus(
                    _host.LastPresetError ?? "The presets file could not be read; built-in presets were restored.",
                    true);
            }
        }
        catch (Exception exception)
        {
            _setStatus($"Reloading presets failed: {exception.Message}", true);
        }
    }

    private string MakeUniqueName(string baseName)
    {
        var candidate = baseName;
        for (var suffix = 2; _host.PresetManager.FindPreset(candidate) is not null; suffix++)
        {
            candidate = $"{baseName} {suffix}";
        }

        return candidate;
    }

    private void RaiseCommandStates()
    {
        DuplicatePresetCommand.RaiseCanExecuteChanged();
        DeletePresetCommand.RaiseCanExecuteChanged();
        AddButtonBindingCommand.RaiseCanExecuteChanged();
        RemoveButtonBindingCommand.RaiseCanExecuteChanged();
    }
}
