namespace Bread.Infrastructure.HidMaestro;

using System.Diagnostics;
using HIDMaestro;
using Bread.Core.Common;
using Bread.Core.Domain;
using Bread.Core.Emulation;
using Bread.Core.Preset;
using Microsoft.Extensions.Logging;

/// <summary>
/// <see cref="IVirtualGamepad"/> implementation backed by HIDMaestro.
/// A dedicated output pump thread publishes the mirrored state on a steady cadence.
/// </summary>
public sealed class HidMaestroGamepad : ObservableObject, IVirtualGamepad, IDisposable
{
    public const string FriendlyNamePrefix = "Virtual Xbox 360 Controller";
    private const int PumpIntervalMilliseconds = 8;
    private static readonly TimeSpan KeepAliveInterval = TimeSpan.FromMilliseconds(100);

    private readonly object _sync = new();
    private readonly HidMaestroGamepadState _state = new();
    private readonly uint _userIndex;
    private readonly HidMaestroBus _bus;
    private readonly ILogger? _logger;

    private HMController? _controller;
    private HMProfile? _profile;
    private Thread? _pumpThread;
    private ManualResetEventSlim? _pumpStop;
    private string _friendlyName;
    private uint _ledNumber;
    private TimeSpan _connectionTime;
    private long _submittedStates;
    private long _pumpFailures;
    private DateTimeOffset? _lastSubmitUtc;
    private bool _dirty;
    private bool _faulted;
    private bool _disposed;

    public HidMaestroGamepad(uint userIndex, HidMaestroBus bus, ILogger? logger = null)
    {
        ArgumentNullException.ThrowIfNull(bus);
        if (userIndex is < 1 or > HidMaestroBus.MaxControllersCount)
        {
            throw new ArgumentException("userIndex must be in range 1 - 4", nameof(userIndex));
        }

        _userIndex = userIndex;
        _bus = bus;
        _logger = logger;
        _friendlyName = $"{FriendlyNamePrefix} #{userIndex}";
    }

    public event EventHandler? Disconnected;

    public uint UserIndex => _userIndex;

    public string FriendlyName
    {
        get
        {
            lock (_sync)
            {
                return _friendlyName;
            }
        }

        private set
        {
            bool changed;
            lock (_sync)
            {
                changed = !string.Equals(_friendlyName, value, StringComparison.Ordinal);
                if (changed)
                {
                    _friendlyName = value;
                }
            }

            if (changed)
            {
                OnPropertyChanged();
            }
        }
    }

    public bool Exists
    {
        get
        {
            lock (_sync)
            {
                return _controller is not null;
            }
        }
    }

    public bool IsOwned
    {
        get
        {
            lock (_sync)
            {
                return _controller is not null;
            }
        }
    }

    public uint LedNumber
    {
        get
        {
            lock (_sync)
            {
                return _ledNumber;
            }
        }

        set
        {
            bool changed;
            lock (_sync)
            {
                changed = _ledNumber != value;
                _ledNumber = value;
            }

            if (changed)
            {
                OnPropertyChanged();
            }

            FriendlyName = value is >= 1 and <= 4
                ? $"{FriendlyNamePrefix} #{_userIndex} [Led #{value}]"
                : $"{FriendlyNamePrefix} #{_userIndex}";
        }
    }

    /// <summary>
    /// Gets how long it took from the plug-in request until HIDMaestro created the controller.
    /// </summary>
    public TimeSpan ConnectionTime
    {
        get
        {
            lock (_sync)
            {
                return _connectionTime;
            }
        }
    }

    /// <summary>
    /// Gets a point-in-time snapshot of output pump counters for diagnostics tools.
    /// </summary>
    public HidMaestroDiagnostics Diagnostics
    {
        get
        {
            lock (_sync)
            {
                return new HidMaestroDiagnostics(
                    IsOwned: _controller is not null,
                    SubmittedStates: Interlocked.Read(ref _submittedStates),
                    PumpFailures: Interlocked.Read(ref _pumpFailures),
                    LastSubmitUtc: _lastSubmitUtc,
                    ConnectionTime: _connectionTime);
            }
        }
    }

    public bool PlugIn()
    {
        lock (_sync)
        {
            ThrowIfDisposed();
            if (_controller is not null)
            {
                throw new GamepadIsInUseException(FriendlyName + " is already mounted!");
            }
        }

        if (!_bus.IsDriverInstalled)
        {
            throw new VirtualBusNotInstalledException("HIDMaestro driver is not installed!");
        }

        var stopwatch = Stopwatch.StartNew();
        HMController controller;
        HMProfile profile;
        try
        {
            controller = _bus.CreateController(_userIndex, out profile);
        }
        catch (Exception exception)
        {
            throw MapCreateException(exception);
        }

        HidMaestroGamepadSnapshot snapshot;
        lock (_sync)
        {
            _state.Reset();
            snapshot = _state.Snapshot();
            _dirty = false;
            _faulted = false;
            Interlocked.Exchange(ref _submittedStates, 0);
            Interlocked.Exchange(ref _pumpFailures, 0);
            _lastSubmitUtc = null;
        }

        try
        {
            var initial = HidMaestroStateMapper.CreateState(profile, snapshot);
            controller.SubmitState(in initial);
            Interlocked.Increment(ref _submittedStates);
            lock (_sync)
            {
                _lastSubmitUtc = DateTimeOffset.UtcNow;
            }
        }
        catch (Exception exception)
        {
            try
            {
                controller.Dispose();
            }
            catch (Exception disposeException)
            {
                _logger?.LogWarning(disposeException, "Disposing HIDMaestro controller after failed initial submit failed");
            }

            throw new GamepadException("Failed to submit the initial controller state.", exception);
        }

        var stopEvent = new ManualResetEventSlim(false);
        var thread = new Thread(() => PumpLoop(controller, profile, stopEvent))
        {
            IsBackground = true,
            Name = $"HIDMaestro output pump #{_userIndex}",
            Priority = ThreadPriority.AboveNormal
        };

        lock (_sync)
        {
            ThrowIfDisposed();
            _controller = controller;
            _profile = profile;
            _connectionTime = stopwatch.Elapsed;
            _pumpStop = stopEvent;
            _pumpThread = thread;
            _dirty = true;
        }

        thread.Start();
        return true;
    }

    public bool Unplug(bool isForced)
    {
        HMController? controller;
        Thread? thread;
        ManualResetEventSlim? stop;
        lock (_sync)
        {
            controller = _controller;
            if (controller is null)
            {
                return false;
            }

            _controller = null;
            _profile = null;
            thread = _pumpThread;
            stop = _pumpStop;
            _pumpThread = null;
            _pumpStop = null;
            _faulted = false;
            _dirty = false;
        }

        stop?.Set();
        if (thread is not null && !ReferenceEquals(thread, Thread.CurrentThread))
        {
            thread.Join(TimeSpan.FromSeconds(1));
        }

        stop?.Dispose();

        var success = true;
        try
        {
            controller.Dispose();
        }
        catch (Exception exception)
        {
            success = false;
            _logger?.LogError(exception, "Disposing HIDMaestro controller failed");
        }

        lock (_sync)
        {
            _state.Reset();
        }

        LedNumber = 0;
        return success;
    }

    public bool SetButtonState(uint button, bool value)
    {
        if (!Enum.IsDefined(typeof(XboxButton), button))
        {
            return false;
        }

        return MutateState(() => _state.SetButtonState(button, value));
    }

    public bool SetTriggerState(uint trigger, byte value)
    {
        if (!Enum.IsDefined(typeof(XboxTrigger), trigger))
        {
            return false;
        }

        return MutateState(() => _state.SetTriggerState(trigger, value));
    }

    public bool SetDpadState(int value)
    {
        return MutateState(() => _state.SetDpadState(value));
    }

    public bool SetAxisState(uint axis, short value)
    {
        if (!Enum.IsDefined(typeof(XboxAxis), axis))
        {
            return false;
        }

        return MutateState(() => _state.SetAxisState(axis, value));
    }

    public bool GetButtonState(uint button)
    {
        if (!Enum.IsDefined(typeof(XboxButton), button))
        {
            throw new InvalidOperationException("Xbox controller has no such button: " + button);
        }

        return _state.GetButtonState(button);
    }

    public byte GetTriggerState(uint trigger)
    {
        if (!Enum.IsDefined(typeof(XboxTrigger), trigger))
        {
            throw new InvalidOperationException("Xbox controller has no such trigger: " + trigger);
        }

        return _state.GetTriggerState(trigger);
    }

    public int GetDpadState() => _state.GetDpadState();

    public short GetAxisState(uint axis)
    {
        if (!Enum.IsDefined(typeof(XboxAxis), axis))
        {
            throw new InvalidOperationException("Xbox controller has no such axis: " + axis);
        }

        return _state.GetAxisState(axis);
    }

    public bool SetCustomFunctionState(uint function, bool value)
    {
        if (!Enum.IsDefined(typeof(XboxCustomFunction), function))
        {
            throw new InvalidOperationException("Xbox controller has no such custom function: " + function);
        }

        return CustomFunctionHelper.SetFunctionState(this, (XboxCustomFunction)function, value);
    }

    public bool GetCustomFunctionState(uint function)
    {
        if (!Enum.IsDefined(typeof(XboxCustomFunction), function))
        {
            throw new InvalidOperationException("Xbox controller has no such custom function: " + function);
        }

        var xboxCustomFunction = (XboxCustomFunction)function;
        return CustomFunctionHelper.GetFunctionType(xboxCustomFunction) switch
        {
            FunctionType.Button => GetButtonState((uint)CustomFunctionHelper.GetXboxButton(xboxCustomFunction)),
            FunctionType.Axis => GetAxisState((uint)CustomFunctionHelper.GetXboxAxis(xboxCustomFunction, out _)) != 0,
            FunctionType.Dpad => (GetDpadState() & (int)CustomFunctionHelper.GetDpadDirection(xboxCustomFunction)) != 0,
            FunctionType.Trigger => GetTriggerState((uint)CustomFunctionHelper.GetXboxTrigger(xboxCustomFunction)) != 0,
            _ => throw new NotImplementedException("Not implemented Function Type: " + CustomFunctionHelper.GetFunctionType(xboxCustomFunction))
        };
    }

    public void Dispose()
    {
        lock (_sync)
        {
            if (_disposed)
            {
                return;
            }

            _disposed = true;
        }

        if (Exists || IsOwned)
        {
            Unplug(true);
        }

        GC.SuppressFinalize(this);
    }

    private bool MutateState(Action mutation)
    {
        lock (_sync)
        {
            if (_disposed || _controller is null)
            {
                // Without an owned controller the call has no effect on the mirrored
                // state either, so getters keep reporting the last real output.
                return false;
            }

            mutation();
            _dirty = true;
            return true;
        }
    }

    private void PumpLoop(HMController controller, HMProfile profile, ManualResetEventSlim stopEvent)
    {
        var stopwatch = Stopwatch.StartNew();
        var lastSubmit = TimeSpan.Zero;

        while (!stopEvent.Wait(PumpIntervalMilliseconds))
        {
            HidMaestroGamepadSnapshot snapshot;
            bool shouldSubmit;
            lock (_sync)
            {
                if (_disposed || _faulted || !ReferenceEquals(_controller, controller))
                {
                    break;
                }

                var keepAlive = stopwatch.Elapsed - lastSubmit >= KeepAliveInterval;
                shouldSubmit = _dirty || keepAlive;
                if (!shouldSubmit)
                {
                    continue;
                }

                snapshot = _state.Snapshot();
                _dirty = false;
            }

            try
            {
                var hmState = HidMaestroStateMapper.CreateState(profile, snapshot);
                controller.SubmitState(in hmState);
                Interlocked.Increment(ref _submittedStates);
                lock (_sync)
                {
                    _lastSubmitUtc = DateTimeOffset.UtcNow;
                }

                lastSubmit = stopwatch.Elapsed;
            }
            catch (ObjectDisposedException exception)
            {
                lock (_sync)
                {
                    if (!ReferenceEquals(_controller, controller))
                    {
                        // Expected while Unplug tears the controller down after stopping the pump.
                        break;
                    }

                    _faulted = true;
                }

                Interlocked.Increment(ref _pumpFailures);
                _logger?.LogError(exception, "HIDMaestro output pump used a disposed controller #{UserIndex}", _userIndex);
                RaiseDisconnected();
                break;
            }
            catch (Exception exception)
            {
                Interlocked.Increment(ref _pumpFailures);
                _logger?.LogError(exception, "HIDMaestro output pump failed for controller #{UserIndex}", _userIndex);
                lock (_sync)
                {
                    if (ReferenceEquals(_controller, controller))
                    {
                        _faulted = true;
                    }
                }

                RaiseDisconnected();
                break;
            }
        }
    }

    private void RaiseDisconnected()
    {
        try
        {
            Disconnected?.Invoke(this, EventArgs.Empty);
        }
        catch (Exception exception)
        {
            _logger?.LogError(exception, "A Disconnected subscriber threw an exception");
        }
    }

    private static GamepadException MapCreateException(Exception exception)
    {
        return exception switch
        {
            UnauthorizedAccessException => new VirtualBusNotInstalledException(
                "HIDMaestro requires an elevated process to install its driver or create virtual controllers."),
            DllNotFoundException or BadImageFormatException => new VirtualBusNotInstalledException(
                "HIDMaestro.Core is unavailable for this process architecture (x64 or ARM64 required)."),
            _ when exception.GetType().Name == "HMResourceInUseException" => new GamepadOwnedException(
                "The virtual controller identity is in use by another process: " + exception.Message),
            _ when exception.GetType().Name == "HMProfileException" => new GamepadException(
                "The HIDMaestro profile could not be deployed: " + exception.Message),
            InvalidOperationException when exception.Message.Contains("already in use", StringComparison.OrdinalIgnoreCase)
                => new GamepadIsInUseException(exception.Message),
            _ => new GamepadException("Failed to create the virtual controller: " + exception.Message, exception)
        };
    }

    private void ThrowIfDisposed()
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
    }
}
