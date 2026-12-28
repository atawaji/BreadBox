namespace Bread.Infrastructure.XInput;

using Bread.Core.Input;
using Microsoft.Extensions.Logging;

/// <summary>
/// Polls physical XInput controllers and publishes normalized snapshots for the first
/// connected controller. Polling runs on a lightweight timer thread; snapshots are only
/// raised when the state actually changes.
/// </summary>
public sealed class XInputGamepadSource : IGamepadInputSource
{
    public static readonly TimeSpan DefaultPollInterval = TimeSpan.FromMilliseconds(16);

    private const int ControllerSlotCount = 4;

    private readonly object _sync = new();
    private readonly Func<int, XInputState?> _stateReader;
    private readonly TimeSpan _pollInterval;
    private readonly ILogger<XInputGamepadSource>? _logger;
    private readonly List<GamepadInputReading> _lastReadings = new();

    private Timer? _timer;
    private bool _running;
    private bool _disposed;
    private bool _hasActiveController;
    private bool _readErrorLogged;
    private int _activeIndex = -1;
    private string? _activeDeviceId;
    private long _pollCount;
    private long _snapshotCount;

    public XInputGamepadSource(
        ILogger<XInputGamepadSource>? logger = null,
        Func<int, XInputState?>? stateReader = null,
        TimeSpan? pollInterval = null)
    {
        _logger = logger;
        _stateReader = stateReader ?? DefaultStateReader;
        _pollInterval = pollInterval ?? DefaultPollInterval;
        if (_pollInterval <= TimeSpan.Zero)
        {
            _pollInterval = DefaultPollInterval;
        }
    }

    public event EventHandler<GamepadInputSnapshotEventArgs>? SnapshotAvailable;

    public bool IsRunning
    {
        get
        {
            lock (_sync)
            {
                return _running;
            }
        }
    }

    public string? ActiveDeviceId
    {
        get
        {
            lock (_sync)
            {
                return _activeDeviceId;
            }
        }
    }

    public long PollCount => Interlocked.Read(ref _pollCount);

    public long SnapshotCount => Interlocked.Read(ref _snapshotCount);

    public void Start()
    {
        lock (_sync)
        {
            if (_disposed || _running)
            {
                return;
            }

            _running = true;
            _timer = new Timer(OnTimer, null, TimeSpan.Zero, _pollInterval);
        }
    }

    public void Stop()
    {
        Timer? timer;
        GamepadInputSnapshot? disconnectSnapshot = null;

        lock (_sync)
        {
            if (!_running && _timer is null)
            {
                return;
            }

            _running = false;
            timer = _timer;
            _timer = null;

            if (_hasActiveController)
            {
                _hasActiveController = false;
                var index = Math.Max(0, _activeIndex);
                _activeIndex = -1;
                _activeDeviceId = null;
                _lastReadings.Clear();
                disconnectSnapshot = GamepadInputSnapshot.Disconnected(index, XInputGamepadMapper.DefaultDeviceId);
            }
        }

        timer?.Dispose();

        if (disconnectSnapshot is not null)
        {
            Interlocked.Increment(ref _snapshotCount);
            SnapshotAvailable?.Invoke(this, new GamepadInputSnapshotEventArgs(disconnectSnapshot));
        }
    }

    /// <summary>
    /// Performs a single poll cycle and raises <see cref="SnapshotAvailable"/> when the
    /// active controller state or connection changed. Exposed for deterministic tests.
    /// </summary>
    public bool Poll() => PollCore(requireRunning: false);

    private bool PollCore(bool requireRunning)
    {
        GamepadInputSnapshot? snapshot;

        lock (_sync)
        {
            if (_disposed || (requireRunning && !_running))
            {
                return false;
            }

            Interlocked.Increment(ref _pollCount);

            XInputState? activeState = null;
            var activeIndex = -1;
            for (var index = 0; index < ControllerSlotCount; index++)
            {
                XInputState? state;
                try
                {
                    state = _stateReader(index);
                }
                catch (Exception exception)
                {
                    if (!_readErrorLogged)
                    {
                        _readErrorLogged = true;
                        _logger?.LogWarning(exception, "Polling XInput slot {Index} failed", index);
                    }

                    state = null;
                }

                if (state.HasValue)
                {
                    activeState = state;
                    activeIndex = index;
                    break;
                }
            }

            if (activeState is null)
            {
                if (!_hasActiveController)
                {
                    return false;
                }

                var previousIndex = Math.Max(0, _activeIndex);
                _hasActiveController = false;
                _activeIndex = -1;
                _activeDeviceId = null;
                _lastReadings.Clear();
                snapshot = GamepadInputSnapshot.Disconnected(previousIndex, XInputGamepadMapper.DefaultDeviceId);
            }
            else
            {
                var readings = XInputGamepadMapper.Map(activeState.Value, XInputGamepadMapper.DefaultDeviceId);
                var changed = !_hasActiveController
                    || _activeIndex != activeIndex
                    || !ReadingsEqual(_lastReadings, readings);
                if (!changed)
                {
                    return false;
                }

                _hasActiveController = true;
                _activeIndex = activeIndex;
                _activeDeviceId = XInputGamepadMapper.DefaultDeviceId;
                _lastReadings.Clear();
                _lastReadings.AddRange(readings);
                snapshot = new GamepadInputSnapshot(activeIndex, XInputGamepadMapper.DefaultDeviceId, true, readings);
            }
        }

        Interlocked.Increment(ref _snapshotCount);
        SnapshotAvailable?.Invoke(this, new GamepadInputSnapshotEventArgs(snapshot));
        return true;
    }

    public void Dispose()
    {
        Timer? timer;
        lock (_sync)
        {
            if (_disposed)
            {
                return;
            }

            _disposed = true;
            _running = false;
            timer = _timer;
            _timer = null;
            _hasActiveController = false;
            _activeIndex = -1;
            _activeDeviceId = null;
            _lastReadings.Clear();
        }

        timer?.Dispose();
    }

    private void OnTimer(object? state)
    {
        try
        {
            PollCore(requireRunning: true);
        }
        catch (Exception exception)
        {
            _logger?.LogWarning(exception, "XInput polling failed");
        }
    }

    private static XInputState? DefaultStateReader(int index) =>
        XInputNative.TryGetState(index, out var state) ? state : null;

    private static bool ReadingsEqual(
        IReadOnlyList<GamepadInputReading> left,
        IReadOnlyList<GamepadInputReading> right)
    {
        if (left.Count != right.Count)
        {
            return false;
        }

        for (var index = 0; index < left.Count; index++)
        {
            var a = left[index];
            var b = right[index];
            if (!a.InputId.Equals(b.InputId)
                || a.IsPressed != b.IsPressed
                || Math.Abs(a.AnalogValue - b.AnalogValue) > 0.0001)
            {
                return false;
            }
        }

        return true;
    }
}
