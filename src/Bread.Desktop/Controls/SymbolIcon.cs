namespace Bread.Desktop.Controls;

using System.Collections.Generic;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;

/// <summary>
/// Renders a WPF-UI symbol name as the matching glyph from the bundled Lucide icon font.
/// The original WPF views reference Fluent symbol names; keeping those names in XAML makes
/// the port mechanical while the font guarantees the correct visual.
/// </summary>
public sealed class SymbolIcon : TextBlock
{
    private static readonly FontFamily IconFont = new("avares://Bread/Assets/Fonts#lucide");

    private static readonly IReadOnlyDictionary<string, string> Glyphs = new Dictionary<string, string>
    {
        ["Add24"] = "\uE141", // plus
        ["Apps24"] = "\uE105", // layout-grid
        ["ArrowClockwise24"] = "\uE14D", // rotate-cw
        ["ArrowCounterclockwise24"] = "\uE14C", // rotate-ccw
        ["ArrowDownload24"] = "\uE0B6", // download
        ["ArrowRight24"] = "\uE04D", // arrow-right
        ["ArrowRouting24"] = "\uE543", // route
        ["ArrowSwap24"] = "\uE24A", // arrow-left-right
        ["ArrowSync24"] = "\uE149", // refresh-cw
        ["ArrowUndo24"] = "\uE2A1", // undo-2
        ["Copy24"] = "\uE0A2", // copy
        ["Cursor24"] = "\uE1C3", // mouse-pointer-2
        ["DataHistogram24"] = "\uE2A3", // chart-column
        ["Delete24"] = "\uE18E", // trash-2
        ["DocumentText24"] = "\uE0D0", // file-text
        ["Edit24"] = "\uE1F9", // pencil
        ["Flash24"] = "\uE1B4", // zap
        ["Games24"] = "\uE0E3", // gamepad-2
        ["History24"] = "\uE1F5", // history
        ["Home24"] = "\uE0F9", // house
        ["Info24"] = "\uE0FF", // info
        ["Joystick20"] = "\uE359", // joystick
        ["Keyboard24"] = "\uE284", // keyboard
        ["Link24"] = "\uE108", // link
        ["Options24"] = "\uE29A", // sliders-horizontal
        ["Pin24"] = "\uE259", // pin
        ["Play24"] = "\uE140", // play
        ["PlugConnected24"] = "\uE383", // plug
        ["Pulse24"] = "\uE038", // activity
        ["Record24"] = "\uE07A", // circle
        ["RecordStop24"] = "\uE16B", // square
        ["Save24"] = "\uE151", // save
        ["Settings24"] = "\uE158", // settings
        ["Shield24"] = "\uE15C", // shield
        ["ShieldCheckmark24"] = "\uE1FF", // shield-check
        ["Stop24"] = "\uE16B", // square
        ["SubtractCircle24"] = "\uE082", // circle-minus
        ["TextBulletListSquare24"] = "\uE10C", // list
        ["TopSpeed24"] = "\uE1BF", // gauge
        ["UsbStick24"] = "\uE35A", // usb
        ["Wand24"] = "\uE35B", // wand-sparkles
        ["Wrench24"] = "\uE1B1", // wrench
    };

    public static readonly StyledProperty<string?> SymbolProperty =
        AvaloniaProperty.Register<SymbolIcon, string?>(nameof(Symbol));

    static SymbolIcon()
    {
        SymbolProperty.Changed.AddClassHandler<SymbolIcon>((icon, _) => icon.UpdateGlyph());
    }

    public SymbolIcon()
    {
        FontFamily = IconFont;
        TextAlignment = TextAlignment.Center;
    }

    public string? Symbol
    {
        get => GetValue(SymbolProperty);
        set => SetValue(SymbolProperty, value);
    }

    private void UpdateGlyph()
    {
        Text = Symbol is not null && Glyphs.TryGetValue(Symbol, out var glyph)
            ? glyph
            : string.Empty;
    }
}
