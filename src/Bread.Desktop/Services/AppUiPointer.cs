namespace Bread.Desktop.Services;

using System.Runtime.InteropServices;

/// <summary>
/// Reports whether the pointer is currently over a window owned by this process. Used while
/// capturing a preset binding key so mouse clicks on Bread's own buttons, selectors and lists
/// stay UI input instead of being captured as the binding key.
/// </summary>
internal static class AppUiPointer
{
    public static bool IsOverOwnProcessWindow()
    {
        try
        {
            if (!GetCursorPos(out var point))
            {
                return false;
            }

            var window = WindowFromPoint(point);
            if (window == IntPtr.Zero)
            {
                return false;
            }

            _ = GetWindowThreadProcessId(window, out var processId);
            return processId == (uint)Environment.ProcessId;
        }
        catch
        {
            // If the pointer cannot be resolved, do not suppress input.
            return false;
        }
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct NativePoint
    {
        public int X;
        public int Y;
    }

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetCursorPos(out NativePoint point);

    [DllImport("user32.dll")]
    private static extern IntPtr WindowFromPoint(NativePoint point);

    [DllImport("user32.dll")]
    private static extern uint GetWindowThreadProcessId(IntPtr window, out uint processId);
}
