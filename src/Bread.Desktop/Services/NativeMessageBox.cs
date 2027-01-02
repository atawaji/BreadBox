namespace Bread.Desktop.Services;

using System.Runtime.InteropServices;

/// <summary>
/// Native Win32 message boxes for synchronous startup/shutdown/confirm prompts where an
/// Avalonia modal window cannot be shown safely yet (or a blocking answer is required).
/// </summary>
public static class NativeMessageBox
{
    private const uint MbOk = 0x00000000;
    private const uint MbYesNo = 0x00000004;
    private const uint MbIconError = 0x00000010;
    private const uint MbIconQuestion = 0x00000020;
    private const uint MbIconWarning = 0x00000030;
    private const uint MbDefaultButton2 = 0x00000100;
    private const int IdYes = 6;

    public static void ShowError(string message, string caption) =>
        MessageBoxW(0, message, caption, MbOk | MbIconError);

    public static void ShowWarning(string message, string caption) =>
        MessageBoxW(0, message, caption, MbOk | MbIconWarning);

    public static bool ConfirmDiscard(string message, string caption) =>
        MessageBoxW(0, message, caption, MbYesNo | MbIconQuestion | MbDefaultButton2) == IdYes;

    [DllImport("user32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern int MessageBoxW(nint hWnd, string text, string caption, uint type);
}
