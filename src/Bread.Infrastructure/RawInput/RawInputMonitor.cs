namespace Bread.Infrastructure.RawInput;

using System.ComponentModel;
using System.Diagnostics;
using System.Runtime.InteropServices;
using Bread.Core.Domain;
using Bread.Core.Input;
using Microsoft.Extensions.Logging;

/// <summary>
/// <see cref="IInputMonitor"/> implementation backed by Windows Raw Input.
/// </summary>
/// <remarks>
/// <para>A dedicated message-loop thread owns a message-only window registered with
/// <c>RIDEV_INPUTSINK | RIDEV_DEVNOTIFY</c> for keyboards and mice, so capture keeps
/// working when the application is in the background.</para>
/// <para>Raw Input cannot suppress input globally. <see cref="InputEventArgs.Handled"/> is
/// reported for diagnostics only; use per-process masking when a controller-only mode is
/// required.</para>
/// </remarks>
public sealed class RawInputMonitor : IInputMonitor, IMouseMoveDeadZoneConfigurable
{
    public const int MouseMoveDeadZoneMin = 0;
    public const int MouseMoveDeadZoneMax = 12;

    private static readonly TimeSpan MouseAutoReleaseDelay = TimeSpan.FromMilliseconds(50);
    private const int MaxRawPacketSize = 4096;

    private readonly object _sync = new();
    private readonly Dictionary<string, RawInputDeviceInfo> _devicesByPath = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<IntPtr, RawInputDeviceInfo> _devicesByHandle = new();
    private readonly RawInputStateTracker _stateTracker = new();
    private readonly Dictionary<(string Device, InputKey Key), CancellationTokenSource> _releaseTimers = new();
    private readonly Dictionary<(string Device, InputKey Key), int> _virtualKeys = new();
    private readonly ManualResetEventSlim _ready = new(false);
    private readonly ILogger<RawInputMonitor>? _logger;

    private NativeMethods.WndProcDelegate? _wndProc;
    private IntPtr _instance;
    private IntPtr _hwnd;
    private IntPtr _rawInputBuffer;
    private int _rawInputBufferSize;
    private string? _className;
    private Thread? _thread;
    private Exception? _startException;
    private volatile bool _isRunning;
    private bool _disposed;
    private uint _nextKeyboardId = 1;
    private uint _nextMouseId = 11;
    private int _mouseMoveDeadZone = 1;
    private int _generation;
    private long _inputPackets;
    private long _keyboardEvents;
    private long _mouseEvents;
    private long _mouseMovementSamples;
    private long _deviceChangeEvents;
    private long _duplicateEventsFiltered;
    private long _malformedPackets;

    public RawInputMonitor(ILogger<RawInputMonitor>? logger = null)
    {
        _logger = logger;
    }

    public event EventHandler<InputEventArgs>? InputActivity;

    public event EventHandler<InputDeviceChangedEventArgs>? InputDeviceChanged;

    public event EventHandler<MouseMovementEventArgs>? MouseMovement;

    public IReadOnlyList<Keyboard> Keyboards
    {
        get
        {
            lock (_sync)
            {
                return _devicesByPath.Values
                    .Where(d => d.IsKeyboard && d.IsAttached)
                    .OrderBy(d => d.DeviceId)
                    .Select(d => d.Keyboard)
                    .ToList()
                    .AsReadOnly();
            }
        }
    }

    public IReadOnlyList<Mouse> Mice
    {
        get
        {
            lock (_sync)
            {
                return _devicesByPath.Values
                    .Where(d => !d.IsKeyboard && d.IsAttached)
                    .OrderBy(d => d.DeviceId)
                    .Select(d => d.Mouse)
                    .ToList()
                    .AsReadOnly();
            }
        }
    }

    public bool IsRunning => _isRunning;

    /// <summary>
    /// Gets or sets the minimum mouse movement (0-12) required to report a move key.
    /// </summary>
    public int MouseMoveDeadZone
    {
        get => _mouseMoveDeadZone;
        set => _mouseMoveDeadZone = Math.Clamp(value, MouseMoveDeadZoneMin, MouseMoveDeadZoneMax);
    }

    public long InputPacketsProcessed => Interlocked.Read(ref _inputPackets);

    public long KeyboardEventsProcessed => Interlocked.Read(ref _keyboardEvents);

    public long MouseEventsProcessed => Interlocked.Read(ref _mouseEvents);

    public long MouseMovementSamples => Interlocked.Read(ref _mouseMovementSamples);

    public long DeviceChangeEvents => Interlocked.Read(ref _deviceChangeEvents);

    /// <summary>
    /// Gets a point-in-time snapshot of raw input counters for diagnostics.
    /// </summary>
    public RawInputDiagnostics Diagnostics
    {
        get
        {
            lock (_sync)
            {
                return new RawInputDiagnostics(
                    IsRunning: _isRunning,
                    KeyboardCount: _devicesByPath.Values.Count(d => d.IsKeyboard && d.IsAttached),
                    MouseCount: _devicesByPath.Values.Count(d => !d.IsKeyboard && d.IsAttached),
                    InputPackets: Interlocked.Read(ref _inputPackets),
                    KeyboardEvents: Interlocked.Read(ref _keyboardEvents),
                    MouseEvents: Interlocked.Read(ref _mouseEvents),
                    DeviceChangeEvents: Interlocked.Read(ref _deviceChangeEvents),
                    DuplicateEventsFiltered: Interlocked.Read(ref _duplicateEventsFiltered),
                    MalformedPackets: Interlocked.Read(ref _malformedPackets),
                    MouseMovementSamples: Interlocked.Read(ref _mouseMovementSamples));
            }
        }
    }

    public void Start()
    {
        ThrowIfDisposed();

        lock (_sync)
        {
            if (_isRunning)
            {
                return;
            }

            _startException = null;
            _ready.Reset();
            _generation++;
            _devicesByPath.Clear();
            _devicesByHandle.Clear();
            _stateTracker.Clear();
            _virtualKeys.Clear();
            _releaseTimers.Clear();
            _nextKeyboardId = 1;
            _nextMouseId = 11;
            _isRunning = true;

            _thread = new Thread(ThreadMain)
            {
                IsBackground = true,
                Priority = ThreadPriority.Highest,
                Name = "Raw Input message loop"
            };
            _thread.Start();
        }

        if (!_ready.Wait(TimeSpan.FromSeconds(10)))
        {
            _isRunning = false;
            throw new InvalidOperationException("Raw input monitor failed to start in time.");
        }

        if (_startException is not null)
        {
            _isRunning = false;
            throw new InvalidOperationException("Raw input monitor failed to start.", _startException);
        }
    }

    public void Stop()
    {
        IntPtr hwnd;
        Thread? thread;

        lock (_sync)
        {
            if (!_isRunning)
            {
                return;
            }

            _isRunning = false;
            _generation++;
            hwnd = _hwnd;
            thread = _thread;
            _thread = null;
        }

        if (hwnd != IntPtr.Zero)
        {
            NativeMethods.PostMessage(hwnd, NativeMethods.WmAppStop, IntPtr.Zero, IntPtr.Zero);
        }

        if (thread is not null && !ReferenceEquals(thread, Thread.CurrentThread))
        {
            if (!thread.Join(TimeSpan.FromSeconds(3)))
            {
                _logger?.LogWarning("Raw input thread did not exit in time.");
            }
        }

        CancelAllReleaseTimers();

        lock (_sync)
        {
            foreach (var device in _devicesByPath.Values)
            {
                device.IsAttached = false;
                device.Handle = IntPtr.Zero;
            }

            _devicesByPath.Clear();
            _devicesByHandle.Clear();
            _stateTracker.Clear();
            _virtualKeys.Clear();
            _hwnd = IntPtr.Zero;
        }
    }

    public bool IsKeyDown(InputDevice device, InputKey key)
    {
        ArgumentNullException.ThrowIfNull(device);

        lock (_sync)
        {
            return _stateTracker.IsDown(device.StrongName, key);
        }
    }

    public bool? IsPhysicallyDown(InputDevice device, InputKey key)
    {
        ArgumentNullException.ThrowIfNull(device);

        int virtualKey;
        lock (_sync)
        {
            if (!_virtualKeys.TryGetValue((device.StrongName, key), out virtualKey)
                || !_isRunning)
            {
                return null;
            }
        }

        return (NativeMethods.GetAsyncKeyState(virtualKey) & 0x8000) != 0;
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        Stop();
        _disposed = true;
        _ready.Dispose();
        GC.SuppressFinalize(this);
    }

    private void ThreadMain()
    {
        try
        {
            InitializeWindow();
            RegisterRawInput();
            RescanDevices();

            _ready.Set();

            while (NativeMethods.GetMessage(out var message, IntPtr.Zero, 0, 0) > 0)
            {
                NativeMethods.TranslateMessage(ref message);
                NativeMethods.DispatchMessage(ref message);
            }
        }
        catch (Exception exception)
        {
            _startException = exception;
            _ready.Set();
            _logger?.LogError(exception, "Raw input message loop failed");
        }
        finally
        {
            _isRunning = false;
            UnregisterRawInput();
            FreeRawInputBuffer();

            var hwnd = _hwnd;
            _hwnd = IntPtr.Zero;
            if (hwnd != IntPtr.Zero)
            {
                NativeMethods.DestroyWindow(hwnd);
            }

            if (_className is not null && _instance != IntPtr.Zero)
            {
                NativeMethods.UnregisterClass(_className, _instance);
            }
        }
    }

    private void InitializeWindow()
    {
        _instance = NativeMethods.GetModuleHandle(null);
        _className = "Bread.RawInput." + Guid.NewGuid().ToString("N");
        _wndProc = WndProc;

        var windowClass = new NativeMethods.WndClassEx
        {
            Size = (uint)Marshal.SizeOf<NativeMethods.WndClassEx>(),
            Style = 0,
            WndProc = Marshal.GetFunctionPointerForDelegate(_wndProc),
            ClassExtra = 0,
            WindowExtra = 0,
            Instance = _instance,
            Icon = IntPtr.Zero,
            Cursor = IntPtr.Zero,
            BackgroundBrush = IntPtr.Zero,
            MenuName = null,
            ClassName = _className,
            SmallIcon = IntPtr.Zero
        };

        var atom = NativeMethods.RegisterClassEx(ref windowClass);
        if (atom == 0)
        {
            var error = Marshal.GetLastWin32Error();
            if (error != NativeMethods.ErrorClassAlreadyExists)
            {
                throw new Win32Exception(error, "Failed to register the raw input window class.");
            }
        }

        _hwnd = NativeMethods.CreateWindowEx(
            0,
            _className,
            string.Empty,
            0,
            0,
            0,
            0,
            0,
            NativeMethods.HwndMessage,
            IntPtr.Zero,
            _instance,
            IntPtr.Zero);

        if (_hwnd == IntPtr.Zero)
        {
            throw new Win32Exception(Marshal.GetLastWin32Error(), "Failed to create the raw input window.");
        }
    }

    private void RegisterRawInput()
    {
        var devices = new[]
        {
            new NativeMethods.RawInputDevice
            {
                UsagePage = NativeMethods.UsagePageGenericDesktop,
                Usage = NativeMethods.UsageKeyboard,
                Flags = NativeMethods.RidevInputSink | NativeMethods.RidevDevNotify,
                Target = _hwnd
            },
            new NativeMethods.RawInputDevice
            {
                UsagePage = NativeMethods.UsagePageGenericDesktop,
                Usage = NativeMethods.UsageMouse,
                Flags = NativeMethods.RidevInputSink | NativeMethods.RidevDevNotify,
                Target = _hwnd
            }
        };

        if (!NativeMethods.RegisterRawInputDevices(
                devices,
                (uint)devices.Length,
                (uint)Marshal.SizeOf<NativeMethods.RawInputDevice>()))
        {
            throw new Win32Exception(Marshal.GetLastWin32Error(), "Failed to register raw input devices.");
        }
    }

    private void UnregisterRawInput()
    {
        if (_hwnd == IntPtr.Zero)
        {
            return;
        }

        var devices = new[]
        {
            new NativeMethods.RawInputDevice { UsagePage = NativeMethods.UsagePageGenericDesktop, Usage = NativeMethods.UsageKeyboard, Flags = NativeMethods.RidevRemove },
            new NativeMethods.RawInputDevice { UsagePage = NativeMethods.UsagePageGenericDesktop, Usage = NativeMethods.UsageMouse, Flags = NativeMethods.RidevRemove }
        };
        _ = NativeMethods.RegisterRawInputDevices(devices, (uint)devices.Length, (uint)Marshal.SizeOf<NativeMethods.RawInputDevice>());
    }

    private IntPtr WndProc(IntPtr hwnd, uint message, IntPtr wParam, IntPtr lParam)
    {
        try
        {
            switch (message)
            {
                case NativeMethods.WmInput:
                    HandleRawInput(lParam);
                    return IntPtr.Zero;

                case NativeMethods.WmInputDeviceChange:
                    HandleDeviceChange(wParam, lParam);
                    return IntPtr.Zero;

                case NativeMethods.WmAppStop:
                    NativeMethods.PostQuitMessage(0);
                    return IntPtr.Zero;

                case NativeMethods.WmClose:
                    NativeMethods.PostQuitMessage(0);
                    return IntPtr.Zero;
            }
        }
        catch (Exception exception)
        {
            _logger?.LogError(exception, "Raw input window procedure failed");
        }

        return NativeMethods.DefWindowProc(hwnd, message, wParam, lParam);
    }

    private void HandleRawInput(IntPtr rawInputHandle)
    {
        Interlocked.Increment(ref _inputPackets);

        var headerSize = (uint)Marshal.SizeOf<NativeMethods.RawInputHeader>();
        var size = 0u;
        _ = NativeMethods.GetRawInputData(rawInputHandle, NativeMethods.RidInput, IntPtr.Zero, ref size, headerSize);
        if (size == 0)
        {
            return;
        }

        if (size > MaxRawPacketSize)
        {
            Interlocked.Increment(ref _malformedPackets);
            _logger?.LogDebug("Ignoring oversized raw input packet ({Size} bytes)", size);
            return;
        }

        EnsureRawInputBuffer((int)size);
        var copied = NativeMethods.GetRawInputData(rawInputHandle, NativeMethods.RidInput, _rawInputBuffer, ref size, headerSize);
        if (copied == uint.MaxValue)
        {
            Interlocked.Increment(ref _malformedPackets);
            return;
        }

        ProcessRawInputBuffer(_rawInputBuffer, copied);
    }

    /// <summary>
    /// Validates and dispatches one complete native raw-input packet. Kept internal so
    /// packet-size and malformed-payload handling can be tested without native capture.
    /// </summary>
    internal void ProcessRawInputBuffer(IntPtr buffer, uint size)
    {
        var headerSize = (uint)Marshal.SizeOf<NativeMethods.RawInputHeader>();
        if (buffer == IntPtr.Zero || size == 0)
        {
            return;
        }

        if (size > MaxRawPacketSize || size < headerSize)
        {
            Interlocked.Increment(ref _malformedPackets);
            return;
        }

        var header = Marshal.PtrToStructure<NativeMethods.RawInputHeader>(buffer);
        if (header.Type == NativeMethods.RimTypeKeyboard)
        {
            if (size < headerSize + (uint)Marshal.SizeOf<NativeMethods.RawKeyboard>())
            {
                Interlocked.Increment(ref _malformedPackets);
                return;
            }

            var keyboard = Marshal.PtrToStructure<NativeMethods.RawKeyboard>(IntPtr.Add(buffer, (int)headerSize));
            ProcessKeyboard(header.Device, keyboard);
        }
        else if (header.Type == NativeMethods.RimTypeMouse)
        {
            if (size < headerSize + (uint)Marshal.SizeOf<NativeMethods.RawMouse>())
            {
                Interlocked.Increment(ref _malformedPackets);
                return;
            }

            var mouse = Marshal.PtrToStructure<NativeMethods.RawMouse>(IntPtr.Add(buffer, (int)headerSize));
            ProcessMouse(header.Device, mouse);
        }
    }

    private void ProcessKeyboard(IntPtr handle, NativeMethods.RawKeyboard keyboard)
    {
        var device = ResolveDevice(handle, isKeyboard: true);
        if (device is null)
        {
            return;
        }

        var parsed = RawInputParser.ParseKeyboard(keyboard.MakeCode, keyboard.Flags, keyboard.VirtualKey);
        if (parsed is null)
        {
            return;
        }

        var virtualKey = ResolveVirtualKey(keyboard.MakeCode, keyboard.Flags, keyboard.VirtualKey);
        if (parsed.Value.IsDown)
        {
            if (virtualKey > 0)
            {
                lock (_sync)
                {
                    _virtualKeys[(device.StrongName, parsed.Value.Key)] = virtualKey;
                }
            }
        }

        Interlocked.Increment(ref _keyboardEvents);
        ProcessKeyInfos(device, new[] { parsed.Value });

        if (!parsed.Value.IsDown)
        {
            lock (_sync)
            {
                _virtualKeys.Remove((device.StrongName, parsed.Value.Key));
            }
        }
    }

    private void ProcessMouse(IntPtr handle, NativeMethods.RawMouse mouse)
    {
        var device = ResolveDevice(handle, isKeyboard: false);
        if (device is null)
        {
            return;
        }

        var delta = RawInputParser.ParseMouseDelta(mouse.Flags, mouse.LastX, mouse.LastY);
        var events = RawInputParser.ParseMouse(
            mouse.Flags,
            mouse.ButtonFlags,
            unchecked((short)mouse.ButtonData),
            mouse.LastX,
            mouse.LastY,
            _mouseMoveDeadZone);

        if (events.Count > 0)
        {
            // Track the physical Win32 button state before raising events so diagnostics and
            // the stuck-key watchdog can query it during the synchronous handler.
            lock (_sync)
            {
                foreach (var keyEvent in events)
                {
                    var vk = GetMouseVirtualKey(keyEvent.Key);
                    if (vk == 0)
                    {
                        continue;
                    }

                    var id = (device.StrongName, keyEvent.Key);
                    if (keyEvent.IsDown)
                    {
                        _virtualKeys[id] = vk;
                    }
                    else
                    {
                        _virtualKeys.Remove(id);
                    }
                }
            }

            Interlocked.Add(ref _mouseEvents, events.Count);
            ProcessKeyInfos(device, events);
        }

        if (delta is { } relative)
        {
            Interlocked.Increment(ref _mouseMovementSamples);
            MouseMovement?.Invoke(
                this,
                new MouseMovementEventArgs(device.InputDevice, relative.DeltaX, relative.DeltaY, relative.Timestamp));
        }
    }

    private static int ResolveVirtualKey(ushort makeCode, ushort flags, ushort virtualKey)
    {
        if (virtualKey is not (0 or 0xFF))
        {
            return virtualKey;
        }

        var state = (KeyState)(flags & (RawInputParser.RiKeyBreak | RawInputParser.RiKeyE0 | RawInputParser.RiKeyE1));
        if ((state & KeyState.E0) != 0)
        {
            // MapVirtualKey does not know about the E0 prefix, so resolve the scan codes
            // whose extended form differs from their base form explicitly.
            var extended = makeCode switch
            {
                0x1C => 0x0D, // VK_RETURN (numpad Enter)
                0x1D => 0xA3, // VK_RCONTROL
                0x35 => 0x6F, // VK_DIVIDE
                0x37 => 0x2C, // VK_SNAPSHOT
                0x38 => 0xA5, // VK_RMENU
                0x47 => 0x24, // VK_HOME
                0x48 => 0x26, // VK_UP
                0x49 => 0x21, // VK_PRIOR
                0x4B => 0x25, // VK_LEFT
                0x4D => 0x27, // VK_RIGHT
                0x4F => 0x23, // VK_END
                0x50 => 0x28, // VK_DOWN
                0x51 => 0x22, // VK_NEXT
                0x52 => 0x2D, // VK_INSERT
                0x53 => 0x2E, // VK_DELETE
                _ => 0
            };

            if (extended != 0)
            {
                return extended;
            }
        }

        if (state == KeyState.E1 && makeCode == (ushort)InputKey.LeftControl)
        {
            return 0x13; // VK_PAUSE
        }

        var mapped = NativeMethods.MapVirtualKey(makeCode, NativeMethods.MapvkVscToVkEx);
        return mapped is > 0 and <= 0xFF ? (int)mapped : 0;
    }

    private static int GetMouseVirtualKey(InputKey key) => key switch
    {
        InputKey.MouseLeftButton => 0x01,
        InputKey.MouseRightButton => 0x02,
        InputKey.MouseMiddleButton => 0x04,
        InputKey.MouseExtraLeft => 0x05,
        InputKey.MouseExtraRight => 0x06,
        _ => 0
    };

    private RawInputDeviceInfo? ResolveDevice(IntPtr handle, bool isKeyboard)
    {
        lock (_sync)
        {
            if (_devicesByHandle.TryGetValue(handle, out var existing) && existing.IsAttached)
            {
                return existing;
            }
        }

        var path = GetDeviceName(handle);
        if (string.IsNullOrEmpty(path))
        {
            return null;
        }

        var device = AddOrAttach(handle, path, isKeyboard, out _, out var stateChanged);
        if (stateChanged)
        {
            RaiseInputDeviceChanged(device.InputDevice, isRemoved: false);
        }

        return device;
    }

    private void HandleDeviceChange(IntPtr wParam, IntPtr lParam)
    {
        Interlocked.Increment(ref _deviceChangeEvents);

        if ((int)wParam == NativeMethods.GidcArrival)
        {
            var type = GetDeviceType(lParam);
            if (type is not (NativeMethods.RimTypeKeyboard or NativeMethods.RimTypeMouse))
            {
                return;
            }

            var path = GetDeviceName(lParam);
            if (string.IsNullOrEmpty(path))
            {
                return;
            }

            var device = AddOrAttach(lParam, path, type == NativeMethods.RimTypeKeyboard, out _, out var stateChanged);
            if (stateChanged)
            {
                RaiseInputDeviceChanged(device.InputDevice, isRemoved: false);
            }
        }
        else if ((int)wParam == NativeMethods.GidcRemoval)
        {
            RemoveDevice(lParam);
        }
    }

    internal void RemoveDevice(IntPtr handle)
    {
        RawInputDeviceInfo? removed = null;
        lock (_sync)
        {
            if (!_devicesByHandle.Remove(handle, out var info))
            {
                return;
            }

            if (info.Handle == handle)
            {
                info.Handle = IntPtr.Zero;
            }

            info.IsAttached = false;
            _stateTracker.RemoveDevice(info.StrongName);
            CancelReleaseTimersForDeviceLocked(info.StrongName);
            foreach (var key in _virtualKeys.Keys.Where(k => k.Device == info.StrongName).ToList())
            {
                _virtualKeys.Remove(key);
            }

            removed = info;
        }

        if (removed is not null)
        {
            RaiseInputDeviceChanged(removed.InputDevice, isRemoved: true);
        }
    }

    internal RawInputDeviceInfo AddOrAttach(
        IntPtr handle,
        string path,
        bool isKeyboard,
        out bool isNew,
        out bool stateChanged)
    {
        RawInputDeviceInfo device;
        lock (_sync)
        {
            if (_devicesByPath.TryGetValue(path, out var existing))
            {
                stateChanged = !existing.IsAttached || existing.Handle != handle;
                if (existing.Handle != IntPtr.Zero && existing.Handle != handle)
                {
                    _devicesByHandle.Remove(existing.Handle);
                }

                existing.IsAttached = true;
                existing.Handle = handle;
                _devicesByHandle[handle] = existing;
                device = existing;
                isNew = false;
            }
            else
            {
                var deviceId = isKeyboard ? _nextKeyboardId++ : _nextMouseId++;
                device = new RawInputDeviceInfo(deviceId, path, isKeyboard)
                {
                    Handle = handle,
                    IsAttached = true
                };
                _devicesByPath[path] = device;
                _devicesByHandle[handle] = device;
                isNew = true;
                stateChanged = true;
            }
        }

        return device;
    }

    private void RescanDevices()
    {
        var size = (uint)Marshal.SizeOf<NativeMethods.RawInputDeviceList>();
        var count = 0u;
        var result = NativeMethods.GetRawInputDeviceList(null, ref count, size);
        if (result == uint.MaxValue || count == 0)
        {
            return;
        }

        var list = new NativeMethods.RawInputDeviceList[count];
        if (NativeMethods.GetRawInputDeviceList(list, ref count, size) == uint.MaxValue)
        {
            return;
        }

        var added = new List<RawInputDeviceInfo>();
        for (var i = 0; i < count; i++)
        {
            var item = list[i];
            if (item.Type is not (NativeMethods.RimTypeKeyboard or NativeMethods.RimTypeMouse))
            {
                continue;
            }

            var path = GetDeviceName(item.Device);
            if (string.IsNullOrEmpty(path))
            {
                continue;
            }

            var device = AddOrAttach(item.Device, path, item.Type == NativeMethods.RimTypeKeyboard, out _, out var stateChanged);
            if (stateChanged)
            {
                added.Add(device);
            }
        }

        foreach (var device in added)
        {
            RaiseInputDeviceChanged(device.InputDevice, isRemoved: false);
        }
    }

    private static string? GetDeviceName(IntPtr handle)
    {
        var size = 0u;
        _ = NativeMethods.GetRawInputDeviceInfo(handle, NativeMethods.RidiDeviceName, IntPtr.Zero, ref size);
        if (size == 0 || size > 4096)
        {
            return null;
        }

        var buffer = Marshal.AllocHGlobal((int)size * sizeof(char));
        try
        {
            var copied = NativeMethods.GetRawInputDeviceInfo(handle, NativeMethods.RidiDeviceName, buffer, ref size);
            if (copied == uint.MaxValue || copied == 0)
            {
                return null;
            }

            return Marshal.PtrToStringUni(buffer);
        }
        finally
        {
            Marshal.FreeHGlobal(buffer);
        }
    }

    private static uint GetDeviceType(IntPtr handle)
    {
        var infoSize = (uint)Marshal.SizeOf<NativeMethods.RawInputDeviceInfo>();
        var buffer = Marshal.AllocHGlobal((int)infoSize);
        try
        {
            var info = new NativeMethods.RawInputDeviceInfo { Size = infoSize };
            Marshal.StructureToPtr(info, buffer, false);
            var size = infoSize;
            var result = NativeMethods.GetRawInputDeviceInfo(handle, NativeMethods.RidiDeviceInfo, buffer, ref size);
            if (result == uint.MaxValue)
            {
                return NativeMethods.RimTypeHid;
            }

            return Marshal.PtrToStructure<NativeMethods.RawInputDeviceInfo>(buffer).Type;
        }
        finally
        {
            Marshal.FreeHGlobal(buffer);
        }
    }

    private void ProcessKeyInfos(RawInputDeviceInfo device, IReadOnlyList<RawInputKeyEvent> keyInfos)
    {
        List<RawInputKeyEvent>? accepted = null;
        lock (_sync)
        {
            foreach (var keyInfo in keyInfos)
            {
                if (_stateTracker.TryAccept(device.StrongName, keyInfo))
                {
                    accepted ??= new List<RawInputKeyEvent>(keyInfos.Count);
                    accepted.Add(keyInfo);
                }
                else
                {
                    Interlocked.Increment(ref _duplicateEventsFiltered);
                }
            }
        }

        if (accepted is null)
        {
            return;
        }

        foreach (var keyInfo in accepted)
        {
            RaiseInputActivity(device, keyInfo.Key, keyInfo.IsDown, keyInfo.Timestamp);
            if (keyInfo.IsDown && keyInfo.AutoRelease)
            {
                ReleaseKeyWithDelay(device, keyInfo.Key, MouseAutoReleaseDelay);
            }
        }
    }

    private bool RaiseInputActivity(RawInputDeviceInfo device, InputKey key, bool isDown, long timestamp)
    {
        var handler = InputActivity;
        if (handler is null)
        {
            return false;
        }

        var args = new InputEventArgs(device.InputDevice, key, isDown, handled: false)
        {
            // Preserve the capture-thread timestamp from the raw packet so latency
            // measurements start at packet reception, not at event delivery.
            Timestamp = timestamp,
        };
        try
        {
            handler(this, args);
            return args.Handled;
        }
        catch (Exception exception)
        {
            _logger?.LogError(exception, "An InputActivity subscriber threw an exception");
            return false;
        }
    }

    private void ReleaseKeyWithDelay(RawInputDeviceInfo device, InputKey key, TimeSpan delay)
    {
        var timerKey = (device.StrongName, key);
        var cts = new CancellationTokenSource();
        // Capture the token before the source can be disposed by a stop/cancel/replacement.
        var token = cts.Token;
        int generation;

        lock (_sync)
        {
            generation = _generation;
            if (_releaseTimers.TryGetValue(timerKey, out var previous))
            {
                previous.Cancel();
                previous.Dispose();
            }

            _releaseTimers[timerKey] = cts;
        }

        _ = Task.Run(async () =>
        {
            try
            {
                try
                {
                    await Task.Delay(delay, token).ConfigureAwait(false);
                }
                catch (OperationCanceledException)
                {
                    return;
                }
                catch (ObjectDisposedException)
                {
                    return;
                }

                if (!_isRunning)
                {
                    return;
                }

                bool wasDown = false;
                lock (_sync)
                {
                    if (_releaseTimers.TryGetValue(timerKey, out var current) && ReferenceEquals(current, cts))
                    {
                        _releaseTimers.Remove(timerKey);
                    }
                    else if (_generation != generation)
                    {
                        return;
                    }

                    if (generation != _generation || !device.IsAttached || !_stateTracker.IsDown(device.StrongName, key))
                    {
                        return;
                    }

                    // Auto-release is deliberately forwarded without duplicate filtering; drive
                    // the tracker's state directly so the next real press is seen as a transition.
                    _stateTracker.TryAccept(
                        device.StrongName,
                        new RawInputKeyEvent(key, IsDown: false, AutoRelease: false, Timestamp: Stopwatch.GetTimestamp()));
                    wasDown = true;
                }

                if (wasDown)
                {
                    RaiseInputActivity(device, key, isDown: false, Stopwatch.GetTimestamp());
                }
            }
            catch (Exception exception)
            {
                _logger?.LogDebug(exception, "Delayed auto-release of {Key} failed", key);
            }
            finally
            {
                cts.Dispose();
            }
        });
    }

    private void CancelAllReleaseTimers()
    {
        lock (_sync)
        {
            foreach (var timer in _releaseTimers.Values)
            {
                timer.Cancel();
                timer.Dispose();
            }

            _releaseTimers.Clear();
        }
    }

    private void CancelReleaseTimersForDeviceLocked(string strongName)
    {
        var keys = _releaseTimers.Keys.Where(k => k.Device == strongName).ToList();
        foreach (var key in keys)
        {
            var timer = _releaseTimers[key];
            _releaseTimers.Remove(key);
            timer.Cancel();
            timer.Dispose();
        }
    }

    private void EnsureRawInputBuffer(int size)
    {
        if (_rawInputBuffer != IntPtr.Zero && _rawInputBufferSize >= size)
        {
            return;
        }

        FreeRawInputBuffer();
        _rawInputBufferSize = Math.Max(size, 256);
        _rawInputBuffer = Marshal.AllocHGlobal(_rawInputBufferSize);
    }

    private void FreeRawInputBuffer()
    {
        if (_rawInputBuffer != IntPtr.Zero)
        {
            Marshal.FreeHGlobal(_rawInputBuffer);
            _rawInputBuffer = IntPtr.Zero;
            _rawInputBufferSize = 0;
        }
    }

    private void RaiseInputDeviceChanged(InputDevice device, bool isRemoved)
    {
        var handler = InputDeviceChanged;
        if (handler is null)
        {
            return;
        }

        try
        {
            handler(this, new InputDeviceChangedEventArgs(device, isRemoved));
        }
        catch (Exception exception)
        {
            _logger?.LogError(exception, "An InputDeviceChanged subscriber threw an exception");
        }
    }

    private void ThrowIfDisposed()
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
    }
}
