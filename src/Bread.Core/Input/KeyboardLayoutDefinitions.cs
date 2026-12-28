namespace Bread.Core.Input;

using Bread.Core.Domain;

/// <summary>
/// Factory for the ANSI / US 104-key keyboard layout definition.
/// </summary>
/// <remarks>
/// Uses stable physical key IDs (not display characters) so that mappings
/// survive keyboard layout and input language changes. Positions are in
/// abstract layout units where 1 unit = one standard key width (~19px).
/// The WPF renderer scales these units to the available space.
/// </remarks>
public static class AnsiKeyboardLayout
{
    public const string LayoutId = "ansi-104";
    public const string DisplayName = "ANSI / US 104-key";

    public static KeyboardLayoutDefinition Create()
    {
        var keys = new List<KeyboardKeyDefinition>();

        // Row 0: Escape, F1-F12, PrintScreen, ScrollLock, Pause
        // Escape is at far left, F-keys spread across, then nav cluster
        AddRow(keys, 0,
            ("esc", InputKey.Escape, 0x01, "Esc", null, 0.0, KeyCategory.Toggle, false),
            ("f1", InputKey.F1, 0x3B, "F1", null, 1.0, KeyCategory.Function, false),
            ("f2", InputKey.F2, 0x3C, "F2", null, 1.0, KeyCategory.Function, false),
            ("f3", InputKey.F3, 0x3D, "F3", null, 1.0, KeyCategory.Function, false),
            ("f4", InputKey.F4, 0x3E, "F4", null, 1.0, KeyCategory.Function, false),
            ("f5", InputKey.F5, 0x3F, "F5", null, 1.0, KeyCategory.Function, false),
            ("f6", InputKey.F6, 0x40, "F6", null, 1.0, KeyCategory.Function, false),
            ("f7", InputKey.F7, 0x41, "F7", null, 1.0, KeyCategory.Function, false),
            ("f8", InputKey.F8, 0x42, "F8", null, 1.0, KeyCategory.Function, false),
            ("f9", InputKey.F9, 0x43, "F9", null, 1.0, KeyCategory.Function, false),
            ("f10", InputKey.F10, 0x44, "F10", null, 1.0, KeyCategory.Function, false),
            ("f11", InputKey.F11, 0x57, "F11", null, 1.0, KeyCategory.Function, false),
            ("f12", InputKey.F12, 0x58, "F12", null, 1.0, KeyCategory.Function, false),
            ("prtsc", InputKey.PrintScreen, 0x54, "PrtSc", null, 1.25, KeyCategory.Toggle, false),
            ("scrlk", InputKey.ScrollLock, 0x5E, "ScrLk", null, 1.25, KeyCategory.Lock, false),
            ("pause", InputKey.Break, 0x52, "Pause", null, 1.25, KeyCategory.Toggle, false));

        // Row 1: Backtick, 1-0, -, =, Backspace
        AddRow(keys, 1,
            ("grave", InputKey.Tilde, 0x29, "`", "~", 1.0, KeyCategory.Alphanumeric, false),
            ("1", InputKey.One, 0x02, "1", "!", 1.0, KeyCategory.Alphanumeric, false),
            ("2", InputKey.Two, 0x03, "2", "@", 1.0, KeyCategory.Alphanumeric, false),
            ("3", InputKey.Three, 0x04, "3", "#", 1.0, KeyCategory.Alphanumeric, false),
            ("4", InputKey.Four, 0x05, "4", "$", 1.0, KeyCategory.Alphanumeric, false),
            ("5", InputKey.Five, 0x06, "5", "%", 1.0, KeyCategory.Alphanumeric, false),
            ("6", InputKey.Six, 0x07, "6", "^", 1.0, KeyCategory.Alphanumeric, false),
            ("7", InputKey.Seven, 0x08, "7", "&", 1.0, KeyCategory.Alphanumeric, false),
            ("8", InputKey.Eight, 0x09, "8", "*", 1.0, KeyCategory.Alphanumeric, false),
            ("9", InputKey.Nine, 0x0A, "9", "(", 1.0, KeyCategory.Alphanumeric, false),
            ("0", InputKey.Zero, 0x0B, "0", ")", 1.0, KeyCategory.Alphanumeric, false),
            ("minus", InputKey.DashUnderscore, 0x0C, "-", "_", 1.0, KeyCategory.Alphanumeric, false),
            ("equals", InputKey.PlusEquals, 0x0D, "=", "+", 1.0, KeyCategory.Alphanumeric, false),
            ("backspace", InputKey.Backspace, 0x0E, "Bksp", null, 2.0, KeyCategory.Toggle, false));

        // Row 2: Tab, Q-P, [, ], \
        AddRow(keys, 2,
            ("tab", InputKey.Tab, 0x0F, "Tab", null, 1.5, KeyCategory.Toggle, false),
            ("q", InputKey.Q, 0x10, "Q", null, 1.0, KeyCategory.Alphanumeric, false),
            ("w", InputKey.W, 0x11, "W", null, 1.0, KeyCategory.Alphanumeric, false),
            ("e", InputKey.E, 0x12, "E", null, 1.0, KeyCategory.Alphanumeric, false),
            ("r", InputKey.R, 0x13, "R", null, 1.0, KeyCategory.Alphanumeric, false),
            ("t", InputKey.T, 0x14, "T", null, 1.0, KeyCategory.Alphanumeric, false),
            ("y", InputKey.Y, 0x15, "Y", null, 1.0, KeyCategory.Alphanumeric, false),
            ("u", InputKey.U, 0x16, "U", null, 1.0, KeyCategory.Alphanumeric, false),
            ("i", InputKey.I, 0x17, "I", null, 1.0, KeyCategory.Alphanumeric, false),
            ("o", InputKey.O, 0x18, "O", null, 1.0, KeyCategory.Alphanumeric, false),
            ("p", InputKey.P, 0x19, "P", null, 1.0, KeyCategory.Alphanumeric, false),
            ("lbracket", InputKey.OpenBracketBrace, 0x1A, "[", "{", 1.0, KeyCategory.Alphanumeric, false),
            ("rbracket", InputKey.CloseBracketBrace, 0x1B, "]", "}", 1.0, KeyCategory.Alphanumeric, false),
            ("backslash", InputKey.BackslashPipe, 0x2B, "\\", "|", 1.25, KeyCategory.Alphanumeric, false));

        // Row 3: CapsLock, A-L, ;, ', Enter
        AddRow(keys, 3,
            ("caps", InputKey.CapsLock, 0x3A, "Caps", null, 1.75, KeyCategory.Lock, true),
            ("a", InputKey.A, 0x1E, "A", null, 1.0, KeyCategory.Alphanumeric, false),
            ("s", InputKey.S, 0x1F, "S", null, 1.0, KeyCategory.Alphanumeric, false),
            ("d", InputKey.D, 0x20, "D", null, 1.0, KeyCategory.Alphanumeric, false),
            ("f", InputKey.F, 0x21, "F", null, 1.0, KeyCategory.Alphanumeric, false),
            ("g", InputKey.G, 0x22, "G", null, 1.0, KeyCategory.Alphanumeric, false),
            ("h", InputKey.H, 0x23, "H", null, 1.0, KeyCategory.Alphanumeric, false),
            ("j", InputKey.J, 0x24, "J", null, 1.0, KeyCategory.Alphanumeric, false),
            ("k", InputKey.K, 0x25, "K", null, 1.0, KeyCategory.Alphanumeric, false),
            ("l", InputKey.L, 0x26, "L", null, 1.0, KeyCategory.Alphanumeric, false),
            ("semicolon", InputKey.SemicolonColon, 0x27, ";", ":", 1.0, KeyCategory.Alphanumeric, false),
            ("quote", InputKey.SingleDoubleQuote, 0x28, "'", "\"", 1.0, KeyCategory.Alphanumeric, false),
            ("enter", InputKey.Enter, 0x1C, "Enter", null, 2.25, KeyCategory.Toggle, false));

        // Row 4: LeftShift, Z-M, comma, period, /, RightShift
        AddRow(keys, 4,
            ("lshift", InputKey.LeftShift, 0x2A, "Shift", null, 2.25, KeyCategory.Modifier, true),
            ("z", InputKey.Z, 0x2C, "Z", null, 1.0, KeyCategory.Alphanumeric, false),
            ("x", InputKey.X, 0x2D, "X", null, 1.0, KeyCategory.Alphanumeric, false),
            ("c", InputKey.C, 0x2E, "C", null, 1.0, KeyCategory.Alphanumeric, false),
            ("v", InputKey.V, 0x2F, "V", null, 1.0, KeyCategory.Alphanumeric, false),
            ("b", InputKey.B, 0x30, "B", null, 1.0, KeyCategory.Alphanumeric, false),
            ("n", InputKey.N, 0x31, "N", null, 1.0, KeyCategory.Alphanumeric, false),
            ("m", InputKey.M, 0x32, "M", null, 1.0, KeyCategory.Alphanumeric, false),
            ("comma", InputKey.CommaLeftArrow, 0x33, ",", "<", 1.0, KeyCategory.Alphanumeric, false),
            ("period", InputKey.PeriodRightArrow, 0x34, ".", ">", 1.0, KeyCategory.Alphanumeric, false),
            ("slash", InputKey.ForwardSlashQuestionMark, 0x35, "/", "?", 1.0, KeyCategory.Alphanumeric, false),
            ("rshift", InputKey.RightShift, 0x36, "Shift", null, 2.25, KeyCategory.Modifier, false));

        // Row 5: LeftCtrl, LeftWin, LeftAlt, Space, RightAlt, RightWin, Menu, RightCtrl
        AddRow(keys, 5,
            ("lctrl", InputKey.LeftControl, 0x1D, "Ctrl", null, 1.25, KeyCategory.Modifier, true),
            ("lwin", InputKey.LeftWindows, 0x5B, "Win", null, 1.0, KeyCategory.Modifier, false),
            ("lalt", InputKey.LeftAlt, 0x38, "Alt", null, 1.0, KeyCategory.Modifier, false),
            ("space", InputKey.Space, 0x39, "Space", null, 6.25, KeyCategory.Space, false),
            ("ralt", InputKey.RightAlt, 0x5E, "Alt", null, 1.0, KeyCategory.Modifier, false),
            ("rwin", InputKey.RightWindows, 0x5C, "Win", null, 1.0, KeyCategory.Modifier, false),
            ("menu", InputKey.Menu, 0x5D, "Menu", null, 1.0, KeyCategory.Modifier, false),
            ("rctrl", InputKey.RightControl, 0x1D, "Ctrl", null, 1.25, KeyCategory.Modifier, false));

        return new KeyboardLayoutDefinition(LayoutId, DisplayName, keys);
    }

    private static void AddRow(
        List<KeyboardKeyDefinition> keys,
        int row,
        params (string KeyId, InputKey InputKey, int ScanCode, string DisplayLabel, string? SecondaryLabel, double Width, KeyCategory Category, bool IsLeftSide)[] keyDefs)
    {
        double x = 0;
        int column = 0;
        foreach (var (keyId, inputKey, scanCode, displayLabel, secondaryLabel, width, category, isLeftSide) in keyDefs)
        {
            keys.Add(new KeyboardKeyDefinition(
                keyId,
                inputKey,
                scanCode,
                displayLabel,
                secondaryLabel,
                x,
                row,
                width,
                1.0,
                row,
                column,
                category,
                isLeftSide));
            x += width + 0.125; // add gap between keys
            column++;
        }
    }
}

/// <summary>
/// Factory for the ISO 105-key keyboard layout definition.
/// </summary>
public static class IsoKeyboardLayout
{
    public const string LayoutId = "iso-105";
    public const string DisplayName = "ISO / EU 105-key";

    public static KeyboardLayoutDefinition Create()
    {
        // ISO layout is ANSI with:
        // - Extra key next to LeftShift (typically <> or \)
        // - Enter key is inverted-L shape (spans 2 rows vertically on right)
        // - Left Shift is shorter
        // - Right Alt replaced by AltGr
        var ansi = AnsiKeyboardLayout.Create();
        var keys = new List<KeyboardKeyDefinition>(ansi.Keys);

        // Replace left shift (2.25 wide) with shorter ISO left shift (~1.25)
        // and add ISO extra key after it
        var lshiftIdx = keys.FindIndex(k => k.KeyId == "lshift");
        if (lshiftIdx >= 0)
        {
            keys[lshiftIdx] = new KeyboardKeyDefinition(
                "lshift", InputKey.LeftShift, 0x2A, "Shift", null,
                keys[lshiftIdx].X, keys[lshiftIdx].Y,
                1.25, keys[lshiftIdx].Height,
                keys[lshiftIdx].Row, keys[lshiftIdx].Column,
                keys[lshiftIdx].Category, keys[lshiftIdx].IsLeftSide);

            // Insert ISO extra key after left shift
            keys.Insert(lshiftIdx + 1, new KeyboardKeyDefinition(
                "iso_extra",
                InputKey.Oem102,
                0x56,
                "<>",
                null,
                keys[lshiftIdx].X + 1.25 + 0.125,
                keys[lshiftIdx].Y,
                1.0, 1.0,
                keys[lshiftIdx].Row,
                keys[lshiftIdx].Column + 1,
                KeyCategory.Alphanumeric, false));
        }

        return new KeyboardLayoutDefinition(LayoutId, DisplayName, keys);
    }
}
