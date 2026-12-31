namespace Bread.Desktop.ViewModels;

using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Globalization;
using System.IO;
using System.Windows.Threading;
using Bread.Application;
using Bread.Application.Diagnostics;
using Bread.Application.Installation;
using Bread.Application.Logging;
using Bread.Application.Settings;
using Bread.Core.Common;
using Bread.Core.Distribution;
using Bread.Core.Emulation;
using Bread.Core.Input;
using Bread.Core.Services;
using Bread.Core.Settings;
using Bread.Desktop.Commands;
using Bread.Desktop.Services;
using Microsoft.Extensions.Logging;

/// <summary>
/// Root view model for the main window. Owns the per-tab view models, marshals host events
/// onto the dispatcher, drives capture/emulation commands and mirrors the activity log.
/// </summary>
public sealed class MainViewModel : ObservableObject, IDisposable
{
    private const int MaxLogEntries = 400;

    private readonly BreadHost _host;
    private readonly LogHub _logHub;
    private readonly Action<Action> _dispatch;
    private readonly Func<bool> _installDriver;
    private readonly SettingsService _settingsService;
    private readonly InstallationService _installationService;
    private readonly UpdateService _updateService;
    private readonly bool _ownsUpdateService;
    private readonly ILogger<MainViewModel> _logger;
    private BreadDiagnostics? _diagnostics;
    private DispatcherTimer? _diagnosticsTimer;
    private int _diagnosticsIntervalMs = 1000;
    private string _hotkeyStatusText = "Global hotkeys register when the main window is ready.";
    private string _statusMessage = "Ready.";
    private bool _isStatusError;
    private bool _isInputRunning;
    private bool _isEmulationStarted;
    private bool _circularDiagnosticsEnabled;
    private bool _isDeveloperModeEnabled;
    private bool _isSimpleMode;
    private bool _disposed;
    private int _lastPendingApprovalCount;

    public MainViewModel(
        BreadHost host,
        LogHub logHub,
        Action<Action>? dispatch = null,
        Func<bool>? installDriver = null,
        Func<string, bool>? confirmDiscard = null,
        SettingsService? settingsService = null,
        IStartupRegistration? startupRegistration = null,
        InstallationService? installationService = null,
        UpdateService? updateService = null)
    {
        _host = host ?? throw new ArgumentNullException(nameof(host));
        _logHub = logHub ?? throw new ArgumentNullException(nameof(logHub));
        _dispatch = dispatch ?? DefaultDispatch;
        _installDriver = installDriver ?? (() => DriverInstallation.Install(_host));
        _logger = logHub.CreateLogger<MainViewModel>();
        var discardPrompt = confirmDiscard ?? (_ => true);
        if (settingsService is null)
        {
            // Keep settings beside the host's own data files so tests and portable runs never
            // touch the real per-user profile unless the shell composes it there.
            var dataDirectory = Path.GetDirectoryName(Path.GetFullPath(host.Options.MappingProfilesFilePath))
                ?? BreadHostOptions.DefaultDataDirectory;
            settingsService = new SettingsService(Path.Combine(dataDirectory, SettingsStore.FileName));
            settingsService.Load();
        }

        _settingsService = settingsService;
        _isSimpleMode = IsSimpleMode;
        _diagnosticsIntervalMs = _settingsService.Current.Diagnostics.RefreshIntervalMs;
        Settings = new SettingsViewModel(
            _settingsService,
            _host,
            startupRegistration ?? new RegistryStartupRegistration());
        // Subscribe to the service rather than the Settings page so shell-driven saves
        // (for example the Simple/Expert toggle) run the same live-apply path.
        _settingsService.Changed += OnSettingsSaved;
        _isDeveloperModeEnabled = _settingsService.Current.Diagnostics.DeveloperMode;
        LabService = new DiagnosticsLabService(host, logHub, appVersion: AboutViewModel.ResolveBuildVersion());
        Lab = new DiagnosticsLabViewModel(LabService, _dispatch, () => _isDeveloperModeEnabled);
        _installationService = installationService ?? new InstallationService();
        _ownsUpdateService = updateService is null;
        _updateService = updateService ?? new UpdateService(currentVersion: AboutViewModel.ResolveBuildVersion());
        Updates = new InstallAndUpdateViewModel(
            _installationService,
            _updateService,
            _host,
            _settingsService,
            _installDriver,
            (message, isError) => SetStatus(message, isError),
            () => RefreshFromHost());

        // One shared editor instance keeps the Presets tab and the Visual Mapper tab editing
        // the exact same preset circular-motion/full-rotation settings.
        var circularEditor = new PresetCircularMotionViewModel(host);
        Presets = new PresetsViewModel(host, SetStatus, circularEditor, discardPrompt);
        GameProfiles = new GameProfilesViewModel(host, SetStatus);
        Masking = new MaskingViewModel(host, SetStatus);
        Integrations = new IntegrationsViewModel(host, SetStatus, _dispatch, _settingsService);
        Integrations.PropertyChanged += OnIntegrationsPropertyChanged;
        _lastPendingApprovalCount = Integrations.PendingRequests.Count;
        About = new AboutViewModel();

        var layoutRegistry = new VisualLayoutRegistry();

        try
        {
            // The host owns live input state (keyboard and physical gamepad snapshots)
            // and the active mapping profile loaded from the data directory.
            VisualMapper = new VisualMapperViewModel(
                host,
                SetStatus,
                host.InputStateStore,
                layoutRegistry,
                host.ActiveMappingProfile,
                circularEditor,
                discardPrompt);
        }
        catch (Exception ex)
        {
            _logger?.LogError(ex, "Failed to create VisualMapperViewModel");
            throw;
        }

        AnalogLab = new AnalogLabViewModel(host, SetStatus);
        Trajectories = new TrajectoryEditorViewModel(host, SetStatus, discardPrompt, _dispatch);
        Timeline = new TimelineViewModel(host, SetStatus);
        Macros = new MacroStudioViewModel(host, SetStatus, discardPrompt, _dispatch);
        Devices = new DeviceAssignmentsViewModel(host, SetStatus, _dispatch);
        ControllerTesting = new ControllerTestingViewModel(host, SetStatus, _dispatch);
        Setup = new SetupViewModel(host, _settingsService, _dispatch, _installDriver);
        Setup.Completed += OnSetupCompleted;

        StartEmulationCommand = new RelayCommand(StartEmulation, () => !_isEmulationStarted);
        StopEmulationCommand = new RelayCommand(StopEmulation, () => _isEmulationStarted);
        StartCaptureCommand = new RelayCommand(StartCapture, () => !_isInputRunning);
        StopCaptureCommand = new RelayCommand(StopCapture, () => _isInputRunning);
        AddSlotCommand = new RelayCommand(AddSlot, () => !_isEmulationStarted && Slots.Count < MaxSlots);
        RemoveSlotCommand = new RelayCommand(RemoveSlot, () => !_isEmulationStarted && Slots.Count > 1);
        AutoAssignDevicesCommand = new RelayCommand(AutoAssignDevices, () => !_isEmulationStarted);
        RefreshDiagnosticsCommand = new RelayCommand(RefreshDiagnostics);
        ClearCircularDiagnosticsCommand = new RelayCommand(ClearCircularDiagnostics);
        ClearLogsCommand = new RelayCommand(ClearLogs);
        InstallDriverCommand = new RelayCommand(InstallDriver, () => !IsDriverInstalled);
        NavigateCommand = new RelayCommand<string>(key => RequestNavigation(key ?? string.Empty));
        SetUiModeCommand = new RelayCommand<string>(mode => SetUiMode(mode ?? AppSettings.DefaultUiMode));

        foreach (var entry in logHub.Snapshot())
        {
            LogEntries.Add(entry);
        }

        _host.StateChanged += OnHostStateChanged;
        _host.PresetsChanged += OnHostPresetsChanged;
        _host.ProfilesChanged += OnHostProfilesChanged;
        _host.DeviceAssignmentsChanged += OnHostDeviceAssignmentsChanged;
        _host.PresetLoadFailed += OnHostPresetLoadFailed;
        _host.PropertyChanged += OnHostPropertyChanged;
        Presets.PresetsChanged += OnPresetsChanged;
        Presets.MappingProfileCopied += OnMappingProfileCopied;
        VisualMapper.PresetsChanged += OnVisualMapperPresetsChanged;
        _logHub.LogAdded += OnLogAdded;

        _isInputRunning = _host.IsInputRunning;
        _isEmulationStarted = _host.IsEmulationStarted;
        RefreshFromHost();
    }

    public ObservableCollection<SlotViewModel> Slots { get; } = new();

    public PresetsViewModel Presets { get; }

    public GameProfilesViewModel GameProfiles { get; }

    public MaskingViewModel Masking { get; }

    /// <summary>Integrations page view model (local named-pipe bridge, grants and approvals).</summary>
    public IntegrationsViewModel Integrations { get; }

    public VisualMapperViewModel VisualMapper { get; }

    public AnalogLabViewModel AnalogLab { get; }

    public TrajectoryEditorViewModel Trajectories { get; }

    public TimelineViewModel Timeline { get; }

    public MacroStudioViewModel Macros { get; }

    public DeviceAssignmentsViewModel Devices { get; }

    public ControllerTestingViewModel ControllerTesting { get; }

    /// <summary>First-run setup wizard; also reopened from Home/Settings for a rerun.</summary>
    public SetupViewModel Setup { get; }

    public AboutViewModel About { get; }

    /// <summary>Dedicated persisted settings page view model.</summary>
    public SettingsViewModel Settings { get; }

    /// <summary>Diagnostics laboratory service shared by the shell and the lab page.</summary>
    public DiagnosticsLabService LabService { get; }

    /// <summary>Diagnostics Laboratory view model (visible only when developer mode is on).</summary>
    public DiagnosticsLabViewModel Lab { get; }

    /// <summary>Install &amp; Update page view model (installation checks, driver wizard, updates).</summary>
    public InstallAndUpdateViewModel Updates { get; }

    /// <summary>
    /// True when the persisted Diagnostics.DeveloperMode setting is enabled. Controls the
    /// Diagnostics Lab navigation entry so the normal UI stays uncluttered.
    /// </summary>
    public bool IsDeveloperModeEnabled => _isDeveloperModeEnabled;

    /// <summary>Current persisted settings snapshot, read by shell window behavior.</summary>
    public AppSettings CurrentSettings => _settingsService.Current;

    /// <summary>True when the shell shows only the everyday Simple pages.</summary>
    public bool IsSimpleMode => string.Equals(
        _settingsService.Current.General.UiMode,
        AppSettings.UiModeSimple,
        StringComparison.OrdinalIgnoreCase);

    /// <summary>True when the shell shows the full Expert navigation.</summary>
    public bool IsExpertMode => !IsSimpleMode;

    /// <summary>Shell-level navigation key for the Simple landing page.</summary>
    public const string HomeNavigationKey = "Home";

    /// <summary>Shell-level navigation key for the Expert landing page.</summary>
    public const string ControllersNavigationKey = "Controllers";

    /// <summary>Raised when the shell should navigate to a page named by its navigation key.</summary>
    public event EventHandler<string>? NavigationRequested;

    /// <summary>Raised after settings are successfully saved and live host effects applied.</summary>
    public event EventHandler<AppSettings>? SettingsApplied;

    /// <summary>Raised when a hotkey or tray action asks the shell to show or hide the window.</summary>
    public event EventHandler? ToggleWindowRequested;

    /// <summary>Raised for user-visible failures that warrant a system tray notification.</summary>
    public event EventHandler<string>? CriticalErrorRaised;

    /// <summary>Raised when the startup release check finds a newer version; the message names it.</summary>
    public event EventHandler<string>? UpdateAvailableRaised;

    /// <summary>
    /// Raised when integration clients start waiting for approval while the shell is running;
    /// the message names the client(s) so the tray can surface the pending request.
    /// </summary>
    public event EventHandler<string>? PendingApprovalRaised;

    public ObservableCollection<LogEntry> LogEntries { get; } = new();

    public RelayCommand StartEmulationCommand { get; }

    public RelayCommand StopEmulationCommand { get; }

    public RelayCommand StartCaptureCommand { get; }

    public RelayCommand StopCaptureCommand { get; }

    public RelayCommand AddSlotCommand { get; }

    public RelayCommand RemoveSlotCommand { get; }

    public RelayCommand AutoAssignDevicesCommand { get; }

    public RelayCommand RefreshDiagnosticsCommand { get; }

    public RelayCommand ClearCircularDiagnosticsCommand { get; }

    public RelayCommand ClearLogsCommand { get; }

    public RelayCommand InstallDriverCommand { get; }

    /// <summary>Requests shell navigation by page key (for example "Devices" or "Home").</summary>
    public RelayCommand<string> NavigateCommand { get; }

    /// <summary>Switches the shell between Simple and Expert ("Simple" / "Expert").</summary>
    public RelayCommand<string> SetUiModeCommand { get; }

    /// <summary>Raises <see cref="NavigationRequested"/> for the given page key.</summary>
    public void RequestNavigation(string pageKey)
    {
        if (_disposed || string.IsNullOrWhiteSpace(pageKey))
        {
            return;
        }

        NavigationRequested?.Invoke(this, pageKey);
    }

    public int MaxSlots => _host.Options.EmulationManagerOptions.MaxSlotsCount;

    public bool IsDriverInstalled => _host.IsVirtualControllerDriverInstalled;

    public bool IsDriverMissing => !IsDriverInstalled;

    public bool IsInputRunning => _isInputRunning;

    public bool IsEmulationStarted => _isEmulationStarted;

    public bool IsTranslationPaused => _host.IsTranslationPaused;

    public string TranslationStateText => _host.IsTranslationPaused
        ? "Translation paused"
        : "Translation active";

    /// <summary>Single-line state mirrored by the tray tooltip and menu status item.</summary>
    public string TrayStatusText
    {
        get
        {
            var emulation = _host.IsEmulationStarted
                ? $"Emulating {_host.EmulationManager.Slots.Count} controller(s)"
                : "Emulation stopped";
            var capture = _host.IsInputRunning ? "Capture on" : "Capture off";
            var activeProfile = _host.ActiveGameProfile is { } profile ? $" | Profile: {profile.Name}" : string.Empty;
            var paused = _host.IsTranslationPaused ? " | Paused" : string.Empty;
            var pending = Integrations.PendingRequests.Count;
            var approvals = pending > 0 ? $" | Approvals: {pending}" : string.Empty;
            return $"{emulation} | {capture}{activeProfile}{paused}{approvals}";
        }
    }

    public int DiagnosticsRefreshIntervalMs =>
        _diagnosticsTimer is not null
            ? (int)Math.Round(_diagnosticsTimer.Interval.TotalMilliseconds)
            : _diagnosticsIntervalMs;

    public string CaptureStatusText => _isInputRunning ? "Input capture running" : "Input capture stopped";

    public string EmulationStatusText => _isEmulationStarted
        ? $"Emulating {Slots.Count} controller(s)"
        : "Emulation stopped";

    public bool CanStartEmulation => !_isEmulationStarted;

    public bool CanStopEmulation => _isEmulationStarted;

    public bool CanStartCapture => !_isInputRunning;

    public bool CanStopCapture => _isInputRunning;

    public bool CanEditSlots => !_isEmulationStarted;

    public int SlotCapacity => MaxSlots;

    public string SlotCountText => Slots.Count == 1 ? "1 slot configured" : $"{Slots.Count} slots configured";

    public bool HasSlots => Slots.Count > 0;

    public string StatusMessage => _statusMessage;

    public bool IsStatusError => _isStatusError;

    /// <summary>Latest result of registering configured hotkeys with Windows.</summary>
    public string HotkeyStatusText => _hotkeyStatusText;

    public void SetHotkeyStatus(string text)
    {
        _hotkeyStatusText = string.IsNullOrWhiteSpace(text)
            ? "Global hotkeys register when the main window is ready."
            : text;
        OnPropertyChanged(nameof(HotkeyStatusText));
    }

    public string DiagnosticsUpdatedText { get; private set; } = "No snapshot yet";

    public string DiagInputCapture => _diagnostics is null ? "—" : _diagnostics.InputRunning ? "Running" : "Stopped";

    public string DiagEmulation => _diagnostics is null ? "—" : _diagnostics.EmulationStarted ? "Started" : "Stopped";

    public string DiagActiveProfile => string.IsNullOrWhiteSpace(_diagnostics?.ActiveGameProfile)
        ? "None"
        : _diagnostics!.ActiveGameProfile!;

    public string DiagSlotCount => _diagnostics?.SlotCount.ToString() ?? "0";

    public string DiagPipelineMode => _diagnostics is null
        ? "—"
        : _diagnostics.Pipeline.IsAsyncPipeline ? "Asynchronous bounded channel" : "Synchronous";

    public string DiagQueuedEvents => _diagnostics?.Pipeline.QueuedEvents.ToString() ?? "0";

    public string DiagProcessedEvents => _diagnostics?.Pipeline.ProcessedEvents.ToString() ?? "0";

    public string DiagDroppedEvents => _diagnostics?.Pipeline.DroppedEvents.ToString() ?? "0";

    public string DiagBackpressureDrops => _diagnostics?.Pipeline.BackpressureDrops.ToString() ?? "0";

    public string DiagMovementDrops => _diagnostics?.Pipeline.MovementDrops.ToString() ?? "0";

    public string DiagReconciledEvents => _diagnostics?.Pipeline.ReconciledEvents.ToString() ?? "0";

    public string DiagQueueHighWaterMark => _diagnostics?.Pipeline.QueueHighWaterMark.ToString() ?? "0";

    public string DiagTranslationLatency => _diagnostics is { } latency
        ? string.Create(
            CultureInfo.InvariantCulture,
            $"{latency.Pipeline.AverageTranslationToOutputMs:0.00} ms avg · {latency.Pipeline.P95TranslationToOutputMs:0.00} ms p95 · {latency.Pipeline.MaxTranslationToOutputMs:0.00} ms max")
        : "—";

    public string DiagStuckKeyReleases => _diagnostics?.Pipeline.StuckKeyReleases.ToString() ?? "0";

    public string DiagPendingReconnects => _diagnostics?.Pipeline.PendingReconnectSlots.ToString() ?? "0";

    public string DiagTrackedPressedKeys => _diagnostics?.Pipeline.TrackedPressedKeys.ToString() ?? "0";

    public string DiagActiveMacros => _diagnostics?.Pipeline.ActiveMacros.ToString() ?? "0";

    public string DiagMacroSteps => _diagnostics?.Pipeline.MacroStepsExecuted.ToString() ?? "0";

    public string DiagRawInputSummary => _diagnostics?.RawInput is { } raw
        ? $"{raw.KeyboardCount} keyboard(s), {raw.MouseCount} mouse/mice · {raw.InputPackets} packet(s)"
        : "Raw Input diagnostics unavailable";

    public string DiagRawInputEvents => _diagnostics?.RawInput is { } raw
        ? $"Keyboard events {raw.KeyboardEvents} · mouse events {raw.MouseEvents} · device changes {raw.DeviceChangeEvents}"
        : "—";

    public string DiagRawInputFiltering => _diagnostics?.RawInput is { } raw
        ? $"Duplicates filtered {raw.DuplicateEventsFiltered} · malformed packets {raw.MalformedPackets}"
        : "—";

    public string DiagMaskingAvailability => _diagnostics is null
        ? "—"
        : !_diagnostics.MaskingAvailable
            ? "Proxy not available"
            : "Proxy available";

    public string DiagMaskingProxy => string.IsNullOrWhiteSpace(_diagnostics?.MaskingProxyPath)
        ? "Not found"
        : _diagnostics!.MaskingProxyPath!;

    public string DiagMaskingRuleCount => _diagnostics?.MaskingRuleCount.ToString() ?? "0";

    /// <summary>
    /// Opts in to recording requested and emitted circular-motion stick positions. Off by
    /// default; toggling either way clears the bounded in-memory buffer.
    /// </summary>
    public bool CircularDiagnosticsEnabled
    {
        get => _circularDiagnosticsEnabled;
        set
        {
            if (_disposed || _circularDiagnosticsEnabled == value)
            {
                return;
            }

            _circularDiagnosticsEnabled = value;
            _host.SetCircularDiagnosticsEnabled(value);
            _host.AnalogRuntime.ClearCircularDiagnostics();
            OnPropertyChanged();
            OnPropertyChanged(nameof(DiagCircularDiagnostics));
        }
    }

    public string DiagCircularDiagnostics =>
        $"{_host.AnalogRuntime.GetCircularDiagnostics().Count} sample(s) recorded (bounded to 4096; session only)";

    /// <summary>
    /// Called once by the application after the main window is shown: starts input capture
    /// (which also performs initial device assignment and game profile polling).
    /// </summary>
    public void Initialize()
    {
        if (_disposed)
        {
            return;
        }

        StartDiagnosticsTimer();
        RefreshFromHost();
        // Reflect the bridge state only; auto-start is owned by the host when emulation starts.
        Integrations.Refresh();

        if (!_settingsService.Current.Input.StartCaptureOnStartup)
        {
            SetStatus("Input capture is set to stay off at startup. Use Start Capture when ready.");
            RefreshFromHost();
            return;
        }

        if (!_host.IsInputRunning)
        {
            try
            {
                _host.Start();
                _logger.LogInformation("Input capture started automatically");
            }
            catch (Exception exception)
            {
                _logger.LogError(exception, "Starting input capture automatically failed");
                SetStatus($"Starting input capture failed: {exception.Message}", true);
            }
        }

        if (_host.LastPresetError is { Length: > 0 } presetError)
        {
            SetStatus(presetError, true);
        }
        else if (_host.LastProfileError is { Length: > 0 } profileError)
        {
            SetStatus(profileError, true);
        }
        else if (_host.IsInputRunning)
        {
            SetStatus("Input capture is running. Assign input devices to each slot, then start emulation.");
        }

        RefreshFromHost();
    }

    /// <summary>
    /// Checks the release feed once after startup when <c>Update.CheckOnStartup</c> is enabled.
    /// Called explicitly by the shell after <see cref="Initialize"/> so tests never hit the
    /// network. Failures are logged quietly; a newer release updates the Install &amp; Update
    /// page, the status line and raises <see cref="UpdateAvailableRaised"/> for the tray.
    /// </summary>
    public async Task CheckForUpdatesOnStartupAsync(CancellationToken cancellationToken = default)
    {
        if (_disposed || !_settingsService.Current.Update.CheckOnStartup)
        {
            return;
        }

        var channel = UpdateChannels.ParseOrDefault(_settingsService.Current.Update.Channel);
        var versionText = AboutViewModel.ResolveBuildVersion();
        var plus = versionText.IndexOf('+');
        if (plus >= 0)
        {
            versionText = versionText[..plus];
        }

        var current = SemanticVersion.TryParse(versionText, out var parsed)
            ? parsed
            : SemanticVersion.Parse("0.0.0");
        UpdateCheckResult result;
        try
        {
            result = await _updateService
                .CheckForUpdatesAsync(current, channel, cancellationToken: cancellationToken)
                .ConfigureAwait(false);
        }
        catch (Exception exception) when (exception is not (OutOfMemoryException or StackOverflowException))
        {
            _logger.LogWarning(exception, "Startup update check failed");
            return;
        }

        _dispatch(() =>
        {
            if (_disposed)
            {
                return;
            }

            Updates.ApplyCheckResult(result);
            if (result.IsUpdateAvailable && result.Latest is { } latest)
            {
                _logger.LogInformation("Update available: Bread {Version} on the {Channel} channel", latest.Version, channel);
                SetStatus(result.Message);
                UpdateAvailableRaised?.Invoke(this, result.Message);
            }
            else if (!result.Success)
            {
                _logger.LogWarning("Startup update check failed: {Message}", result.Message);
            }
        });
    }

    /// <summary>Refreshes all host-dependent properties; must run on the UI thread.</summary>
    public void RefreshFromHost()
    {
        if (_disposed)
        {
            return;
        }

        SyncSlots();

        _isInputRunning = _host.IsInputRunning;
        _isEmulationStarted = _host.IsEmulationStarted;
        OnPropertyChanged(nameof(IsInputRunning));
        OnPropertyChanged(nameof(IsEmulationStarted));
        OnPropertyChanged(nameof(CaptureStatusText));
        OnPropertyChanged(nameof(EmulationStatusText));
        OnPropertyChanged(nameof(CanStartEmulation));
        OnPropertyChanged(nameof(CanStopEmulation));
        OnPropertyChanged(nameof(CanStartCapture));
        OnPropertyChanged(nameof(CanStopCapture));
        OnPropertyChanged(nameof(CanEditSlots));
        OnPropertyChanged(nameof(SlotCountText));
        OnPropertyChanged(nameof(HasSlots));
        OnPropertyChanged(nameof(IsDriverInstalled));
        OnPropertyChanged(nameof(IsDriverMissing));
        OnPropertyChanged(nameof(IsTranslationPaused));
        OnPropertyChanged(nameof(TranslationStateText));
        OnPropertyChanged(nameof(TrayStatusText));
        OnPropertyChanged(nameof(DiagnosticsRefreshIntervalMs));

        GameProfiles.RefreshActiveState();
        Masking.RefreshStatus();
        Integrations.Refresh();
        Devices.RefreshFromHost();
        ControllerTesting.RefreshNow();
        Presets.RefreshTargetsFromHost();
        VisualMapper.RefreshTargetOptions();
        RefreshDiagnostics();
        RaiseCommandStates();
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;

        if (_diagnosticsTimer is not null)
        {
            _diagnosticsTimer.Stop();
            _diagnosticsTimer.Tick -= OnDiagnosticsTimerTick;
            _diagnosticsTimer = null;
        }

        Updates.Dispose();
        if (_ownsUpdateService)
        {
            _updateService.Dispose();
        }

        Lab.Dispose();
        LabService.Dispose();
        Integrations.PropertyChanged -= OnIntegrationsPropertyChanged;
        Integrations.Dispose();
        _host.StateChanged -= OnHostStateChanged;
        _host.PresetsChanged -= OnHostPresetsChanged;
        _host.ProfilesChanged -= OnHostProfilesChanged;
        _host.DeviceAssignmentsChanged -= OnHostDeviceAssignmentsChanged;
        _host.PresetLoadFailed -= OnHostPresetLoadFailed;
        _host.PropertyChanged -= OnHostPropertyChanged;
        _settingsService.Changed -= OnSettingsSaved;
        Setup.Completed -= OnSetupCompleted;
        Setup.Dispose();
        Presets.PresetsChanged -= OnPresetsChanged;
        Presets.MappingProfileCopied -= OnMappingProfileCopied;
        Presets.Dispose();
        VisualMapper.PresetsChanged -= OnVisualMapperPresetsChanged;
        _logHub.LogAdded -= OnLogAdded;

        VisualMapper.Dispose();
        AnalogLab.Dispose();
        Trajectories.Dispose();
        Timeline.Dispose();
        Macros.Dispose();
        Devices.Dispose();
        ControllerTesting.Dispose();

        foreach (var slot in Slots)
        {
            slot.Dispose();
        }

        Slots.Clear();
        GC.SuppressFinalize(this);
    }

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

    private void SyncSlots()
    {
        var wanted = new List<SlotViewModel>();
        foreach (var hostSlot in _host.EmulationManager.Slots)
        {
            var existing = Slots.FirstOrDefault(slot => ReferenceEquals(slot.Slot, hostSlot));
            existing ??= new SlotViewModel(_host, hostSlot, _dispatch, SetStatus);
            wanted.Add(existing);
        }

        foreach (var old in Slots.Where(slot => !wanted.Contains(slot)).ToArray())
        {
            Slots.Remove(old);
            old.Dispose();
        }

        for (var index = 0; index < wanted.Count; index++)
        {
            var target = wanted[index];
            if (index < Slots.Count && ReferenceEquals(Slots[index], target))
            {
                continue;
            }

            var currentIndex = Slots.IndexOf(target);
            if (currentIndex >= 0)
            {
                Slots.Move(currentIndex, index);
            }
            else
            {
                Slots.Insert(index, target);
            }
        }

        foreach (var slot in Slots)
        {
            slot.RefreshFromHost();
        }
    }

    private void OnIntegrationsPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (_disposed || e.PropertyName != nameof(IntegrationsViewModel.HasPendingRequests))
        {
            return;
        }

        // IntegrationsViewModel raises its property changes on the dispatched UI thread.
        OnPropertyChanged(nameof(TrayStatusText));
        var count = Integrations.PendingRequests.Count;
        var previous = _lastPendingApprovalCount;
        _lastPendingApprovalCount = count;
        if (count <= previous || count == 0)
        {
            return;
        }

        var first = Integrations.PendingRequests[0];
        var message = count == 1
            ? $"{first.ClientName} ({first.ClientId}) is waiting for approval. Open Bread's Integrations page to approve or deny it."
            : $"{count} clients are waiting for approval. Open Bread's Integrations page to review them.";
        PendingApprovalRaised?.Invoke(this, message);
    }

    private void OnHostStateChanged(object? sender, EventArgs e) =>
        _dispatch(() =>
        {
            if (!_disposed)
            {
                RefreshFromHost();
            }
        });

    private void OnHostPresetsChanged(object? sender, EventArgs e) =>
        _dispatch(() =>
        {
            if (_disposed)
            {
                return;
            }

            Presets.RefreshFromHost();
            VisualMapper.RefreshCircularPresets();
            GameProfiles.RefreshPresetOptions();
            RefreshFromHost();
        });

    private void OnHostProfilesChanged(object? sender, EventArgs e) =>
        _dispatch(() =>
        {
            if (_disposed)
            {
                return;
            }

            GameProfiles.RefreshFromHost();
            RefreshFromHost();
        });

    private void OnHostDeviceAssignmentsChanged(object? sender, EventArgs e) =>
        _dispatch(() =>
        {
            if (!_disposed)
            {
                Devices.RefreshFromHost();
            }
        });

    private void OnHostPresetLoadFailed(object? sender, PresetLoadFailedEventArgs e)
    {
        _dispatch(() =>
        {
            if (_disposed)
            {
                return;
            }

            SetStatus(
                e.IsBackupCreated
                    ? $"The presets file could not be read. A backup was saved to '{e.BackupFilePath}' and built-in presets were restored."
                    : "The presets file could not be read. Built-in presets were restored.",
                true);
        });
    }

    private void OnHostPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName is not (nameof(BreadHost.SelectedSlot)
            or nameof(BreadHost.ActiveMappingProfile)
            or nameof(BreadHost.SelectedPreset)))
        {
            return;
        }

        _dispatch(() =>
        {
            if (_disposed)
            {
                return;
            }

            // Visual Mapper subscribes to the host directly; the Presets editor only needs its
            // target pickers reconciled, never a discard prompt (RefreshTargetsFromHost is silent).
            Presets.RefreshTargetsFromHost();
        });
    }

    private void OnMappingProfileCopied(object? sender, EventArgs e) =>
        _dispatch(() =>
        {
            if (_disposed)
            {
                return;
            }

            // The Presets tab rewrote the active profile in place; rebuild the Visual Mapper
            // editor from that same profile object so both tabs stay on one model.
            VisualMapper.RefreshAfterExternalProfileUpdate();
            RefreshFromHost();
        });

    private void OnVisualMapperPresetsChanged(object? sender, EventArgs e) =>
        _dispatch(() =>
        {
            if (_disposed)
            {
                return;
            }

            // Saving the Visual Mapper profile can sync bindings back into the selected custom
            // preset, so the Presets tab, circular picker and game-profile pickers all refresh.
            Presets.RefreshFromHost();
            VisualMapper.RefreshCircularPresets();
            GameProfiles.RefreshPresetOptions();
            foreach (var slot in Slots)
            {
                slot.RefreshFromHost();
            }
        });

    private void OnPresetsChanged(object? sender, EventArgs e) =>
        _dispatch(() =>
        {
            if (_disposed)
            {
                return;
            }

            // Presets created, renamed or removed in the Presets tab must show up in the
            // slot preset pickers, the Visual Mapper circular preset picker and game profiles.
            VisualMapper.RefreshCircularPresets();
            GameProfiles.RefreshPresetOptions();
            foreach (var slot in Slots)
            {
                slot.RefreshFromHost();
            }
        });

    private void OnLogAdded(object? sender, LogEntry entry) =>
        _dispatch(() =>
        {
            if (_disposed)
            {
                return;
            }

            LogEntries.Add(entry);
            while (LogEntries.Count > MaxLogEntries)
            {
                LogEntries.RemoveAt(0);
            }
        });

    private void SetStatus(string message, bool isError = false)
    {
        _dispatch(() =>
        {
            if (_disposed)
            {
                return;
            }

            _statusMessage = message ?? string.Empty;
            _isStatusError = isError;
            OnPropertyChanged(nameof(StatusMessage));
            OnPropertyChanged(nameof(IsStatusError));
            if (isError && !string.IsNullOrWhiteSpace(_statusMessage))
            {
                CriticalErrorRaised?.Invoke(this, _statusMessage);
            }
        });
    }

    /// <summary>
    /// Switches the shell between Simple and Expert, persisting the choice. Returns false when
    /// the save fails; the current mode is left untouched in that case. Changing mode raises
    /// <see cref="NavigationRequested"/> with the new mode's landing page.
    /// </summary>
    public bool SetUiMode(string mode)
    {
        if (_disposed)
        {
            return false;
        }

        var normalized = string.Equals(mode, AppSettings.UiModeSimple, StringComparison.OrdinalIgnoreCase)
            ? AppSettings.UiModeSimple
            : AppSettings.UiModeExpert;
        if (string.Equals(_settingsService.Current.General.UiMode, normalized, StringComparison.Ordinal))
        {
            return true;
        }

        var candidate = _settingsService.Current.Clone();
        candidate.General.UiMode = normalized;
        var result = _settingsService.Save(candidate, _host);
        if (!result.Success)
        {
            SetStatus(result.Message, true);
            return false;
        }

        // SettingsService.Changed ran ApplySettingsSnapshot synchronously during Save, which
        // updated the mode properties and raised the landing-page navigation request.
        SetStatus(IsSimpleMode
            ? "Simple mode on. Everyday pages only."
            : "Expert mode on. Every page is available.");
        return true;
    }

    private void OnSettingsSaved(object? sender, AppSettings settings) => ApplySettingsSnapshot(settings);

    private void ApplySettingsSnapshot(AppSettings settings)
    {
        if (_disposed)
        {
            return;
        }

        _diagnosticsIntervalMs = settings.Diagnostics.RefreshIntervalMs;
        if (_diagnosticsTimer is not null)
        {
            _diagnosticsTimer.Interval = TimeSpan.FromMilliseconds(_diagnosticsIntervalMs);
        }

        if (_isDeveloperModeEnabled != settings.Diagnostics.DeveloperMode)
        {
            _isDeveloperModeEnabled = settings.Diagnostics.DeveloperMode;
            OnPropertyChanged(nameof(IsDeveloperModeEnabled));
        }

        var wasSimple = _isSimpleMode;
        _isSimpleMode = IsSimpleMode;
        OnPropertyChanged(nameof(DiagnosticsRefreshIntervalMs));
        OnPropertyChanged(nameof(IsSimpleMode));
        OnPropertyChanged(nameof(IsExpertMode));
        if (wasSimple != _isSimpleMode)
        {
            NavigationRequested?.Invoke(this, _isSimpleMode ? HomeNavigationKey : ControllersNavigationKey);
        }

        Updates.RefreshSettings();
        RefreshFromHost();
        SettingsApplied?.Invoke(this, settings);
    }

    /// <summary>
    /// Executes a global hotkey action. Every action is safe to trigger while emulation is
    /// stopped; exceptions are logged instead of escaping the window message hook.
    /// </summary>
    public void HandleHotkeyAction(HotkeyAction action)
    {
        if (_disposed)
        {
            return;
        }

        try
        {
            switch (action)
            {
                case HotkeyAction.ToggleEmulation:
                    ToggleEmulationFromUi();
                    break;
                case HotkeyAction.PauseTranslation:
                    TogglePauseTranslationFromUi();
                    break;
                case HotkeyAction.EmergencyStop:
                    EmergencyStopFromUi();
                    break;
                case HotkeyAction.NextPreset:
                    StepPreset(1);
                    break;
                case HotkeyAction.PreviousPreset:
                    StepPreset(-1);
                    break;
                case HotkeyAction.NextSlot:
                    StepSlot(1);
                    break;
                case HotkeyAction.ToggleMasking:
                    ToggleMaskingFromUi();
                    break;
                case HotkeyAction.CancelMacros:
                    CancelMacrosFromUi();
                    break;
                case HotkeyAction.ToggleWindow:
                    ToggleWindowRequested?.Invoke(this, EventArgs.Empty);
                    break;
            }
        }
        catch (Exception exception)
        {
            _logger.LogError(exception, "Hotkey action {Action} failed", action);
            SetStatus($"Hotkey action failed: {exception.Message}", true);
        }
    }

    /// <summary>Starts emulation when stopped, otherwise stops it (tray/hotkey entry point).</summary>
    public void ToggleEmulationFromUi()
    {
        if (_host.IsEmulationStarted)
        {
            StopEmulation();
        }
        else
        {
            StartEmulation();
        }
    }

    /// <summary>Stops emulation and releases all virtual controls (tray entry point).</summary>
    public void StopEmulationFromUi()
    {
        if (_host.IsEmulationStarted)
        {
            StopEmulation();
        }
    }

    /// <summary>Pauses or resumes translation while emulation is running.</summary>
    public void TogglePauseTranslationFromUi()
    {
        if (!_host.IsEmulationStarted)
        {
            SetStatus("Translation was not paused because emulation is stopped.");
            return;
        }

        var pause = !_host.IsTranslationPaused;
        _host.SetTranslationPaused(pause);
        SetStatus(pause
            ? "Translation paused; virtual controls were released."
            : "Translation resumed.");
        RefreshFromHost();
    }

    /// <summary>Emergency stop: cancels macros, stops emulation and releases every control.</summary>
    public void EmergencyStopFromUi()
    {
        var wasEmulating = _host.EmergencyStop();
        SetStatus(wasEmulating
            ? "Emergency stop: emulation stopped and all virtual controls were released."
            : "Emergency stop: emulation was not running.");
        RefreshFromHost();
    }

    /// <summary>Switches the selected slot to the next or previous preset in the preset list.</summary>
    public void StepPreset(int delta)
    {
        if (_host.SelectAdjacentPreset(delta))
        {
            var name = _host.SelectedSlot is { } slot
                ? _host.EmulationManager.Slots.FirstOrDefault(candidate => candidate.SlotNumber == slot)?.Preset?.Name
                : null;
            SetStatus($"Preset switched to {name ?? "the next preset"}.");
        }
        else
        {
            SetStatus("No preset was available to switch to.");
        }

        RefreshFromHost();
    }

    /// <summary>Switches the selected controller slot to the next configured slot.</summary>
    public void StepSlot(int delta)
    {
        if (_host.SelectAdjacentSlot(delta))
        {
            SetStatus($"Selected controller slot #{_host.SelectedSlot}.");
        }
        else
        {
            SetStatus("No other controller slot is configured.");
        }

        RefreshFromHost();
    }

    /// <summary>Suspends active masking rules or re-applies them.</summary>
    public void ToggleMaskingFromUi()
    {
        if (_host.ToggleMasking())
        {
            SetStatus(_host.IsMaskingSuspended
                ? "Masking suspended; configured rules are kept for re-apply."
                : "Masking rules re-applied.");
        }
        else
        {
            SetStatus("Masking is unavailable, has no rules, or could not be re-applied.", true);
        }

        RefreshFromHost();
    }

    /// <summary>Cancels every running macro.</summary>
    public void CancelMacrosFromUi()
    {
        if (_host.CancelActiveMacro(null))
        {
            SetStatus("Running macros cancelled.");
        }
        else
        {
            SetStatus("No macro is running.");
        }

        RefreshFromHost();
    }

    /// <summary>
    /// Applies the persisted setup scenario to the host and opens the first-run wizard when
    /// setup has never been completed. Called once by the shell after <see cref="Initialize"/>.
    /// </summary>
    public void ApplySetupOnStartup()
    {
        if (_disposed)
        {
            return;
        }

        var setup = _settingsService.Current.Setup;
        try
        {
            _host.SetGamepadPassthrough(string.Equals(
                setup.Scenario,
                SetupPreferences.ScenarioGamepadPassthrough,
                StringComparison.Ordinal));
        }
        catch (Exception exception)
        {
            _logger.LogWarning(exception, "Applying the persisted gamepad passthrough scenario failed");
        }

        if (!setup.Completed)
        {
            Setup.OpenForFirstRun();
        }
    }

    private void OnSetupCompleted(object? sender, SetupCompletedEventArgs e)
    {
        _dispatch(() =>
        {
            if (_disposed)
            {
                return;
            }

            var passthrough = string.Equals(
                _settingsService.Current.Setup.Scenario,
                SetupPreferences.ScenarioGamepadPassthrough,
                StringComparison.Ordinal);
            RefreshFromHost();

            if (e.StartEmulation && !_host.IsEmulationStarted)
            {
                StartEmulation();
            }

            // A failed start keeps StartEmulation's error status; completion only lands when
            // no start was requested or emulation actually started.
            if (!e.StartEmulation || _host.IsEmulationStarted)
            {
                SetStatus(passthrough
                    ? "Setup complete. Gamepad passthrough is on."
                    : "Setup complete. You can start emulation whenever you're ready.");
            }

            if (e.OpenControllerTesting)
            {
                RequestNavigation(ShellNavigationKeyControllerTesting);
            }
        });
    }

    private const string ShellNavigationKeyControllerTesting = "ControllerTesting";

    private void StartEmulation()
    {
        try
        {
            _host.StartEmulation();
            _logger.LogInformation("Emulation started for {SlotCount} slot(s)", Slots.Count);
            SetStatus($"Emulation started for {Slots.Count} controller(s).");
        }
        catch (VirtualBusNotInstalledException exception)
        {
            _logger.LogError(exception, "Starting emulation failed: the virtual controller driver is not installed");
            SetStatus(
                "The virtual controller driver is not installed. Use Install driver above (administrator required), then start emulation again.",
                true);
        }
        catch (Exception exception)
        {
            _logger.LogError(exception, "Starting emulation failed");
            SetStatus($"Starting emulation failed: {exception.Message}", true);
        }

        RefreshFromHost();
    }

    private void InstallDriver()
    {
        if (_host.IsVirtualControllerDriverInstalled)
        {
            SetStatus("The virtual controller driver is already installed.");
            RefreshFromHost();
            return;
        }

        try
        {
            SetStatus("Installing the virtual controller driver. Confirm the administrator prompt...");
            var installerSucceeded = _installDriver();
            _host.RefreshVirtualControllerDriverState();
            if (_host.IsVirtualControllerDriverInstalled)
            {
                _logger.LogInformation("Virtual controller driver installed");
                SetStatus("Virtual controller driver installed. You can start emulation now.");
            }
            else
            {
                _logger.LogWarning("Virtual controller driver installation did not complete");
                SetStatus(
                    installerSucceeded
                        ? "The virtual controller driver is still not available. Try again as administrator."
                        : "Driver installation was cancelled or failed. The virtual controller driver is required once before emulation can start.",
                    true);
            }
        }
        catch (Exception exception)
        {
            _logger.LogError(exception, "Installing the virtual controller driver failed");
            SetStatus($"Installing the virtual controller driver failed: {exception.Message}", true);
        }

        RefreshFromHost();
    }

    private void StopEmulation()
    {
        try
        {
            _host.StopEmulation();
            _logger.LogInformation("Emulation stopped");
            SetStatus(_host.IsInputRunning
                ? "Emulation stopped; input capture is still running."
                : "Emulation stopped.");
        }
        catch (Exception exception)
        {
            _logger.LogError(exception, "Stopping emulation failed");
            SetStatus($"Stopping emulation failed: {exception.Message}", true);
        }

        RefreshFromHost();
    }

    private void StartCapture()
    {
        try
        {
            _host.Start();
            _logger.LogInformation("Input capture started");
            SetStatus("Input capture started.");
        }
        catch (Exception exception)
        {
            _logger.LogError(exception, "Starting input capture failed");
            SetStatus($"Starting input capture failed: {exception.Message}", true);
        }

        RefreshFromHost();
    }

    private void StopCapture()
    {
        var wasEmulating = _host.IsEmulationStarted;
        try
        {
            _host.Stop();
            _logger.LogInformation("Input capture stopped");
            SetStatus(wasEmulating
                ? "Input capture stopped and emulation was stopped."
                : "Input capture stopped.");
        }
        catch (Exception exception)
        {
            _logger.LogError(exception, "Stopping input capture failed");
            SetStatus($"Stopping input capture failed: {exception.Message}", true);
        }

        RefreshFromHost();
    }

    private void AddSlot()
    {
        try
        {
            if (_host.AddSlot())
            {
                SetStatus($"Slot added. {Slots.Count} of {MaxSlots} slot(s) configured.");
            }
            else
            {
                SetStatus($"The maximum of {MaxSlots} slot(s) is already configured.", true);
            }
        }
        catch (Exception exception)
        {
            SetStatus($"Adding a slot failed: {exception.Message}", true);
        }

        RefreshFromHost();
    }

    private void RemoveSlot()
    {
        try
        {
            if (_host.RemoveSlot())
            {
                SetStatus($"Last slot removed. {Slots.Count} slot(s) remain.");
            }
            else
            {
                SetStatus("At least one slot must remain.", true);
            }
        }
        catch (Exception exception)
        {
            SetStatus($"Removing a slot failed: {exception.Message}", true);
        }

        RefreshFromHost();
    }

    private void AutoAssignDevices()
    {
        try
        {
            _host.AutoAssignDevices();
            RefreshFromHost();
            var assigned = Slots.Count(slot => slot.Slot.Keyboard.DeviceID != 0 || slot.Slot.Mouse.DeviceID != 0);
            SetStatus($"Free keyboards and mice were assigned to empty slots ({assigned} of {Slots.Count} slot(s) have a device).");
        }
        catch (Exception exception)
        {
            SetStatus($"Auto-assigning input devices failed: {exception.Message}", true);
        }
    }

    private void RefreshDiagnostics()
    {
        if (_disposed)
        {
            return;
        }

        try
        {
            _diagnostics = _host.GetDiagnostics();
            DiagnosticsUpdatedText = $"Updated {DateTime.Now:HH:mm:ss}";
        }
        catch (Exception exception)
        {
            _logger.LogWarning(exception, "Capturing diagnostics failed");
            return;
        }

        try
        {
            Lab.Update(LabService.Sample(_isDeveloperModeEnabled));
        }
        catch (Exception exception)
        {
            _logger.LogWarning(exception, "Sampling the diagnostics laboratory failed");
        }

        OnPropertyChanged(nameof(DiagnosticsUpdatedText));
        OnPropertyChanged(nameof(DiagInputCapture));
        OnPropertyChanged(nameof(DiagEmulation));
        OnPropertyChanged(nameof(DiagActiveProfile));
        OnPropertyChanged(nameof(DiagSlotCount));
        OnPropertyChanged(nameof(DiagPipelineMode));
        OnPropertyChanged(nameof(DiagQueuedEvents));
        OnPropertyChanged(nameof(DiagProcessedEvents));
        OnPropertyChanged(nameof(DiagDroppedEvents));
        OnPropertyChanged(nameof(DiagBackpressureDrops));
        OnPropertyChanged(nameof(DiagMovementDrops));
        OnPropertyChanged(nameof(DiagReconciledEvents));
        OnPropertyChanged(nameof(DiagQueueHighWaterMark));
        OnPropertyChanged(nameof(DiagTranslationLatency));
        OnPropertyChanged(nameof(DiagStuckKeyReleases));
        OnPropertyChanged(nameof(DiagPendingReconnects));
        OnPropertyChanged(nameof(DiagTrackedPressedKeys));
        OnPropertyChanged(nameof(DiagActiveMacros));
        OnPropertyChanged(nameof(DiagMacroSteps));
        OnPropertyChanged(nameof(DiagRawInputSummary));
        OnPropertyChanged(nameof(DiagRawInputEvents));
        OnPropertyChanged(nameof(DiagRawInputFiltering));
        OnPropertyChanged(nameof(DiagMaskingAvailability));
        OnPropertyChanged(nameof(DiagMaskingProxy));
        OnPropertyChanged(nameof(DiagMaskingRuleCount));
        OnPropertyChanged(nameof(DiagCircularDiagnostics));
    }

    private void ClearCircularDiagnostics()
    {
        if (_disposed)
        {
            return;
        }

        _host.AnalogRuntime.ClearCircularDiagnostics();
        OnPropertyChanged(nameof(DiagCircularDiagnostics));
    }

    private void ClearLogs()
    {
        _logHub.Clear();
        LogEntries.Clear();
        SetStatus("Activity log cleared.");
    }

    private void StartDiagnosticsTimer()
    {
        if (_diagnosticsTimer is not null)
        {
            return;
        }

        var dispatcher = System.Windows.Application.Current?.Dispatcher;
        if (dispatcher is null)
        {
            return;
        }

        _diagnosticsTimer = new DispatcherTimer(DispatcherPriority.Background, dispatcher)
        {
            Interval = TimeSpan.FromMilliseconds(_diagnosticsIntervalMs)
        };
        _diagnosticsTimer.Tick += OnDiagnosticsTimerTick;
        _diagnosticsTimer.Start();
    }

    private void OnDiagnosticsTimerTick(object? sender, EventArgs e)
    {
        if (!_disposed)
        {
            RefreshDiagnostics();
        }
    }

    private void RaiseCommandStates()
    {
        StartEmulationCommand.RaiseCanExecuteChanged();
        StopEmulationCommand.RaiseCanExecuteChanged();
        StartCaptureCommand.RaiseCanExecuteChanged();
        StopCaptureCommand.RaiseCanExecuteChanged();
        AddSlotCommand.RaiseCanExecuteChanged();
        RemoveSlotCommand.RaiseCanExecuteChanged();
        AutoAssignDevicesCommand.RaiseCanExecuteChanged();
        InstallDriverCommand.RaiseCanExecuteChanged();
    }
}
