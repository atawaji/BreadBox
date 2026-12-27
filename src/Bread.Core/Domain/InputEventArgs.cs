namespace Bread.Core.Domain;

using System.Diagnostics;

/// <summary>
/// A single logical input event raised by the capture monitor.
/// </summary>
/// <remarks>
/// <para><see cref="Timestamp"/> is recorded on the capture thread using a monotonic clock
/// (<see cref="Stopwatch.GetTimestamp"/>) so capture-to-translation and translation-to-output
/// latency can be measured without being affected by clock adjustments.</para>
/// </remarks>
public class InputEventArgs : EventArgs
{
    private static readonly double TimestampFrequency = 1000.0 / Stopwatch.Frequency;

    public InputEventArgs(InputDevice inputDevice, InputKey key, bool isDown, bool handled)
    {
        InputDevice = inputDevice ?? throw new ArgumentNullException(nameof(inputDevice));
        Key = key;
        IsDown = isDown;
        Handled = handled;
        Timestamp = Stopwatch.GetTimestamp();
    }

    /// <summary>Gets the monotonic timestamp (Stopwatch ticks) captured on the input thread.</summary>
    public long Timestamp { get; init; }

    /// <summary>Gets the timestamp as milliseconds since the process started.</summary>
    public double TimestampMs => Timestamp * TimestampFrequency;

    public InputDevice InputDevice { get; }
    public InputKey Key { get; }
    public bool IsDown { get; }
    public bool Handled { get; set; }

    public override string ToString() =>
        $"{Key} on {InputDevice.StrongName} {(IsDown ? "pressed" : "released")}";
}