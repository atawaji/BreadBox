namespace Bread.Core.Input;

using Bread.Core.Domain;

/// <summary>
/// Helpers for classifying and translating <see cref="InputKey"/> values.
/// </summary>
public static class KeysHelper
{
    public static bool IsMouseWheelKey(InputKey key) =>
        key is InputKey.MouseWheelUp
            or InputKey.MouseWheelDown
            or InputKey.MouseWheelLeft
            or InputKey.MouseWheelRight;

    public static bool IsMouseMoveKey(InputKey key) =>
        key is InputKey.MouseMoveLeft
            or InputKey.MouseMoveRight
            or InputKey.MouseMoveUp
            or InputKey.MouseMoveDown;

    public static bool IsMouseClickKey(InputKey key) =>
        key is InputKey.MouseLeftButton
            or InputKey.MouseRightButton
            or InputKey.MouseMiddleButton
            or InputKey.MouseExtraLeft
            or InputKey.MouseExtraRight;

    /// <summary>
    /// Converts a raw scan code plus its state flags into the logical key exposed to the application.
    /// </summary>
    /// <remarks>
    /// This mirrors the legacy Interception wrapper: E0/E1 prefixed scan codes are mapped to their
    /// logical keys (navigation keys, media keys, right modifiers, Pause, etc.).
    /// </remarks>
    public static InputKey GetCorrectedKey(InputKey key, KeyState state)
    {
        if (state == KeyState.Up || state == KeyState.Down)
        {
            return key;
        }

        if ((state == KeyState.E1 || state == (KeyState.E1 | KeyState.Up)) && key == InputKey.LeftControl)
        {
            return InputKey.Pause;
        }

        if (state == (KeyState.E0 | KeyState.Down) || state == (KeyState.Up | KeyState.E0))
        {
            return key switch
            {
                InputKey.Q => InputKey.MediaPreviousTrack,
                InputKey.G => InputKey.MediaPlayPause,
                InputKey.P => InputKey.MediaNextTrack,
                InputKey.B => InputKey.VolumeUp,
                InputKey.C => InputKey.VolumeDown,
                InputKey.D => InputKey.VolumeMute,

                InputKey.Numpad0 => InputKey.Insert,
                InputKey.Numpad1 => InputKey.End,
                InputKey.Numpad2 => InputKey.Down,
                InputKey.Numpad3 => InputKey.PageDown,
                InputKey.Numpad4 => InputKey.Left,
                InputKey.Numpad6 => InputKey.Right,
                InputKey.Numpad7 => InputKey.Home,
                InputKey.Numpad8 => InputKey.Up,
                InputKey.Numpad9 => InputKey.PageUp,

                InputKey.NumpadAsterisk => InputKey.PrintScreen,
                InputKey.NumpadDelete => InputKey.Delete,
                InputKey.LeftControl => InputKey.RightControl,
                InputKey.LeftAlt => InputKey.RightAlt,
                InputKey.Menu => InputKey.Menu,
                InputKey.LeftBackslashPipe => InputKey.Oem102,
                (InputKey)120 => InputKey.Oem13,
                InputKey.E => InputKey.Oem2,
                InputKey.I => InputKey.Oem3,
                (InputKey)95 => InputKey.Oem5,
                InputKey.Nine => InputKey.Oem6,
                InputKey.M => InputKey.Oem7,
                InputKey.LeftWindows => InputKey.LeftWindows,
                (InputKey)110 => InputKey.Oem4,
                InputKey.LeftShift => InputKey.ShiftModifier,
                InputKey.ScrollLock => InputKey.Break,
                InputKey.Escape => InputKey.Oem0,
                InputKey.ForwardSlashQuestionMark => InputKey.NumpadDivide,
                InputKey.RightWindows => InputKey.RightWindows,
                InputKey.Enter => InputKey.NumpadEnter,
                _ => InputKey.Unknown
            };
        }

        return InputKey.Unknown;
    }
}
