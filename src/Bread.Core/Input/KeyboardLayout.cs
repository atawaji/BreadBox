namespace Bread.Core.Input;

using Bread.Core.Domain;

/// <summary>
/// A single key on a graphical keyboard layout.
/// </summary>
public sealed class KeyboardKey
{
    public KeyboardKey(
        InputKey inputKey,
        string label,
        int row,
        int column,
        double x,
        double y,
        double width,
        double height,
        KeyboardKeyType type = KeyboardKeyType.Standard)
    {
        InputKey = inputKey;
        Label = label;
        Row = row;
        Column = column;
        X = x;
        Y = y;
        Width = width;
        Height = height;
        Type = type;
    }

    /// <summary>The logical input key this graphical key represents.</summary>
    public InputKey InputKey { get; }

    /// <summary>The text displayed on the key face.</summary>
    public string Label { get; }

    /// <summary>Logical row index (0 = top).</summary>
    public int Row { get; }

    /// <summary>Logical column index within the row.</summary>
    public int Column { get; }

    /// <summary>X position in layout units.</summary>
    public double X { get; }

    /// <summary>Y position in layout units.</summary>
    public double Y { get; }

    /// <summary>Width in layout units.</summary>
    public double Width { get; }

    /// <summary>Height in layout units.</summary>
    public double Height { get; }

    /// <summary>The functional type of the key.</summary>
    public KeyboardKeyType Type { get; }
}

/// <summary>
/// The functional type of a keyboard key, used for visual styling.
/// </summary>
public enum KeyboardKeyType
{
    Standard,     // Regular letter/number key
    Modifier,     // Shift, Control, Alt, Windows
    Lock,         // CapsLock, NumLock, ScrollLock
    Toggle,       // Escape, Tab, Enter, Backspace
    Navigation,   // Arrow keys, Home, End, PageUp/Down
    Numpad,       // Numpad keys
    Function,     // F1-F12
    Media,        // Media control keys
    Space,        // Spacebar
    Mouse,        // Mouse button representation (for visual mouse)
}

/// <summary>
/// A complete keyboard layout: a collection of keys with positions and metadata.
/// </summary>
public sealed class KeyboardLayout
{
    private readonly List<KeyboardKey> _keys = new();

    public KeyboardLayout(string id, string name)
    {
        Id = id;
        Name = name;
    }

    public string Id { get; }
    public string Name { get; }

    public IReadOnlyList<KeyboardKey> Keys => _keys;

    public void Add(KeyboardKey key)
    {
        ArgumentNullException.ThrowIfNull(key);
        _keys.Add(key);
    }

    /// <summary>Gets the key for a given <see cref="InputKey"/>, or null if unmapped.</summary>
    public KeyboardKey? FindByInputKey(InputKey inputKey) =>
        _keys.FirstOrDefault(k => k.InputKey == inputKey);

    /// <summary>Gets all keys of a given type.</summary>
    public IReadOnlyList<KeyboardKey> FindByType(KeyboardKeyType type) =>
        _keys.Where(k => k.Type == type).ToList();
}

/// <summary>
/// Standard QWERTY keyboard layout definitions.
/// </summary>
public static class KeyboardLayouts
{
    private static readonly Lazy<KeyboardLayout> _qwerty = new(CreateQwerty);

    public static KeyboardLayout Qwerty => _qwerty.Value;

    private static KeyboardLayout CreateQwerty()
    {
        var layout = new KeyboardLayout("qwerty", "QWERTY");

        // Row 0: Escape, F1-F12, PrintScreen, ScrollLock, Pause
        layout.Add(new KeyboardKey(InputKey.Escape, "Esc", 0, 0, 0, 0, 55, 32, KeyboardKeyType.Toggle));
        layout.Add(new KeyboardKey(InputKey.F1, "F1", 0, 1, 60, 0, 48, 32, KeyboardKeyType.Function));
        layout.Add(new KeyboardKey(InputKey.F2, "F2", 0, 2, 111, 0, 48, 32, KeyboardKeyType.Function));
        layout.Add(new KeyboardKey(InputKey.F3, "F3", 0, 3, 162, 0, 48, 32, KeyboardKeyType.Function));
        layout.Add(new KeyboardKey(InputKey.F4, "F4", 0, 4, 213, 0, 48, 32, KeyboardKeyType.Function));
        layout.Add(new KeyboardKey(InputKey.F5, "F5", 0, 5, 270, 0, 48, 32, KeyboardKeyType.Function));
        layout.Add(new KeyboardKey(InputKey.F6, "F6", 0, 6, 321, 0, 48, 32, KeyboardKeyType.Function));
        layout.Add(new KeyboardKey(InputKey.F7, "F7", 0, 7, 372, 0, 48, 32, KeyboardKeyType.Function));
        layout.Add(new KeyboardKey(InputKey.F8, "F8", 0, 8, 423, 0, 48, 32, KeyboardKeyType.Function));
        layout.Add(new KeyboardKey(InputKey.F9, "F9", 0, 9, 480, 0, 48, 32, KeyboardKeyType.Function));
        layout.Add(new KeyboardKey(InputKey.F10, "F10", 0, 10, 531, 0, 48, 32, KeyboardKeyType.Function));
        layout.Add(new KeyboardKey(InputKey.F11, "F11", 0, 11, 582, 0, 48, 32, KeyboardKeyType.Function));
        layout.Add(new KeyboardKey(InputKey.F12, "F12", 0, 12, 633, 0, 48, 32, KeyboardKeyType.Function));
        layout.Add(new KeyboardKey(InputKey.PrintScreen, "PrtSc", 0, 13, 690, 0, 55, 32, KeyboardKeyType.Toggle));
        layout.Add(new KeyboardKey(InputKey.ScrollLock, "ScrLk", 0, 14, 750, 0, 55, 32, KeyboardKeyType.Lock));
        layout.Add(new KeyboardKey(InputKey.Break, "Pause", 0, 15, 810, 0, 55, 32, KeyboardKeyType.Toggle));

        // Row 1: Backtick, 1-0, -, =, Backspace
        layout.Add(new KeyboardKey(InputKey.Tilde, "`", 1, 0, 0, 36, 55, 44, KeyboardKeyType.Standard));
        layout.Add(new KeyboardKey(InputKey.One, "1", 1, 1, 59, 36, 44, 44, KeyboardKeyType.Standard));
        layout.Add(new KeyboardKey(InputKey.Two, "2", 1, 2, 107, 36, 44, 44, KeyboardKeyType.Standard));
        layout.Add(new KeyboardKey(InputKey.Three, "3", 1, 3, 155, 36, 44, 44, KeyboardKeyType.Standard));
        layout.Add(new KeyboardKey(InputKey.Four, "4", 1, 4, 203, 36, 44, 44, KeyboardKeyType.Standard));
        layout.Add(new KeyboardKey(InputKey.Five, "5", 1, 5, 251, 36, 44, 44, KeyboardKeyType.Standard));
        layout.Add(new KeyboardKey(InputKey.Six, "6", 1, 6, 299, 36, 44, 44, KeyboardKeyType.Standard));
        layout.Add(new KeyboardKey(InputKey.Seven, "7", 1, 7, 347, 36, 44, 44, KeyboardKeyType.Standard));
        layout.Add(new KeyboardKey(InputKey.Eight, "8", 1, 8, 395, 36, 44, 44, KeyboardKeyType.Standard));
        layout.Add(new KeyboardKey(InputKey.Nine, "9", 1, 9, 443, 36, 44, 44, KeyboardKeyType.Standard));
        layout.Add(new KeyboardKey(InputKey.Zero, "0", 1, 10, 491, 36, 44, 44, KeyboardKeyType.Standard));
        layout.Add(new KeyboardKey(InputKey.DashUnderscore, "-", 1, 11, 539, 36, 44, 44, KeyboardKeyType.Standard));
        layout.Add(new KeyboardKey(InputKey.PlusEquals, "=", 1, 12, 587, 36, 44, 44, KeyboardKeyType.Standard));
        layout.Add(new KeyboardKey(InputKey.Backspace, "Bksp", 1, 13, 635, 36, 80, 44, KeyboardKeyType.Toggle));

        // Row 2: Tab, Q-P, [, ], \
        layout.Add(new KeyboardKey(InputKey.Tab, "Tab", 2, 0, 0, 84, 62, 44, KeyboardKeyType.Toggle));
        layout.Add(new KeyboardKey(InputKey.Q, "Q", 2, 1, 66, 84, 44, 44, KeyboardKeyType.Standard));
        layout.Add(new KeyboardKey(InputKey.W, "W", 2, 2, 114, 84, 44, 44, KeyboardKeyType.Standard));
        layout.Add(new KeyboardKey(InputKey.E, "E", 2, 3, 162, 84, 44, 44, KeyboardKeyType.Standard));
        layout.Add(new KeyboardKey(InputKey.R, "R", 2, 4, 210, 84, 44, 44, KeyboardKeyType.Standard));
        layout.Add(new KeyboardKey(InputKey.T, "T", 2, 5, 258, 84, 44, 44, KeyboardKeyType.Standard));
        layout.Add(new KeyboardKey(InputKey.Y, "Y", 2, 6, 306, 84, 44, 44, KeyboardKeyType.Standard));
        layout.Add(new KeyboardKey(InputKey.U, "U", 2, 7, 354, 84, 44, 44, KeyboardKeyType.Standard));
        layout.Add(new KeyboardKey(InputKey.I, "I", 2, 8, 402, 84, 44, 44, KeyboardKeyType.Standard));
        layout.Add(new KeyboardKey(InputKey.O, "O", 2, 9, 450, 84, 44, 44, KeyboardKeyType.Standard));
        layout.Add(new KeyboardKey(InputKey.P, "P", 2, 10, 498, 84, 44, 44, KeyboardKeyType.Standard));
        layout.Add(new KeyboardKey(InputKey.OpenBracketBrace, "[", 2, 11, 546, 84, 44, 44, KeyboardKeyType.Standard));
        layout.Add(new KeyboardKey(InputKey.CloseBracketBrace, "]", 2, 12, 594, 84, 44, 44, KeyboardKeyType.Standard));
        layout.Add(new KeyboardKey(InputKey.BackslashPipe, "\\", 2, 13, 642, 84, 44, 44, KeyboardKeyType.Standard));

        // Row 3: CapsLock, A-L, ;, ', Enter
        layout.Add(new KeyboardKey(InputKey.CapsLock, "Caps", 3, 0, 0, 132, 68, 44, KeyboardKeyType.Lock));
        layout.Add(new KeyboardKey(InputKey.A, "A", 3, 1, 72, 132, 44, 44, KeyboardKeyType.Standard));
        layout.Add(new KeyboardKey(InputKey.S, "S", 3, 2, 120, 132, 44, 44, KeyboardKeyType.Standard));
        layout.Add(new KeyboardKey(InputKey.D, "D", 3, 3, 168, 132, 44, 44, KeyboardKeyType.Standard));
        layout.Add(new KeyboardKey(InputKey.F, "F", 3, 4, 216, 132, 44, 44, KeyboardKeyType.Standard));
        layout.Add(new KeyboardKey(InputKey.G, "G", 3, 5, 264, 132, 44, 44, KeyboardKeyType.Standard));
        layout.Add(new KeyboardKey(InputKey.H, "H", 3, 6, 312, 132, 44, 44, KeyboardKeyType.Standard));
        layout.Add(new KeyboardKey(InputKey.J, "J", 3, 7, 360, 132, 44, 44, KeyboardKeyType.Standard));
        layout.Add(new KeyboardKey(InputKey.K, "K", 3, 8, 408, 132, 44, 44, KeyboardKeyType.Standard));
        layout.Add(new KeyboardKey(InputKey.L, "L", 3, 9, 456, 132, 44, 44, KeyboardKeyType.Standard));
        layout.Add(new KeyboardKey(InputKey.SemicolonColon, ";", 3, 10, 504, 132, 44, 44, KeyboardKeyType.Standard));
        layout.Add(new KeyboardKey(InputKey.SingleDoubleQuote, "'", 3, 11, 552, 132, 44, 44, KeyboardKeyType.Standard));
        layout.Add(new KeyboardKey(InputKey.Enter, "Enter", 3, 12, 600, 132, 80, 44, KeyboardKeyType.Toggle));

        // Row 4: LeftShift, Z-M, comma, period, /, RightShift
        layout.Add(new KeyboardKey(InputKey.LeftShift, "Shift", 4, 0, 0, 180, 82, 44, KeyboardKeyType.Modifier));
        layout.Add(new KeyboardKey(InputKey.Z, "Z", 4, 1, 86, 180, 44, 44, KeyboardKeyType.Standard));
        layout.Add(new KeyboardKey(InputKey.X, "X", 4, 2, 134, 180, 44, 44, KeyboardKeyType.Standard));
        layout.Add(new KeyboardKey(InputKey.C, "C", 4, 3, 182, 180, 44, 44, KeyboardKeyType.Standard));
        layout.Add(new KeyboardKey(InputKey.V, "V", 4, 4, 230, 180, 44, 44, KeyboardKeyType.Standard));
        layout.Add(new KeyboardKey(InputKey.B, "B", 4, 5, 278, 180, 44, 44, KeyboardKeyType.Standard));
        layout.Add(new KeyboardKey(InputKey.N, "N", 4, 6, 326, 180, 44, 44, KeyboardKeyType.Standard));
        layout.Add(new KeyboardKey(InputKey.M, "M", 4, 7, 374, 180, 44, 44, KeyboardKeyType.Standard));
        layout.Add(new KeyboardKey(InputKey.CommaLeftArrow, ",", 4, 8, 422, 180, 44, 44, KeyboardKeyType.Standard));
        layout.Add(new KeyboardKey(InputKey.PeriodRightArrow, ".", 4, 9, 470, 180, 44, 44, KeyboardKeyType.Standard));
        layout.Add(new KeyboardKey(InputKey.ForwardSlashQuestionMark, "/", 4, 10, 518, 180, 44, 44, KeyboardKeyType.Standard));
        layout.Add(new KeyboardKey(InputKey.RightShift, "Shift", 4, 11, 566, 180, 82, 44, KeyboardKeyType.Modifier));

        // Row 5: LeftCtrl, LeftWin, LeftAlt, Space, RightAlt, RightWin, Menu, RightCtrl
        layout.Add(new KeyboardKey(InputKey.LeftControl, "Ctrl", 5, 0, 0, 228, 60, 44, KeyboardKeyType.Modifier));
        layout.Add(new KeyboardKey(InputKey.LeftWindows, "Win", 5, 1, 64, 228, 55, 44, KeyboardKeyType.Modifier));
        layout.Add(new KeyboardKey(InputKey.LeftAlt, "Alt", 5, 2, 123, 228, 55, 44, KeyboardKeyType.Modifier));
        layout.Add(new KeyboardKey(InputKey.Space, "Space", 5, 3, 182, 228, 300, 44, KeyboardKeyType.Space));
        layout.Add(new KeyboardKey(InputKey.RightAlt, "Alt", 5, 4, 486, 228, 55, 44, KeyboardKeyType.Modifier));
        layout.Add(new KeyboardKey(InputKey.RightWindows, "Win", 5, 5, 545, 228, 55, 44, KeyboardKeyType.Modifier));
        layout.Add(new KeyboardKey(InputKey.Menu, "Menu", 5, 6, 604, 228, 55, 44, KeyboardKeyType.Modifier));
        layout.Add(new KeyboardKey(InputKey.RightControl, "Ctrl", 5, 7, 663, 228, 60, 44, KeyboardKeyType.Modifier));

        // Row 6: Navigation cluster
        layout.Add(new KeyboardKey(InputKey.Insert, "Ins", 6, 0, 720, 180, 48, 20, KeyboardKeyType.Navigation));
        layout.Add(new KeyboardKey(InputKey.Home, "Home", 6, 1, 772, 180, 48, 20, KeyboardKeyType.Navigation));
        layout.Add(new KeyboardKey(InputKey.PageUp, "PgUp", 6, 2, 824, 180, 48, 20, KeyboardKeyType.Navigation));
        layout.Add(new KeyboardKey(InputKey.Delete, "Del", 6, 0, 720, 204, 48, 20, KeyboardKeyType.Navigation));
        layout.Add(new KeyboardKey(InputKey.End, "End", 6, 1, 772, 204, 48, 20, KeyboardKeyType.Navigation));
        layout.Add(new KeyboardKey(InputKey.PageDown, "PgDn", 6, 2, 824, 204, 48, 20, KeyboardKeyType.Navigation));

        // Arrow keys
        layout.Add(new KeyboardKey(InputKey.Up, "↑", 6, 3, 788, 204, 44, 20, KeyboardKeyType.Navigation));
        layout.Add(new KeyboardKey(InputKey.Left, "←", 6, 4, 740, 228, 44, 44, KeyboardKeyType.Navigation));
        layout.Add(new KeyboardKey(InputKey.Down, "↓", 6, 5, 788, 228, 44, 20, KeyboardKeyType.Navigation));
        layout.Add(new KeyboardKey(InputKey.Right, "→", 6, 6, 836, 228, 44, 44, KeyboardKeyType.Navigation));

        return layout;
    }
}
