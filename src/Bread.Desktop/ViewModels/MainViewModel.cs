namespace Bread.Desktop.ViewModels;

using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Globalization;
using System.Windows.Threading;
using Bread.Application;
using Bread.Application.Logging;
using Bread.Core.Common;
using Bread.Core.Emulation;
using Bread.Core.Input;
using Bread.Core.Services;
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
    private readonly ILogger<MainViewModel> _logger;
    private BreadDiagnostics? _diagnostics;
    private DispatcherTimer? _diagnosticsTimer;
    private string _statusMessage = "Ready.";
    private bool _isStatusError;
    private bool _isInputRunning;
    private bool _isEmulationStarted;
    private bool _circularDiagnosticsEnabled;
    private bool _disposed;

    public MainViewModel(
        BreadHost host,
        LogHub logHub,
        Action<Action>? dispatch = null,
        Func<bool>? installDriver = null,
        Func<string, bool>? confirmDiscard = null)
    {
        _host = host ?? throw new ArgumentNullException(nameof(host));
        _logHub = logHub ?? throw new ArgumentNullException(nameof(logHub));
        _dispatch = dispatch ?? DefaultDispatch;
        _installDriver = installDriver ?? (() => DriverInstallation.Install(_host));
        _logger = logHub.CreateLogger<MainViewModel>();
        var discardPrompt = confirmDiscard ?? (_ => true);

        // One shared editor instance keeps the Presets tab and the Visual Mapper tab editing
        // the exact same preset circular-motion/full-rotation settings.
        var circularEditor = new PresetCircularMotionViewModel(host);
        Presets = new PresetsViewModel(host, SetStatus, circularEditor, discardPrompt);
        GameProfiles = new GameProfilesViewModel(host, SetStatus);
        Masking = new MaskingViewModel(host, SetStatus);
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

    public VisualMapperViewModel VisualMapper { get; }

    public AnalogLabViewModel AnalogLab { get; }

    public TrajectoryEditorViewModel Trajectories { get; }

    public TimelineViewModel Timeline { get; }

    public MacroStudioViewModel Macros { get; }

    public DeviceAssignmentsViewModel Devices { get; }

    public ControllerTestingViewModel ControllerTesting { get; }

    public AboutViewModel About { get; }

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

    public int MaxSlots => _host.Options.EmulationManagerOptions.MaxSlotsCount;

    public bool IsDriverInstalled => _host.IsVirtualControllerDriverInstalled;

    public bool IsDriverMissing => !IsDriverInstalled;

    public bool IsInputRunning => _isInputRunning;

    public bool IsEmulationStarted => _isEmulationStarted;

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

        GameProfiles.RefreshActiveState();
        Masking.RefreshStatus();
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

        _host.StateChanged -= OnHostStateChanged;
        _host.PresetsChanged -= OnHostPresetsChanged;
        _host.ProfilesChanged -= OnHostProfilesChanged;
        _host.DeviceAssignmentsChanged -= OnHostDeviceAssignmentsChanged;
        _host.PresetLoadFailed -= OnHostPresetLoadFailed;
        _host.PropertyChanged -= OnHostPropertyChanged;
        Presets.PresetsChanged -= OnPresetsChanged;
        Presets.MappingProfileCopied -= OnMappingProfileCopied;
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
        });
    }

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
            SetStatus("Emulation stopped; input capture is still running.");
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
            Interval = TimeSpan.FromSeconds(1)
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
