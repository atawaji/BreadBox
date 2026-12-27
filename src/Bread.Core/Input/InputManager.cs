namespace Bread.Core.Input;

using System.Text;
using Bread.Core.Common;
using Bread.Core.Domain;
using Microsoft.Extensions.Logging;

/// <summary>
/// Default <see cref="IInputManager"/> implementation. Wraps an <see cref="IInputMonitor"/>,
/// maintains the device lists (with the <c>None</c> sentinels first), records input history
/// and detects the emergency gestures.
/// </summary>
/// <remarks>
/// Input events and emergency events are raised synchronously on the monitor's callback thread.
/// UI layers are responsible for dispatching to their UI thread.
/// </remarks>
public sealed class InputManager : ObservableObject, IInputManager
{
    public const InputKey EmergencyLeftKey = InputKey.LeftControl;
    public const InputKey EmergencyRightKey = InputKey.RightControl;

    private readonly IInputMonitor _monitor;
    private readonly ILogger<InputManager>? _logger;
    private readonly object _sync = new();
    private readonly StringBuilder _history = new();
    private List<Keyboard> _keyboards;
    private List<Mouse> _mice;

    private int _emergencyLeftDownCount;
    private int _emergencyLeftUpCount;
    private int _emergencyRightDownCount;
    private int _emergencyRightUpCount;
    private bool _disposed;

    public InputManager(IInputMonitor monitor, ILogger<InputManager>? logger = null)
    {
        _monitor = monitor ?? throw new ArgumentNullException(nameof(monitor));
        _logger = logger;

        _keyboards = BuildKeyboards();
        _mice = BuildMice();

        _monitor.InputActivity += OnMonitorInputActivity;
        _monitor.InputDeviceChanged += OnMonitorInputDeviceChanged;
    }

    public event EventHandler<InputEventArgs>? InputActivity;
    public event EventHandler<InputDeviceChangedEventArgs>? InputDeviceChanged;
    public event EventHandler? EmergencyStop;
    public event EventHandler? EmergencyLeft;
    public event EventHandler? EmergencyRight;
    public event EventHandler? InputMonitorHistoryChanged;

    public IReadOnlyList<Keyboard> Keyboards
    {
        get
        {
            lock (_sync)
            {
                return _keyboards;
            }
        }
    }

    public IReadOnlyList<Mouse> Mice
    {
        get
        {
            lock (_sync)
            {
                return _mice;
            }
        }
    }

    public string InputMonitorHistory
    {
        get
        {
            lock (_sync)
            {
                return _history.ToString();
            }
        }
    }

    public bool IsRunning => _monitor.IsRunning;

    public void Start()
    {
        ThrowIfDisposed();
        _monitor.Start();
        OnPropertyChanged(nameof(IsRunning));
    }

    public void Stop()
    {
        if (_disposed)
        {
            return;
        }

        _monitor.Stop();
        OnPropertyChanged(nameof(IsRunning));
    }

    public void ClearInputMonitorHistory()
    {
        lock (_sync)
        {
            _history.Clear();
        }

        InputMonitorHistoryChanged?.Invoke(this, EventArgs.Empty);
    }

    public bool IsKeyDown(InputDevice device, InputKey key)
    {
        ArgumentNullException.ThrowIfNull(device);
        return _monitor.IsKeyDown(device, key);
    }

    public bool? IsPhysicallyDown(InputDevice device, InputKey key)
    {
        ArgumentNullException.ThrowIfNull(device);
        return _monitor.IsPhysicallyDown(device, key);
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        _monitor.InputActivity -= OnMonitorInputActivity;
        _monitor.InputDeviceChanged -= OnMonitorInputDeviceChanged;
        _monitor.Dispose();
    }

    private void OnMonitorInputActivity(object? sender, InputEventArgs e)
    {
        InputActivity?.Invoke(this, e);

        if (!KeysHelper.IsMouseMoveKey(e.Key))
        {
            AppendHistory(e);
        }

        CheckForEmergencyHit(e);
    }

    private void AppendHistory(InputEventArgs e)
    {
        lock (_sync)
        {
            _history.AppendLine(e.ToString());
        }

        InputMonitorHistoryChanged?.Invoke(this, EventArgs.Empty);
    }

    private void OnMonitorInputDeviceChanged(object? sender, InputDeviceChangedEventArgs e)
    {
        RefreshDevices();
        InputDeviceChanged?.Invoke(this, e);
    }

    private void RefreshDevices()
    {
        var keyboards = BuildKeyboards();
        var mice = BuildMice();

        lock (_sync)
        {
            _keyboards = keyboards;
            _mice = mice;
        }

        OnPropertyChanged(nameof(Keyboards));
        OnPropertyChanged(nameof(Mice));
    }

    private List<Keyboard> BuildKeyboards()
    {
        var keyboards = new List<Keyboard> { Keyboard.None };
        foreach (var keyboard in _monitor.Keyboards)
        {
            if (keyboard.DeviceID != 0)
            {
                keyboards.Add(keyboard);
            }
        }

        return keyboards;
    }

    private List<Mouse> BuildMice()
    {
        var mice = new List<Mouse> { Mouse.None };
        foreach (var mouse in _monitor.Mice)
        {
            if (mouse.DeviceID != 0)
            {
                mice.Add(mouse);
            }
        }

        return mice;
    }

    private void CheckForEmergencyHit(InputEventArgs e)
    {
        var device = e.InputDevice;
        bool isCtrlDown = _monitor.IsKeyDown(device, InputKey.LeftControl)
            || _monitor.IsKeyDown(device, InputKey.RightControl);
        bool isAltDown = _monitor.IsKeyDown(device, InputKey.LeftAlt)
            || _monitor.IsKeyDown(device, InputKey.RightAlt);
        bool isDeleteDown = _monitor.IsKeyDown(device, InputKey.Delete)
            || _monitor.IsKeyDown(device, InputKey.NumpadDelete);

        if (isCtrlDown && isAltDown && isDeleteDown)
        {
            _logger?.LogInformation("Emergency stop detected (Ctrl+Alt+Delete) on {Device}", device.StrongName);
            ResetEmergency();
            EmergencyStop?.Invoke(this, EventArgs.Empty);
            return;
        }

        if (e.Key == EmergencyLeftKey)
        {
            if (e.IsDown)
            {
                _emergencyLeftDownCount++;
            }
            else
            {
                _emergencyLeftUpCount++;
            }
        }
        else if (e.Key == EmergencyRightKey)
        {
            if (e.IsDown)
            {
                _emergencyRightDownCount++;
            }
            else
            {
                _emergencyRightUpCount++;
            }
        }
        else
        {
            ResetEmergency();
            return;
        }

        if (_emergencyLeftDownCount >= 5 && _emergencyLeftUpCount >= 5)
        {
            _logger?.LogInformation("Emergency left gesture detected (5x LeftControl)");
            ResetEmergency();
            EmergencyLeft?.Invoke(this, EventArgs.Empty);
        }
        else if (_emergencyRightDownCount >= 5 && _emergencyRightUpCount >= 5)
        {
            _logger?.LogInformation("Emergency right gesture detected (5x RightControl)");
            ResetEmergency();
            EmergencyRight?.Invoke(this, EventArgs.Empty);
        }
    }

    private void ResetEmergency()
    {
        _emergencyLeftDownCount = 0;
        _emergencyLeftUpCount = 0;
        _emergencyRightDownCount = 0;
        _emergencyRightUpCount = 0;
    }

    private void ThrowIfDisposed()
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
    }
}
