namespace Bread.Desktop.ViewModels;

using System.Collections.ObjectModel;
using Bread.Application;
using Bread.Application.Settings;
using Bread.Core.Common;
using Bread.Core.Domain;
using Bread.Core.Emulation;
using Bread.Core.Preset;
using Bread.Core.Settings;
using Bread.Desktop.Commands;
using Bread.Desktop.Services;
using Microsoft.Extensions.Logging;

/// <summary>Payload raised when the setup wizard finishes successfully.</summary>
public sealed class SetupCompletedEventArgs : EventArgs
{
    public SetupCompletedEventArgs(bool startEmulation, bool openControllerTesting)
    {
        StartEmulation = startEmulation;
        OpenControllerTesting = openControllerTesting;
    }

    /// <summary>True when the user asked to start emulation right after finishing setup.</summary>
    public bool StartEmulation { get; }

    /// <summary>True when the user asked to open Controller Testing after finishing setup.</summary>
    public bool OpenControllerTesting { get; }
}

/// <summary>One selectable preset row on the wizard's Preset step.</summary>
public sealed class SetupPresetItem
{
    public SetupPresetItem(Preset preset)
    {
        Preset = preset ?? throw new ArgumentNullException(nameof(preset));
        Name = preset.Name;
        Summary = PresetFormatting.Summary(preset);
    }

    public Preset Preset { get; }

    public string Name { get; }

    public string Summary { get; }

    public override string ToString() => Name;
}

/// <summary>
/// One controller slot row on the wizard's Devices step. Offers the slot's keyboard and
/// mouse pickers using the same option-building rules as the Controllers page slot cards.
/// </summary>
public sealed class SetupSlotViewModel : ObservableObject
{
    private readonly SetupViewModel _owner;
    private readonly IEmulationSlot _slot;

    public SetupSlotViewModel(SetupViewModel owner, IEmulationSlot slot)
    {
        _owner = owner ?? throw new ArgumentNullException(nameof(owner));
        _slot = slot ?? throw new ArgumentNullException(nameof(slot));
    }

    internal IEmulationSlot Slot => _slot;

    public uint SlotNumber => _slot.SlotNumber;

    public string SlotTitle => $"Slot #{_slot.SlotNumber}";

    public ObservableCollection<Keyboard> AvailableKeyboards { get; } = new();

    public ObservableCollection<Mouse> AvailableMice { get; } = new();

    public Keyboard SelectedKeyboard
    {
        get => _slot.Keyboard;
        set
        {
            // ComboBox writes null while its ItemsSource is rebuilt; never unset a device.
            if (value is null || ReferenceEquals(_slot.Keyboard, value))
            {
                return;
            }

            _owner.ApplySlotDevices(this, value, _slot.Mouse);
        }
    }

    public Mouse SelectedMouse
    {
        get => _slot.Mouse;
        set
        {
            if (value is null || ReferenceEquals(_slot.Mouse, value))
            {
                return;
            }

            _owner.ApplySlotDevices(this, _slot.Keyboard, value);
        }
    }

    public bool CanEditDevices => !_owner.IsEmulationRunning;

    public string DeviceSummary
    {
        get
        {
            var keyboard = _slot.Keyboard;
            var mouse = _slot.Mouse;
            var hasKeyboard = keyboard.DeviceID != 0;
            var hasMouse = mouse.DeviceID != 0;
            if (!hasKeyboard && !hasMouse)
            {
                return "No input devices selected";
            }

            var parts = new List<string>(2);
            if (hasKeyboard)
            {
                parts.Add(string.IsNullOrWhiteSpace(keyboard.FriendlyName) ? keyboard.StrongName : keyboard.FriendlyName);
            }

            if (hasMouse)
            {
                parts.Add(string.IsNullOrWhiteSpace(mouse.FriendlyName) ? mouse.StrongName : mouse.FriendlyName);
            }

            return string.Join("  ·  ", parts);
        }
    }

    public void RefreshFromHost(BreadHost host)
    {
        RefreshKeyboardOptions(host);
        RefreshMouseOptions(host);
        OnPropertyChanged(nameof(SelectedKeyboard));
        OnPropertyChanged(nameof(SelectedMouse));
        OnPropertyChanged(nameof(CanEditDevices));
        OnPropertyChanged(nameof(DeviceSummary));
    }

    private void RefreshKeyboardOptions(BreadHost host)
    {
        var current = _slot.Keyboard;
        var hostKeyboards = host.InputManager.Keyboards;
        var none = hostKeyboards.FirstOrDefault(device => device.DeviceID == 0)
            ?? (Keyboard.None.Match(current) ? current : Keyboard.None);

        var options = new List<Keyboard> { none };
        if (!ReferenceEquals(current, none))
        {
            options.Add(current);
        }

        foreach (var device in hostKeyboards)
        {
            if (device.DeviceID == 0 || options.Any(existing => ReferenceEquals(existing, device) || existing.DeviceID == device.DeviceID))
            {
                continue;
            }

            options.Add(device);
        }

        SyncCollection(AvailableKeyboards, options);
    }

    private void RefreshMouseOptions(BreadHost host)
    {
        var current = _slot.Mouse;
        var hostMice = host.InputManager.Mice;
        var none = hostMice.FirstOrDefault(device => device.DeviceID == 0)
            ?? (Mouse.None.Match(current) ? current : Mouse.None);

        var options = new List<Mouse> { none };
        if (!ReferenceEquals(current, none))
        {
            options.Add(current);
        }

        foreach (var device in hostMice)
        {
            if (device.DeviceID == 0 || options.Any(existing => ReferenceEquals(existing, device) || existing.DeviceID == device.DeviceID))
            {
                continue;
            }

            options.Add(device);
        }

        SyncCollection(AvailableMice, options);
    }

    private static void SyncCollection<T>(ObservableCollection<T> target, IReadOnlyList<T> options)
    {
        if (target.Count == options.Count)
        {
            var same = true;
            for (var index = 0; index < options.Count; index++)
            {
                if (!EqualityComparer<T>.Default.Equals(target[index], options[index]))
                {
                    same = false;
                    break;
                }
            }

            if (same)
            {
                return;
            }
        }

        target.Clear();
        foreach (var option in options)
        {
            target.Add(option);
        }
    }
}

/// <summary>
/// First-run setup wizard. Works on a detached draft of the persisted settings and only
/// writes the <c>Setup</c> section (resume progress while installing the driver, and the
/// completed answers at Finish). Cancelling never saves and never clears completion.
/// </summary>
public sealed class SetupViewModel : ObservableObject, IDisposable
{
    public const int WelcomeStep = SetupPreferences.WelcomeStep;
    public const int EnvironmentStep = 1;
    public const int ScenarioStep = 2;
    public const int DevicesStep = 3;
    public const int PresetStep = 4;
    public const int OptionalStep = 5;
    public const int FinishStep = SetupPreferences.FinishStep;
    public const int StepCount = FinishStep + 1;
    public const int MaxTargetProcessLength = 260;

    private static readonly string[] StepTitles =
    {
        "Welcome to Bread",
        "Check your environment",
        "How will you play?",
        "Assign your devices",
        "Choose a preset",
        "Optional preferences",
        "You're all set",
    };

    private static readonly string[] StepSubtitles =
    {
        "Bread turns a keyboard and mouse into virtual Xbox controllers. This short setup takes a couple of minutes.",
        "Bread needs the virtual controller driver once. Connected keyboards and mice are detected automatically.",
        "Pick the starting point that matches what you want to do. You can change devices and presets later.",
        "Each slot maps one keyboard and one mouse to one virtual controller.",
        "The preset decides which keys and mouse inputs press which controller buttons, triggers and sticks.",
        "Integration preferences here are saved with the setup answers; manage the live bridge on the Integrations page. Keyboard blocking is saved for a later phase and is not active yet.",
        "Review your choices, then finish to save them. Both options below are off by default.",
    };

    private readonly BreadHost _host;
    private readonly SettingsService _settingsService;
    private readonly Action<Action> _dispatch;
    private readonly Func<bool> _installDriver;
    private readonly Func<bool> _isElevated;
    private readonly Func<bool> _useBackgroundInstall;
    private readonly ILogger? _logger;

    private AppSettings _draft = new();
    private int _currentStep;
    private bool _isOpen;
    private bool _isBusy;
    private string _statusMessage = string.Empty;
    private bool _isStatusError;
    private bool _startEmulationOnFinish;
    private bool _openControllerTestingOnFinish;
    private SetupPresetItem? _selectedPreset;
    private bool _disposed;

    public SetupViewModel(
        BreadHost host,
        SettingsService settingsService,
        Action<Action>? dispatch = null,
        Func<bool>? installDriver = null,
        Func<bool>? isElevated = null,
        ILogger? logger = null,
        Func<bool>? useBackgroundInstall = null)
    {
        _host = host ?? throw new ArgumentNullException(nameof(host));
        _settingsService = settingsService ?? throw new ArgumentNullException(nameof(settingsService));
        _dispatch = dispatch ?? DefaultDispatch;
        _installDriver = installDriver ?? (() => DriverInstallation.Install(_host));
        _isElevated = isElevated ?? DriverInstallation.IsElevated;
        _useBackgroundInstall = useBackgroundInstall ?? DefaultUseBackgroundInstall;
        _logger = logger;

        OpenCommand = new RelayCommand(OpenForRerunCore);
        CloseCommand = new RelayCommand(Close, () => IsOpen && !IsBusy);
        BackCommand = new RelayCommand(Back, () => CanGoBack);
        NextCommand = new RelayCommand(Next, () => CanNext);
        InstallDriverCommand = new RelayCommand(InstallDriver, () => IsDriverMissing && !IsBusy);
        AutoAssignDevicesCommand = new RelayCommand(AutoAssignDevices, () => !IsBusy && !IsEmulationRunning);
        RefreshDevicesCommand = new RelayCommand(RefreshDevices, () => !IsBusy);
    }

    /// <summary>Raised after the wizard finishes and the completed settings are saved.</summary>
    public event EventHandler<SetupCompletedEventArgs>? Completed;

    public RelayCommand OpenCommand { get; }

    public RelayCommand CloseCommand { get; }

    public RelayCommand BackCommand { get; }

    public RelayCommand NextCommand { get; }

    public RelayCommand InstallDriverCommand { get; }

    public RelayCommand AutoAssignDevicesCommand { get; }

    public RelayCommand RefreshDevicesCommand { get; }

    /// <summary>Controller slots offered on the Devices step (one row per host slot).</summary>
    public ObservableCollection<SetupSlotViewModel> Slots { get; } = new();

    /// <summary>Presets offered on the Preset step, refreshed from the host.</summary>
    public ObservableCollection<SetupPresetItem> Presets { get; } = new();

    /// <summary>Summary lines shown on the Finish step.</summary>
    public ObservableCollection<string> FinishSummary { get; } = new();

    public bool IsOpen
    {
        get => _isOpen;
        private set
        {
            if (SetProperty(ref _isOpen, value))
            {
                OnPropertyChanged(nameof(IsClosed));
                CloseCommand.RaiseCanExecuteChanged();
            }
        }
    }

    public bool IsClosed => !IsOpen;

    public int CurrentStep
    {
        get => _currentStep;
        private set
        {
            if (_currentStep == value)
            {
                return;
            }

            _currentStep = value;
            RaiseStepProperties();
        }
    }

    public int StepCountValue => StepCount;

    public string StepPositionText => $"Step {CurrentStep + 1} of {StepCount}";

    public string CurrentStepTitle => StepTitles[CurrentStep];

    public string CurrentStepSubtitle => StepSubtitles[CurrentStep];

    public bool IsWelcomeStep => CurrentStep == WelcomeStep;

    public bool IsEnvironmentStep => CurrentStep == EnvironmentStep;

    public bool IsScenarioStep => CurrentStep == ScenarioStep;

    public bool IsDevicesStep => CurrentStep == DevicesStep;

    public bool IsPresetStep => CurrentStep == PresetStep;

    public bool IsOptionalStep => CurrentStep == OptionalStep;

    public bool IsFinishStep => CurrentStep == FinishStep;

    public bool CanGoBack => CurrentStep > WelcomeStep && !IsBusy;

    public bool CanNext => !IsBusy;

    public string NextLabel => IsFinishStep ? "Finish" : "Next";

    public bool IsBusy
    {
        get => _isBusy;
        private set
        {
            if (SetProperty(ref _isBusy, value))
            {
                RaiseCommandStates();
                OnPropertyChanged(nameof(CanGoBack));
                OnPropertyChanged(nameof(CanNext));
            }
        }
    }

    public string StatusMessage
    {
        get => _statusMessage;
        private set => SetProperty(ref _statusMessage, value ?? string.Empty);
    }

    public bool IsStatusError
    {
        get => _isStatusError;
        private set => SetProperty(ref _isStatusError, value);
    }

    // Environment step readouts.

    public bool IsDriverInstalled => _host.IsVirtualControllerDriverInstalled;

    public bool IsDriverMissing => !IsDriverInstalled;

    public string DriverStatusText => IsDriverInstalled
        ? "Installed"
        : "Not installed. Install it once; Windows asks for administrator approval.";

    public bool IsElevated => _isElevated();

    public string ElevationStatusText => IsElevated
        ? "Running as administrator"
        : "Not running as administrator. The install asks for administrator approval.";

    public int KeyboardCount => _host.InputManager.Keyboards.Count(device => device.DeviceID != 0);

    public int MouseCount => _host.InputManager.Mice.Count(device => device.DeviceID != 0);

    public string DeviceCountsText =>
        $"{KeyboardCount} keyboard(s) and {MouseCount} mouse/mice detected";

    // Scenario step.

    public bool IsKeyboardMouseScenario
    {
        get => _draft.Setup.Scenario == SetupPreferences.ScenarioKeyboardMouse;
        set
        {
            if (value)
            {
                SelectScenario(SetupPreferences.ScenarioKeyboardMouse);
            }
        }
    }

    public bool IsGamepadPassthroughScenario
    {
        get => _draft.Setup.Scenario == SetupPreferences.ScenarioGamepadPassthrough;
        set
        {
            if (value)
            {
                SelectScenario(SetupPreferences.ScenarioGamepadPassthrough);
            }
        }
    }

    public bool IsCustomScenario
    {
        get => _draft.Setup.Scenario == SetupPreferences.ScenarioCustom;
        set
        {
            if (value)
            {
                SelectScenario(SetupPreferences.ScenarioCustom);
            }
        }
    }

    public string ScenarioTitle => DescribeScenario(_draft.Setup.Scenario);

    /// <summary>True when finishing would enable physical gamepad passthrough.</summary>
    public bool WillEnableGamepadPassthrough => _draft.Setup.Scenario == SetupPreferences.ScenarioGamepadPassthrough;

    public string PassthroughSummaryText => WillEnableGamepadPassthrough
        ? "On: a connected physical gamepad is passed through to the selected virtual controller while emulation runs."
        : "Off: physical gamepad passthrough stays disabled.";

    // Devices step.

    public bool IsEmulationRunning => _host.IsEmulationStarted;

    public bool HasSlots => Slots.Count > 0;

    public string DevicesEditingNote => IsEmulationRunning
        ? "Stop emulation before changing devices."
        : "Select a keyboard and mouse for each slot. Auto-assign fills empty slots with free devices.";

    // Preset step.

    public SetupPresetItem? SelectedPreset
    {
        get => _selectedPreset;
        set
        {
            if (value is null || ReferenceEquals(_selectedPreset, value))
            {
                return;
            }

            var previous = _selectedPreset;
            try
            {
                if (_host.SelectPresetForAllSlots(value.Preset))
                {
                    _selectedPreset = value;
                    OnPropertyChanged();
                    SetStatus($"Preset '{value.Name}' selected for every slot.");
                }
                else
                {
                    _selectedPreset = previous;
                    OnPropertyChanged();
                    SetStatus($"Preset '{value.Name}' could not be selected.", true);
                }
            }
            catch (Exception exception)
            {
                _selectedPreset = previous;
                OnPropertyChanged();
                SetStatus($"Selecting preset '{value.Name}' failed: {exception.Message}", true);
            }

            RefreshFinishSummary();
        }
    }

    public string SelectedPresetText => _selectedPreset is { } preset
        ? $"{preset.Name} — {preset.Summary}"
        : "No preset selected";

    public bool HasPresets => Presets.Count > 0;

    // Optional step.

    public bool KeyboardBlockingEnabled
    {
        get => _draft.Setup.KeyboardBlockingEnabled;
        set
        {
            if (_draft.Setup.KeyboardBlockingEnabled == value)
            {
                return;
            }

            _draft.Setup.KeyboardBlockingEnabled = value;
            OnPropertyChanged();
            RefreshFinishSummary();
        }
    }

    public bool IntegrationsEnabled
    {
        get => _draft.Setup.IntegrationsEnabled;
        set
        {
            if (_draft.Setup.IntegrationsEnabled == value)
            {
                return;
            }

            _draft.Setup.IntegrationsEnabled = value;
            OnPropertyChanged();
            RefreshFinishSummary();
        }
    }

    public string TargetProcess
    {
        get => _draft.Setup.TargetProcess;
        set
        {
            var text = value ?? string.Empty;
            if (_draft.Setup.TargetProcess == text)
            {
                return;
            }

            _draft.Setup.TargetProcess = text;
            OnPropertyChanged();
            OnPropertyChanged(nameof(TargetProcessHint));
            if (_isStatusError && text.Length <= MaxTargetProcessLength)
            {
                // Editing clears a prior validation error once the value is valid again.
                SetStatus(string.Empty);
            }

            RefreshFinishSummary();
        }
    }

    public string TargetProcessHint => TargetProcess.Length > MaxTargetProcessLength
        ? $"Too long: {TargetProcess.Length} of {MaxTargetProcessLength} characters."
        : $"Optional. Saved with the setup answers. {TargetProcess.Length} of {MaxTargetProcessLength} characters.";

    // Finish step.

    public bool StartEmulationOnFinish
    {
        get => _startEmulationOnFinish;
        set => SetProperty(ref _startEmulationOnFinish, value);
    }

    public bool OpenControllerTestingOnFinish
    {
        get => _openControllerTestingOnFinish;
        set => SetProperty(ref _openControllerTestingOnFinish, value);
    }

    /// <summary>
    /// Opens the first run at the persisted resume step. The draft starts from a clone of
    /// the current persisted settings; nothing is saved until the user finishes or installs the driver.
    /// </summary>
    public void OpenForFirstRun()
    {
        if (_disposed)
        {
            return;
        }

        var current = _settingsService.Current;
        OpenDraft(current.Clone(), Math.Clamp(current.Setup.ResumeStep, WelcomeStep, FinishStep));
    }

    /// <summary>Reopens the wizard at the Welcome step without clearing completion.</summary>
    public void OpenForRerun() => OpenForRerunCore();

    private void OpenForRerunCore()
    {
        if (_disposed)
        {
            return;
        }

        var current = _settingsService.Current;
        OpenDraft(current.Clone(), WelcomeStep);
    }

    /// <summary>
    /// Cancels the wizard with no save. The persisted completion state and every persisted
    /// setup answer are left exactly as they were.
    /// </summary>
    public void Close()
    {
        if (_disposed || !IsOpen || IsBusy)
        {
            return;
        }

        IsOpen = false;
        SetStatus(string.Empty);
        OnPropertyChanged(nameof(IsClosed));
    }

    public void Back()
    {
        if (_disposed || !CanGoBack)
        {
            return;
        }

        SetStatus(string.Empty);
        MoveTo(CurrentStep - 1);
    }

    public void Next()
    {
        if (_disposed || !CanNext)
        {
            return;
        }

        if (IsFinishStep)
        {
            Finish();
            return;
        }

        if (IsOptionalStep && !ValidateTargetProcess())
        {
            return;
        }

        SetStatus(string.Empty);
        MoveTo(CurrentStep + 1);
    }

    /// <summary>
    /// Persists the driver-install checkpoint (ResumeStep=1, completion untouched), runs the
    /// installer delegate, refreshes the host's driver state and clears the checkpoint.
    /// </summary>
    public void InstallDriver()
    {
        if (_disposed || IsBusy)
        {
            return;
        }

        if (IsDriverInstalled)
        {
            SetStatus("The virtual controller driver is already installed.");
            RefreshChecks();
            return;
        }

        // Checkpoint first so an interruption (closed app, cancelled UAC) resumes at Environment.
        // The checkpoint clones the persisted settings and only moves ResumeStep; uncommitted
        // wizard answers stay in memory and are saved by Finish alone.
        var persisted = _settingsService.Current;
        var checkpoint = persisted.Clone();
        checkpoint.Setup.ResumeStep = EnvironmentStep;
        var checkpointResult = _settingsService.Save(checkpoint, _host);
        if (!checkpointResult.Success)
        {
            SetStatus(checkpointResult.Message, true);
            return;
        }

        IsBusy = true;
        SetStatus("Installing the virtual controller driver. Confirm the administrator prompt...");

        void Complete(bool installerSucceeded, Exception? error)
        {
            IsBusy = false;
            try
            {
                _host.RefreshVirtualControllerDriverState();
            }
            catch (Exception refreshException)
            {
                _logger?.LogWarning(refreshException, "Refreshing the virtual controller driver state failed");
            }

            RefreshChecks();

            if (error is not null)
            {
                _logger?.LogError(error, "Installing the virtual controller driver failed");
                SetStatus($"Installing the virtual controller driver failed: {error.Message}", true);
                return;
            }

            if (_host.IsVirtualControllerDriverInstalled)
            {
                _logger?.LogInformation("Virtual controller driver installed during setup");
                ClearResumeCheckpoint();
                SetStatus("Virtual controller driver installed. You can continue setup.");
            }
            else
            {
                SetStatus(
                    installerSucceeded
                        ? "The virtual controller driver is still not available. Try again as administrator."
                        : "Driver installation was cancelled or failed. Setup will resume at this step next time.",
                    true);
            }
        }

        if (!_useBackgroundInstall())
        {
            // Unit tests and headless dispatchers (no WPF application) run the delegate inline.
            bool succeeded;
            try
            {
                succeeded = _installDriver();
            }
            catch (Exception exception)
            {
                Complete(false, exception);
                return;
            }

            Complete(succeeded, null);
            return;
        }

        // Real UI thread: never block on the elevated helper process.
        _ = Task.Run(() =>
        {
            var succeeded = false;
            Exception? error = null;
            try
            {
                succeeded = _installDriver();
            }
            catch (Exception exception)
            {
                error = exception;
            }

            _dispatch(() =>
            {
                if (!_disposed)
                {
                    Complete(succeeded, error);
                }
            });
        });
    }

    public void AutoAssignDevices()
    {
        if (_disposed || IsBusy)
        {
            return;
        }

        if (IsEmulationRunning)
        {
            SetStatus("Stop emulation before changing devices.", true);
            return;
        }

        try
        {
            _host.AutoAssignDevices();
            RefreshDevices();
            var assigned = Slots.Count(slot => slot.DeviceSummary != "No input devices selected");
            SetStatus($"Free keyboards and mice were assigned to empty slots ({assigned} of {Slots.Count} slot(s) have a device).");
        }
        catch (Exception exception)
        {
            SetStatus($"Auto-assigning input devices failed: {exception.Message}", true);
        }
    }

    public void RefreshDevices()
    {
        if (_disposed)
        {
            return;
        }

        SyncSlots();
        foreach (var slot in Slots)
        {
            slot.RefreshFromHost(_host);
        }

        RefreshChecks();
        OnPropertyChanged(nameof(HasSlots));
        OnPropertyChanged(nameof(IsEmulationRunning));
        OnPropertyChanged(nameof(DevicesEditingNote));
        RaiseCommandStates();
    }

    /// <summary>Re-reads driver, elevation and device counts shown on the Environment step.</summary>
    public void RefreshChecks()
    {
        if (_disposed)
        {
            return;
        }

        OnPropertyChanged(nameof(IsDriverInstalled));
        OnPropertyChanged(nameof(IsDriverMissing));
        OnPropertyChanged(nameof(DriverStatusText));
        OnPropertyChanged(nameof(IsElevated));
        OnPropertyChanged(nameof(ElevationStatusText));
        OnPropertyChanged(nameof(KeyboardCount));
        OnPropertyChanged(nameof(MouseCount));
        OnPropertyChanged(nameof(DeviceCountsText));
        RaiseCommandStates();
    }

    /// <summary>Called by a slot row after a device picker changed.</summary>
    internal void ApplySlotDevices(SetupSlotViewModel row, Keyboard keyboard, Mouse mouse)
    {
        if (_disposed)
        {
            return;
        }

        if (IsEmulationRunning)
        {
            SetStatus("Stop emulation before changing devices.", true);
            row.RefreshFromHost(_host);
            return;
        }

        try
        {
            if (!_host.SelectDevicesForSlot(row.SlotNumber, keyboard, mouse))
            {
                SetStatus($"{row.SlotTitle} could not be updated.", true);
            }
        }
        catch (Exception exception)
        {
            SetStatus($"Changing devices for {row.SlotTitle} failed: {exception.Message}", true);
        }

        RefreshDevices();
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        GC.SuppressFinalize(this);
    }

    // A WPF application owns a dispatcher, so the elevated helper must run off the UI thread.
    private static bool DefaultUseBackgroundInstall() =>
        System.Windows.Application.Current?.Dispatcher is not null;

    private static void DefaultDispatch(Action action)
    {
        var dispatcher = System.Windows.Application.Current?.Dispatcher;
        if (dispatcher is null || dispatcher.CheckAccess())
        {
            action();
        }
        else
        {
            dispatcher.BeginInvoke(action);
        }
    }

    private void OpenDraft(AppSettings draft, int step)
    {
        _draft = draft ?? new AppSettings();
        _draft.Setup ??= new SetupPreferences();
        _startEmulationOnFinish = false;
        _openControllerTestingOnFinish = false;
        OnPropertyChanged(nameof(StartEmulationOnFinish));
        OnPropertyChanged(nameof(OpenControllerTestingOnFinish));
        SetStatus(string.Empty);
        _currentStep = -1;
        MoveTo(step);
        IsOpen = true;
        RefreshAllForOpen();
    }

    private void RefreshAllForOpen()
    {
        RefreshChecks();
        RefreshDevices();
        RefreshPresets();
        RaiseScenarioProperties();
    }

    private void RefreshPresets()
    {
        var previousItem = _selectedPreset;
        var hostPresets = _host.Presets;

        // Resolve to the host preset instance first; rows are only built when the list changes.
        var selectedPreset = MatchHostPreset(previousItem?.Preset, hostPresets)
            ?? MatchHostPreset(_host.SelectedPreset, hostPresets)
            ?? MatchHostPreset(_host.EmulationManager.Slots.FirstOrDefault()?.Preset as Preset, hostPresets)
            ?? (hostPresets.Count > 0 ? hostPresets[0] : null);

        var options = new List<SetupPresetItem>(hostPresets.Count + 1);
        foreach (var preset in hostPresets)
        {
            if (!options.Any(existing => ReferenceEquals(existing.Preset, preset)))
            {
                options.Add(new SetupPresetItem(preset));
            }
        }

        if (selectedPreset is not null && !options.Any(existing => ReferenceEquals(existing.Preset, selectedPreset)))
        {
            options.Add(new SetupPresetItem(selectedPreset));
        }

        var unchanged = Presets.Count == options.Count
            && Presets.Zip(options, (a, b) => ReferenceEquals(a.Preset, b.Preset)).All(same => same);

        if (!unchanged)
        {
            Presets.Clear();
            foreach (var option in options)
            {
                Presets.Add(option);
            }
        }

        // Re-point the selection at the live row instance (existing on early return, rebuilt otherwise).
        _selectedPreset = selectedPreset is null
            ? null
            : Presets.FirstOrDefault(item => ReferenceEquals(item.Preset, selectedPreset));

        if (!unchanged || !ReferenceEquals(previousItem, _selectedPreset))
        {
            OnPropertyChanged(nameof(SelectedPreset));
            OnPropertyChanged(nameof(SelectedPresetText));
            OnPropertyChanged(nameof(HasPresets));
        }
    }

    private Preset? MatchHostPreset(Preset? preset, IReadOnlyList<Preset> hostPresets)
    {
        if (preset is null)
        {
            return null;
        }

        return hostPresets.FirstOrDefault(candidate => ReferenceEquals(candidate, preset))
            ?? hostPresets.FirstOrDefault(candidate => string.Equals(candidate.Name, preset.Name, StringComparison.OrdinalIgnoreCase));
    }

    private void SyncSlots()
    {
        var wanted = new List<SetupSlotViewModel>();
        foreach (var hostSlot in _host.EmulationManager.Slots)
        {
            var existing = Slots.FirstOrDefault(row => ReferenceEquals(row.Slot, hostSlot));
            wanted.Add(existing ?? new SetupSlotViewModel(this, hostSlot));
        }

        if (Slots.Count == wanted.Count && Slots.Zip(wanted, (a, b) => ReferenceEquals(a, b)).All(same => same))
        {
            return;
        }

        Slots.Clear();
        foreach (var row in wanted)
        {
            Slots.Add(row);
        }
    }

    private void RaiseStepProperties()
    {
        OnPropertyChanged(nameof(CurrentStep));
        OnPropertyChanged(nameof(StepPositionText));
        OnPropertyChanged(nameof(CurrentStepTitle));
        OnPropertyChanged(nameof(CurrentStepSubtitle));
        OnPropertyChanged(nameof(IsWelcomeStep));
        OnPropertyChanged(nameof(IsEnvironmentStep));
        OnPropertyChanged(nameof(IsScenarioStep));
        OnPropertyChanged(nameof(IsDevicesStep));
        OnPropertyChanged(nameof(IsPresetStep));
        OnPropertyChanged(nameof(IsOptionalStep));
        OnPropertyChanged(nameof(IsFinishStep));
        OnPropertyChanged(nameof(CanGoBack));
        OnPropertyChanged(nameof(CanNext));
        OnPropertyChanged(nameof(NextLabel));
        RaiseCommandStates();
    }

    private void MoveTo(int step)
    {
        CurrentStep = Math.Clamp(step, WelcomeStep, FinishStep);
        if (CurrentStep == EnvironmentStep)
        {
            RefreshChecks();
        }
        else if (CurrentStep == DevicesStep)
        {
            RefreshDevices();
        }
        else if (CurrentStep == PresetStep)
        {
            RefreshPresets();
        }
        else if (CurrentStep == FinishStep)
        {
            RefreshChecks();
            RefreshDevices();
            RefreshPresets();
            RefreshFinishSummary();
        }
    }

    private void SelectScenario(string scenario)
    {
        if (_draft.Setup.Scenario == scenario)
        {
            return;
        }

        _draft.Setup.Scenario = scenario;
        RaiseScenarioProperties();
        RefreshFinishSummary();
    }

    private void RaiseScenarioProperties()
    {
        OnPropertyChanged(nameof(IsKeyboardMouseScenario));
        OnPropertyChanged(nameof(IsGamepadPassthroughScenario));
        OnPropertyChanged(nameof(IsCustomScenario));
        OnPropertyChanged(nameof(ScenarioTitle));
        OnPropertyChanged(nameof(WillEnableGamepadPassthrough));
        OnPropertyChanged(nameof(PassthroughSummaryText));
    }

    internal static string DescribeScenario(string scenario) => scenario switch
    {
        SetupPreferences.ScenarioGamepadPassthrough => "Physical gamepad passthrough",
        SetupPreferences.ScenarioCustom => "Custom setup",
        _ => "Keyboard and mouse",
    };

    private bool ValidateTargetProcess()
    {
        if (TargetProcess.Length > MaxTargetProcessLength)
        {
            SetStatus(
                $"Target process must be {MaxTargetProcessLength} characters or fewer (currently {TargetProcess.Length}).",
                true);
            return false;
        }

        return true;
    }

    private void RefreshFinishSummary()
    {
        if (_disposed)
        {
            return;
        }

        var lines = new List<string>
        {
            $"Scenario: {DescribeScenario(_draft.Setup.Scenario)}",
            $"Virtual controller driver: {(IsDriverInstalled ? "Installed" : "Not installed")}",
        };

        if (Slots.Count == 0)
        {
            lines.Add("Devices: no slots configured");
        }
        else
        {
            foreach (var slot in Slots)
            {
                lines.Add($"Devices · {slot.SlotTitle}: {slot.DeviceSummary}");
            }
        }

        lines.Add($"Preset: {SelectedPresetText}");
        lines.Add(
            $"Keyboard blocking (saved for a later phase): {(KeyboardBlockingEnabled ? "On" : "Off")}");
        lines.Add(
            $"Integrations preference: {(IntegrationsEnabled ? "On" : "Off")}");
        lines.Add(string.IsNullOrWhiteSpace(TargetProcess)
            ? "Target process: not set"
            : $"Target process: {TargetProcess.Trim()}");
        lines.Add($"Gamepad passthrough after finishing: {(WillEnableGamepadPassthrough ? "On" : "Off")}");

        if (FinishSummary.SequenceEqual(lines))
        {
            return;
        }

        FinishSummary.Clear();
        foreach (var line in lines)
        {
            FinishSummary.Add(line);
        }
    }

    private void Finish()
    {
        if (!ValidateTargetProcess())
        {
            return;
        }

        var candidate = _draft.Clone();
        candidate.Setup.Completed = true;
        candidate.Setup.ResumeStep = WelcomeStep;
        candidate.Setup.TargetProcess = candidate.Setup.TargetProcess.Trim();

        SettingsSaveResult result;
        try
        {
            result = _settingsService.Save(candidate, _host);
        }
        catch (Exception exception)
        {
            _logger?.LogError(exception, "Saving setup settings failed");
            SetStatus($"Setup could not be saved: {exception.Message}", true);
            return;
        }

        if (!result.Success)
        {
            SetStatus(result.Message, true);
            return;
        }

        var completed = _settingsService.Current.Clone();
        _draft = completed;
        ApplyScenarioToHost(completed.Setup.Scenario);

        var startEmulation = _startEmulationOnFinish;
        var openTesting = _openControllerTestingOnFinish;
        IsOpen = false;
        SetStatus("Setup complete.");
        OnPropertyChanged(nameof(IsClosed));
        Completed?.Invoke(this, new SetupCompletedEventArgs(startEmulation, openTesting));
    }

    private void ClearResumeCheckpoint()
    {
        try
        {
            var persisted = _settingsService.Current;
            if (persisted.Setup.ResumeStep == WelcomeStep)
            {
                return;
            }

            var cleared = persisted.Clone();
            cleared.Setup.ResumeStep = WelcomeStep;
            _settingsService.Save(cleared, _host);
        }
        catch (Exception exception)
        {
            // Best-effort only: the next open still lands on the clamped resume step.
            _logger?.LogWarning(exception, "Clearing the setup resume checkpoint failed");
        }
    }

    private void ApplyScenarioToHost(string scenario)
    {
        try
        {
            _host.SetGamepadPassthrough(string.Equals(
                scenario,
                SetupPreferences.ScenarioGamepadPassthrough,
                StringComparison.Ordinal));
        }
        catch (Exception exception)
        {
            _logger?.LogWarning(exception, "Applying the gamepad passthrough scenario failed");
        }
    }

    private void SetStatus(string message, bool isError = false)
    {
        StatusMessage = message;
        IsStatusError = isError;
    }

    private void RaiseCommandStates()
    {
        OpenCommand.RaiseCanExecuteChanged();
        CloseCommand.RaiseCanExecuteChanged();
        BackCommand.RaiseCanExecuteChanged();
        NextCommand.RaiseCanExecuteChanged();
        InstallDriverCommand.RaiseCanExecuteChanged();
        AutoAssignDevicesCommand.RaiseCanExecuteChanged();
        RefreshDevicesCommand.RaiseCanExecuteChanged();
    }
}
