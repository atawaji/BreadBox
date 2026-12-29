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
public sealed class AnalogControlRuntime : IAnalogOutputSink
{
    /// <summary>Contributor used for published calibrated analog stick output.</summary>
    public const string OutputContributor = "analog-motion";

    private const double MaxStickValue = short.MaxValue;
    private const double RawMouseHoldSeconds = 0.05;

    private readonly object _sync = new();
    private readonly MappingProfile? _profile;
    private readonly string? _backendId;
    private string? _gameKey;
    private AnalogCalibrationProfile _calibration;
    private AnalogArbitrationProfile _arbitration;
    private MouseStickOptions _mouseOptions;
    private readonly AnalogMotionEngine _engine;
    private readonly MouseToStickProcessor _mouse;
    private AnalogOutputFrame _lastFrame;
    private AnalogStickId _lastMouseStick;
    private long _lastTimestampTicks;
    private long? _lastMouseEventTicks;
    private bool _hasTimestamp;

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
        _mouse = new MouseToStickProcessor(_mouseOptions);
        _lastMouseStick = _mouseOptions.TargetStick;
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
        _mouse = new MouseToStickProcessor(_mouseOptions);
        _lastMouseStick = _mouseOptions.TargetStick;
        _lastFrame = CreateFrame(0, _engine.Update(0), _calibration);
    }

    /// <summary>Raised after each deterministic update with the calibrated frame.</summary>
    public event EventHandler<AnalogOutputFrame>? FrameUpdated;

    public AnalogMotionEngine Engine => _engine;

    public AnalogSourceArbiter Arbiter => _engine.Arbiter;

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
                return _mouse.AdsActive;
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
            _mouse.SetAdsActive(active);
        }
    }

    public void SetTemporarySensitivity(double multiplier, TimeSpan? duration = null)
    {
        lock (_sync)
        {
            _mouse.SetTemporarySensitivity(multiplier, duration);
        }
    }

    public void ClearTemporarySensitivity()
    {
        lock (_sync)
        {
            _mouse.ClearTemporarySensitivity();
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
                _mouse.UpdateOptions(mouseOptions);
                if (_lastMouseStick != mouseOptions.TargetStick)
                {
                    _engine.ReleaseSource(_lastMouseStick, AnalogSourceKind.Mouse);
                    _lastMouseStick = mouseOptions.TargetStick;
                }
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
            SyncConfigurationLocked();
            _engine.SubmitSource(stick, source, x, y, active, timestampTicks);
        }
    }

    /// <summary>
    /// Processes raw relative mouse movement from capture and submits the result as the
    /// Mouse source. Call <see cref="Update"/> and <see cref="Publish"/> afterwards.
    /// </summary>
    public void ProcessMouseMovement(double deltaX, double deltaY, long timestampTicks)
    {
        lock (_sync)
        {
            SyncConfigurationLocked();

            var elapsed = _lastMouseEventTicks is { } last
                ? Math.Max(0.0, (timestampTicks - last) / (double)Stopwatch.Frequency)
                : 0.0;

            var (rawX, rawY) = _mouse.Process(deltaX, deltaY, elapsed);
            _lastMouseEventTicks = timestampTicks;

            var targetStick = _mouseOptions.TargetStick;
            if (targetStick != _lastMouseStick)
            {
                _engine.ReleaseSource(_lastMouseStick, AnalogSourceKind.Mouse);
                _lastMouseStick = targetStick;
            }

            var normalizedX = rawX / MaxStickValue;
            var normalizedY = rawY / MaxStickValue;
            var active = rawX != 0 || rawY != 0;
            _engine.SubmitSource(
                targetStick,
                AnalogSourceKind.Mouse,
                normalizedX,
                normalizedY,
                active,
                timestampTicks);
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
            _engine.Reset();
            _mouse.Reset();
            _lastMouseEventTicks = null;
            _lastMouseStick = _mouseOptions.TargetStick;
            _lastTimestampTicks = 0;
            _hasTimestamp = false;
            var zero = new AnalogMotionSnapshot(
                0,
                new AnalogStickOutput(AnalogStickId.Left, 0, 0, false, null, _arbitration.LeftStick.Mode),
                new AnalogStickOutput(AnalogStickId.Right, 0, 0, false, null, _arbitration.RightStick.Mode));
            _lastFrame = CreateFrame(0, zero, _calibration);
        }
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
        if (_mouseOptions.Mode == MouseStickMode.Disabled)
        {
            return;
        }

        var targetStick = _mouseOptions.TargetStick;
        if (targetStick != _lastMouseStick)
        {
            _engine.ReleaseSource(_lastMouseStick, AnalogSourceKind.Mouse);
            _lastMouseStick = targetStick;
        }

        if (_lastMouseEventTicks is null && !_mouse.HasOutput)
        {
            return;
        }

        var elapsed = _lastMouseEventTicks is { } last
            ? Math.Max(0.0, (timestampTicks - last) / (double)Stopwatch.Frequency)
            : 0.0;

        if (elapsed <= 0 && timestampTicks == _lastMouseEventTicks)
        {
            // The mouse event already submitted the current value at this exact timestamp;
            // do not run an idle decay step until time actually advances.
            return;
        }

        if (_mouseOptions.Mode == MouseStickMode.Raw)
        {
            // Raw mode is event-pulsed with a short hold so infrequent move packets stay
            // visible for one tick window without leaving the stick stuck active.
            if (_mouse.HasOutput && elapsed >= RawMouseHoldSeconds)
            {
                var (rx, ry) = _mouse.Process(0, 0, elapsed);
                _engine.SubmitSource(
                    targetStick,
                    AnalogSourceKind.Mouse,
                    rx / MaxStickValue,
                    ry / MaxStickValue,
                    active: false,
                    timestampTicks);
                _lastMouseEventTicks = timestampTicks;
            }

            return;
        }

        var (rawX, rawY) = _mouse.Process(0, 0, elapsed);
        _lastMouseEventTicks = timestampTicks;
        _engine.SubmitSource(
            targetStick,
            AnalogSourceKind.Mouse,
            rawX / MaxStickValue,
            rawY / MaxStickValue,
            active: rawX != 0 || rawY != 0,
            timestampTicks);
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
            _mouse.UpdateOptions(mouseOptions);
            if (_lastMouseStick != mouseOptions.TargetStick)
            {
                _engine.ReleaseSource(_lastMouseStick, AnalogSourceKind.Mouse);
                _lastMouseStick = mouseOptions.TargetStick;
            }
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
