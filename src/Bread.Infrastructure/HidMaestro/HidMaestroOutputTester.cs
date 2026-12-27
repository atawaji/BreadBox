namespace Bread.Infrastructure.HidMaestro;

using Bread.Core.Domain;
using Bread.Core.Emulation;

/// <summary>
/// Drives a small set of deterministic states through any <see cref="IVirtualGamepad"/> so
/// a diagnostics UI can verify buttons, triggers, sticks and the D-pad on real hardware.
/// </summary>
public static class HidMaestroOutputTester
{
    private const short AxisMin = (short)XboxAxisPosition.Min;
    private const short AxisCenter = (short)XboxAxisPosition.Center;
    private const short AxisMax = (short)XboxAxisPosition.Max;

    private static readonly XboxButton[] AllButtons =
    {
        XboxButton.A,
        XboxButton.B,
        XboxButton.X,
        XboxButton.Y,
        XboxButton.LeftBumper,
        XboxButton.RightBumper,
        XboxButton.Back,
        XboxButton.Start,
        XboxButton.LeftThumb,
        XboxButton.RightThumb,
        XboxButton.Guide
    };

    /// <summary>
    /// Gets the number of distinct test steps handled by <see cref="ApplyPattern"/>.
    /// </summary>
    public static int PatternCount => 4;

    /// <summary>
    /// Returns a short human readable label for the pattern at <paramref name="step"/>.
    /// </summary>
    public static string DescribePattern(int step) => Normalize(step) switch
    {
        0 => "Neutral",
        1 => "Left side (A, LB, LT, left stick up/left, D-pad up/left)",
        2 => "Right side (B, RB, RT, right stick down/right, D-pad down/right)",
        _ => "All buttons and both triggers"
    };

    /// <summary>
    /// Releases every button, trigger, stick and D-pad direction.
    /// </summary>
    public static void Reset(IVirtualGamepad gamepad)
    {
        ArgumentNullException.ThrowIfNull(gamepad);

        foreach (var button in AllButtons)
        {
            gamepad.SetButtonState((uint)button, false);
        }

        gamepad.SetTriggerState((uint)XboxTrigger.Left, 0);
        gamepad.SetTriggerState((uint)XboxTrigger.Right, 0);
        gamepad.SetAxisState((uint)XboxAxis.X, AxisCenter);
        gamepad.SetAxisState((uint)XboxAxis.Y, AxisCenter);
        gamepad.SetAxisState((uint)XboxAxis.Rx, AxisCenter);
        gamepad.SetAxisState((uint)XboxAxis.Ry, AxisCenter);
        gamepad.SetDpadState((int)XboxDpadDirection.Off);
    }

    /// <summary>
    /// Applies the test pattern for <paramref name="step"/>, cycling through
    /// <see cref="PatternCount"/> patterns.
    /// </summary>
    public static void ApplyPattern(IVirtualGamepad gamepad, int step)
    {
        ArgumentNullException.ThrowIfNull(gamepad);

        Reset(gamepad);
        switch (Normalize(step))
        {
            case 1:
                SetButtons(gamepad, XboxButton.A, XboxButton.LeftBumper, XboxButton.LeftThumb);
                gamepad.SetTriggerState((uint)XboxTrigger.Left, byte.MaxValue);
                gamepad.SetAxisState((uint)XboxAxis.X, AxisMin);
                gamepad.SetAxisState((uint)XboxAxis.Y, AxisMax);
                gamepad.SetDpadState((int)(XboxDpadDirection.Up | XboxDpadDirection.Left));
                break;

            case 2:
                SetButtons(gamepad, XboxButton.B, XboxButton.RightBumper, XboxButton.RightThumb);
                gamepad.SetTriggerState((uint)XboxTrigger.Right, byte.MaxValue);
                gamepad.SetAxisState((uint)XboxAxis.Rx, AxisMax);
                gamepad.SetAxisState((uint)XboxAxis.Ry, AxisMin);
                gamepad.SetDpadState((int)(XboxDpadDirection.Down | XboxDpadDirection.Right));
                break;

            case 3:
                SetButtons(gamepad, AllButtons);
                gamepad.SetTriggerState((uint)XboxTrigger.Left, byte.MaxValue);
                gamepad.SetTriggerState((uint)XboxTrigger.Right, byte.MaxValue);
                gamepad.SetAxisState((uint)XboxAxis.X, AxisMax);
                gamepad.SetAxisState((uint)XboxAxis.Y, AxisMin);
                gamepad.SetAxisState((uint)XboxAxis.Rx, AxisMin);
                gamepad.SetAxisState((uint)XboxAxis.Ry, AxisMax);
                break;
        }
    }

    private static void SetButtons(IVirtualGamepad gamepad, params XboxButton[] buttons)
    {
        foreach (var button in buttons)
        {
            gamepad.SetButtonState((uint)button, true);
        }
    }

    private static int Normalize(int step)
    {
        var normalized = step % PatternCount;
        return normalized < 0 ? normalized + PatternCount : normalized;
    }
}
