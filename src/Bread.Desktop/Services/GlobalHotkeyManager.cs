namespace Bread.Desktop.Services;

using System.ComponentModel;
using System.Runtime.InteropServices;
using Avalonia.Controls;
using Bread.Core.Settings;

/// <summary>Outcome of registering one configured global hotkey with Windows.</summary>
public sealed record HotkeyRegistrationResult(HotkeyAction Action, HotkeyGesture Gesture, bool Registered, string? Error);

/// <summary>
/// Registers system-wide hotkeys through <c>RegisterHotKey</c> against the main window's
/// HWND and dispatches <c>WM_HOTKEY</c> back to <see cref="Pressed"/>. Registration failures
/// (for example another application owns the chord) are reported per action instead of thrown.
/// </summary>
public sealed class GlobalHotkeyManager : IDisposable
{
    private const int WmHotkey = 0x0312;
    private const uint ModNoRepeat = 0x4000;
    private const int FirstHotkeyId = 0x4200;

    private readonly IntPtr _windowHandle;
    private readonly TopLevel _window;
    private readonly Win32Properties.CustomWndProcHookCallback _wndProc;
    private readonly Dictionary<int, HotkeyAction> _handlers = new();
    private bool _disposed;

    public GlobalHotkeyManager(TopLevel window)
    {
        ArgumentNullException.ThrowIfNull(window);
        _window = window;
        _windowHandle = window.TryGetPlatformHandle()?.Handle ?? IntPtr.Zero;
        if (_windowHandle == IntPtr.Zero)
        {
            throw new InvalidOperationException("The window handle must exist before hotkeys can be registered.");
        }

        _wndProc = WndProc;
        Win32Properties.AddWndProcHookCallback(window, _wndProc);
    }

    /// <summary>Raised on the UI thread when a registered chord is pressed.</summary>
    public event EventHandler<HotkeyAction>? Pressed;

    public IReadOnlyList<HotkeyRegistrationResult> RegisterAll(AppSettings settings)
    {
        ArgumentNullException.ThrowIfNull(settings);
        ObjectDisposedException.ThrowIf(_disposed, this);
        UnregisterAll();

        var results = new List<HotkeyRegistrationResult>();
        if (!settings.Hotkeys.Enabled)
        {
            return results;
        }

        foreach (var action in Enum.GetValues<HotkeyAction>())
        {
            if (!settings.Hotkeys.Bindings.TryGetValue(action.ToString(), out var text)
                || string.IsNullOrWhiteSpace(text)
                || !HotkeyGesture.TryParse(text, out var gesture))
            {
                continue;
            }

            var id = FirstHotkeyId + (int)action;
            var modifiers = (uint)gesture.Modifiers | ModNoRepeat;
            if (RegisterHotKey(_windowHandle, id, modifiers, gesture.VirtualKey))
            {
                _handlers[id] = action;
                results.Add(new HotkeyRegistrationResult(action, gesture, true, null));
            }
            else
            {
                var error = new Win32Exception(Marshal.GetLastWin32Error()).Message;
                results.Add(new HotkeyRegistrationResult(action, gesture, false, error));
            }
        }

        return results;
    }

    public void UnregisterAll()
    {
        foreach (var id in _handlers.Keys.ToArray())
        {
            UnregisterHotKey(_windowHandle, id);
        }

        _handlers.Clear();
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        UnregisterAll();
        Win32Properties.RemoveWndProcHookCallback(_window, _wndProc);
    }

    private IntPtr WndProc(IntPtr hwnd, uint msg, IntPtr wParam, IntPtr lParam, ref bool handled)
    {
        if (msg == WmHotkey && _handlers.TryGetValue(wParam.ToInt32(), out var action))
        {
            handled = true;
            Pressed?.Invoke(this, action);
        }

        return IntPtr.Zero;
    }

    [DllImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool RegisterHotKey(IntPtr hWnd, int id, uint fsModifiers, uint vk);

    [DllImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool UnregisterHotKey(IntPtr hWnd, int id);
}
