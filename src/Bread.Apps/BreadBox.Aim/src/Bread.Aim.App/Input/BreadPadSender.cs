using System.Collections.Concurrent;
using System.Windows.Forms;
using Bread.Aim.Input.Contracts;
using Bread.Integrations.Protocol;
using Nextended.UI.Input.Gamepad;

namespace Bread.Aim.Input;

/// <summary>
///     Maps the app's input vocabulary (Nextended gamepad enums, mouse buttons used by triggers) onto the
///     Bread integration <c>Pad.*</c> control ids. Keyboard bindings have no pad equivalent and are
///     intentionally unmapped.
/// </summary>
public static class BreadPadMap
{
    /// <summary>Every control of a full Xbox pad, in a stable order.</summary>
    public static readonly string[] AllControls =
    [
        Pad.FaceSouth, Pad.FaceEast, Pad.FaceWest, Pad.FaceNorth,
        Pad.LeftShoulder, Pad.RightShoulder, Pad.MenuBack, Pad.MenuStart, Pad.SystemGuide,
        Pad.LeftStickClick, Pad.RightStickClick,
        Pad.DPadUp, Pad.DPadDown, Pad.DPadLeft, Pad.DPadRight,
        Pad.LeftTrigger, Pad.RightTrigger,
        Pad.LeftStickX, Pad.LeftStickY, Pad.RightStickX, Pad.RightStickY,
    ];

    public static string? FromButton(GamepadButton button) => button switch
    {
        GamepadButton.A => Pad.FaceSouth,
        GamepadButton.B => Pad.FaceEast,
        GamepadButton.X => Pad.FaceWest,
        GamepadButton.Y => Pad.FaceNorth,
        GamepadButton.LeftShoulder => Pad.LeftShoulder,
        GamepadButton.RightShoulder => Pad.RightShoulder,
        GamepadButton.Back => Pad.MenuBack,
        GamepadButton.Start => Pad.MenuStart,
        GamepadButton.LeftThumb => Pad.LeftStickClick,
        GamepadButton.RightThumb => Pad.RightStickClick,
        GamepadButton.Up => Pad.DPadUp,
        GamepadButton.Down => Pad.DPadDown,
        GamepadButton.Left => Pad.DPadLeft,
        GamepadButton.Right => Pad.DPadRight,
        _ => null,
    };

    public static string? FromSlider(GamepadSlider slider) => slider switch
    {
        GamepadSlider.LeftTrigger => Pad.LeftTrigger,
        GamepadSlider.RightTrigger => Pad.RightTrigger,
        _ => null,
    };

    public static string? FromAxis(GamepadAxis axis) => axis switch
    {
        GamepadAxis.LeftThumbX => Pad.LeftStickX,
        GamepadAxis.LeftThumbY => Pad.LeftStickY,
        GamepadAxis.RightThumbX => Pad.RightStickX,
        GamepadAxis.RightThumbY => Pad.RightStickY,
        _ => null,
    };

    /// <summary>Left mouse button fires the right trigger, right mouse button aims down sights (left trigger).</summary>
    public static string? FromMouseButton(MouseButtons button) => button switch
    {
        MouseButtons.Left => Pad.RightTrigger,
        MouseButtons.Right => Pad.LeftTrigger,
        _ => null,
    };

    internal static string? FromGamepadEventArgs(GamepadEventArgs args)
    {
        if (args.GamepadButton is { } b) return FromButton(b);
        if (args.GamepadSlider is { } s) return FromSlider(s);
        if (args.GamepadAxis is { } a) return FromAxis(a);
        return args.Code is { Length: > 0 } code ? FromCode(code) : null;
    }

    /// <summary>Fallback for normalized code strings ("A", "RT", "DPadUp", "RSX", ...).</summary>
    internal static string? FromCode(string code) => code switch
    {
        "A" => Pad.FaceSouth,
        "B" => Pad.FaceEast,
        "X" => Pad.FaceWest,
        "Y" => Pad.FaceNorth,
        "LB" or "LeftShoulder" => Pad.LeftShoulder,
        "RB" or "RightShoulder" => Pad.RightShoulder,
        "BACK" or "Back" => Pad.MenuBack,
        "START" or "Start" => Pad.MenuStart,
        "LS" or "LeftThumb" => Pad.LeftStickClick,
        "RS" or "RightThumb" => Pad.RightStickClick,
        "UP" or "DPadUp" => Pad.DPadUp,
        "DOWN" or "DPadDown" => Pad.DPadDown,
        "LEFT" or "DPadLeft" => Pad.DPadLeft,
        "RIGHT" or "DPadRight" => Pad.DPadRight,
        "LT" or "LeftTrigger" => Pad.LeftTrigger,
        "RT" or "RightTrigger" => Pad.RightTrigger,
        "LSX" or "LeftStickX" => Pad.LeftStickX,
        "LSY" or "LeftStickY" => Pad.LeftStickY,
        "RSX" or "RightStickX" => Pad.RightStickX,
        "RSY" or "RightStickY" => Pad.RightStickY,
        _ => null,
    };
}

/// <summary>
///     Holds the discrete controls (buttons, triggers, axes) the triggers currently press on the virtual
///     pad. The output pump folds this dictionary into the complete pad frame it sends each tick, so no
///     direct device output exists anywhere in the app.
/// </summary>
public sealed class BreadPadSender
{
    private readonly ConcurrentDictionary<string, double> _values = new(StringComparer.Ordinal);

    /// <summary>True while the Bread output pipeline is running.</summary>
    public bool CanWork => BreadBridgeService.IsRunning;

    public string LastError => BreadBridgeService.Snapshot.ErrorMessage ?? "";

    public void SetControl(string control, double value)
    {
        if (value == 0 || double.IsNaN(value)) _values.TryRemove(control, out _);
        else _values[control] = value;
    }

    public void SetButton(string control, bool pressed) => SetControl(control, pressed ? 1.0 : 0.0);

    public void SetTrigger(string control, double value) => SetControl(control, Math.Clamp(value, 0.0, 1.0));

    public double GetControl(string control) => _values.TryGetValue(control, out var v) ? v : 0.0;

    public void ReleaseAll() => _values.Clear();

    /// <summary>Snapshot of every currently non-neutral control.</summary>
    public Dictionary<string, double> Snapshot()
    {
        var copy = new Dictionary<string, double>(StringComparer.Ordinal);
        foreach (var kv in _values) copy[kv.Key] = kv.Value;
        return copy;
    }
}
