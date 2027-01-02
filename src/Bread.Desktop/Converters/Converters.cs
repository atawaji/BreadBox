namespace Bread.Desktop.Converters;

using System.Globalization;
using Avalonia;
using Avalonia.Data;
using Avalonia.Data.Converters;
using Avalonia.Media;
using Microsoft.Extensions.Logging;

/// <summary>
/// Converts <see cref="bool"/> to its inverse; useful for <c>IsEnabled</c> and visibility bindings.
/// </summary>
public sealed class InverseBooleanConverter : IValueConverter
{
    public object? Convert(object? value, Type targetType, object? parameter, CultureInfo culture) =>
        value is bool flag ? !flag : true;

    public object? ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture) =>
        value is bool flag ? !flag : false;
}

/// <summary>
/// Converts <see cref="bool"/> to visibility for Avalonia's <c>IsVisible</c> property.
/// </summary>
public sealed class BooleanToVisibilityConverter : IValueConverter
{
    public object? Convert(object? value, Type targetType, object? parameter, CultureInfo culture) =>
        value is bool flag && flag;

    public object? ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture) =>
        value is bool flag && flag;
}

/// <summary>
/// Shows an element when the bound <see cref="bool"/> is <see langword="false"/>.
/// </summary>
public sealed class InverseBooleanToVisibilityConverter : IValueConverter
{
    public object? Convert(object? value, Type targetType, object? parameter, CultureInfo culture) =>
        !(value is true);

    public object? ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture) =>
        !(value is true);
}

/// <summary>
/// Maps a log level to a foreground brush suitable for the dark activity log panel.
/// </summary>
public sealed class LogLevelToBrushConverter : IValueConverter
{
    private static readonly IBrush InformationBrush = CreateBrush(0xE2, 0xE8, 0xF0);
    private static readonly IBrush WarningBrush = CreateBrush(0xFB, 0xBF, 0x24);
    private static readonly IBrush ErrorBrush = CreateBrush(0xF8, 0x71, 0x71);
    private static readonly IBrush DebugBrush = CreateBrush(0x94, 0xA3, 0xB8);

    public object? Convert(object? value, Type targetType, object? parameter, CultureInfo culture) =>
        value is LogLevel level
            ? level switch
            {
                LogLevel.Critical or LogLevel.Error => ErrorBrush,
                LogLevel.Warning => WarningBrush,
                LogLevel.Trace or LogLevel.Debug => DebugBrush,
                _ => InformationBrush
            }
            : InformationBrush;

    public object? ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture) =>
        BindingOperations.DoNothing;

    private static IBrush CreateBrush(byte red, byte green, byte blue) =>
        new SolidColorBrush(Color.FromRgb(red, green, blue));
}

/// <summary>
/// Shows an <see cref="Bread.Core.Domain.InputKey"/> with a readable label
/// (for example <c>Left Shift</c> instead of <c>LeftShift</c>) inside item templates.
/// </summary>
public sealed class InputKeyDisplayConverter : IValueConverter
{
    public object? Convert(object? value, Type targetType, object? parameter, CultureInfo culture) =>
        value is Bread.Core.Domain.InputKey key
            ? Bread.Desktop.ViewModels.PresetFormatting.FormatKey(key)
            : value?.ToString() ?? string.Empty;

    public object? ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture) =>
        BindingOperations.DoNothing;
}

/// <summary>
/// Multi-converter for key visual state: pressed + assigned to a highlight brush.
/// </summary>
public sealed class BoolToColorConverter : IMultiValueConverter
{
    public object? Convert(IList<object?> values, Type targetType, object? parameter, CultureInfo culture)
    {
        var isPressed = values.Count > 0 && values[0] is bool p && p;
        var isAssigned = values.Count > 1 && values[1] is bool a && a;

        Color? color = (isPressed, isAssigned) switch
        {
            (true, true) => Color.FromRgb(0x22, 0xC5, 0x5E), // bright green (pressed + assigned)
            (true, false) => Color.FromRgb(0x3B, 0x82, 0xF6), // blue (pressed only)
            (false, true) => Color.FromRgb(0xF5, 0x9E, 0x0B), // amber (assigned only)
            _ => null // transparent / default
        };

        return color is { } c
            ? new SolidColorBrush(c) { Opacity = 0.9 }
            : BindingOperations.DoNothing;
    }

    public object?[] ConvertBack(object? value, Type[] targetTypes, object? parameter, CultureInfo culture) =>
        throw new NotSupportedException();
}

/// <summary>
/// Converts a <see cref="Bread.Core.Input.KeyboardKeyType"/> to a font size for visual scaling.
/// </summary>
public sealed class KeyTypeToFontSizeConverter : IValueConverter
{
    public object? Convert(object? value, Type targetType, object? parameter, CultureInfo culture) =>
        value switch
        {
            Bread.Core.Input.KeyboardKeyType.Modifier => 9.0,
            Bread.Core.Input.KeyboardKeyType.Lock => 9.0,
            Bread.Core.Input.KeyboardKeyType.Toggle => 9.0,
            Bread.Core.Input.KeyboardKeyType.Space => 10.0,
            Bread.Core.Input.KeyboardKeyType.Function => 9.0,
            _ => 10.5
        };

    public object? ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture) =>
        BindingOperations.DoNothing;
}

/// <summary>
/// Converts a <see cref="bool"/> to a color (for example, capture state indicator).
/// </summary>
public sealed class BooleanToColorConverter : IValueConverter
{
    public object? Convert(object? value, Type targetType, object? parameter, CultureInfo culture)
    {
        if (value is bool flag && flag)
        {
            return new SolidColorBrush(Color.FromRgb(0x22, 0xC5, 0x5E)); // green
        }

        return new SolidColorBrush(Color.FromRgb(0x64, 0x74, 0x8B)); // gray
    }

    public object? ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture) =>
        BindingOperations.DoNothing;
}

/// <summary>
/// Converts a <see cref="double"/> to a <see cref="Thickness"/> with uniform values.
/// </summary>
public sealed class DoubleToThicknessConverter : IValueConverter
{
    public object? Convert(object? value, Type targetType, object? parameter, CultureInfo culture)
    {
        if (value is double d)
        {
            return new Thickness(d);
        }

        return new Thickness(0);
    }

    public object? ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture) =>
        BindingOperations.DoNothing;
}

/// <summary>
/// Friendly labels for circular-motion, full-rotation and stick enums used by the editors.
/// </summary>
public sealed class FriendlyEnumDisplayConverter : IValueConverter
{
    public object? Convert(object? value, Type targetType, object? parameter, CultureInfo culture) => value switch
    {
        Bread.Core.Analog.CircularDirection direction => direction switch
        {
            Bread.Core.Analog.CircularDirection.ShortestPath => "Shortest path",
            Bread.Core.Analog.CircularDirection.Clockwise => "Clockwise",
            Bread.Core.Analog.CircularDirection.CounterClockwise => "Counter-clockwise",
            _ => direction.ToString(),
        },
        Bread.Core.Analog.CircularDurationMode mode =>
            mode == Bread.Core.Analog.CircularDurationMode.AngularSpeed
                ? "Angular speed (\u00b0/s)"
                : "Half-turn duration (ms)",
        Bread.Core.Analog.CircularEasingKind easing => easing switch
        {
            Bread.Core.Analog.CircularEasingKind.EaseIn => "Ease in",
            Bread.Core.Analog.CircularEasingKind.EaseOut => "Ease out",
            Bread.Core.Analog.CircularEasingKind.EaseInOut => "Ease in-out",
            _ => easing.ToString(),
        },
        Bread.Core.Analog.CircularInterruptionPolicy policy => policy switch
        {
            Bread.Core.Analog.CircularInterruptionPolicy.Replace => "Replace current",
            Bread.Core.Analog.CircularInterruptionPolicy.Queue => "Queue (bounded)",
            Bread.Core.Analog.CircularInterruptionPolicy.Cancel => "Cancel to target",
            _ => policy.ToString(),
        },
        Bread.Core.Analog.CircularEnableMode mode =>
            mode == Bread.Core.Analog.CircularEnableMode.Held ? "While held" : "Toggle",
        Bread.Core.Analog.FullRotationDirection direction =>
            direction == Bread.Core.Analog.FullRotationDirection.Clockwise ? "Clockwise" : "Counter-clockwise",
        Bread.Core.Analog.AnalogStickId stick =>
            stick == Bread.Core.Analog.AnalogStickId.Left ? "Left stick" : "Right stick",
        _ => value?.ToString() ?? string.Empty,
    };

    public object? ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture) =>
        BindingOperations.DoNothing;
}

public sealed class SocdModeDisplayConverter : IValueConverter
{
    public object? Convert(object? value, Type targetType, object? parameter, CultureInfo culture) =>
        value is Bread.Core.Preset.SocdMode mode
            ? mode switch
            {
                Bread.Core.Preset.SocdMode.None => "None (legacy)",
                Bread.Core.Preset.SocdMode.Neutral => "Neutral (opposites cancel)",
                Bread.Core.Preset.SocdMode.LastInputWins => "Last input wins",
                Bread.Core.Preset.SocdMode.FirstInputWins => "First input wins",
                _ => mode.ToString()
            }
            : value?.ToString() ?? string.Empty;

    public object? ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture) =>
        BindingOperations.DoNothing;
}

/// <summary>True when a count/value is zero (also treats null and empty strings as zero).</summary>
public sealed class IsZeroConverter : IValueConverter
{
    public object? Convert(object? value, Type targetType, object? parameter, CultureInfo culture)
    {
        if (value is null)
        {
            return true;
        }

        if (value is string text)
        {
            return text.Length == 0;
        }

        try
        {
            return System.Convert.ToDouble(value, culture) == 0.0;
        }
        catch
        {
            return false;
        }
    }

    public object? ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture) =>
        BindingOperations.DoNothing;
}

/// <summary>Compares the bound value's string form with the converter parameter.</summary>
public sealed class EqualsConverter : IValueConverter
{
    public object? Convert(object? value, Type targetType, object? parameter, CultureInfo culture) =>
        string.Equals(value?.ToString(), parameter?.ToString(), StringComparison.OrdinalIgnoreCase);

    public object? ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture) =>
        BindingOperations.DoNothing;
}

/// <summary>
/// Chooses between two text values for a boolean using a <c>false|true</c> parameter.
/// </summary>
public sealed class BoolChoiceConverter : IValueConverter
{
    public object? Convert(object? value, Type targetType, object? parameter, CultureInfo culture)
    {
        var choices = parameter?.ToString()?.Split('|');
        if (choices is null || choices.Length < 2)
        {
            return value?.ToString() ?? string.Empty;
        }

        return value is true ? choices[1] : choices[0];
    }

    public object? ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture) =>
        BindingOperations.DoNothing;
}
