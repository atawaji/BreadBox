namespace Bread.Core.Settings;

using System.Globalization;

/// <summary>Application actions that can be bound to a global hotkey.</summary>
public enum HotkeyAction
{
    ToggleEmulation,
    PauseTranslation,
    EmergencyStop,
    NextPreset,
    PreviousPreset,
    NextSlot,
    ToggleMasking,
    CancelMacros,
    ToggleWindow,
}

/// <summary>Modifier flags matching the Win32 <c>RegisterHotKey</c> bit values.</summary>
[Flags]
public enum HotkeyModifiers : uint
{
    None = 0,
    Alt = 0x0001,
    Control = 0x0002,
    Shift = 0x0004,
    Windows = 0x0008,
}

/// <summary>
/// A parsed, normalized global hotkey chord: modifiers plus one non-modifier virtual key.
/// Rendering and parsing share one canonical spelling so conflict checks are exact.
/// </summary>
public readonly record struct HotkeyGesture(uint VirtualKey, HotkeyModifiers Modifiers)
{
    private static readonly IReadOnlyDictionary<string, uint> NamedKeys =
        new Dictionary<string, uint>(StringComparer.OrdinalIgnoreCase)
        {
            ["Backspace"] = 0x08,
            ["Tab"] = 0x09,
            ["Enter"] = 0x0D,
            ["Return"] = 0x0D,
            ["Pause"] = 0x13,
            ["CapsLock"] = 0x14,
            ["Esc"] = 0x1B,
            ["Escape"] = 0x1B,
            ["Space"] = 0x20,
            ["PageUp"] = 0x21,
            ["PageDown"] = 0x22,
            ["End"] = 0x23,
            ["Home"] = 0x24,
            ["Left"] = 0x25,
            ["Up"] = 0x26,
            ["Right"] = 0x27,
            ["Down"] = 0x28,
            ["PrintScreen"] = 0x2C,
            ["Insert"] = 0x2D,
            ["Delete"] = 0x2E,
            ["Num0"] = 0x60,
            ["Num1"] = 0x61,
            ["Num2"] = 0x62,
            ["Num3"] = 0x63,
            ["Num4"] = 0x64,
            ["Num5"] = 0x65,
            ["Num6"] = 0x66,
            ["Num7"] = 0x67,
            ["Num8"] = 0x68,
            ["Num9"] = 0x69,
            ["Multiply"] = 0x6A,
            ["Add"] = 0x6B,
            ["Subtract"] = 0x6D,
            ["Decimal"] = 0x6E,
            ["Divide"] = 0x6F,
            ["NumLock"] = 0x90,
            ["ScrollLock"] = 0x91,
            ["OemMinus"] = 0xBD,
            ["OemPlus"] = 0xBB,
            ["OemOpenBrackets"] = 0xDB,
            ["OemCloseBrackets"] = 0xDD,
            ["OemPipe"] = 0xDC,
            ["OemSemicolon"] = 0xBA,
            ["OemQuotes"] = 0xDE,
            ["OemComma"] = 0xBC,
            ["OemPeriod"] = 0xBE,
            ["OemQuestion"] = 0xBF,
            ["OemTilde"] = 0xC0,
        };

    private static readonly IReadOnlyDictionary<uint, string> KeyNames = BuildKeyNames();

    /// <summary>Gets the canonical spelling, for example <c>Ctrl+Alt+F9</c>.</summary>
    public string Normalized => Format();

    public bool IsValid
    {
        get
        {
            if (VirtualKey == 0 || VirtualKey > 0xFF)
            {
                return false;
            }

            return !IsModifierVirtualKey(VirtualKey);
        }
    }

    public static bool TryParse(string? text, out HotkeyGesture gesture)
    {
        gesture = default;
        if (string.IsNullOrWhiteSpace(text))
        {
            return false;
        }

        var parts = text.Split('+', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        if (parts.Length == 0)
        {
            return false;
        }

        var modifiers = HotkeyModifiers.None;
        var keyToken = string.Empty;
        foreach (var part in parts)
        {
            if (TryParseModifier(part, out var modifier))
            {
                modifiers |= modifier;
                continue;
            }

            if (keyToken.Length > 0)
            {
                // Two non-modifier keys in one chord is not a valid global hotkey.
                return false;
            }

            keyToken = part;
        }

        if (keyToken.Length == 0 || !TryParseKey(keyToken, out var virtualKey))
        {
            return false;
        }

        var parsed = new HotkeyGesture(virtualKey, modifiers);
        if (!parsed.IsValid)
        {
            return false;
        }

        gesture = parsed;
        return true;
    }

    public static HotkeyGesture Parse(string text) =>
        TryParse(text, out var gesture)
            ? gesture
            : throw new FormatException($"'{text}' is not a valid hotkey gesture.");

    public override string ToString() => Format();

    private string Format()
    {
        var parts = new List<string>(5);
        if (Modifiers.HasFlag(HotkeyModifiers.Control))
        {
            parts.Add("Ctrl");
        }

        if (Modifiers.HasFlag(HotkeyModifiers.Alt))
        {
            parts.Add("Alt");
        }

        if (Modifiers.HasFlag(HotkeyModifiers.Shift))
        {
            parts.Add("Shift");
        }

        if (Modifiers.HasFlag(HotkeyModifiers.Windows))
        {
            parts.Add("Win");
        }

        parts.Add(KeyNames.TryGetValue(VirtualKey, out var name)
            ? name
            : $"0x{VirtualKey.ToString("X2", CultureInfo.InvariantCulture)}");
        return string.Join("+", parts);
    }

    private static bool TryParseModifier(string token, out HotkeyModifiers modifier)
    {
        switch (token.ToUpperInvariant())
        {
            case "CTRL":
            case "CONTROL":
                modifier = HotkeyModifiers.Control;
                return true;
            case "ALT":
                modifier = HotkeyModifiers.Alt;
                return true;
            case "SHIFT":
                modifier = HotkeyModifiers.Shift;
                return true;
            case "WIN":
            case "WINDOWS":
            case "META":
                modifier = HotkeyModifiers.Windows;
                return true;
            default:
                modifier = HotkeyModifiers.None;
                return false;
        }
    }

    private static bool TryParseKey(string token, out uint virtualKey)
    {
        virtualKey = 0;
        if (NamedKeys.TryGetValue(token, out var named))
        {
            virtualKey = named;
            return true;
        }

        if (token.Length == 1)
        {
            var upper = char.ToUpperInvariant(token[0]);
            if (upper is >= 'A' and <= 'Z' or >= '0' and <= '9')
            {
                virtualKey = upper;
                return true;
            }
        }

        if (token.Length is 2 or 3
            && (token[0] == 'F' || token[0] == 'f')
            && int.TryParse(token.AsSpan(1), NumberStyles.None, CultureInfo.InvariantCulture, out var fn)
            && fn is >= 1 and <= 24)
        {
            virtualKey = (uint)(0x70 + fn - 1);
            return true;
        }

        if (token.StartsWith("0x", StringComparison.OrdinalIgnoreCase)
            && uint.TryParse(token.AsSpan(2), NumberStyles.HexNumber, CultureInfo.InvariantCulture, out var hex)
            && hex is > 0 and <= 0xFF
            && !IsModifierVirtualKey(hex))
        {
            virtualKey = hex;
            return true;
        }

        return false;
    }

    private static bool IsModifierVirtualKey(uint virtualKey) =>
        virtualKey is 0x10 or 0x11 or 0x12 or 0x5B or 0x5C or 0xA0 or 0xA1 or 0xA2 or 0xA3 or 0xA4 or 0xA5;

    private static IReadOnlyDictionary<uint, string> BuildKeyNames()
    {
        var names = new Dictionary<uint, string>();
        for (var letter = 'A'; letter <= 'Z'; letter++)
        {
            names[(uint)letter] = letter.ToString();
        }

        for (var digit = '0'; digit <= '9'; digit++)
        {
            names[(uint)digit] = digit.ToString();
        }

        for (var fn = 1; fn <= 24; fn++)
        {
            names[(uint)(0x70 + fn - 1)] = $"F{fn}";
        }

        // Keep the first canonical name for aliases (Enter/Return, Esc/Escape).
        foreach (var pair in NamedKeys)
        {
            if (pair.Key.Equals("Return", StringComparison.OrdinalIgnoreCase)
                || pair.Key.Equals("Escape", StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            names.TryAdd(pair.Value, pair.Key);
        }

        return names;
    }
}
