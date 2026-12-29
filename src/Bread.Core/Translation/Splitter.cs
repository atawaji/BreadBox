namespace Bread.Core.Translation;

using System.Collections.Concurrent;
using System.Diagnostics;
using System.Threading.Channels;
using Bread.Core.Analog;
using Bread.Core.Common;
using Bread.Core.Domain;
using Bread.Core.Emulation;
using Bread.Core.Input;
using Bread.Core.Preset;
using Microsoft.Extensions.Logging;

/// <summary>
/// Translates keyboard/mouse input events into virtual gamepad state using the slot presets.
/// This is the UI-agnostic port of the legacy <c>Splitter</c> model.
/// </summary>
/// <remarks>
/// By default input is decoupled from the capture thread: events are written into a bounded
/// channel and translated by a dedicated worker. Pass <see cref="SplitterOptions.ProcessInputSynchronously"/>
/// (or use the legacy test setup) when deterministic inline translation is required.
/// </remarks>
public sealed class Splitter : ObservableObject, IDisposable
{
    private readonly IInputManager _inputManager;
    private readonly IEmulationManager _emulationManager;
    private readonly ILogger<Splitter>? _logger;
    private readonly SplitterOptions _options;
    private readonly TimeProvider _timeProvider;
    private readonly List<InputDevice> _assignedInputDevices = new();
    private readonly object _processLock = new();
    private readonly Dictionary<(string Device, InputKey Key), bool> _keyStates = new();
    private readonly Dictionary<(string Device, InputKey Key), PressedKeyInfo> _pressedKeys = new();
    private readonly Dictionary<(string Device, InputKey Key), long> _pressOrder = new();
    private readonly List<PendingReconnect> _pendingReconnects = new();
    private readonly Dictionary<IEmulationSlot, MacroEngine> _macroEngines = new();

    private readonly Channel<QueuedInput>? _channel;
    private readonly Channel<QueuedInput>? _movementChannel;
    private readonly SemaphoreSlim? _workSignal;
    private readonly CancellationTokenSource? _workerCts;
    private readonly Task? _workerTask;
    private readonly ITimer? _watchdogTimer;
    private readonly CancellationTokenSource _lifetimeCts = new();
    private readonly SocdResolver _socdResolver = new();
    private readonly MappingEngine _mappingEngine = new();
    private readonly ConcurrentDictionary<string, int> _deviceEpochs = new(StringComparer.Ordinal);
    private readonly object _reconcileSync = new();
    private readonly Dictionary<(string Device, InputKey Key), QueuedInput> _reconciliations = new();
    private readonly LatencySampler _captureToTranslationLatency = new();
    private readonly LatencySampler _translationToOutputLatency = new();

    private long _pressSequence;
    private long _queuedEvents;
    private long _processedEvents;
    private long _droppedEvents;
    private long _stuckKeyReleases;
    private long _queueHighWaterMark;
    private long _backpressureDrops;
    private long _movementDrops;
    private long _reconciledEvents;
    private bool _shouldBlockKeyboards = true;
    private bool _shouldBlockMice;
    private volatile bool _translationPaused;
    private volatile bool _disposed;

    public Splitter(
        IInputManager inputManager,
        IEmulationManager emulationManager,
        ILogger<Splitter>? logger = null,
        SplitterOptions? options = null,
        TimeProvider? timeProvider = null)
    {
        _inputManager = inputManager ?? throw new ArgumentNullException(nameof(inputManager));
        _emulationManager = emulationManager ?? throw new ArgumentNullException(nameof(emulationManager));
        _logger = logger;
        _options = options ?? new SplitterOptions();
        _timeProvider = timeProvider ?? TimeProvider.System;

        if (!_options.ProcessInputSynchronously)
        {
            if (_options.InputQueueCapacity <= 0)
            {
                throw new ArgumentOutOfRangeException(nameof(options), "InputQueueCapacity must be positive.");
            }

            if (_options.MovementQueueCapacity <= 0)
            {
                throw new ArgumentOutOfRangeException(nameof(options), "MovementQueueCapacity must be positive.");
            }

            // Critical key/button transitions and high-frequency mouse movement use
            // separate bounded queues. DropWrite plus per-key reconciliation guarantees a
            // full queue can never silently evict a key-up (or a any other transition).
            _channel = Channel.CreateBounded<QueuedInput>(new BoundedChannelOptions(_options.InputQueueCapacity)
            {
                SingleReader = true,
                SingleWriter = false,
                FullMode = BoundedChannelFullMode.DropWrite,
                AllowSynchronousContinuations = false
            });
            _movementChannel = Channel.CreateBounded<QueuedInput>(new BoundedChannelOptions(_options.MovementQueueCapacity)
            {
                SingleReader = true,
                SingleWriter = false,
                FullMode = BoundedChannelFullMode.DropWrite,
                AllowSynchronousContinuations = false
            });
            // Binary wake signal: coalesces concurrent wakeups and cannot accumulate an
            // unbounded surplus when one wakeup drains many queued events.
            _workSignal = new SemaphoreSlim(0, 1);
            _workerCts = new CancellationTokenSource();
            _workerTask = Task.Run(() => ProcessQueueAsync(_workerCts.Token));

            if (_options.StuckKeyTimeout > TimeSpan.Zero && _options.StuckKeySweepInterval > TimeSpan.Zero)
            {
                _watchdogTimer = _timeProvider.CreateTimer(
                    _ => EnqueueStuckKeyReleases(),
                    state: null,
                    dueTime: _options.StuckKeySweepInterval,
                    period: _options.StuckKeySweepInterval);
            }
        }

        _inputManager.EmergencyStop += OnEmergencyStop;
        _inputManager.EmergencyLeft += OnEmergencyLeft;
        _inputManager.EmergencyRight += OnEmergencyRight;
        _inputManager.InputActivity += OnInputActivity;
        _inputManager.InputDeviceChanged += OnInputDeviceChanged;

        _emulationManager.EmulationStarted += OnEmulationStarted;
        _emulationManager.EmulationStopped += OnEmulationStopped;
        _emulationManager.Slots.CollectionChanged += OnSlotsCollectionChanged;
    }

    public IInputManager InputManager => _inputManager;

    public IEmulationManager EmulationManager => _emulationManager;

    public SplitterOptions Options => _options;

    /// <summary>
    /// Optional host analogue sink. When set, preset stick axes and full-rotation bindings
    /// are routed through the single host-owned analogue runtime instead of writing the
    /// controller output directly.
    /// </summary>
    public IPresetAxisSink? PresetAxisSink { get; set; }

    /// <summary>
    /// Optional host-supplied multi-device matcher. When set it decides whether a physical
    /// device is actively routed to a slot (legacy slot devices plus enabled assignment
    /// bindings). Returns null to fall back to the legacy slot keyboard/mouse match.
    /// </summary>
    public Func<IEmulationSlot, InputDevice, bool>? SlotDeviceMatcher { get; set; }

    /// <summary>
    /// Optional host-supplied device-key resolver. Returns the stable assignment key when the
    /// device is bound through a multi-device assignment so translation can use a distinct
    /// per-device contributor; returns null for legacy slot devices.
    /// </summary>
    public Func<IEmulationSlot, InputDevice, string?>? SlotDeviceKeyResolver { get; set; }

    /// <summary>
    /// Optional host-supplied provider returning every physical device currently routed to
    /// any slot. Used to refresh the block-on-assigned set without the splitter owning the
    /// host's assignment model.
    /// </summary>
    public Func<IEnumerable<InputDevice>>? AssignedDeviceProvider { get; set; }

    /// <summary>Rebuilds the set of assigned physical devices after host assignment changes.</summary>
    public void RefreshAssignedDevices()
    {
        lock (_processLock)
        {
            _assignedInputDevices.Clear();
            foreach (var slot in _emulationManager.Slots)
            {
                AddAssignedDevice(slot.Keyboard);
                AddAssignedDevice(slot.Mouse);
            }

            if (AssignedDeviceProvider is { } provider)
            {
                foreach (var device in provider())
                {
                    AddAssignedDevice(device);
                }
            }
        }
    }

    /// <summary>
    /// Gets a snapshot of pipeline diagnostics.
    /// </summary>
    public SplitterDiagnostics Diagnostics
    {
        get
        {
            lock (_processLock)
            {
                var capture = _captureToTranslationLatency.GetStats();
                var output = _translationToOutputLatency.GetStats();
                return new SplitterDiagnostics(
                    IsAsyncPipeline: !_options.ProcessInputSynchronously,
                    QueuedEvents: Interlocked.Read(ref _queuedEvents),
                    ProcessedEvents: Interlocked.Read(ref _processedEvents),
                    DroppedEvents: Interlocked.Read(ref _droppedEvents),
                    StuckKeyReleases: Interlocked.Read(ref _stuckKeyReleases),
                    PendingReconnectSlots: _pendingReconnects.Count,
                    TrackedPressedKeys: _pressedKeys.Count,
                    ActiveMacros: _macroEngines.Values.Sum(e => e.ActiveMacrosCount),
                    MacroStepsExecuted: _macroEngines.Values.Sum(e => e.MacroStepsExecuted),
                    AverageCaptureToTranslationMs: capture.AverageMs,
                    MaxCaptureToTranslationMs: capture.MaxMs,
                    P95CaptureToTranslationMs: capture.P95Ms,
                    AverageTranslationToOutputMs: output.AverageMs,
                    MaxTranslationToOutputMs: output.MaxMs,
                    P95TranslationToOutputMs: output.P95Ms,
                    QueueHighWaterMark: Interlocked.Read(ref _queueHighWaterMark),
                    BackpressureDrops: Interlocked.Read(ref _backpressureDrops),
                    MovementDrops: Interlocked.Read(ref _movementDrops),
                    ReconciledEvents: Interlocked.Read(ref _reconciledEvents),
                    CurrentQueuedEvents: (_channel?.Reader.Count ?? 0) + (_movementChannel?.Reader.Count ?? 0),
                    InputQueueCapacity: _options.InputQueueCapacity,
                    MovementQueueCapacity: _options.MovementQueueCapacity);
            }
        }
    }

    public bool ShouldBlockKeyboards
    {
        get => _shouldBlockKeyboards;
        set => SetProperty(ref _shouldBlockKeyboards, value);
    }

    public bool ShouldBlockMice
    {
        get => _shouldBlockMice;
        set => SetProperty(ref _shouldBlockMice, value);
    }

    public List<InputDevice> AssignedInputDevices => _assignedInputDevices;

    /// <summary>
    /// Gets whether input translation is paused. While paused, events are not translated,
    /// preset outputs are released once, and physical input stays available to the desktop.
    /// </summary>
    public bool IsTranslationPaused => _translationPaused;

    /// <summary>
    /// Pauses or resumes translation. Pausing releases every preset contributor and clears
    /// tracked key state so no virtual control remains held; resuming waits for fresh input
    /// transitions instead of replaying keys pressed during the pause.
    /// </summary>
    public void SetTranslationPaused(bool paused)
    {
        lock (_processLock)
        {
            if (_disposed || _translationPaused == paused)
            {
                return;
            }

            _translationPaused = paused;
            if (paused)
            {
                _keyStates.Clear();
                _pressedKeys.Clear();
                _pressOrder.Clear();
                CancelAllMacroEngines();
                foreach (var slot in _emulationManager.Slots)
                {
                    slot.Output.ReleaseContributors(ControllerOutputService.PresetContributorPrefix);
                }
            }
        }

        OnPropertyChanged(nameof(IsTranslationPaused));
        OnPropertyChanged(nameof(ShouldBlockKeyboards));
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        _inputManager.EmergencyStop -= OnEmergencyStop;
        _inputManager.EmergencyLeft -= OnEmergencyLeft;
        _inputManager.EmergencyRight -= OnEmergencyRight;
        _inputManager.InputActivity -= OnInputActivity;
        _inputManager.InputDeviceChanged -= OnInputDeviceChanged;

        _emulationManager.EmulationStarted -= OnEmulationStarted;
        _emulationManager.EmulationStopped -= OnEmulationStopped;
        _emulationManager.Slots.CollectionChanged -= OnSlotsCollectionChanged;

        _watchdogTimer?.Dispose();
        _lifetimeCts.Cancel();
        _channel?.Writer.TryComplete();
        _movementChannel?.Writer.TryComplete();
        _workerCts?.Cancel();

        // Wake the worker if it is waiting on the signal semaphore.
        try
        {
            _workSignal?.Release();
        }
        catch (SemaphoreFullException)
        {
        }
        catch (ObjectDisposedException)
        {
        }

        if (_workerTask is not null)
        {
            try
            {
                _workerTask.Wait(TimeSpan.FromSeconds(2));
            }
            catch (AggregateException)
            {
                // Cancellation is expected during shutdown.
            }
        }

        if (_workerTask?.IsCompleted != false)
        {
            _workerCts?.Dispose();
            _workSignal?.Dispose();
        }

        _lifetimeCts.Dispose();

        lock (_processLock)
        {
            _keyStates.Clear();
            _pressedKeys.Clear();
            _pressOrder.Clear();
            _pendingReconnects.Clear();
            foreach (var slot in _emulationManager.Slots)
            {
                slot.Output.ReleaseContributors(ControllerOutputService.PresetContributorPrefix);
            }
        }

        lock (_reconcileSync)
        {
            _reconciliations.Clear();
        }

        lock (_macroEngines)
        {
            foreach (var engine in _macroEngines.Values)
            {
                engine.Dispose();
            }

            _macroEngines.Clear();
        }
    }

    private void OnInputActivity(object? sender, InputEventArgs e)
    {
        if (_disposed)
        {
            return;
        }

        if (_options.ProcessInputSynchronously)
        {
            lock (_processLock)
            {
                if (_disposed)
                {
                    return;
                }

                SweepStuckKeysLocked(_timeProvider.GetUtcNow());
                ProcessInputLocked(e);
            }

            return;
        }

        if (_channel is null || _movementChannel is null)
        {
            return;
        }

        var queued = new QueuedInput(
            e,
            IsSynthetic: false,
            DeviceEpoch: GetDeviceEpoch(e.InputDevice.StrongName));

        if (KeysHelper.IsMouseMoveKey(e.Key))
        {
            EnqueueMovement(queued);
        }
        else
        {
            EnqueueDiscrete(queued);
        }
    }

    /// <summary>
    /// Reconciles tracked pressed state with the platform's physical key state. Intended to
    /// be called after focus changes or other interruptions where transitions could have been
    /// missed. Keys known to be physically up are synthesized as releases.
    /// </summary>
    public void ReconcileWithPhysicalState()
    {
        if (_disposed)
        {
            return;
        }

        List<InputEventArgs>? releases = null;
        lock (_processLock)
        {
            if (_disposed)
            {
                return;
            }

            foreach (var (id, info) in _pressedKeys.ToArray())
            {
                if (info.ReleasePending)
                {
                    continue;
                }

                bool? physicallyDown;
                try
                {
                    physicallyDown = _inputManager.IsPhysicallyDown(info.Device, info.Key);
                }
                catch (Exception exception)
                {
                    _logger?.LogDebug(exception, "Physical key state check failed for {Key}", info.Key);
                    physicallyDown = null;
                }

                if (physicallyDown == false)
                {
                    releases ??= new List<InputEventArgs>();
                    releases.Add(new InputEventArgs(info.Device, info.Key, isDown: false, handled: false));
                }
            }

            if (_options.ProcessInputSynchronously && releases is not null)
            {
                foreach (var release in releases)
                {
                    Interlocked.Increment(ref _reconciledEvents);
                    ProcessInputLocked(release, countAsProcessed: false);
                }

                return;
            }
        }

        if (releases is null || _channel is null)
        {
            return;
        }

        foreach (var release in releases)
        {
            var queued = new QueuedInput(
                release,
                IsSynthetic: true,
                DeviceEpoch: GetDeviceEpoch(release.InputDevice.StrongName),
                IsReconciliation: true);
            Interlocked.Increment(ref _queuedEvents);
            if (!TryWriteAndSignal(_channel, queued))
            {
                Interlocked.Increment(ref _droppedEvents);
                Interlocked.Increment(ref _backpressureDrops);
                RecordReconciliation(queued);
            }
        }
    }

    private void EnqueueDiscrete(QueuedInput queued)
    {
        var channel = _channel!;
        var id = (queued.Args.InputDevice.StrongName, queued.Args.Key);

        // QueuedEvents represents every discrete event submitted to the pipeline; dropped
        // events are still accounted here and separately in DroppedEvents/BackpressureDrops.
        Interlocked.Increment(ref _queuedEvents);

        // Hold the reconciliation lock across the write so a newly queued event always
        // supersedes any older dropped state for the same physical key. This preserves
        // ordering between queued transitions and the reconciliation pass.
        bool written;
        lock (_reconcileSync)
        {
            _reconciliations.Remove(id);
            written = channel.Reader.Count < _options.InputQueueCapacity
                && channel.Writer.TryWrite(queued);
            if (!written)
            {
                // Coalesce to the newest desired state for the key; it is applied once the
                // worker has drained the bounded queue (state reconciliation).
                _reconciliations[id] = queued;
            }
        }

        SignalWorker();

        if (written)
        {
            UpdateQueueHighWater();
        }
        else
        {
            Interlocked.Increment(ref _droppedEvents);
            Interlocked.Increment(ref _backpressureDrops);
        }
    }

    private void EnqueueMovement(QueuedInput queued)
    {
        var channel = _movementChannel!;

        // Movement is relative and composite (direction pulses), so it is coalesced by
        // dropping under pressure rather than replayed later; it never enters the discrete
        // queue and cannot evict a key/button transition.
        Interlocked.Increment(ref _queuedEvents);
        if (channel.Reader.Count >= _options.MovementQueueCapacity
            || !TryWriteAndSignal(channel, queued))
        {
            Interlocked.Increment(ref _droppedEvents);
            Interlocked.Increment(ref _backpressureDrops);
            Interlocked.Increment(ref _movementDrops);
            return;
        }

        UpdateQueueHighWater();
    }

    private bool TryWriteAndSignal(Channel<QueuedInput> channel, QueuedInput queued)
    {
        if (!channel.Writer.TryWrite(queued))
        {
            return false;
        }

        SignalWorker();
        return true;
    }

    private void SignalWorker()
    {
        try
        {
            _workSignal?.Release();
        }
        catch (SemaphoreFullException)
        {
        }
        catch (ObjectDisposedException)
        {
        }
    }

    private void UpdateQueueHighWater()
    {
        var depth = (_channel?.Reader.Count ?? 0) + (_movementChannel?.Reader.Count ?? 0);
        while (true)
        {
            var current = Interlocked.Read(ref _queueHighWaterMark);
            if (depth <= current)
            {
                return;
            }

            if (Interlocked.CompareExchange(ref _queueHighWaterMark, depth, current) == current)
            {
                return;
            }
        }
    }

    private void RecordReconciliation(QueuedInput queued)
    {
        lock (_reconcileSync)
        {
            // Coalesce to the newest desired state per physical key so a dropped key-up can
            // never be followed by a stale key-down for the same control.
            _reconciliations[(queued.Args.InputDevice.StrongName, queued.Args.Key)] = queued;
        }

        SignalWorker();
    }

    private async Task ProcessQueueAsync(CancellationToken cancellationToken)
    {
        try
        {
            while (!cancellationToken.IsCancellationRequested)
            {
                await _workSignal!.WaitAsync(cancellationToken).ConfigureAwait(false);

                var processedAny = DrainQueuedWork(cancellationToken);
                while (processedAny && !cancellationToken.IsCancellationRequested)
                {
                    processedAny = DrainQueuedWork(cancellationToken);
                }
            }
        }
        catch (OperationCanceledException)
        {
        }
    }

    private bool DrainQueuedWork(CancellationToken cancellationToken)
    {
        var processedAny = false;
        while (!cancellationToken.IsCancellationRequested
            && _channel!.Reader.TryRead(out var queued))
        {
            ProcessQueued(queued, reconciled: false);
            processedAny = true;
        }

        while (!cancellationToken.IsCancellationRequested
            && _movementChannel!.Reader.TryRead(out var queued))
        {
            ProcessQueued(queued, reconciled: false);
            processedAny = true;
        }

        if (!cancellationToken.IsCancellationRequested && DrainReconciliations(cancellationToken))
        {
            processedAny = true;
        }

        return processedAny;
    }

    private bool DrainReconciliations(CancellationToken cancellationToken)
    {
        List<QueuedInput> pending;
        lock (_reconcileSync)
        {
            if (_reconciliations.Count == 0)
            {
                return false;
            }

            pending = _reconciliations.Values.ToList();
            _reconciliations.Clear();
        }

        var processedAny = false;
        foreach (var queued in pending)
        {
            if (cancellationToken.IsCancellationRequested)
            {
                break;
            }

            ProcessQueued(queued, reconciled: true);
            processedAny = true;
        }

        return processedAny;
    }

    private void ProcessQueued(QueuedInput queued, bool reconciled)
    {
        lock (_processLock)
        {
            if (_disposed)
            {
                return;
            }

            if (!IsCurrentDeviceEpoch(queued.Args.InputDevice.StrongName, queued.DeviceEpoch))
            {
                // Device was removed/reattached after this event was enqueued; applying a
                // stale transition could leave a ghost press. Drop it safely.
                return;
            }

            var isReconciliation = reconciled || queued.IsReconciliation;
            ProcessInputLocked(queued.Args, countAsProcessed: !isReconciliation);
            if (isReconciliation)
            {
                Interlocked.Increment(ref _reconciledEvents);
            }
        }
    }

    private void ProcessInputLocked(InputEventArgs e, bool countAsProcessed = true)
    {
        if (_translationPaused)
        {
            // Paused: leave physical input untouched for the desktop and never update
            // tracked state, so resuming cannot synthesize stale releases or ghost presses.
            e.Handled = false;
            return;
        }

        var translationStarted = Stopwatch.GetTimestamp();
        RecordCaptureToTranslationLatency(e, translationStarted);

        try
        {
            UpdateKeyState(e);

            if (_emulationManager.IsEmulationStarted)
            {
                if (_assignedInputDevices.Any(device => device.Match(e.InputDevice)))
                {
                    e.Handled = e.InputDevice.IsKeyboard ? ShouldBlockKeyboards : ShouldBlockMice;
                }

                foreach (var slot in _emulationManager.Slots)
                {
                    if (!MatchesSlot(slot, e.InputDevice))
                    {
                        continue;
                    }

                    var assignmentKey = SlotDeviceKeyResolver?.Invoke(slot, e.InputDevice);
                    var contributor = assignmentKey is null
                        ? ControllerOutputService.PresetContributor
                        : $"{ControllerOutputService.PresetContributor}:{assignmentKey}";

                    if (ProcessSpecialInput(e, slot, assignmentKey))
                    {
                        continue;
                    }

                    ProcessFullRotations(e, slot);
                    TranslateInput(e, slot, FunctionType.Button, contributor);
                    TranslateInput(e, slot, FunctionType.Trigger, contributor);
                    TranslateInput(e, slot, FunctionType.Axis, contributor);
                    TranslateInput(e, slot, FunctionType.Dpad, contributor);
                }
            }

            if (countAsProcessed)
            {
                Interlocked.Increment(ref _processedEvents);
            }
        }
        finally
        {
            var elapsedMs = (Stopwatch.GetTimestamp() - translationStarted) * (1000.0 / Stopwatch.Frequency);
            _translationToOutputLatency.Add(elapsedMs);
        }
    }

    /// <summary>
    /// Records the capture-to-translation latency for the input event using the monotonic
    /// clock timestamp captured on the input thread.
    /// </summary>
    private void RecordCaptureToTranslationLatency(InputEventArgs e, long translationStarted)
    {
        var elapsedMs = (translationStarted - e.Timestamp) * (1000.0 / Stopwatch.Frequency);
        _captureToTranslationLatency.Add(elapsedMs);
    }

    private int GetDeviceEpoch(string strongName) => _deviceEpochs.GetOrAdd(strongName, 0);

    private void AdvanceDeviceEpoch(string strongName)
    {
        _deviceEpochs.AddOrUpdate(strongName, 1, static (_, value) => unchecked(value + 1));
    }

    private bool IsCurrentDeviceEpoch(string strongName, int epoch) => GetDeviceEpoch(strongName) == epoch;

    private void ClearReconciliationsForDevice(string strongName)
    {
        lock (_reconcileSync)
        {
            var keys = _reconciliations.Keys
                .Where(key => string.Equals(key.Device, strongName, StringComparison.Ordinal))
                .ToList();
            foreach (var key in keys)
            {
                _reconciliations.Remove(key);
            }
        }
    }

    private sealed class LatencySampler
    {
        private const int Capacity = 512;
        private readonly long[] _samples = new long[Capacity];
        private int _index;
        private int _count;

        public void Add(double elapsedMs)
        {
            var rounded = (long)Math.Round(Math.Max(0, elapsedMs));
            _samples[_index] = rounded;
            _index = (_index + 1) % Capacity;
            if (_count < Capacity)
            {
                _count++;
            }
        }

        public (double AverageMs, double MaxMs, double P95Ms) GetStats()
        {
            if (_count == 0)
            {
                return (0, 0, 0);
            }

            var sum = 0L;
            var max = 0L;
            var sorted = new long[_count];
            for (var i = 0; i < _count; i++)
            {
                var index = (_index + i) % Capacity;
                var sample = _samples[index];
                sorted[i] = sample;
                sum += sample;
                if (sample > max)
                {
                    max = sample;
                }
            }

            Array.Sort(sorted);
            var p95Index = (int)Math.Ceiling(_count * 0.95) - 1;
            if (p95Index < 0) p95Index = 0;
            if (p95Index >= _count) p95Index = _count - 1;

            return (
                AverageMs: sum / (double)_count,
                MaxMs: max,
                P95Ms: sorted[p95Index]);
        }
    }

    /// <summary>
    /// Handles key-driven features that bypass regular and SOCD translation: toggles,
    /// macros and chords. Returns <see langword="true"/> when the key is reserved by one
    /// of them, in which case regular mappings must not run.
    /// </summary>
    private bool ProcessSpecialInput(InputEventArgs e, IEmulationSlot slot, string? assignmentKey = null)
    {
        if (ProcessToggleInput(e, slot))
        {
            return true;
        }

        if (GetOrCreateMacroEngine(slot).TryTrigger(e))
        {
            return true;
        }

        return ProcessChordInput(e, slot, assignmentKey);
    }

    private bool ProcessToggleInput(InputEventArgs e, IEmulationSlot slot)
    {
        var matched = false;
        foreach (var toggle in slot.Preset.Toggles.ToArray())
        {
            if (toggle.Key != e.Key)
            {
                continue;
            }

            matched = true;
            if (!e.IsDown || !Enum.IsDefined(typeof(XboxButton), toggle.Button))
            {
                continue;
            }

            var newValue = !slot.Output.GetButtonState(ControllerOutputService.PresetToggleContributor, toggle.Button);
            slot.Output.SetButton(ControllerOutputService.PresetToggleContributor, toggle.Button, newValue);
            LogTranslation(e, slot, $"Toggle {(XboxButton)toggle.Button} {(newValue ? "On" : "Off")}");
        }

        return matched;
    }

    private bool ProcessChordInput(InputEventArgs e, IEmulationSlot slot, string? assignmentKey = null)
    {
        var matched = false;
        foreach (var chord in slot.Preset.Chords.ToArray())
        {
            var keys = chord.GetKeys();
            if (keys.Count == 0 || !keys.Contains(e.Key))
            {
                continue;
            }

            matched = true;
            if (!Enum.IsDefined(typeof(XboxButton), chord.Button))
            {
                continue;
            }

            var allDown = keys.All(key => IsKeyDownLocal(e.InputDevice, key));
            var contributor = assignmentKey is null
                ? $"preset.chord:{chord.Button}:{string.Join('+', keys)}"
                : $"preset.chord:{assignmentKey}:{chord.Button}:{string.Join('+', keys)}";
            var current = slot.Output.GetButtonState(contributor, chord.Button);
            if (current == allDown)
            {
                continue;
            }

            slot.Output.SetButton(contributor, chord.Button, allDown);
            LogTranslation(e, slot, $"Chord {(XboxButton)chord.Button} {(allDown ? "Down" : "Up")}");
        }

        return matched;
    }

    private void UpdateKeyState(InputEventArgs e)
    {
        var id = (e.InputDevice.StrongName, e.Key);
        if (e.IsDown)
        {
            _keyStates[id] = true;
            if (_pressedKeys.TryGetValue(id, out var existing))
            {
                // Auto-repeat or a fresh press keeps a held key active and resets the watchdog.
                _pressedKeys[id] = existing with { Since = _timeProvider.GetUtcNow(), ReleasePending = false };
            }
            else
            {
                _pressedKeys[id] = new PressedKeyInfo(e.InputDevice, e.Key, _timeProvider.GetUtcNow());
                _pressOrder[id] = ++_pressSequence;
            }
        }
        else
        {
            _keyStates[id] = false;
            _pressedKeys.Remove(id);
            _pressOrder.Remove(id);
        }
    }

    private void SweepStuckKeysLocked(DateTimeOffset now)
    {
        if (_options.StuckKeyTimeout <= TimeSpan.Zero)
        {
            return;
        }

        List<InputEventArgs>? releases = null;
        foreach (var (id, info) in _pressedKeys.ToArray())
        {
            if (!ShouldReleaseStuckKeyLocked(id, info, now))
            {
                continue;
            }

            _pressedKeys[id] = info with { Since = now, ReleasePending = true };
            releases ??= new List<InputEventArgs>();
            releases.Add(new InputEventArgs(info.Device, info.Key, isDown: false, handled: false));
        }

        if (releases is null)
        {
            return;
        }

        foreach (var release in releases)
        {
            Interlocked.Increment(ref _stuckKeyReleases);
            _logger?.LogWarning(
                "Stuck-key watchdog force-released {Key} on {Device} after {Timeout}",
                release.Key,
                release.InputDevice.StrongName,
                _options.StuckKeyTimeout);
            ProcessInputLocked(release);
        }
    }

    /// <summary>
    /// Decides whether a tracked key is stale. When the monitor can report physical
    /// key state, keys that are physically up are released without waiting for the
    /// timeout, and keys that are physically still held are never force-released.
    /// </summary>
    private bool ShouldReleaseStuckKeyLocked((string Device, InputKey Key) id, PressedKeyInfo info, DateTimeOffset now)
    {
        if (info.ReleasePending)
        {
            return false;
        }

        bool? physicallyDown;
        try
        {
            physicallyDown = _inputManager.IsPhysicallyDown(info.Device, info.Key);
        }
        catch (Exception exception)
        {
            _logger?.LogDebug(exception, "Physical key state check failed for {Key}", info.Key);
            physicallyDown = null;
        }

        var timeout = _options.PerKeyStuckKeyTimeouts.TryGetValue(id.Key, out var keyOverride)
            ? keyOverride
            : _options.PerDeviceStuckKeyTimeouts.TryGetValue(id.Device, out var deviceOverride)
                ? deviceOverride
                : _options.StuckKeyTimeout;
        var expired = now - info.Since >= timeout;
        if (physicallyDown == true)
        {
            if (expired)
            {
                // Still held: postpone the timeout instead of releasing a live key.
                _pressedKeys[id] = info with { Since = now };
            }

            return false;
        }

        if (physicallyDown == false)
        {
            return true;
        }

        return expired;
    }

    private void EnqueueStuckKeyReleases()
    {
        if (_disposed || _channel is null || _options.StuckKeyTimeout <= TimeSpan.Zero)
        {
            return;
        }

        List<InputEventArgs>? releases = null;
        lock (_processLock)
        {
            if (_disposed)
            {
                return;
            }

            var now = _timeProvider.GetUtcNow();
            foreach (var (id, info) in _pressedKeys.ToArray())
            {
                if (!ShouldReleaseStuckKeyLocked(id, info, now))
                {
                    continue;
                }

                _pressedKeys[id] = info with { Since = now, ReleasePending = true };
                releases ??= new List<InputEventArgs>();
                releases.Add(new InputEventArgs(info.Device, info.Key, isDown: false, handled: false));
            }
        }

        if (releases is null)
        {
            return;
        }

        foreach (var release in releases)
        {
            Interlocked.Increment(ref _stuckKeyReleases);
            _logger?.LogWarning(
                "Stuck-key watchdog force-released {Key} on {Device} after {Timeout}",
                release.Key,
                release.InputDevice.StrongName,
                _options.StuckKeyTimeout);

            EnqueueDiscrete(new QueuedInput(
                release,
                IsSynthetic: true,
                DeviceEpoch: GetDeviceEpoch(release.InputDevice.StrongName)));
        }
    }

    private void ProcessFullRotations(InputEventArgs e, IEmulationSlot slot)
    {
        if (!e.IsDown
            || PresetAxisSink is not { } sink
            || slot.Preset.FullRotations.Count == 0
            || !slot.Gamepad.IsOwned)
        {
            return;
        }

        var timestamp = e.Timestamp > 0 ? e.Timestamp : Stopwatch.GetTimestamp();
        HashSet<(AnalogStickId Stick, FullRotationDirection Direction)>? triggered = null;
        foreach (var rotation in slot.Preset.FullRotations.ToList())
        {
            if (rotation.Key == InputKey.None || rotation.Key != e.Key)
            {
                continue;
            }

            triggered ??= new HashSet<(AnalogStickId, FullRotationDirection)>();
            if (!triggered.Add((rotation.Stick, rotation.Direction)))
            {
                continue;
            }

            if (sink.TriggerPresetFullRotation(slot, rotation.Stick, rotation.Direction, timestamp))
            {
                LogTranslation(e, slot, $"{rotation.Stick} stick full rotation {rotation.Direction}");
            }
        }
    }

    private void TranslateInput(InputEventArgs e, IEmulationSlot slot, FunctionType functionType, string contributor)
    {
        if (!slot.Gamepad.IsOwned)
        {
            return;
        }

        var socdMode = slot.Preset.SocdMode;
        if (socdMode != SocdMode.None && functionType is FunctionType.Axis or FunctionType.Dpad)
        {
            TranslateSocdInput(e, slot, functionType, socdMode, contributor);
            return;
        }

        var mappings = _mappingEngine.GetMappings(slot.Preset, e.Key, functionType);

        foreach (var mapping in mappings)
        {
            if (!e.IsDown && !AreAllKeysUp(e.InputDevice, mapping.Keys))
            {
                // Not all keys mapped to the function are released, so keep it active.
                continue;
            }

            string? functionName;
            switch (functionType)
            {
                case FunctionType.Button:
                    functionName = SetButton(slot.Output, mapping, e.IsDown, contributor);
                    break;
                case FunctionType.Axis:
                    functionName = SetAxis(slot, mapping, e.IsDown, HasOppositeAxisKeysDown(slot, mapping, e.InputDevice), e.Timestamp, contributor);
                    break;
                case FunctionType.Dpad:
                    functionName = SetDpad(slot.Output, mapping, e.IsDown, contributor);
                    break;
                case FunctionType.Trigger:
                    functionName = SetTrigger(slot.Output, mapping, e.IsDown, contributor);
                    break;
                default:
                    throw new NotImplementedException("Not implemented function type: " + functionType);
            }

            if (functionName is not null)
            {
                LogTranslation(e, slot, functionName);
            }
        }
    }

    private void TranslateSocdInput(InputEventArgs e, IEmulationSlot slot, FunctionType functionType, SocdMode mode, string contributor)
    {
        var filtered = slot.Preset.FilterByKey(e.Key);
        if (functionType == FunctionType.Axis)
        {
            var axes = filtered.Axes.Select(x => x.Axis)
                .Concat(filtered.CustomFunctions
                    .Where(c => CustomFunctionHelper.GetFunctionType((XboxCustomFunction)c.Function) == FunctionType.Axis)
                    .Select(c => (uint)CustomFunctionHelper.GetXboxAxis((XboxCustomFunction)c.Function, out _)))
                .Distinct();

            foreach (var axis in axes)
            {
                ApplyAxisSocd(e, slot, axis, mode, contributor);
            }

            return;
        }

        var hasDpadBindings = filtered.Dpads.Count > 0
            || filtered.CustomFunctions.Any(c =>
                CustomFunctionHelper.GetFunctionType((XboxCustomFunction)c.Function) == FunctionType.Dpad);
        if (hasDpadBindings)
        {
            ApplyDpadSocd(e, slot, mode, contributor);
        }
    }

    private void ApplyAxisSocd(InputEventArgs e, IEmulationSlot slot, uint axis, SocdMode mode, string contributor)
    {
        var minKeys = slot.Preset.GetKeys(new PresetAxis(axis, (short)XboxAxisPosition.Min, InputKey.None));
        var maxKeys = slot.Preset.GetKeys(new PresetAxis(axis, (short)XboxAxisPosition.Max, InputKey.None));
        var minActive = GetActiveKeys(e.InputDevice, minKeys);
        var maxActive = GetActiveKeys(e.InputDevice, maxKeys);
        var desired = _socdResolver.ResolveAxis(
            mode,
            minActive,
            maxActive,
            key => GetPressOrder(e.InputDevice, key));

        var current = slot.Output.GetAxisState(axis);
        ApplyAxisWrite(slot, axis, desired, e.Timestamp, contributor);
        if (slot.Output.GetAxisState(axis) == current)
        {
            return;
        }

        LogTranslation(e, slot, $"{(XboxAxis)axis} Axis {(XboxAxisPosition)desired}");
    }

    private void ApplyDpadSocd(InputEventArgs e, IEmulationSlot slot, SocdMode mode, string contributor)
    {
        var downKeys = slot.Preset.GetKeys(new PresetDpad((int)XboxDpadDirection.Down, InputKey.None));
        var upKeys = slot.Preset.GetKeys(new PresetDpad((int)XboxDpadDirection.Up, InputKey.None));
        var leftKeys = slot.Preset.GetKeys(new PresetDpad((int)XboxDpadDirection.Left, InputKey.None));
        var rightKeys = slot.Preset.GetKeys(new PresetDpad((int)XboxDpadDirection.Right, InputKey.None));

        var desired = _socdResolver.ResolveDpad(
            mode,
            GetActiveKeys(e.InputDevice, downKeys),
            GetActiveKeys(e.InputDevice, upKeys),
            GetActiveKeys(e.InputDevice, leftKeys),
            GetActiveKeys(e.InputDevice, rightKeys),
            key => GetPressOrder(e.InputDevice, key));

        var current = slot.Output.GetDpadState();
        slot.Output.SetDpadMask(contributor, desired);
        if (slot.Output.GetDpadState() == current)
        {
            return;
        }

        LogTranslation(e, slot, ((XboxDpadDirection)desired).ToString());
    }

    private List<InputKey> GetActiveKeys(InputDevice device, List<InputKey> keys) =>
        keys.Where(key => IsKeyDownLocal(device, key)).Distinct().ToList();

    private long GetPressOrder(InputDevice device, InputKey key) =>
        _pressOrder.TryGetValue((device.StrongName, key), out var order) ? order : long.MinValue;

    private bool IsKeyDownLocal(InputDevice device, InputKey key) =>
        _keyStates.TryGetValue((device.StrongName, key), out var isDown) && isDown;

    private void LogTranslation(InputEventArgs e, IEmulationSlot slot, string functionName)
    {
        var suppress = (e.InputDevice.IsKeyboard && ShouldBlockKeyboards)
            || (!e.InputDevice.IsKeyboard && ShouldBlockMice);

        _logger?.LogDebug(
            "Translate {Suppress}{Device} {Key} {Direction} --> Gamepad #{UserIndex} {Function} | Slot #{Slot} | Preset '{Preset}'",
            suppress ? "(suppress) " : string.Empty,
            e.InputDevice.StrongName,
            e.Key,
            e.IsDown ? "DOWN" : "UP",
            slot.Gamepad.UserIndex,
            functionName,
            slot.SlotNumber,
            slot.Preset.Name);
    }

    private static string? SetButton(ControllerOutputService output, Mapping mapping, bool isKeyDown, string contributor)
    {
        var button = mapping.Function;
        var before = output.GetButtonState(button);
        output.SetButton(contributor, button, isKeyDown);
        if (output.GetButtonState(button) == before)
        {
            return null;
        }

        return ((XboxButton)button).ToString();
    }

    private static string? SetTrigger(ControllerOutputService output, Mapping mapping, bool isKeyDown, string contributor)
    {
        var trigger = mapping.Function;
        var before = output.GetTriggerState(trigger);
        var newValue = isKeyDown ? byte.MaxValue : byte.MinValue;
        output.SetTrigger(contributor, trigger, newValue);
        if (output.GetTriggerState(trigger) == before)
        {
            return null;
        }

        return ((XboxTrigger)trigger).ToString();
    }

    private string? SetAxis(
        IEmulationSlot slot,
        Mapping mapping,
        bool isKeyDown,
        bool hasOppositeDown,
        long timestampTicks,
        string contributor)
    {
        var axis = mapping.Function;
        var axisValue = mapping.TargetValue ?? 0;
        var before = slot.Output.GetAxisState(axis);
        var newValue = isKeyDown ? axisValue : (short)XboxAxisPosition.Center;

        if (hasOppositeDown && !isKeyDown)
        {
            newValue = axisValue == (short)XboxAxisPosition.Min
                ? (short)XboxAxisPosition.Max
                : (short)XboxAxisPosition.Min;
        }

        ApplyAxisWrite(slot, axis, newValue, timestampTicks, contributor);
        if (slot.Output.GetAxisState(axis) == before)
        {
            return null;
        }

        return $"{(XboxAxis)axis} Axis {(XboxAxisPosition)newValue}";
    }

    private void ApplyAxisWrite(IEmulationSlot slot, uint axis, short value, long timestampTicks, string contributor)
    {
        if (PresetAxisSink is { } sink)
        {
            var timestamp = timestampTicks > 0 ? timestampTicks : Stopwatch.GetTimestamp();
            if (sink.SubmitPresetAxis(slot, axis, value, timestamp))
            {
                return;
            }
        }

        slot.Output.SetAxis(contributor, axis, value);
    }

    private static string? SetDpad(ControllerOutputService output, Mapping mapping, bool isKeyDown, string contributor)
    {
        var direction = (int)mapping.Function;
        var oldValue = output.GetDpadState();
        output.SetDpadDirection(contributor, direction, isKeyDown);
        var merged = output.GetDpadState();
        if (merged == oldValue)
        {
            return null;
        }

        return ((XboxDpadDirection)merged).ToString();
    }

    private bool HasOppositeAxisKeysDown(IEmulationSlot slot, Mapping mapping, InputDevice inputDevice)
    {
        var axis = mapping.Function;
        var value = mapping.TargetValue ?? 0;

        value = value == (short)XboxAxisPosition.Min
            ? (short)XboxAxisPosition.Max
            : (short)XboxAxisPosition.Min;

        var keys = slot.Preset.GetKeys(new PresetAxis(axis, value, InputKey.None));
        return !AreAllKeysUp(inputDevice, keys);
    }

    private bool AreAllKeysUp(InputDevice device, List<InputKey> keys) =>
        keys.All(key => !IsKeyDownLocal(device, key));

    private void OnEmergencyStop(object? sender, EventArgs e)
    {
        lock (_processLock)
        {
            if (!_disposed)
            {
                _emulationManager.Stop();
            }
        }
    }

    private void OnEmergencyLeft(object? sender, EventArgs e)
    {
        ShouldBlockKeyboards = !ShouldBlockKeyboards;
        _logger?.LogInformation("Emergency activated: ShouldBlockKeyboards = {Value}", ShouldBlockKeyboards);
    }

    private void OnEmergencyRight(object? sender, EventArgs e)
    {
        ShouldBlockMice = !ShouldBlockMice;
        _logger?.LogInformation("Emergency activated: ShouldBlockMice = {Value}", ShouldBlockMice);
    }

    private bool MatchesSlot(IEmulationSlot slot, InputDevice device) =>
        SlotDeviceMatcher?.Invoke(slot, device) ?? LegacyMatchesSlot(slot, device);

    private static bool LegacyMatchesSlot(IEmulationSlot slot, InputDevice device) =>
        (slot.Keyboard is not null && slot.Keyboard.Match(device))
        || (slot.Mouse is not null && slot.Mouse.Match(device));

    private void OnInputDeviceChanged(object? sender, InputDeviceChangedEventArgs e)
    {
        lock (_processLock)
        {
            if (_disposed)
            {
                return;
            }

            if (e.IsRemoved)
            {
                HandleDeviceRemoved(e.ChangedDevice);
            }
            else
            {
                HandleDeviceAttached(e.ChangedDevice);
            }
        }
    }

    private void HandleDeviceRemoved(InputDevice changedDevice)
    {
        foreach (var slot in _emulationManager.Slots)
        {
            if (slot.Keyboard is null || slot.Keyboard.Match(changedDevice))
            {
                slot.InvalidateReason = SlotInvalidationReason.Keyboard_Unplugged;
                slot.Output.ResetAll();
                slot.Gamepad.Unplug(false);
                AddPendingReconnect(slot, changedDevice, isKeyboard: true);
            }

            if (slot.Mouse is null || slot.Mouse.Match(changedDevice))
            {
                slot.InvalidateReason = SlotInvalidationReason.Mouse_Unplugged;
                slot.Output.ResetAll();
                slot.Gamepad.Unplug(false);
                AddPendingReconnect(slot, changedDevice, isKeyboard: false);
            }
        }

        if (SlotDeviceKeyResolver is not null)
        {
            foreach (var slot in _emulationManager.Slots)
            {
                var assignmentKey = SlotDeviceKeyResolver(slot, changedDevice);
                if (assignmentKey is not null)
                {
                    ReleaseDevicePresetContributors(slot, assignmentKey);
                }
            }
        }

        // Release every logical key the device was holding so a disconnect can never
        // leave a virtual button stuck down (spec 1.4: release controls immediately on
        // disconnection). Also drop the device from the physical/logical state models.
        ReleaseDeviceState(changedDevice);
    }

    private static void ReleaseDevicePresetContributors(IEmulationSlot slot, string deviceKey)
    {
        slot.Output.ReleaseContributors($"{ControllerOutputService.PresetContributor}:{deviceKey}");
        slot.Output.ReleaseContributors($"preset.chord:{deviceKey}");
    }

    /// <summary>
    /// Synthesizes key-up events for every key the device currently has pressed, then
    /// purges the device from all tracked state dictionaries. Called on device removal
    /// and on disposal.
    /// </summary>
    private void ReleaseDeviceState(InputDevice device)
    {
        var strongName = device.StrongName;

        // Invalidate any queued/reconciled events from the removed device generation so a
        // stale transition can never be applied after the device is gone.
        AdvanceDeviceEpoch(strongName);
        ClearReconciliationsForDevice(strongName);

        lock (_processLock)
        {
            var releases = _pressedKeys
                .Where(pair => pair.Key.Device == strongName && pair.Value.ReleasePending == false)
                .Select(pair => new InputEventArgs(device, pair.Key.Key, isDown: false, handled: false))
                .ToList();

            foreach (var release in releases)
            {
                var id = (release.InputDevice.StrongName, release.Key);
                _keyStates[id] = false;
                _pressedKeys.Remove(id);
                _pressOrder.Remove(id);
            }

            // Release immediately on disconnection (spec 1.4) while serialized with the
            // worker via _processLock, regardless of pipeline mode.
            foreach (var release in releases)
            {
                Interlocked.Increment(ref _stuckKeyReleases);
                ProcessInputLocked(release, countAsProcessed: false);
            }
        }
    }

    private void AddPendingReconnect(IEmulationSlot slot, InputDevice device, bool isKeyboard)
    {
        if (_pendingReconnects.Any(p => ReferenceEquals(p.Slot, slot) && p.IsKeyboard == isKeyboard))
        {
            return;
        }

        _pendingReconnects.Add(new PendingReconnect(slot, device, isKeyboard));
    }

    private void HandleDeviceAttached(InputDevice device)
    {
        if (_pendingReconnects.Count == 0)
        {
            return;
        }

        var matches = _pendingReconnects
            .Where(p => IsSameDevice(p.Device, device))
            .ToList();
        if (matches.Count == 0)
        {
            return;
        }

        foreach (var pending in matches)
        {
            _pendingReconnects.Remove(pending);

            if (!_emulationManager.Slots.Contains(pending.Slot))
            {
                continue;
            }

            if (pending.IsKeyboard && device is Keyboard keyboard)
            {
                pending.Slot.Keyboard = keyboard;
            }
            else if (!pending.IsKeyboard && device is Mouse mouse)
            {
                pending.Slot.Mouse = mouse;
            }
            else
            {
                continue;
            }

            if (pending.Slot.InvalidateReason is SlotInvalidationReason.Keyboard_Unplugged
                    or SlotInvalidationReason.Mouse_Unplugged
                && !_pendingReconnects.Any(p => ReferenceEquals(p.Slot, pending.Slot)))
            {
                pending.Slot.InvalidateReason = SlotInvalidationReason.None;
                TryReplugAfterReconnect(pending.Slot);
            }

            _logger?.LogInformation(
                "Reconnected input device {Device} to slot #{Slot}",
                device.StrongName,
                pending.Slot.SlotNumber);
        }

        RefreshAssignedDevices();
    }

    private MacroEngine GetOrCreateMacroEngine(IEmulationSlot slot)
    {
        lock (_macroEngines)
        {
            if (!_macroEngines.TryGetValue(slot, out var engine))
            {
                engine = new MacroEngine(slot, _logger, _timeProvider);
                _macroEngines[slot] = engine;
            }

            return engine;
        }
    }

    private void OnSlotsCollectionChanged(object? sender, System.Collections.Specialized.NotifyCollectionChangedEventArgs e)
    {
        if (e.OldItems is not null)
        {
            foreach (IEmulationSlot slot in e.OldItems)
            {
                lock (_macroEngines)
                {
                    if (_macroEngines.TryGetValue(slot, out var engine))
                    {
                        _macroEngines.Remove(slot);
                        engine.Dispose();
                    }
                }
            }
        }

        if (e.NewItems is not null)
        {
            foreach (IEmulationSlot slot in e.NewItems)
            {
                GetOrCreateMacroEngine(slot);
            }
        }
    }

    private void TryReplugAfterReconnect(IEmulationSlot slot)
    {
        if (!_emulationManager.IsEmulationStarted || slot.Gamepad.IsOwned)
        {
            return;
        }

        try
        {
            if (!slot.Gamepad.PlugIn())
            {
                slot.InvalidateReason = SlotInvalidationReason.Controller_Plug_In_Failed;
            }
        }
        catch (GamepadException exception)
        {
            slot.InvalidateReason = exception switch
            {
                VirtualBusNotInstalledException => SlotInvalidationReason.VirtualBus_Not_Installed,
                XboxAccessoriesNotInstalledException => SlotInvalidationReason.Additional_Drivers_Not_Installed,
                VirtualBusFullException => SlotInvalidationReason.VirtualBus_Full,
                GamepadIsInUseException => SlotInvalidationReason.Controller_Already_Plugged_In,
                GamepadOwnedException => SlotInvalidationReason.Controller_In_Use,
                XinputSlotsFullException => SlotInvalidationReason.XinputBus_Full,
                _ => SlotInvalidationReason.Controller_Plug_In_Failed
            };
            _logger?.LogError(exception, "Auto-reconnect plug in failed for slot #{Slot}", slot.SlotNumber);
        }
        catch (Exception exception)
        {
            slot.InvalidateReason = SlotInvalidationReason.Controller_Plug_In_Failed;
            _logger?.LogError(exception, "Auto-reconnect plug in failed unexpectedly for slot #{Slot}", slot.SlotNumber);
        }
    }

    private static bool IsSameDevice(InputDevice removed, InputDevice attached)
    {
        if (removed.Match(attached))
        {
            return true;
        }

        return removed.IsKeyboard == attached.IsKeyboard
            && !string.IsNullOrEmpty(removed.HardwareID)
            && string.Equals(removed.HardwareID, attached.HardwareID, StringComparison.OrdinalIgnoreCase);
    }


    private void OnEmulationStarted(object? sender, EventArgs e)
    {
        lock (_processLock)
        {
            _pendingReconnects.RemoveAll(p => !_emulationManager.Slots.Contains(p.Slot));
            RefreshAssignedDevices();
        }
    }

    private void AddAssignedDevice(InputDevice? device)
    {
        if (device is null || device.DeviceID == 0)
        {
            return;
        }

        if (_assignedInputDevices.All(existing => !existing.Match(device)))
        {
            _assignedInputDevices.Add(device);
        }
    }

    private void OnEmulationStopped(object? sender, EventArgs e)
    {
        lock (_processLock)
        {
            CancelAllMacroEngines();
            foreach (var slot in _emulationManager.Slots)
            {
                slot.Output.ResetAll();
            }

            _assignedInputDevices.Clear();
            _pendingReconnects.RemoveAll(p => !_emulationManager.Slots.Contains(p.Slot));
        }
    }

    private void CancelAllMacroEngines()
    {
        lock (_macroEngines)
        {
            foreach (var engine in _macroEngines.Values)
            {
                engine.CancelAll();
            }
        }
    }

    private readonly record struct QueuedInput(
        InputEventArgs Args,
        bool IsSynthetic,
        int DeviceEpoch,
        bool IsReconciliation = false);

    private readonly record struct PressedKeyInfo(InputDevice Device, InputKey Key, DateTimeOffset Since, bool ReleasePending = false);

    private sealed record PendingReconnect(IEmulationSlot Slot, InputDevice Device, bool IsKeyboard);
}
