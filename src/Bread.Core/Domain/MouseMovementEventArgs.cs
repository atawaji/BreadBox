namespace Bread.Core.Domain;

using System.Diagnostics;

/// <summary>
/// A relative mouse movement sample captured from a physical mouse. Deltas are raw counts
/// (positive X = right, positive Y = down) and are never synthesized from absolute-position
/// devices such as tablets or RDP pointers.
/// </summary>
public sealed class MouseMovementEventArgs : EventArgs
{
    public MouseMovementEventArgs(InputDevice inputDevice, int deltaX, int deltaY, long? timestampTicks = null)
    {
        InputDevice = inputDevice ?? throw new ArgumentNullException(nameof(inputDevice));
        DeltaX = deltaX;
        DeltaY = deltaY;
        TimestampTicks = timestampTicks ?? Stopwatch.GetTimestamp();
    }

    public InputDevice InputDevice { get; }

    public int DeltaX { get; }

    public int DeltaY { get; }

    public long TimestampTicks { get; }
}
