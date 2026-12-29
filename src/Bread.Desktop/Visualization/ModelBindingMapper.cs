namespace Bread.Desktop.Visualization;

using Bread.Core.Domain;
using Bread.Core.Input;

/// <summary>
/// Maps the binding strings stored in the reference 3D models (<c>keyboard:key_*</c> and
/// <c>gamepad:*</c>) onto Bread's input keys and controller controls.
/// </summary>
public static class ModelBindingMapper
{
    /// <summary>
    /// Parses a model binding such as <c>keyboard:key_a</c> into a Bread <see cref="InputKey"/>.
    /// </summary>
    public static bool TryParseKeyboardKey(string? binding, out InputKey key)
    {
        key = InputKey.None;
        if (string.IsNullOrEmpty(binding))
        {
            return false;
        }

        const string prefix = "keyboard:key_";
        if (!binding.StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }

        var name = binding[prefix.Length..].Trim().ToLowerInvariant();
        if (name.Length == 1)
        {
            var ch = name[0];
            if (ch is >= 'a' and <= 'z')
            {
                key = Enum.Parse<InputKey>(char.ToUpperInvariant(ch).ToString());
                return true;
            }

            key = ch switch
            {
                '0' => InputKey.Zero,
                '1' => InputKey.One,
                '2' => InputKey.Two,
                '3' => InputKey.Three,
                '4' => InputKey.Four,
                '5' => InputKey.Five,
                '6' => InputKey.Six,
                '7' => InputKey.Seven,
                '8' => InputKey.Eight,
                '9' => InputKey.Nine,
                '-' => InputKey.DashUnderscore,
                '=' => InputKey.PlusEquals,
                '[' => InputKey.OpenBracketBrace,
                ']' => InputKey.CloseBracketBrace,
                '\\' => InputKey.BackslashPipe,
                ';' => InputKey.SemicolonColon,
                '\'' => InputKey.SingleDoubleQuote,
                ',' => InputKey.CommaLeftArrow,
                '.' => InputKey.PeriodRightArrow,
                '/' => InputKey.ForwardSlashQuestionMark,
                '`' => InputKey.Tilde,
                _ => InputKey.None,
            };
            return key != InputKey.None;
        }

        switch (name)
        {
            case "escape": key = InputKey.Escape; return true;
            case "backspace": key = InputKey.Backspace; return true;
            case "tab": key = InputKey.Tab; return true;
            case "capslock": key = InputKey.CapsLock; return true;
            case "return":
            case "enter": key = InputKey.Enter; return true;
            case "space": key = InputKey.Space; return true;
            case "left shift": key = InputKey.LeftShift; return true;
            case "right shift": key = InputKey.RightShift; return true;
            case "left ctrl":
            case "left control": key = InputKey.LeftControl; return true;
            case "right ctrl":
            case "right control": key = InputKey.RightControl; return true;
            case "left alt": key = InputKey.LeftAlt; return true;
            case "right alt":
            case "ralt": key = InputKey.RightAlt; return true;
            case "left gui":
            case "left win":
            case "left windows": key = InputKey.LeftWindows; return true;
            case "right gui":
            case "right win":
            case "right windows": key = InputKey.RightWindows; return true;
            case "menu": key = InputKey.Menu; return true;
            case "up": key = InputKey.Up; return true;
            case "down": key = InputKey.Down; return true;
            case "left": key = InputKey.Left; return true;
            case "right": key = InputKey.Right; return true;
            case "home": key = InputKey.Home; return true;
            case "end": key = InputKey.End; return true;
            case "pageup": key = InputKey.PageUp; return true;
            case "pagedown": key = InputKey.PageDown; return true;
            case "insert": key = InputKey.Insert; return true;
            case "delete": key = InputKey.Delete; return true;
            case "printscreen": key = InputKey.PrintScreen; return true;
            case "pause":
            case "break": key = InputKey.Break; return true;
            case "f1": key = InputKey.F1; return true;
            case "f2": key = InputKey.F2; return true;
            case "f3": key = InputKey.F3; return true;
            case "f4": key = InputKey.F4; return true;
            case "f5": key = InputKey.F5; return true;
            case "f6": key = InputKey.F6; return true;
            case "f7": key = InputKey.F7; return true;
            case "f8": key = InputKey.F8; return true;
            case "f9": key = InputKey.F9; return true;
            case "f10": key = InputKey.F10; return true;
            case "f11": key = InputKey.F11; return true;
            case "f12": key = InputKey.F12; return true;
            default: return false;
        }
    }

    /// <summary>
    /// Maps a model binding such as <c>gamepad:b0</c> or <c>gamepad:leftstick</c> onto the
    /// semantic control identifier shared by the controller layouts (for example <c>Pad.FaceSouth</c>).
    /// </summary>
    public static string? GetControllerSemanticId(string? binding)
    {
        if (string.IsNullOrEmpty(binding))
        {
            return null;
        }

        const string prefix = "gamepad:";
        if (!binding.StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
        {
            return null;
        }

        var code = binding[prefix.Length..].Trim().ToLowerInvariant();
        return code switch
        {
            "b0" => "Pad.FaceSouth",
            "b1" => "Pad.FaceEast",
            "b2" => "Pad.FaceWest",
            "b3" => "Pad.FaceNorth",
            "b4" => "Pad.MenuBack",
            "b5" => "Pad.SystemGuide",
            "b6" => "Pad.MenuStart",
            "b7" => "Pad.LeftStickClick",
            "b8" => "Pad.RightStickClick",
            "b9" => "Pad.LeftShoulder",
            "b10" => "Pad.RightShoulder",
            "b11" => "Pad.DPadUp",
            "b12" => "Pad.DPadDown",
            "b13" => "Pad.DPadLeft",
            "b14" => "Pad.DPadRight",
            "b20" => "Pad.Touchpad",
            "leftstick" => "Pad.LeftStick",
            "rightstick" => "Pad.RightStick",
            "a4" => "Pad.LeftTrigger",
            "a5" => "Pad.RightTrigger",
            _ => null,
        };
    }

    /// <summary>
    /// Maps a mouse model binding (<c>mouse:mouse_left</c>, <c>mouse:mouse_scroll_xy</c>,
    /// <c>mouse:mouse_xy</c>, ...) onto every mouse control id the mesh represents. The scroll
    /// wheel mesh serves both wheel-up and wheel-down; the movement mesh serves the pseudo
    /// <see cref="MouseControls.Movement"/> control.
    /// </summary>
    public static IReadOnlyList<string> GetMouseControlIds(string? binding)
    {
        if (string.IsNullOrEmpty(binding))
        {
            return Array.Empty<string>();
        }

        const string prefix = "mouse:";
        if (!binding.StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
        {
            return Array.Empty<string>();
        }

        var code = binding[prefix.Length..].Trim().ToLowerInvariant();
        return code switch
        {
            "mouse_left" => new[] { MouseControls.Left },
            "mouse_right" => new[] { MouseControls.Right },
            "mouse_middle" => new[] { MouseControls.Middle },
            "mouse_4" => new[] { MouseControls.Button4 },
            "mouse_5" => new[] { MouseControls.Button5 },
            "mouse_scroll_xy" => new[] { MouseControls.WheelUp, MouseControls.WheelDown },
            "mouse_hscroll" => new[] { MouseControls.WheelLeft, MouseControls.WheelRight },
            "mouse_xy" => new[] { MouseControls.Movement },
            _ => Array.Empty<string>(),
        };
    }

    /// <summary>Parses a mouse binding into the primary control id, or null for shell/no binding.</summary>
    public static string? GetMouseControlId(string? binding)
    {
        var ids = GetMouseControlIds(binding);
        return ids.Count > 0 ? ids[0] : null;
    }

    /// <summary>
    /// Resolves the layout-specific control id for a model binding, or <see langword="null"/>
    /// when the binding is not an interactive controller control.
    /// </summary>
    public static string? GetControllerControlId(string? binding, ControllerLayoutDefinition layout)
    {
        var semanticId = GetControllerSemanticId(binding);
        if (semanticId is null || layout is null)
        {
            return null;
        }

        return layout.FindBySemanticId(semanticId)?.ControlId;
    }
}
