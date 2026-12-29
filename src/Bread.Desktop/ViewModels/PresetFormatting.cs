namespace Bread.Desktop.ViewModels;

using Bread.Core.Domain;
using Bread.Core.Preset;

/// <summary>
/// Human readable labels for the numeric legacy preset mapping values.
/// </summary>
internal static class PresetFormatting
{
    public static string FormatButton(uint button)
    {
        var value = (XboxButton)button;
        return button == 0 ? "None" : value.ToString();
    }

    public static string FormatTrigger(uint trigger) => trigger switch
    {
        0 => "None",
        (uint)XboxTrigger.Left => "Left trigger",
        (uint)XboxTrigger.Right => "Right trigger",
        _ => trigger.ToString()
    };

    public static string FormatAxis(uint axis, short value)
    {
        var axisName = Enum.IsDefined(typeof(XboxAxis), axis) ? ((XboxAxis)axis).ToString() : axis.ToString();
        var direction = value switch
        {
            (short)XboxAxisPosition.Min => "-",
            (short)XboxAxisPosition.Max => "+",
            _ => value.ToString()
        };
        return $"{axisName} {direction}";
    }

    public static string FormatDpad(int direction) =>
        direction == 0 ? "Off" : ((XboxDpadDirection)direction).ToString();

    public static string FormatCustom(uint function) =>
        Enum.IsDefined(typeof(XboxCustomFunction), function)
            ? ((XboxCustomFunction)function).ToString().Replace('_', ' ')
            : function.ToString();

    public static string FormatKey(InputKey key) => key switch
    {
        InputKey.OpenBracketBrace => "[",
        InputKey.CloseBracketBrace => "]",
        InputKey.SemicolonColon => ";",
        InputKey.SingleDoubleQuote => "'",
        InputKey.DashUnderscore => "-",
        InputKey.PlusEquals => "=",
        InputKey.Tilde => "~",
        InputKey.BackslashPipe => "\\",
        InputKey.CommaLeftArrow => ",",
        InputKey.PeriodRightArrow => ".",
        InputKey.ForwardSlashQuestionMark => "/",
        InputKey.LeftControl => "Left Ctrl",
        InputKey.RightControl => "Right Ctrl",
        InputKey.LeftShift => "Left Shift",
        InputKey.RightShift => "Right Shift",
        InputKey.LeftAlt => "Left Alt",
        InputKey.RightAlt => "Right Alt",
        InputKey.LeftWindows => "Left Windows",
        InputKey.Space => "Space",
        _ => key.ToString()
    };

    public static string Summary(IPreset preset)
    {
        var extras = preset.CustomFunctions.Count + preset.Chords.Count + preset.Toggles.Count + preset.Macros.Count;
        var summary = $"{preset.Buttons.Count} buttons · {preset.Triggers.Count} triggers · {preset.Axes.Count} axes · {preset.Dpads.Count} D-pad";
        if (extras > 0)
        {
            summary += $" · {extras} extra";
        }

        var circular = DescribeCircular(preset);
        if (circular.Length > 0)
        {
            summary += $" · {circular}";
        }

        return summary;
    }

    public static string DetailSummary(IPreset preset) =>
        $"{preset.Buttons.Count} buttons · {preset.Triggers.Count} triggers · {preset.Axes.Count} axes · " +
        $"{preset.Dpads.Count} D-pad · {preset.CustomFunctions.Count} custom · {preset.Chords.Count} chords · " +
        $"{preset.Toggles.Count} toggles · {preset.Macros.Count} macros · {DescribeCircular(preset, includeOff: true)}";

    private static string DescribeCircular(IPreset preset, bool includeOff = false)
    {
        var left = preset.CircularMotion?.LeftStick?.Enabled == true;
        var right = preset.CircularMotion?.RightStick?.Enabled == true;
        var parts = new List<string>(3);
        if (left && right)
        {
            parts.Add("circular L+R");
        }
        else if (left)
        {
            parts.Add("circular L");
        }
        else if (right)
        {
            parts.Add("circular R");
        }
        else if (includeOff)
        {
            parts.Add("circular off");
        }

        if (preset.FullRotations.Count > 0)
        {
            parts.Add($"360° {preset.FullRotations.Count}");
        }

        return string.Join(" · ", parts);
    }
}
