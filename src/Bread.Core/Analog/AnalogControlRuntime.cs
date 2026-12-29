namespace Bread.Core.Analog;

using System.Diagnostics;
using Bread.Core.Domain;
using Bread.Core.Emulation;
using Bread.Core.Input;

/// <summary>
/// Receives analogue intents from <see cref="MappingExecutor"/>. Implementations own source
/// arbitration and publication so the executor never competes with another axis writer.
/// </summary>
public interface IAnalogOutputSink
{
    /// <summary>Submits the current value for one stick source.</summary>
    void SubmitSource(
        AnalogStickId stick,
        AnalogSourceKind source,
        double x,
        double y,
        bool active,
        long timestampTicks);

    /// <summary>Releases all source values owned by the sink.</summary>
    void Reset();
}

/// <summary>Receives edge-triggered full-rotation commands from a mapping executor.</summary>
public interface IFullRotationSink
{
    void TriggerFullRotation(AnalogStickId stick, FullRotationDirection direction, long timestampTicks);
}

/// <summary>
/// Optional sink used by <see cref="Bread.Core.Translation.Splitter"/> so legacy preset
/// stick axes and full-rotation bindings flow through the host-owned analogue runtime
/// instead of writing the controller output directly.
/// </summary>
public interface IPresetAxisSink
{
    /// <summary>Submits a preset axis value. Returns true when the sink owns the write.</summary>
    bool SubmitPresetAxis(Bread.Core.Emulation.IEmulationSlot slot, uint axis, short value, long timestampTicks);

    /// <summary>Triggers a preset full-rotation binding. Returns true when handled.</summary>
    bool TriggerPresetFullRotation(
        Bread.Core.Emulation.IEmulationSlot slot,
        AnalogStickId stick,
        FullRotationDirection direction,
        long timestampTicks);
}

/// <summary>Calibrated authoritative output for both sticks at one update instant.</summary>
public sealed record AnalogOutputFrame(
    long TimestampTicks,
    AnalogMotionSnapshot Motion,
    AnalogStickSample LeftSample,
    AnalogStickSample RightSample)
{
    public AnalogStickSample GetSample(AnalogStickId stick) => stick == AnalogStickId.Left ? LeftSample : RightSample;

    public AnalogStickOutput GetResolved(AnalogStickId stick) => Motion.GetStick(stick);

    public (short X, short Y) GetOutputRaw(AnalogStickId stick)
    {
        var sample = GetSample(stick);
        return (sample.OutputRawX, sample.OutputRawY);
    }
}

/// <summary>
/// Single analogue pipeline for one virtual controller: accepts mouse movement, mapped
/// keyboard/analogue intents and typed motion commands, resolves them through
/// <see cref="AnalogMotionEngine"/> and <see cref="AnalogSourceArbiter"/>, applies software
/// calibration once and publishes the result to one <see cref="ControllerOutputService"/>
/// contributor.
/// </summary>
/// <remarks>
/// The runtime does not own a thread or timer. The composition root (BreadHost) owns the
/// update loop and calls <see cref="Update"/> with a monotonic <see cref="Stopwatch"/>
/// timestamp, then <see cref="Publish"/>. Calibration is software-only: it transforms
/// values inside Bread before they reach the virtual controller and never modifies a
/// physical device.
/// </remarks>
public sealed class AnalogControlRuntime : IAnalogOutputSink, IFullRotationSink
{
    /// <summary>Contributor used for published calibrated analog stick output.</summary>
    public const string OutputContributor = "analog-motion";

    private const double MaxStickValue = short.MaxValue;
    private const double RawMouseHoldSeconds = 0.05;
    private const string DefaultMouseKey = "default";

    private readonly object _sync = new();
    private MappingProfile? _profile;
    private readonly string? _backendId;
    private string? _gameKey;
    private AnalogCalibrationProfile _calibration;
    private AnalogArbitrationProfile _arbitration;
    private MouseStickOptions _mouseOptions;
    private readonly AnalogMotionEngine _engine;
    private readonly Dictionary<string, MouseState> _mouseStates = new(StringComparer.OrdinalIgnoreCase);
    private readonly string?[] _mouseOwner = new string?[2];
    private readonly CircularMotionSynthesizer _circular = new();
    private AnalogCircularMotionProfile _circularProfile = new();
    private readonly RequestedVector[] _mappingKeyboard = { new(0, 0, false), new(0, 0, false) };
    private readonly RequestedVector[] _presetDirection = { new(0, 0, false), new(0, 0, false) };
    private readonly double[] _presetAxes = new double[4];
    private readonly RequestedVector[] _rawRequested = { new(0, 0, false), new(0, 0, false) };
    private AnalogOutputFrame _lastFrame;
    private long _lastTimestampTicks;
    private bool _hasTimestamp;
    private bool _adsActive;
    private bool _temporarySensitivityActive;
    private double _temporarySensitivityMultiplier = 1.0;
    private TimeSpan? _temporarySensitivityDuration;

    /// <summary>Creates a runtime bound to a profile, resolving backend and game overrides.</summary>
    public AnalogControlRuntime(MappingProfile profile, string? backendId = null, string? gameKey = null)
    {
        _profile = profile ?? throw new ArgumentNullException(nameof(profile));
        _backendId = backendId;
        _gameKey = gameKey;
        _calibration = profile.GetAnalogCalibration(backendId);
        _arbitration = profile.AnalogArbitration ?? new AnalogArbitrationProfile();
        _mouseOptions = profile.ResolveMouseStick(gameKey) ?? new MouseStickOptions();
        _engine = new AnalogMotionEngine(_arbitration);
        _lastFrame = CreateFrame(0, _engine.Update(0), _calibration);
    }

    /// <summary>Creates a standalone runtime with explicit configuration, used by tests and tooling.</summary>
    public AnalogControlRuntime(
        AnalogCalibrationProfile calibration,
        AnalogArbitrationProfile? arbitration = null,
        MouseStickOptions? mouseOptions = null)
    {
        _calibration = calibration ?? throw new ArgumentNullException(nameof(calibration));
        _arbitration = arbitration ?? new AnalogArbitrationProfile();
        _mouseOptions = mouseOptions ?? new MouseStickOptions();
        _engine = new AnalogMotionEngine(_arbitration);
        _lastFrame = CreateFrame(0, _engine.Update(0), _calibration);
    }

    /// <summary>
    /// Swaps the source profile for another editing target (for example a different slot's
    /// profile). All mouse state and analogue contributions are cleared.
    /// </summary>
    public void SetProfile(MappingProfile profile)
    {
        ArgumentNullException.ThrowIfNull(profile);
        lock (_sync)
        {
            _profile = profile;
            ResetStateLocked();
        }
    }

    /// <summary>Raised after each deterministic update with the calibrated frame.</summary>
    public event EventHandler<AnalogOutputFrame>? FrameUpdated;

    public AnalogMotionEngine Engine => _engine;

    public AnalogSourceArbiter Arbiter => _engine.Arbiter;

    public AnalogCircularMotionProfile CircularMotionProfile
    {
        get
        {
            lock (_sync)
            {
                return _circularProfile;
            }
        }
    }

    /// <summary>Enables opt-in circular-motion diagnostics (requested + emitted positions).</summary>
    public bool CircularDiagnosticsEnabled
    {
        get
        {
            lock (_sync)
            {
                return _circular.DiagnosticsEnabled;
            }
        }
        set
        {
            lock (_sync)
            {
                _circular.DiagnosticsEnabled = value;
            }
        }
    }

    public IReadOnlyList<CircularMotionDiagnosticEntry> GetCircularDiagnostics()
    {
        lock (_sync)
        {
            return _circular.Diagnostics.ToArray();
        }
    }

    public void ClearCircularDiagnostics()
    {
        lock (_sync)
        {
            _circular.ClearDiagnostics();
        }
    }

    /// <summary>Gets the live circular-motion state for one stick.</summary>
    public CircularStickState GetCircularState(AnalogStickId stick)
    {
        lock (_sync)
        {
            return _circular.GetState(stick);
        }
    }

    /// <summary>Applies the active preset's per-stick circular-motion settings.</summary>
    public void SetCircularMotionProfile(AnalogCircularMotionProfile profile)
    {
        ArgumentNullException.ThrowIfNull(profile);
        lock (_sync)
        {
            _circularProfile = profile;
            _circular.Configure(profile, _hasTimestamp ? _lastTimestampTicks : 0);
        }
    }

    /// <summary>Feeds a physical key transition to the optional circular enable/toggle gate.</summary>
    public void SetPhysicalKeyState(InputKey key, bool isDown, long timestampTicks)
    {
        lock (_sync)
        {
            timestampTicks = NormalizeTimestampLocked(timestampTicks);
            SyncConfigurationLocked();
            _circular.Configure(_circularProfile, timestampTicks);
            _circular.SetKeyState(key, isDown, timestampTicks);
            SubmitCircularStateLocked(timestampTicks);
        }
    }

    /// <summary>
    /// Submits a legacy preset axis value (X/Y/Rx/Ry in signed 16-bit space). The axis
    /// values are combined per stick into a direction request for circular processing.
    /// </summary>
    public void SubmitPresetAxis(uint axis, short value, long timestampTicks)
    {
        lock (_sync)
        {
            timestampTicks = NormalizeTimestampLocked(timestampTicks);
            SyncConfigurationLocked();
            _circular.Configure(_circularProfile, timestampTicks);
            var normalized = value < 0 ? value / 32768.0 : value / 32767.0;
            normalized = Math.Clamp(normalized, -1.0, 1.0);

            switch ((XboxAxis)axis)
            {
                case XboxAxis.X:
                    _presetAxes[0] = normalized;
                    break;
                case XboxAxis.Y:
                    _presetAxes[1] = normalized;
                    break;
                case XboxAxis.Rx:
                    _presetAxes[2] = normalized;
                    break;
                case XboxAxis.Ry:
                    _presetAxes[3] = normalized;
                    break;
                default:
                    return;
            }

            _presetDirection[0] = new RequestedVector(_presetAxes[0], _presetAxes[1], _presetAxes[0] != 0 || _presetAxes[1] != 0);
            _presetDirection[1] = new RequestedVector(_presetAxes[2], _presetAxes[3], _presetAxes[2] != 0 || _presetAxes[3] != 0);
            UpdateRequestedLocked(AnalogStickId.Left, timestampTicks);
            UpdateRequestedLocked(AnalogStickId.Right, timestampTicks);
        }
    }

    /// <inheritdoc />
    public void TriggerFullRotation(AnalogStickId stick, FullRotationDirection direction, long timestampTicks)
    {
        lock (_sync)
        {
            timestampTicks = NormalizeTimestampLocked(timestampTicks);
            SyncConfigurationLocked();
            _circular.Configure(_circularProfile, timestampTicks);
            _circular.TriggerFullRotation(stick, direction, timestampTicks);
        }
    }

    public AnalogCalibrationProfile Calibration
    {
        get
        {
            lock (_sync)
            {
                SyncConfigurationLocked();
                return _calibration;
            }
        }
    }

    public AnalogArbitrationProfile Arbitration
    {
        get
        {
            lock (_sync)
            {
                SyncConfigurationLocked();
                return _arbitration;
            }
        }
    }

    public MouseStickOptions MouseOptions
    {
        get
        {
            lock (_sync)
            {
                SyncConfigurationLocked();
                return _mouseOptions;
            }
        }
    }

    public AnalogOutputFrame LastFrame
    {
        get
        {
            lock (_sync)
            {
                return _lastFrame;
            }
        }
    }

    public bool AdsActive
    {
        get
        {
            lock (_sync)
            {
                return _adsActive;
            }
        }
    }

    /// <summary>Updates the profile game key used to resolve per-game mouse-to-stick options.</summary>
    public void SetGameKey(string? gameKey)
    {
        lock (_sync)
        {
            _gameKey = gameKey;
            SyncConfigurationLocked();
        }
    }

    /// <summary>Selects ADS (true) or hip-fire (false) sensitivity for mouse-to-stick.</summary>
    public void SetAdsActive(bool active)
    {
        lock (_sync)
        {
            _adsActive = active;
            foreach (var state in _mouseStates.Values)
            {
                state.Processor.SetAdsActive(active);
            }
        }
    }

    public void SetTemporarySensitivity(double multiplier, TimeSpan? duration = null)
    {
        lock (_sync)
        {
            _temporarySensitivityActive = duration is not { } window || window > TimeSpan.Zero;
            _temporarySensitivityMultiplier = multiplier;
            _temporarySensitivityDuration = duration;
            foreach (var state in _mouseStates.Values)
            {
                state.Processor.SetTemporarySensitivity(multiplier, duration);
            }
        }
    }

    public void ClearTemporarySensitivity()
    {
        lock (_sync)
        {
            _temporarySensitivityActive = false;
            _temporarySensitivityMultiplier = 1.0;
            _temporarySensitivityDuration = null;
            foreach (var state in _mouseStates.Values)
            {
                state.Processor.ClearTemporarySensitivity();
            }
        }
    }

    /// <summary>
    /// Replaces configuration for a standalone runtime. Bound profiles are refreshed
    /// automatically from the profile instance.
    /// </summary>
    public void UpdateConfiguration(
        AnalogCalibrationProfile calibration,
        AnalogArbitrationProfile arbitration,
        MouseStickOptions mouseOptions)
    {
        ArgumentNullException.ThrowIfNull(calibration);
        ArgumentNullException.ThrowIfNull(arbitration);
        ArgumentNullException.ThrowIfNull(mouseOptions);

        lock (_sync)
        {
            var mouseChanged = !ReferenceEquals(_mouseOptions, mouseOptions);
            var calibrationChanged = !ReferenceEquals(_calibration, calibration);
            var arbitrationChanged = !ReferenceEquals(_arbitration, arbitration);
            _calibration = calibration;
            _arbitration = arbitration;
            _mouseOptions = mouseOptions;

            if (calibrationChanged)
            {
                _calibration = calibration;
            }

            if (arbitrationChanged)
            {
                _arbitration = arbitration;
                _engine.Arbiter.Profile = arbitration;
            }

            if (mouseChanged)
            {
                foreach (var state in _mouseStates.Values)
                {
                    state.Processor.UpdateOptions(mouseOptions);
                }

                ReleaseAllMouseSourcesLocked();
            }
        }
    }

    /// <summary>
    /// Submits a mapped keyboard or external analogue intent. Values are clamped by the
    /// engine and never written directly to the controller.
    /// </summary>
    public void SubmitSource(
        AnalogStickId stick,
        AnalogSourceKind source,
        double x,
        double y,
        bool active,
        long timestampTicks)
    {
        lock (_sync)
        {
            timestampTicks = NormalizeTimestampLocked(timestampTicks);
            SyncConfigurationLocked();
            if (source == AnalogSourceKind.Keyboard)
            {
                _mappingKeyboard[Index(stick)] = new RequestedVector(x, y, active);
                UpdateRequestedLocked(stick, timestampTicks);
                return;
            }

            _engine.SubmitSource(stick, source, x, y, active, timestampTicks);
        }
    }

    /// <summary>
    /// Processes raw relative mouse movement from capture and submits the result as the
    /// Mouse source. Call <see cref="Update"/> and <see cref="Publish"/> afterwards.
    /// </summary>
    public void ProcessMouseMovement(double deltaX, double deltaY, long timestampTicks) =>
        ProcessMouseMovement(DefaultMouseKey, deltaX, deltaY, timestampTicks);

    /// <summary>
    /// Processes raw relative mouse movement for one physical mouse identified by its stable
    /// device key. Each mouse keeps its own processor state; the stick target is resolved from
    /// the active profile's enabled movement mappings, falling back to
    /// <see cref="MouseStickOptions.TargetStick"/> when no movement mapping applies to the mouse.
    /// </summary>
    public void ProcessMouseMovement(string? mouseKey, double deltaX, double deltaY, long timestampTicks)
    {
        lock (_sync)
        {
            timestampTicks = NormalizeTimestampLocked(timestampTicks);
            SyncConfigurationLocked();

            var key = string.IsNullOrWhiteSpace(mouseKey) ? DefaultMouseKey : mouseKey;
            var state = GetOrCreateMouseStateLocked(key);
            var elapsed = state.LastEventTicks is { } last
                ? Math.Max(0.0, (timestampTicks - last) / (double)Stopwatch.Frequency)
                : 0.0;

            var (rawX, rawY) = state.Processor.Process(deltaX, deltaY, elapsed);
            state.LastEventTicks = timestampTicks;
            ApplyMouseOutputLocked(key, rawX, rawY, timestampTicks);
        }
    }

    /// <summary>
    /// Advances mouse decay/smoothing and all scripted motions to
    /// <paramref name="timestampTicks"/>, returning the calibrated authoritative frame.
    /// Timestamps must be monotonic.
    /// </summary>
    public AnalogOutputFrame Update(long timestampTicks)
    {
        AnalogOutputFrame frame;
        lock (_sync)
        {
            SyncConfigurationLocked();

            if (_hasTimestamp && timestampTicks < _lastTimestampTicks)
            {
                throw new ArgumentOutOfRangeException(
                    nameof(timestampTicks),
                    timestampTicks,
                    $"Analogue runtime time must be monotonic; last update was {_lastTimestampTicks} ticks.");
            }

            UpdateMouseLocked(timestampTicks);
            SubmitCircularStateLocked(timestampTicks);
            var snapshot = _engine.Update(timestampTicks);
            _lastTimestampTicks = timestampTicks;
            _hasTimestamp = true;
            frame = CreateFrame(timestampTicks, snapshot, _calibration);
            _lastFrame = frame;
        }

        FrameUpdated?.Invoke(this, frame);
        return frame;
    }

    /// <summary>Publishes a calibrated frame to one controller output contributor.</summary>
    public void Publish(ControllerOutputService output, AnalogOutputFrame frame)
    {
        ArgumentNullException.ThrowIfNull(output);
        ArgumentNullException.ThrowIfNull(frame);

        PublishStick(output, AnalogStickId.Left, XboxAxis.X, XboxAxis.Y, frame.LeftSample);
        PublishStick(output, AnalogStickId.Right, XboxAxis.Rx, XboxAxis.Ry, frame.RightSample);
    }

    /// <summary>Updates and publishes in one call; used by the host update loop.</summary>
    public AnalogOutputFrame PublishCurrent(ControllerOutputService output, long timestampTicks)
    {
        var frame = Update(timestampTicks);
        Publish(output, frame);
        return frame;
    }

    /// <summary>Releases every analogue source and resets the runtime clock.</summary>
    public void Reset()
    {
        lock (_sync)
        {
            ResetStateLocked();
        }
    }

    private void ResetStateLocked()
    {
        _engine.Reset();
        _mouseStates.Clear();
        Array.Clear(_mouseOwner);
        _circular.Reset();
        Array.Clear(_mappingKeyboard);
        Array.Clear(_presetDirection);
        Array.Clear(_presetAxes);
        Array.Clear(_rawRequested);
        _lastTimestampTicks = 0;
        _hasTimestamp = false;
        var zero = new AnalogMotionSnapshot(
            0,
            new AnalogStickOutput(AnalogStickId.Left, 0, 0, false, null, _arbitration.LeftStick.Mode),
            new AnalogStickOutput(AnalogStickId.Right, 0, 0, false, null, _arbitration.RightStick.Mode));
        _lastFrame = CreateFrame(0, zero, _calibration);
    }

    /// <summary>Applies software trigger calibration to a raw 0-255 mapping value.</summary>
    public byte CalibrateTrigger(bool right, byte rawValue)
    {
        lock (_sync)
        {
            SyncConfigurationLocked();
            return _calibration.ProcessTrigger(right, rawValue / (double)byte.MaxValue);
        }
    }

    /// <summary>Applies software trigger calibration to a normalized [0,1] value.</summary>
    public byte CalibrateTrigger(bool right, double normalizedValue)
    {
        lock (_sync)
        {
            SyncConfigurationLocked();
            return _calibration.ProcessTrigger(right, Math.Clamp(normalizedValue, 0.0, 1.0));
        }
    }

    /// <summary>Returns a copy of the calibration lab sample for a stick.</summary>
    public AnalogStickSample ProcessStickSample(AnalogStickId stick, double rawX, double rawY)
    {
        lock (_sync)
        {
            SyncConfigurationLocked();
            return _calibration.GetStick(stick).Process(rawX, rawY);
        }
    }

    /// <summary>Compares circular and square boundaries for the same raw stick sample.</summary>
    public (AnalogStickSample Circular, AnalogStickSample Square) CompareBoundaries(
        AnalogStickId stick,
        double rawX,
        double rawY)
    {
        lock (_sync)
        {
            SyncConfigurationLocked();
            var calibration = _calibration.GetStick(stick);
            return (
                calibration.ProcessWithBoundary(rawX, rawY, StickBoundaryMode.Circular),
                calibration.ProcessWithBoundary(rawX, rawY, StickBoundaryMode.Square));
        }
    }

    private void UpdateMouseLocked(long timestampTicks)
    {
        if (_mouseStates.Count == 0 || _mouseOptions.Mode == MouseStickMode.Disabled)
        {
            return;
        }

        foreach (var state in _mouseStates.Values)
        {
            if (state.LastEventTicks is null && !state.Processor.HasOutput)
            {
                continue;
            }

            var elapsed = state.LastEventTicks is { } last
                ? Math.Max(0.0, (timestampTicks - last) / (double)Stopwatch.Frequency)
                : 0.0;

            if (elapsed <= 0 && timestampTicks == state.LastEventTicks)
            {
                // The mouse event already submitted the current value at this exact timestamp;
                // do not run an idle decay step until time actually advances.
                continue;
            }

            if (_mouseOptions.Mode == MouseStickMode.Raw)
            {
                // Raw mode is event-pulsed with a short hold so infrequent move packets stay
                // visible for one tick window without leaving the stick stuck active.
                if (state.Processor.HasOutput && elapsed >= RawMouseHoldSeconds)
                {
                    var (rx, ry) = state.Processor.Process(0, 0, elapsed);
                    state.LastEventTicks = timestampTicks;
                    ApplyMouseOutputLocked(state.Key, rx, ry, timestampTicks);
                }

                continue;
            }

            var (rawX, rawY) = state.Processor.Process(0, 0, elapsed);
            state.LastEventTicks = timestampTicks;
            ApplyMouseOutputLocked(state.Key, rawX, rawY, timestampTicks);
        }
    }

    private MouseState GetOrCreateMouseStateLocked(string key)
    {
        if (_mouseStates.TryGetValue(key, out var existing))
        {
            return existing;
        }

        var state = new MouseState(key, _mouseOptions);
        if (_adsActive)
        {
            state.Processor.SetAdsActive(true);
        }

        if (_temporarySensitivityActive)
        {
            state.Processor.SetTemporarySensitivity(_temporarySensitivityMultiplier, _temporarySensitivityDuration);
        }

        _mouseStates[key] = state;
        return state;
    }

    private void ApplyMouseOutputLocked(string mouseKey, short rawX, short rawY, long timestampTicks)
    {
        var normalizedX = rawX / MaxStickValue;
        var normalizedY = rawY / MaxStickValue;
        var xStick = ResolveMouseAxisStickLocked(mouseKey, MouseControls.MoveX);
        var yStick = ResolveMouseAxisStickLocked(mouseKey, MouseControls.MoveY);

        if (xStick is null && yStick is null)
        {
            return;
        }

        if (xStick == yStick)
        {
            SubmitMouseStickLocked(mouseKey, xStick!.Value, normalizedX, normalizedY, timestampTicks);
            return;
        }

        if (xStick is { } xs)
        {
            SubmitMouseStickLocked(mouseKey, xs, normalizedX, 0, timestampTicks);
        }

        if (yStick is { } ys)
        {
            SubmitMouseStickLocked(mouseKey, ys, 0, normalizedY, timestampTicks);
        }
    }

    private void SubmitMouseStickLocked(
        string mouseKey,
        AnalogStickId stick,
        double x,
        double y,
        long timestampTicks)
    {
        var index = Index(stick);
        var active = x != 0 || y != 0;
        var owner = _mouseOwner[index];

        if (active)
        {
            _mouseOwner[index] = mouseKey;
            _engine.SubmitSource(stick, AnalogSourceKind.Mouse, x, y, true, timestampTicks);
            return;
        }

        // Another mouse currently owns this stick; never let an idle mouse clear its output.
        if (owner is not null && !string.Equals(owner, mouseKey, StringComparison.OrdinalIgnoreCase))
        {
            return;
        }

        _mouseOwner[index] = null;
        _engine.SubmitSource(stick, AnalogSourceKind.Mouse, 0, 0, false, timestampTicks);
    }

    private void ReleaseAllMouseSourcesLocked()
    {
        _engine.ReleaseSource(AnalogStickId.Left, AnalogSourceKind.Mouse);
        _engine.ReleaseSource(AnalogStickId.Right, AnalogSourceKind.Mouse);
        Array.Clear(_mouseOwner);
    }

    /// <summary>
    /// Resolves the stick a relative movement axis drives. Explicit enabled movement mappings
    /// for this mouse (or the wildcard <c>mouse</c> device) take precedence; when no movement
    /// mapping applies at all the legacy <see cref="MouseStickOptions.TargetStick"/> is used
    /// for both axes.
    /// </summary>
    private AnalogStickId? ResolveMouseAxisStickLocked(string mouseKey, string semanticId)
    {
        var profile = _profile;
        if (profile is not null)
        {
            // Any explicit movement mapping for this mouse (including one that only covers the
            // other axis) opts the mouse out of the legacy single-target fallback; an axis with
            // no mapping of its own stays idle instead of leaking onto TargetStick.
            var hasExplicitForMouse = false;
            var bestPriority = int.MinValue;
            var bestSpecific = false;
            string? bestMappingId = null;
            XboxAxis? bestAxis = null;

            foreach (var mapping in profile.Mappings)
            {
                if (!mapping.Enabled
                    || mapping.Direction != MappingDirection.MouseToGamepad
                    || !MouseControls.IsMovementSource(mapping.SourceInputId)
                    || !MatchesMouse(mapping.SourceInputId.DeviceId, mouseKey))
                {
                    continue;
                }

                hasExplicitForMouse = true;
                if (!string.Equals(mapping.SourceInputId.SemanticId, semanticId, StringComparison.OrdinalIgnoreCase))
                {
                    continue;
                }

                if (!MappingTargetSemantics.TryResolve(mapping.TargetAction, out var target)
                    || target.Kind != ResolvedTargetKind.Axis)
                {
                    continue;
                }

                var axis = (XboxAxis)target.ControlId;
                if (!IsAxisForSemantic(semanticId, axis))
                {
                    continue;
                }

                var specific = !string.IsNullOrWhiteSpace(mapping.SourceInputId.DeviceId)
                    && !string.Equals(mapping.SourceInputId.DeviceId, MouseControls.DeviceId, StringComparison.OrdinalIgnoreCase);
                var better = bestAxis is null
                    || (specific && !bestSpecific)
                    || (specific == bestSpecific
                        && (mapping.Priority > bestPriority
                            || (mapping.Priority == bestPriority
                                && string.CompareOrdinal(mapping.MappingId, bestMappingId) < 0)));
                if (better)
                {
                    bestPriority = mapping.Priority;
                    bestSpecific = specific;
                    bestMappingId = mapping.MappingId;
                    bestAxis = axis;
                }
            }

            if (bestAxis is { } resolved)
            {
                return resolved switch
                {
                    XboxAxis.X => AnalogStickId.Left,
                    XboxAxis.Y => AnalogStickId.Left,
                    XboxAxis.Rx => AnalogStickId.Right,
                    XboxAxis.Ry => AnalogStickId.Right,
                    _ => null,
                };
            }

            if (hasExplicitForMouse)
            {
                return null;
            }
        }

        return _mouseOptions.TargetStick;
    }

    private static bool IsAxisForSemantic(string semanticId, XboxAxis axis) =>
        string.Equals(semanticId, MouseControls.MoveX, StringComparison.OrdinalIgnoreCase)
            ? axis is XboxAxis.X or XboxAxis.Rx
            : axis is XboxAxis.Y or XboxAxis.Ry;

    private static bool MatchesMouse(string? mappingDeviceId, string mouseKey)
    {
        if (string.IsNullOrWhiteSpace(mappingDeviceId)
            || string.Equals(mappingDeviceId, MouseControls.DeviceId, StringComparison.OrdinalIgnoreCase))
        {
            return true;
        }

        if (string.Equals(mappingDeviceId, mouseKey, StringComparison.OrdinalIgnoreCase))
        {
            return true;
        }

        return mappingDeviceId.StartsWith("mouse:", StringComparison.OrdinalIgnoreCase)
            && string.Equals(mappingDeviceId[6..], mouseKey, StringComparison.OrdinalIgnoreCase);
    }

    private sealed class MouseState
    {
        public MouseState(string key, MouseStickOptions options)
        {
            Key = key;
            Processor = new MouseToStickProcessor(options);
        }

        public string Key { get; }

        public MouseToStickProcessor Processor { get; }

        public long? LastEventTicks { get; set; }
    }

    private void UpdateRequestedLocked(AnalogStickId stick, long timestampTicks)
    {
        var index = Index(stick);
        var preset = _presetDirection[index];
        var mapping = _mappingKeyboard[index];
        var requested = preset.Active ? preset : mapping;
        _rawRequested[index] = requested;

        _circular.Configure(_circularProfile, timestampTicks);
        _circular.SetRequested(stick, requested.X, requested.Y, requested.Active, timestampTicks);

        if (!_circular.IsSynthesizing(stick))
        {
            _engine.SubmitSource(
                stick,
                AnalogSourceKind.Keyboard,
                Clamp(requested.X),
                Clamp(requested.Y),
                requested.Active,
                timestampTicks);
        }
    }

    private void SubmitCircularStateLocked(long timestampTicks)
    {
        _circular.Configure(_circularProfile, timestampTicks);
        var emissions = _circular.Update(timestampTicks);

        for (var i = 0; i < 2; i++)
        {
            var stick = i == 0 ? AnalogStickId.Left : AnalogStickId.Right;
            if (_circular.IsSynthesizing(stick) || _circular.IsEffectiveEnabled(stick))
            {
                var emission = i == 0 ? emissions.Left : emissions.Right;
                _engine.SubmitSource(
                    stick,
                    AnalogSourceKind.Keyboard,
                    Clamp(emission.X),
                    Clamp(emission.Y),
                    emission.Active,
                    timestampTicks);
            }
            else
            {
                var raw = _rawRequested[i];
                _engine.SubmitSource(
                    stick,
                    AnalogSourceKind.Keyboard,
                    Clamp(raw.X),
                    Clamp(raw.Y),
                    raw.Active,
                    timestampTicks);
            }
        }
    }

    private static int Index(AnalogStickId stick) => stick == AnalogStickId.Left ? 0 : 1;

    private readonly record struct RequestedVector(double X, double Y, bool Active);

    private long NormalizeTimestampLocked(long timestampTicks)
    {
        if (_hasTimestamp && timestampTicks < _lastTimestampTicks)
        {
            return _lastTimestampTicks;
        }

        _lastTimestampTicks = timestampTicks;
        _hasTimestamp = true;
        return timestampTicks;
    }

    private void SyncConfigurationLocked()
    {
        if (_profile is null)
        {
            return;
        }

        var calibration = _profile.GetAnalogCalibration(_backendId);
        if (!ReferenceEquals(_calibration, calibration))
        {
            _calibration = calibration;
        }

        var arbitration = _profile.AnalogArbitration ?? new AnalogArbitrationProfile();
        if (!ReferenceEquals(_arbitration, arbitration))
        {
            _arbitration = arbitration;
            _engine.Arbiter.Profile = arbitration;
        }

        var mouseOptions = _profile.ResolveMouseStick(_gameKey) ?? new MouseStickOptions();
        if (!ReferenceEquals(_mouseOptions, mouseOptions))
        {
            _mouseOptions = mouseOptions;
            foreach (var state in _mouseStates.Values)
            {
                state.Processor.UpdateOptions(mouseOptions);
            }

            ReleaseAllMouseSourcesLocked();
        }
    }

    private static AnalogOutputFrame CreateFrame(
        long timestampTicks,
        AnalogMotionSnapshot snapshot,
        AnalogCalibrationProfile calibration)
    {
        var left = calibration.LeftStick.Process(snapshot.LeftStick.X, snapshot.LeftStick.Y);
        var right = calibration.RightStick.Process(snapshot.RightStick.X, snapshot.RightStick.Y);
        return new AnalogOutputFrame(timestampTicks, snapshot, left, right);
    }

    private static double Clamp(double value) =>
        double.IsFinite(value) ? Math.Clamp(value, -1.0, 1.0) : 0.0;

    private static void PublishStick(
        ControllerOutputService output,
        AnalogStickId stick,
        XboxAxis xAxis,
        XboxAxis yAxis,
        AnalogStickSample sample)
    {
        _ = stick;
        output.SetAxis(OutputContributor, (uint)xAxis, sample.OutputRawX);
        output.SetAxis(OutputContributor, (uint)yAxis, sample.OutputRawY);
    }
}
