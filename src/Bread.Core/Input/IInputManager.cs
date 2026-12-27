namespace Bread.Core.Input;

using Bread.Core.Domain;

/// <summary>
/// High level input service used by the application.
/// It exposes the connected devices (including the <see cref="Keyboard.None"/> /
/// <see cref="Mouse.None"/> sentinels), keeps an input history and detects
/// emergency key gestures.
/// </summary>
public interface IInputManager : IDisposable
{
    /// <summary>
    /// Raised when a keyboard or mouse has activity. <see cref="InputEventArgs.Handled"/> is
    /// an informational "consumed" signal; Raw Input cannot block the stroke globally.
    /// </summary>
    event EventHandler<InputEventArgs>? InputActivity;

    /// <summary>
    /// Raised when a keyboard or mouse is attached or removed.
    /// </summary>
    event EventHandler<InputDeviceChangedEventArgs>? InputDeviceChanged;

    /// <summary>
    /// Raised when Ctrl+Alt+Delete is pressed.
    /// </summary>
    event EventHandler? EmergencyStop;

    /// <summary>
    /// Raised when LeftControl is pressed 5 times in a row.
    /// </summary>
    event EventHandler? EmergencyLeft;

    /// <summary>
    /// Raised when RightControl is pressed 5 times in a row.
    /// </summary>
    event EventHandler? EmergencyRight;

    /// <summary>
    /// Raised when <see cref="InputMonitorHistory"/> changes.
    /// </summary>
    event EventHandler? InputMonitorHistoryChanged;

    /// <summary>
    /// Gets the up to date keyboards list. The first element is always <see cref="Keyboard.None"/>.
    /// </summary>
    IReadOnlyList<Keyboard> Keyboards { get; }

    /// <summary>
    /// Gets the up to date mice list. The first element is always <see cref="Mouse.None"/>.
    /// </summary>
    IReadOnlyList<Mouse> Mice { get; }

    /// <summary>
    /// Gets the history of input events as text.
    /// </summary>
    string InputMonitorHistory { get; }

    /// <summary>
    /// Gets whether input capture is running.
    /// </summary>
    bool IsRunning { get; }

    /// <summary>
    /// Starts capturing input.
    /// </summary>
    void Start();

    /// <summary>
    /// Stops capturing input.
    /// </summary>
    void Stop();

    /// <summary>
    /// Clears <see cref="InputMonitorHistory"/>.
    /// </summary>
    void ClearInputMonitorHistory();

    /// <summary>
    /// Determines whether the desired key is currently held on the desired device.
    /// </summary>
    bool IsKeyDown(InputDevice device, InputKey key);

    /// <summary>
    /// Determines whether the operating system currently reports the key as physically down,
    /// or <see langword="null"/> when the underlying monitor cannot tell.
    /// </summary>
    bool? IsPhysicallyDown(InputDevice device, InputKey key) => null;
}
