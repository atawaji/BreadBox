namespace Bread.Core.Tests;

using Bread.Core.Domain;
using Bread.Core.Emulation;
using Bread.Core.Input;
using Bread.Core.Preset;

internal sealed class FakeTimeProvider : TimeProvider
{
    public DateTimeOffset UtcNow { get; set; } = new(2025, 1, 1, 0, 0, 0, TimeSpan.Zero);

    public override DateTimeOffset GetUtcNow() => UtcNow;
}

internal sealed class FakeVirtualGamepad : IVirtualGamepad
{
    private readonly Dictionary<uint, bool> _buttons = new();
    private readonly Dictionary<uint, byte> _triggers = new();
    private readonly Dictionary<uint, short> _axes = new();
    private int _dpad;

    public FakeVirtualGamepad(uint userIndex)
    {
        UserIndex = userIndex;
        FriendlyName = $"Fake Gamepad #{userIndex}";
    }

    public event EventHandler? Disconnected;

    public uint UserIndex { get; }

    public string FriendlyName { get; private set; }

    public bool Exists { get; set; }

    public bool IsOwned { get; set; }

    public uint LedNumber { get; set; }

    public int PlugInCallCount { get; private set; }

    public int UnplugCallCount { get; private set; }

    public bool? LastUnplugWasForced { get; private set; }

    public bool PlugInResult { get; set; } = true;

    public Exception? PlugInException { get; set; }

    public bool UnplugResult { get; set; } = true;

    public Action<FakeVirtualGamepad>? OnPlugIn { get; set; }

    public Action<uint, bool>? OnSetButtonState { get; set; }

    public List<string> Calls { get; } = new();

    public bool PlugIn()
    {
        PlugInCallCount++;
        Calls.Add("PlugIn");
        if (PlugInException is not null)
        {
            throw PlugInException;
        }

        if (PlugInResult)
        {
            IsOwned = true;
            Exists = true;
            OnPlugIn?.Invoke(this);
        }

        return PlugInResult;
    }

    public bool Unplug(bool isForced)
    {
        UnplugCallCount++;
        LastUnplugWasForced = isForced;
        Calls.Add($"Unplug({isForced})");
        if (UnplugResult)
        {
            IsOwned = false;
            Exists = false;
        }

        return UnplugResult;
    }

    public bool SetButtonState(uint button, bool value)
    {
        OnSetButtonState?.Invoke(button, value);
        _buttons[button] = value;
        Calls.Add($"Button({button})={value}");
        return true;
    }

    public bool SetTriggerState(uint trigger, byte value)
    {
        _triggers[trigger] = value;
        Calls.Add($"Trigger({trigger})={value}");
        return true;
    }

    public bool SetDpadState(int value)
    {
        _dpad = value;
        Calls.Add($"Dpad={value}");
        return true;
    }

    public bool SetAxisState(uint axis, short value)
    {
        _axes[axis] = value;
        Calls.Add($"Axis({axis})={value}");
        return true;
    }

    public bool SetCustomFunctionState(uint function, bool value)
    {
        return CustomFunctionHelper.SetFunctionState(this, (XboxCustomFunction)function, value);
    }

    public bool GetButtonState(uint button) => _buttons.GetValueOrDefault(button);

    public byte GetTriggerState(uint trigger) => _triggers.GetValueOrDefault(trigger);

    public int GetDpadState() => _dpad;

    public short GetAxisState(uint axis) => _axes.GetValueOrDefault(axis);

    public bool GetCustomFunctionState(uint function)
    {
        var customFunction = (XboxCustomFunction)function;
        return CustomFunctionHelper.GetFunctionType(customFunction) switch
        {
            FunctionType.Button => GetButtonState((uint)CustomFunctionHelper.GetXboxButton(customFunction)),
            FunctionType.Trigger => GetTriggerState((uint)CustomFunctionHelper.GetXboxTrigger(customFunction)) != 0,
            FunctionType.Axis => GetAxisState((uint)CustomFunctionHelper.GetXboxAxis(customFunction, out _)) != 0,
            FunctionType.Dpad => (GetDpadState() & (int)CustomFunctionHelper.GetDpadDirection(customFunction)) != 0,
            _ => false
        };
    }

    public void SetFriendlyName(string friendlyName) => FriendlyName = friendlyName;

    public void RaiseDisconnected() => Disconnected?.Invoke(this, EventArgs.Empty);
}

internal sealed class FakeXInputBus : IXInputBus
{
    public int MaxControllers { get; set; } = 4;

    public int EmptySlotsCount { get; set; } = 4;

    public int ClearAllTagsCount { get; private set; }

    public List<uint> ClearedLeds { get; } = new();

    public void ClearAllTags() => ClearAllTagsCount++;

    public void ClearTagForLed(uint ledNumber) => ClearedLeds.Add(ledNumber);
}

internal sealed class FakeInputMonitor : IInputMonitor
{
    private readonly Dictionary<string, Dictionary<InputKey, bool>> _keyStates = new();

    public event EventHandler<InputEventArgs>? InputActivity;

    public event EventHandler<InputDeviceChangedEventArgs>? InputDeviceChanged;

    public List<Keyboard> KeyboardsList { get; } = new();

    public List<Mouse> MiceList { get; } = new();

    public Func<InputDevice, InputKey, bool?>? PhysicalStateProvider { get; set; }

    public IReadOnlyList<Keyboard> Keyboards => KeyboardsList;

    public IReadOnlyList<Mouse> Mice => MiceList;

    public bool IsRunning { get; private set; }

    public int StartCount { get; private set; }

    public int StopCount { get; private set; }

    public int DisposeCount { get; private set; }

    public void Start()
    {
        StartCount++;
        IsRunning = true;
    }

    public void Stop()
    {
        StopCount++;
        IsRunning = false;
    }

    public bool IsKeyDown(InputDevice device, InputKey key)
    {
        ArgumentNullException.ThrowIfNull(device);
        return _keyStates.TryGetValue(device.StrongName, out var states)
            && states.TryGetValue(key, out var isDown)
            && isDown;
    }

    public bool? IsPhysicallyDown(InputDevice device, InputKey key)
    {
        ArgumentNullException.ThrowIfNull(device);
        return PhysicalStateProvider?.Invoke(device, key);
    }

    public void SetKeyState(InputDevice device, InputKey key, bool isDown)
    {
        if (!_keyStates.TryGetValue(device.StrongName, out var states))
        {
            states = new Dictionary<InputKey, bool>();
            _keyStates[device.StrongName] = states;
        }

        states[key] = isDown;
    }

    public bool RaiseInput(InputDevice device, InputKey key, bool isDown)
    {
        SetKeyState(device, key, isDown);
        var args = new InputEventArgs(device, key, isDown, false);
        InputActivity?.Invoke(this, args);
        return args.Handled;
    }

    public void RaiseDeviceChanged(InputDevice device, bool isRemoved)
    {
        InputDeviceChanged?.Invoke(this, new InputDeviceChangedEventArgs(device, isRemoved));
    }

    public void Dispose()
    {
        DisposeCount++;
        IsRunning = false;
    }
}

internal sealed class TempDirectory : IDisposable
{
    public TempDirectory()
    {
        Path = System.IO.Path.Combine(
            System.IO.Path.GetTempPath(),
            "Bread.Tests",
            Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(Path);
    }

    public string Path { get; }

    public string File(string name) => System.IO.Path.Combine(Path, name);

    public void Dispose()
    {
        try
        {
            Directory.Delete(Path, recursive: true);
        }
        catch (IOException)
        {
        }
        catch (UnauthorizedAccessException)
        {
        }
    }
}

internal static class TestDevices
{
    public static Keyboard CreateKeyboard(uint deviceId = 1) =>
        new(deviceId, $@"HID\VID_KBD_{deviceId}", $"Keyboard_{deviceId:D2}", $"Test Keyboard {deviceId}");

    public static Mouse CreateMouse(uint deviceId = 11) =>
        new(deviceId, $@"HID\VID_MOUSE_{deviceId}", $"Mouse_{deviceId - 10:D2}", $"Test Mouse {deviceId - 10}");
}
