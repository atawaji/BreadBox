using Bread.Aim.Input.Gamepad;

namespace Bread.Aim.Config;

/// <summary>User choices for stick output (how the aim's correction becomes pad stick deflection).</summary>
public class ControllerSettings : BaseSettings
{
    // ---- Aim output on the right stick ----

    /// <summary>The game's stick deadzone (%). Aim corrections are remapped above it so small ones still turn the view. 0 = off.</summary>
    public double GameDeadzonePct
    {
        get;
        set => SetField(ref field, Math.Clamp(value, 0, 50));
    }

    /// <summary>Ceiling of the aim's stick deflection (%).</summary>
    public double MaxOutputPct
    {
        get;
        set => SetField(ref field, Math.Clamp(value, 5, 100));
    } = 100;

    /// <summary>The game's stick response curve; the aim compensates with its inverse.</summary>
    public StickResponseCurve ResponseCurve
    {
        get;
        set => SetField(ref field, value);
    } = StickResponseCurve.Linear;

    /// <summary>How much the physical right stick takes over while aiming: blend = this % · stick deflection. 0 = aim only.</summary>
    public double ManualOverridePct
    {
        get;
        set => SetField(ref field, Math.Clamp(value, 0, 100));
    } = 100;

    /// <summary>1 = the manual override default moved from 0 to 100 (<see cref="MigrateManualOverrideDefault"/>).</summary>
    public int SchemaVersion { get; set; }

    /// <summary>
    ///     Configs saved before carry the old default 0 (aim only): the user couldn't steer against the aim.
    ///     Raise it once; a 0 chosen afterwards stays.
    /// </summary>
    internal void MigrateManualOverrideDefault()
    {
        if (SchemaVersion >= 1) return;
        if (ManualOverridePct == 0) ManualOverridePct = 100;
        SchemaVersion = 1;
    }

    /// <summary>0–50: counter the crosshair drift from strafing with the left stick, toward the target only.</summary>
    public double AntiStrafePct
    {
        get;
        set => SetField(ref field, Math.Clamp(value, 0, 50));
    }

    /// <summary>
    ///     How fast the game turns the view at full stick deflection, in screen pixels per second. The V2 aim
    ///     engine plans stick deflection from it and learns the remaining difference while aiming.
    /// </summary>
    public double StickTurnSpeedPxPerSec
    {
        get;
        set => SetField(ref field, Math.Clamp(value, 100, 30000));
    } = 3000;

    /// <summary>Southpaw: the aim drives the left stick (games with swapped sticks).</summary>
    public bool AimStickLeft
    {
        get;
        set => SetField(ref field, value);
    }

    /// <summary>Invert only the aim's vertical stick output (games with inverted look).</summary>
    public bool InvertAiY
    {
        get;
        set => SetField(ref field, value);
    }
}
