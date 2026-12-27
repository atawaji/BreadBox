namespace Bread.Core.Translation;

using System.Threading.Channels;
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
    private readonly Dictionary<(IEmulationSlot Slot, PresetMacro Macro), CancellationTokenSource> _activeMacros = new();

    private readonly Channel<QueuedInput>? _channel;
    private readonly CancellationTokenSource? _workerCts;
    private readonly Task? _workerTask;
    private readonly ITimer? _watchdogTimer;
    private readonly CancellationTokenSource _lifetimeCts = new();

    private long _pressSequence;
    private long _queuedEvents;
    private long _processedEvents;
    private long _droppedEvents;
    private long _stuckKeyReleases;
    private long _macroStepsExecuted;
    private int _activeMacrosCount;
    private bool _shouldBlockKeyboards = true;
    private bool _shouldBlockMice;
    private bool _disposed;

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

        if (_options.InputQueueCapacity <= 0)
        {
            throw new ArgumentOutOfRangeException(nameof(options), "InputQueueCapacity must be positive.");
        }

        if (!_options.ProcessInputSynchronously)
        {
            var channel = Channel.CreateBounded<QueuedInput>(new BoundedChannelOptions(_options.InputQueueCapacity)
            {
                SingleReader = true,
                SingleWriter = false,
                FullMode = _options.FullMode,
                AllowSynchronousContinuations = false
            });

            _channel = channel;
            _workerCts = new CancellationTokenSource();
            _workerTask = Task.Run(() => ProcessQueueAsync(channel.Reader, _workerCts.Token));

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
    }

    public IInputManager InputManager => _inputManager;

    public IEmulationManager EmulationManager => _emulationManager;

    public SplitterOptions Options => _options;

    /// <summary>
    /// Gets a snapshot of pipeline diagnostics.
    /// </summary>
    public SplitterDiagnostics Diagnostics
    {
        get
        {
            lock (_processLock)
            {
                return new SplitterDiagnostics(
                    IsAsyncPipeline: !_options.ProcessInputSynchronously,
                    QueuedEvents: Interlocked.Read(ref _queuedEvents),
                    ProcessedEvents: Interlocked.Read(ref _processedEvents),
                    DroppedEvents: Interlocked.Read(ref _droppedEvents),
                    StuckKeyReleases: Interlocked.Read(ref _stuckKeyReleases),
                    PendingReconnectSlots: _pendingReconnects.Count,
                    TrackedPressedKeys: _pressedKeys.Count,
                    ActiveMacros: Volatile.Read(ref _activeMacrosCount),
                    MacroStepsExecuted: Interlocked.Read(ref _macroStepsExecuted));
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

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _inputManager.EmergencyStop -= OnEmergencyStop;
        _inputManager.EmergencyLeft -= OnEmergencyLeft;
        _inputManager.EmergencyRight -= OnEmergencyRight;
        _inputManager.InputActivity -= OnInputActivity;
        _inputManager.InputDeviceChanged -= OnInputDeviceChanged;

        _emulationManager.EmulationStarted -= OnEmulationStarted;
        _emulationManager.EmulationStopped -= OnEmulationStopped;

        _watchdogTimer?.Dispose();
        _lifetimeCts.Cancel();
        _channel?.Writer.TryComplete();
        _workerCts?.Cancel();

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
        }

        lock (_processLock)
        {
            _disposed = true;
            CancelAllMacrosLocked();
            _keyStates.Clear();
            _pressedKeys.Clear();
            _pressOrder.Clear();
            _pendingReconnects.Clear();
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

        if (_channel is null)
        {
            return;
        }

        if (_channel.Reader.Count >= _options.InputQueueCapacity)
        {
            Interlocked.Increment(ref _droppedEvents);
        }

        if (_channel.Writer.TryWrite(new QueuedInput(e, IsSynthetic: false)))
        {
            Interlocked.Increment(ref _queuedEvents);
        }
        else
        {
            Interlocked.Increment(ref _droppedEvents);
        }
    }

    private async Task ProcessQueueAsync(ChannelReader<QueuedInput> reader, CancellationToken cancellationToken)
    {
        try
        {
            await foreach (var queued in reader.ReadAllAsync(cancellationToken).ConfigureAwait(false))
            {
                lock (_processLock)
                {
                    if (_disposed)
                    {
                        return;
                    }

                    ProcessInputLocked(queued.Args);
                }
            }
        }
        catch (OperationCanceledException)
        {
        }
    }

    private void ProcessInputLocked(InputEventArgs e)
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

                if (ProcessSpecialInput(e, slot))
                {
                    continue;
                }

                TranslateInput(e, slot, FunctionType.Button);
                TranslateInput(e, slot, FunctionType.Trigger);
                TranslateInput(e, slot, FunctionType.Axis);
                TranslateInput(e, slot, FunctionType.Dpad);
            }
        }

        Interlocked.Increment(ref _processedEvents);
    }

    /// <summary>
    /// Handles key-driven features that bypass regular and SOCD translation: toggles,
    /// macros and chords. Returns <see langword="true"/> when the key is reserved by one
    /// of them, in which case regular mappings must not run.
    /// </summary>
    private bool ProcessSpecialInput(InputEventArgs e, IEmulationSlot slot)
    {
        if (ProcessToggleInput(e, slot))
        {
            return true;
        }

        if (ProcessMacroInput(e, slot))
        {
            return true;
        }

        return ProcessChordInput(e, slot);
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

            var newValue = !slot.Gamepad.GetButtonState(toggle.Button);
            slot.Gamepad.SetButtonState(toggle.Button, newValue);
            LogTranslation(e, slot, $"Toggle {(XboxButton)toggle.Button} {(newValue ? "On" : "Off")}");
        }

        return matched;
    }

    private bool ProcessMacroInput(InputEventArgs e, IEmulationSlot slot)
    {
        var matched = false;
        foreach (var macro in slot.Preset.Macros.ToArray())
        {
            if (macro.Key != e.Key)
            {
                continue;
            }

            matched = true;
            if (!e.IsDown)
            {
                continue;
            }

            var key = (slot, macro);
            if (_activeMacros.ContainsKey(key))
            {
                if (!macro.IsToggle)
                {
                    continue;
                }

                if (_activeMacros.Remove(key, out var running))
                {
                    running.Cancel();
                }

                _logger?.LogDebug("Macro {Key} on slot #{Slot} cancelled by toggle", macro.Key, slot.SlotNumber);
                continue;
            }

            if (macro.Steps.Count == 0)
            {
                continue;
            }

            StartMacroLocked(slot, macro);
        }

        return matched;
    }

    private void StartMacroLocked(IEmulationSlot slot, PresetMacro macro)
    {
        if (_disposed || _lifetimeCts.IsCancellationRequested)
        {
            return;
        }

        CancellationTokenSource cts;
        try
        {
            cts = CancellationTokenSource.CreateLinkedTokenSource(_lifetimeCts.Token);
        }
        catch (ObjectDisposedException)
        {
            return;
        }

        _activeMacros[(slot, macro)] = cts;
        Interlocked.Increment(ref _activeMacrosCount);
        _ = RunMacroAsync(slot, macro, cts);
    }

    private async Task RunMacroAsync(IEmulationSlot slot, PresetMacro macro, CancellationTokenSource cts)
    {
        var cancellationToken = cts.Token;
        PresetMacroStep? pressedStep = null;

        try
        {
            foreach (var step in macro.Steps.ToArray())
            {
                cancellationToken.ThrowIfCancellationRequested();

                if (!Enum.IsDefined(typeof(XboxCustomFunction), step.Function))
                {
                    continue;
                }

                var hold = Math.Max(0, step.HoldMilliseconds);
                var delay = Math.Max(0, step.DelayMilliseconds);

                pressedStep = step;
                slot.Gamepad.SetCustomFunctionState((uint)step.Function, true);
                Interlocked.Increment(ref _macroStepsExecuted);
                _logger?.LogDebug(
                    "Macro {Key} on slot #{Slot}: {Function} down for {Hold}ms",
                    macro.Key,
                    slot.SlotNumber,
                    step.Function,
                    hold);

                if (hold > 0)
                {
                    await Task.Delay(TimeSpan.FromMilliseconds(hold), _timeProvider, cancellationToken).ConfigureAwait(false);
                }

                slot.Gamepad.SetCustomFunctionState((uint)step.Function, false);
                pressedStep = null;

                if (delay > 0)
                {
                    await Task.Delay(TimeSpan.FromMilliseconds(delay), _timeProvider, cancellationToken).ConfigureAwait(false);
                }
            }
        }
        catch (OperationCanceledException)
        {
            // Cancelled by toggle, emulation stop or disposal.
        }
        catch (Exception exception)
        {
            _logger?.LogError(exception, "Macro {Key} on slot #{Slot} failed", macro.Key, slot.SlotNumber);
        }
        finally
        {
            if (pressedStep is not null)
            {
                try
                {
                    slot.Gamepad.SetCustomFunctionState((uint)pressedStep.Function, false);
                }
                catch (Exception exception)
                {
                    _logger?.LogWarning(exception, "Releasing the interrupted macro step failed");
                }
            }

            try
            {
                cts.Dispose();
            }
            catch (ObjectDisposedException)
            {
            }

            lock (_processLock)
            {
                var key = (slot, macro);
                if (_activeMacros.TryGetValue(key, out var current) && ReferenceEquals(current, cts))
                {
                    _activeMacros.Remove(key);
                }
            }

            Interlocked.Decrement(ref _activeMacrosCount);
        }
    }

    private void CancelAllMacrosLocked()
    {
        foreach (var cts in _activeMacros.Values.ToArray())
        {
            try
            {
                cts.Cancel();
            }
            catch (ObjectDisposedException)
            {
            }
        }

        _activeMacros.Clear();
    }

    private bool ProcessChordInput(InputEventArgs e, IEmulationSlot slot)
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
            var current = slot.Gamepad.GetButtonState(chord.Button);
            if (current == allDown)
            {
                continue;
            }

            slot.Gamepad.SetButtonState(chord.Button, allDown);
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

        var expired = now - info.Since >= _options.StuckKeyTimeout;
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

            if (_channel.Writer.TryWrite(new QueuedInput(release, IsSynthetic: true)))
            {
                Interlocked.Increment(ref _queuedEvents);
            }
            else
            {
                Interlocked.Increment(ref _droppedEvents);
                lock (_processLock)
                {
                    var id = (release.InputDevice.StrongName, release.Key);
                    if (_pressedKeys.TryGetValue(id, out var current) && current.ReleasePending)
                    {
                        // Retry on the next sweep.
                        _pressedKeys[id] = current with { ReleasePending = false };
                    }
                }
            }
        }
    }

    private void TranslateInput(InputEventArgs e, IEmulationSlot slot, FunctionType functionType)
    {
        if (!slot.Gamepad.IsOwned)
        {
            return;
        }

        var socdMode = slot.Preset.SocdMode;
        if (socdMode != SocdMode.None && functionType is FunctionType.Axis or FunctionType.Dpad)
        {
            TranslateSocdInput(e, slot, functionType, socdMode);
            return;
        }

        var mappings = GetMappings(e.Key, slot, functionType);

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
                    functionName = SetButton(slot.Gamepad, mapping, e.IsDown);
                    break;
                case FunctionType.Axis:
                    functionName = SetAxis(slot.Gamepad, mapping, e.IsDown, HasOppositeAxisKeysDown(slot, mapping, e.InputDevice));
                    break;
                case FunctionType.Dpad:
                    functionName = SetDpad(slot.Gamepad, mapping, e.IsDown);
                    break;
                case FunctionType.Trigger:
                    functionName = SetTrigger(slot.Gamepad, mapping, e.IsDown);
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

    private void TranslateSocdInput(InputEventArgs e, IEmulationSlot slot, FunctionType functionType, SocdMode mode)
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
                ApplyAxisSocd(e, slot, axis, mode);
            }

            return;
        }

        var hasDpadBindings = filtered.Dpads.Count > 0
            || filtered.CustomFunctions.Any(c =>
                CustomFunctionHelper.GetFunctionType((XboxCustomFunction)c.Function) == FunctionType.Dpad);
        if (hasDpadBindings)
        {
            ApplyDpadSocd(e, slot, mode);
        }
    }

    private void ApplyAxisSocd(InputEventArgs e, IEmulationSlot slot, uint axis, SocdMode mode)
    {
        var minKeys = slot.Preset.GetKeys(new PresetAxis(axis, (short)XboxAxisPosition.Min, InputKey.None));
        var maxKeys = slot.Preset.GetKeys(new PresetAxis(axis, (short)XboxAxisPosition.Max, InputKey.None));
        var minActive = GetActiveKeys(e.InputDevice, minKeys);
        var maxActive = GetActiveKeys(e.InputDevice, maxKeys);
        var direction = ResolveSocd(mode, e.InputDevice, negativeActive: minActive, positiveActive: maxActive);

        var desired = direction switch
        {
            < 0 => (short)XboxAxisPosition.Min,
            > 0 => (short)XboxAxisPosition.Max,
            _ => (short)XboxAxisPosition.Center
        };

        var current = slot.Gamepad.GetAxisState(axis);
        if (current == desired)
        {
            return;
        }

        slot.Gamepad.SetAxisState(axis, desired);
        LogTranslation(e, slot, $"{(XboxAxis)axis} Axis {(XboxAxisPosition)desired}");
    }

    private void ApplyDpadSocd(InputEventArgs e, IEmulationSlot slot, SocdMode mode)
    {
        var downKeys = slot.Preset.GetKeys(new PresetDpad((int)XboxDpadDirection.Down, InputKey.None));
        var upKeys = slot.Preset.GetKeys(new PresetDpad((int)XboxDpadDirection.Up, InputKey.None));
        var leftKeys = slot.Preset.GetKeys(new PresetDpad((int)XboxDpadDirection.Left, InputKey.None));
        var rightKeys = slot.Preset.GetKeys(new PresetDpad((int)XboxDpadDirection.Right, InputKey.None));

        var vertical = ResolveSocd(
            mode,
            e.InputDevice,
            negativeActive: GetActiveKeys(e.InputDevice, downKeys),
            positiveActive: GetActiveKeys(e.InputDevice, upKeys));
        var horizontal = ResolveSocd(
            mode,
            e.InputDevice,
            negativeActive: GetActiveKeys(e.InputDevice, leftKeys),
            positiveActive: GetActiveKeys(e.InputDevice, rightKeys));

        var desired = (vertical < 0 ? (int)XboxDpadDirection.Down : vertical > 0 ? (int)XboxDpadDirection.Up : 0)
            | (horizontal < 0 ? (int)XboxDpadDirection.Left : horizontal > 0 ? (int)XboxDpadDirection.Right : 0);

        var current = slot.Gamepad.GetDpadState();
        if (current == desired)
        {
            return;
        }

        slot.Gamepad.SetDpadState(desired);
        LogTranslation(e, slot, ((XboxDpadDirection)desired).ToString());
    }

    private List<InputKey> GetActiveKeys(InputDevice device, List<InputKey> keys) =>
        keys.Where(key => IsKeyDownLocal(device, key)).Distinct().ToList();

    private int ResolveSocd(
        SocdMode mode,
        InputDevice device,
        IReadOnlyList<InputKey> negativeActive,
        IReadOnlyList<InputKey> positiveActive)
    {
        if (negativeActive.Count == 0 && positiveActive.Count == 0)
        {
            return 0;
        }

        if (negativeActive.Count == 0)
        {
            return 1;
        }

        if (positiveActive.Count == 0)
        {
            return -1;
        }

        if (mode == SocdMode.Neutral)
        {
            return 0;
        }

        var negativeOrder = negativeActive.Select(key => GetPressOrder(device, key)).ToList();
        var positiveOrder = positiveActive.Select(key => GetPressOrder(device, key)).ToList();

        if (mode == SocdMode.FirstInputWins)
        {
            return negativeOrder.Min() <= positiveOrder.Min() ? -1 : 1;
        }

        // LastInputWins (and any future mode that resolves by recency).
        return negativeOrder.Max() >= positiveOrder.Max() ? -1 : 1;
    }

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

    private static string? SetButton(IVirtualGamepad gamepad, Mapping mapping, bool isKeyDown)
    {
        var button = mapping.Function;
        var currentValue = gamepad.GetButtonState(button);
        if (currentValue == isKeyDown)
        {
            return null;
        }

        gamepad.SetButtonState(button, isKeyDown);
        return ((XboxButton)button).ToString();
    }

    private static string? SetTrigger(IVirtualGamepad gamepad, Mapping mapping, bool isKeyDown)
    {
        var trigger = mapping.Function;
        var currentValue = gamepad.GetTriggerState(trigger);
        var newValue = isKeyDown ? byte.MaxValue : byte.MinValue;
        if (currentValue == newValue)
        {
            return null;
        }

        gamepad.SetTriggerState(trigger, newValue);
        return ((XboxTrigger)trigger).ToString();
    }

    private static string? SetAxis(IVirtualGamepad gamepad, Mapping mapping, bool isKeyDown, bool hasOppositeDown)
    {
        var axis = mapping.Function;
        var axisValue = mapping.TargetValue ?? 0;
        var oldValue = gamepad.GetAxisState(axis);
        var newValue = isKeyDown ? axisValue : (short)XboxAxisPosition.Center;

        if (hasOppositeDown && !isKeyDown)
        {
            newValue = axisValue == (short)XboxAxisPosition.Min
                ? (short)XboxAxisPosition.Max
                : (short)XboxAxisPosition.Min;
        }

        if (oldValue == newValue)
        {
            return null;
        }

        gamepad.SetAxisState(axis, newValue);
        return $"{(XboxAxis)axis} Axis {(XboxAxisPosition)newValue}";
    }

    private static string? SetDpad(IVirtualGamepad gamepad, Mapping mapping, bool isKeyDown)
    {
        var direction = (int)mapping.Function;
        var oldValue = gamepad.GetDpadState();
        var newValue = isKeyDown ? oldValue | direction : oldValue & ~direction;
        if (oldValue == newValue)
        {
            return null;
        }

        gamepad.SetDpadState(newValue);
        return ((XboxDpadDirection)newValue).ToString();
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

    private List<Mapping> GetMappings(InputKey inputKey, IEmulationSlot slot, FunctionType functionType)
    {
        var filtered = slot.Preset.FilterByKey(inputKey);
        var mappings = new List<Mapping>();

        switch (functionType)
        {
            case FunctionType.Button:
                foreach (var presetButton in filtered.Buttons)
                {
                    mappings.Add(new Mapping(presetButton.Button, slot.Preset.GetKeys(presetButton)));
                }

                foreach (var customFunction in filtered.CustomFunctions)
                {
                    var xboxFunction = (XboxCustomFunction)customFunction.Function;
                    if (CustomFunctionHelper.GetFunctionType(xboxFunction) == functionType)
                    {
                        var button = (uint)CustomFunctionHelper.GetXboxButton(xboxFunction);
                        mappings.Add(new Mapping(button, slot.Preset.GetKeys(customFunction)));
                    }
                }

                break;

            case FunctionType.Axis:
                foreach (var presetAxis in filtered.Axes)
                {
                    mappings.Add(new Mapping(presetAxis.Axis, slot.Preset.GetKeys(presetAxis), presetAxis.Value));
                }

                foreach (var presetCustom in filtered.CustomFunctions)
                {
                    var xboxCustomFunction = (XboxCustomFunction)presetCustom.Function;
                    if (CustomFunctionHelper.GetFunctionType(xboxCustomFunction) == functionType)
                    {
                        var axis = CustomFunctionHelper.GetXboxAxis(xboxCustomFunction, out var pos);
                        mappings.Add(new Mapping((uint)axis, slot.Preset.GetKeys(presetCustom), (short)pos));
                    }
                }

                break;

            case FunctionType.Dpad:
                foreach (var presetDpad in filtered.Dpads)
                {
                    mappings.Add(new Mapping((uint)presetDpad.Direction, slot.Preset.GetKeys(presetDpad)));
                }

                foreach (var customDpad in filtered.CustomFunctions)
                {
                    var xboxFunction = (XboxCustomFunction)customDpad.Function;
                    if (CustomFunctionHelper.GetFunctionType(xboxFunction) == functionType)
                    {
                        var direction = CustomFunctionHelper.GetDpadDirection(xboxFunction);
                        mappings.Add(new Mapping((uint)direction, slot.Preset.GetKeys(customDpad)));
                    }
                }

                break;

            case FunctionType.Trigger:
                foreach (var presetTrigger in filtered.Triggers)
                {
                    mappings.Add(new Mapping(presetTrigger.Trigger, slot.Preset.GetKeys(presetTrigger)));
                }

                foreach (var customFunction in filtered.CustomFunctions)
                {
                    var xboxFunction = (XboxCustomFunction)customFunction.Function;
                    if (CustomFunctionHelper.GetFunctionType(xboxFunction) == functionType)
                    {
                        var trigger = (uint)CustomFunctionHelper.GetXboxTrigger(xboxFunction);
                        mappings.Add(new Mapping(trigger, slot.Preset.GetKeys(customFunction)));
                    }
                }

                break;
        }

        return mappings;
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

    private static bool MatchesSlot(IEmulationSlot slot, InputDevice device) =>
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
                slot.Gamepad.Unplug(false);
                AddPendingReconnect(slot, changedDevice, isKeyboard: true);
            }

            if (slot.Mouse is null || slot.Mouse.Match(changedDevice))
            {
                slot.InvalidateReason = SlotInvalidationReason.Mouse_Unplugged;
                slot.Gamepad.Unplug(false);
                AddPendingReconnect(slot, changedDevice, isKeyboard: false);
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

    private void RefreshAssignedDevices()
    {
        _assignedInputDevices.Clear();
        foreach (var slot in _emulationManager.Slots)
        {
            AddAssignedDevice(slot.Keyboard);
            AddAssignedDevice(slot.Mouse);
        }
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
            CancelAllMacrosLocked();
            _assignedInputDevices.Clear();
            _pendingReconnects.RemoveAll(p => !_emulationManager.Slots.Contains(p.Slot));
        }
    }

    private readonly record struct QueuedInput(InputEventArgs Args, bool IsSynthetic);

    private readonly record struct PressedKeyInfo(InputDevice Device, InputKey Key, DateTimeOffset Since, bool ReleasePending = false);

    private sealed record PendingReconnect(IEmulationSlot Slot, InputDevice Device, bool IsKeyboard);
}
