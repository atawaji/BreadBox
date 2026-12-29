namespace Bread.Core.Input;

using Bread.Core.Domain;

/// <summary>
/// Platform level source of keyboard and mouse input.
/// Infrastructure implements this interface on top of Windows Raw Input.
/// </summary>
/// <remarks>
/// Events are raised on the monitor's callback thread. Raw Input cannot suppress input
/// globally, so <see cref="InputEventArgs.Handled"/> is an informational signal only;
/// per-process hiding is provided by the masking service instead.
/// </remarks>
public interface IInputMonitor : IDisposable
{
    /// <summary>
    /// Raised for every translated key press/release of a connected keyboard or mouse.
    /// </summary>
    event EventHandler<InputEventArgs>? InputActivity;

    /// <summary>
    /// Raised when a keyboard or mouse is attached or removed.
    /// </summary>
    event EventHandler<InputDeviceChangedEventArgs>? InputDeviceChanged;

    /// <summary>
    /// Raised for raw relative mouse movement. Monitors that do not surface relative
    /// deltas keep the default no-op implementation.
    /// </summary>
    event EventHandler<MouseMovementEventArgs>? MouseMovement
    {
        add { }
        remove { }
    }

    /// <summary>
    /// Gets the currently connected keyboards.
    /// </summary>
    IReadOnlyList<Keyboard> Keyboards { get; }

    /// <summary>
    /// Gets the currently connected mice.
    /// </summary>
    IReadOnlyList<Mouse> Mice { get; }

    /// <summary>
    /// Gets whether the monitor is currently capturing input.
    /// </summary>
    bool IsRunning { get; }

    /// <summary>
    /// Starts capturing input.
    /// </summary>
    void Start();

    /// <summary>
    /// Stops capturing input and releases the native context.
    /// </summary>
    void Stop();

    /// <summary>
    /// Determines whether the given key is currently held on the given device.
    /// </summary>
    bool IsKeyDown(InputDevice device, InputKey key);

    /// <summary>
    /// Determines whether the operating system currently reports the key as physically down.
    /// Used by the stuck-key watchdog to distinguish a genuinely held key from a missed
    /// key-up. Returns <see langword="null"/> when physical state cannot be determined.
    /// </summary>
    bool? IsPhysicallyDown(InputDevice device, InputKey key) => null;
}
