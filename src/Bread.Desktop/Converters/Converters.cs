namespace Bread.Desktop.Converters;

using System.Globalization;
using System.Windows;
using System.Windows.Data;
using System.Windows.Media;
using Microsoft.Extensions.Logging;

/// <summary>
/// Converts <see cref="bool"/> to its inverse; useful for <c>IsEnabled</c> bindings.
/// </summary>
public sealed class InverseBooleanConverter : IValueConverter
{
    public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture) =>
        value is bool flag ? !flag : true;

    public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture) =>
        value is bool flag ? !flag : false;
}

/// <summary>
/// Shows an element when the bound <see cref="bool"/> is <see langword="false"/>.
/// </summary>
public sealed class InverseBooleanToVisibilityConverter : IValueConverter
{
    public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture) =>
        value is true ? Visibility.Collapsed : Visibility.Visible;

    public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture) =>
        value is Visibility.Collapsed;
}

/// <summary>
/// Maps a log level to a foreground brush suitable for the dark activity log panel.
/// </summary>
public sealed class LogLevelToBrushConverter : IValueConverter
{
    private static readonly SolidColorBrush InformationBrush = CreateBrush(0xE2, 0xE8, 0xF0);
    private static readonly SolidColorBrush WarningBrush = CreateBrush(0xFB, 0xBF, 0x24);
    private static readonly SolidColorBrush ErrorBrush = CreateBrush(0xF8, 0x71, 0x71);
    private static readonly SolidColorBrush DebugBrush = CreateBrush(0x94, 0xA3, 0xB8);

    public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture) =>
        value is LogLevel level
            ? level switch
            {
                LogLevel.Critical or LogLevel.Error => ErrorBrush,
                LogLevel.Warning => WarningBrush,
                LogLevel.Trace or LogLevel.Debug => DebugBrush,
                _ => InformationBrush
            }
            : InformationBrush;

    public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture) =>
        Binding.DoNothing;

    private static SolidColorBrush CreateBrush(byte red, byte green, byte blue)
    {
        var brush = new SolidColorBrush(Color.FromRgb(red, green, blue));
        brush.Freeze();
        return brush;
    }
}

/// <summary>
/// Shows an <see cref="Bread.Core.Domain.InputKey"/> with a readable label
/// (for example <c>Left Shift</c> instead of <c>LeftShift</c>) inside item templates.
/// </summary>
public sealed class InputKeyDisplayConverter : IValueConverter
{
    public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture) =>
        value is Bread.Core.Domain.InputKey key
            ? Bread.Desktop.ViewModels.PresetFormatting.FormatKey(key)
            : value?.ToString() ?? string.Empty;

    public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture) =>
        Binding.DoNothing;
}

/// <summary>
/// Shows a <see cref="Bread.Core.Preset.SocdMode"/> as spaced words.
/// </summary>
public sealed class SocdModeDisplayConverter : IValueConverter
{
    public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture) =>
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

    public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture) =>
        Binding.DoNothing;
}
