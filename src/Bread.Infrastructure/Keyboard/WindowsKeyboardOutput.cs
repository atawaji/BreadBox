namespace Bread.Infrastructure.Keyboard;

using System.Runtime.InteropServices;
using Bread.Core.Domain;
using Bread.Core.Input;
using Microsoft.Extensions.Logging;

/// <summary>
/// Synthesizes keyboard input on Windows via <c>SendInput</c> for
/// gamepad-to-keyboard mappings.
/// </summary>
public sealed class WindowsKeyboardOutput : IKeyboardOutput, IDisposable
{
    private const uint InputKeyboard = 1;
    private const uint KeyEventFExtendedKey = 0x0001;
    private const uint KeyEventFKeyUp = 0x0002;
    private const uint KeyEventFScanCode = 0x0008;

    private readonly object _sync = new();
    private readonly ILogger<WindowsKeyboardOutput>? _logger;
    private readonly HashSet<InputKey> _pressedKeys = new();
    private bool _disposed;

    public WindowsKeyboardOutput(ILogger<WindowsKeyboardOutput>? logger = null)
    {
        _logger = logger;
    }

    /// <inheritdoc />
    public void SetKeyState(InputKey key, bool isPressed)
    {
        if (key == InputKey.None || key == InputKey.Unknown)
        {
            return;
        }

        lock (_sync)
        {
            if (_disposed)
            {
                return;
            }

            if (isPressed)
            {
                if (!_pressedKeys.Add(key))
                {
                    return;
                }
            }
            else if (!_pressedKeys.Remove(key))
            {
                // Never emit a key-up for a key this output did not press.
                return;
            }

            if (!TryMapKey(key, out var scanCode, out var virtualKey, out var extended))
            {
                _logger?.LogDebug("No keyboard output mapping for {Key}", key);
                return;
            }

            var input = new Input
            {
                Type = InputKeyboard,
                Union = new InputUnion
                {
                    Keyboard = new KeyboardInput
                    {
                        VirtualKey = virtualKey,
                        ScanCode = scanCode,
                        Flags = (scanCode != 0 ? KeyEventFScanCode : 0u)
                            | (extended ? KeyEventFExtendedKey : 0u)
                            | (isPressed ? 0u : KeyEventFKeyUp),
                        Time = 0,
                        ExtraInfo = IntPtr.Zero,
                    },
                },
            };

            var sent = SendInput(1, new[] { input }, Marshal.SizeOf<Input>());
            if (sent == 0)
            {
                _logger?.LogDebug("SendInput failed for {Key} (pressed={Pressed})", key, isPressed);
            }
        }
    }

    /// <summary>Releases any keys still held by this output.</summary>
    public void Dispose()
    {
        lock (_sync)
        {
            if (_disposed)
            {
                return;
            }

            foreach (var key in _pressedKeys.ToList())
            {
                SetKeyStateCore(key, isPressed: false);
            }

            _pressedKeys.Clear();
            _disposed = true;
        }
    }

    private void SetKeyStateCore(InputKey key, bool isPressed)
    {
        if (!TryMapKey(key, out var scanCode, out var virtualKey, out var extended))
        {
            return;
        }

        var input = new Input
        {
            Type = InputKeyboard,
            Union = new InputUnion
            {
                Keyboard = new KeyboardInput
                {
                    VirtualKey = virtualKey,
                    ScanCode = scanCode,
                    Flags = (scanCode != 0 ? KeyEventFScanCode : 0u)
                        | (extended ? KeyEventFExtendedKey : 0u)
                        | (isPressed ? 0u : KeyEventFKeyUp),
                },
            },
        };
        SendInput(1, new[] { input }, Marshal.SizeOf<Input>());
    }

    private static bool TryMapKey(InputKey key, out ushort scanCode, out ushort virtualKey, out bool extended)
    {
        scanCode = 0;
        virtualKey = 0;
        extended = false;

        // Primary keys use their PS/2 set 1 make code, which is exactly the InputKey enum value.
        if ((int)key is > 0 and <= 0xFF)
        {
            scanCode = (ushort)key;
            return true;
        }

        switch (key)
        {
            case InputKey.Up: virtualKey = 0x26; extended = true; return true;
            case InputKey.Down: virtualKey = 0x28; extended = true; return true;
            case InputKey.Left: virtualKey = 0x25; extended = true; return true;
            case InputKey.Right: virtualKey = 0x27; extended = true; return true;
            case InputKey.Home: virtualKey = 0x24; extended = true; return true;
            case InputKey.End: virtualKey = 0x23; extended = true; return true;
            case InputKey.PageUp: virtualKey = 0x21; extended = true; return true;
            case InputKey.PageDown: virtualKey = 0x22; extended = true; return true;
            case InputKey.Insert: virtualKey = 0x2D; extended = true; return true;
            case InputKey.Delete: virtualKey = 0x2E; extended = true; return true;
            case InputKey.RightControl: virtualKey = 0xA3; extended = true; return true;
            case InputKey.RightAlt: virtualKey = 0xA5; extended = true; return true;
            case InputKey.NumpadDivide: virtualKey = 0x6F; extended = true; return true;
            case InputKey.NumpadEnter: virtualKey = 0x0D; extended = true; return true;
            case InputKey.PrintScreen: virtualKey = 0x2C; extended = true; return true;
            case InputKey.Break:
            case InputKey.Pause: virtualKey = 0x13; return true;
            case InputKey.MediaPreviousTrack: virtualKey = 0xB1; return true;
            case InputKey.MediaPlayPause: virtualKey = 0xB3; return true;
            case InputKey.MediaNextTrack: virtualKey = 0xB0; return true;
            case InputKey.VolumeUp: virtualKey = 0xAF; return true;
            case InputKey.VolumeDown: virtualKey = 0xAE; return true;
            case InputKey.VolumeMute: virtualKey = 0xAD; return true;
            case InputKey.Oem102: virtualKey = 0xE2; scanCode = 0x56; return true;
            case InputKey.ShiftModifier: virtualKey = 0xA0; return true;
            case InputKey.Oem13: virtualKey = 0xBB; return true;
            case InputKey.Oem0: virtualKey = 0xC0; return true;
            case InputKey.Oem2: virtualKey = 0xBF; return true;
            case InputKey.Oem3: virtualKey = 0xDC; return true;
            case InputKey.Oem4: virtualKey = 0xDB; return true;
            case InputKey.Oem5: virtualKey = 0xDD; return true;
            case InputKey.Oem6: virtualKey = 0xDE; return true;
            case InputKey.Oem7: virtualKey = 0xBA; return true;
            default: return false;
        }
    }

    [DllImport("user32.dll", SetLastError = true)]
    private static extern uint SendInput(uint nInputs, Input[] pInputs, int cbSize);

    [StructLayout(LayoutKind.Sequential)]
    private struct Input
    {
        public uint Type;
        public InputUnion Union;
    }

    [StructLayout(LayoutKind.Explicit)]
    private struct InputUnion
    {
        [FieldOffset(0)]
        public MouseInput Mouse;

        [FieldOffset(0)]
        public KeyboardInput Keyboard;

        [FieldOffset(0)]
        public HardwareInput Hardware;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct MouseInput
    {
        public int Dx;
        public int Dy;
        public uint MouseData;
        public uint Flags;
        public uint Time;
        public IntPtr ExtraInfo;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct KeyboardInput
    {
        public ushort VirtualKey;
        public ushort ScanCode;
        public uint Flags;
        public uint Time;
        public IntPtr ExtraInfo;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct HardwareInput
    {
        public uint Message;
        public ushort ParamL;
        public ushort ParamH;
    }
}
