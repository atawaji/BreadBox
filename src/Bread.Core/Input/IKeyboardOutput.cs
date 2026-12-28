namespace Bread.Core.Input;

using Bread.Core.Domain;

/// <summary>
/// Sink that emits synthetic keyboard key presses (for example gamepad-to-keyboard mappings).
/// </summary>
public interface IKeyboardOutput
{
    /// <summary>
    /// Presses or releases a keyboard key.
    /// </summary>
    void SetKeyState(InputKey key, bool isPressed);
}
