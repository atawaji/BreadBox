namespace Bread.Integrations.Protocol;

using System.Globalization;

/// <summary>Canonical <c>Pad.*</c> control identifiers accepted on the integrations pipe.</summary>
/// <remarks>
/// Identical to the semantic ids used by <c>Bread.Core</c> (<c>GamepadPassthrough</c> and
/// <c>VirtualControlCatalog</c>) so a contributed value can be applied to the virtual
/// controller without translation. Comparison is ordinal and case-sensitive.
/// </remarks>
public static class Pad
{
    /// <summary>Xbox A button, value 0 or 1.</summary>
    public const string FaceSouth = "Pad.FaceSouth";

    /// <summary>Xbox B button, value 0 or 1.</summary>
    public const string FaceEast = "Pad.FaceEast";

    /// <summary>Xbox X button, value 0 or 1.</summary>
    public const string FaceWest = "Pad.FaceWest";

    /// <summary>Xbox Y button, value 0 or 1.</summary>
    public const string FaceNorth = "Pad.FaceNorth";

    /// <summary>Left bumper, value 0 or 1.</summary>
    public const string LeftShoulder = "Pad.LeftShoulder";

    /// <summary>Right bumper, value 0 or 1.</summary>
    public const string RightShoulder = "Pad.RightShoulder";

    /// <summary>View / Back button, value 0 or 1.</summary>
    public const string MenuBack = "Pad.MenuBack";

    /// <summary>Menu / Start button, value 0 or 1.</summary>
    public const string MenuStart = "Pad.MenuStart";

    /// <summary>Xbox Guide button, value 0 or 1.</summary>
    public const string SystemGuide = "Pad.SystemGuide";

    /// <summary>Left stick click, value 0 or 1.</summary>
    public const string LeftStickClick = "Pad.LeftStickClick";

    /// <summary>Right stick click, value 0 or 1.</summary>
    public const string RightStickClick = "Pad.RightStickClick";

    /// <summary>D-pad up, value 0 or 1.</summary>
    public const string DPadUp = "Pad.DPadUp";

    /// <summary>D-pad down, value 0 or 1.</summary>
    public const string DPadDown = "Pad.DPadDown";

    /// <summary>D-pad left, value 0 or 1.</summary>
    public const string DPadLeft = "Pad.DPadLeft";

    /// <summary>D-pad right, value 0 or 1.</summary>
    public const string DPadRight = "Pad.DPadRight";

    /// <summary>Left trigger, value 0..1.</summary>
    public const string LeftTrigger = "Pad.LeftTrigger";

    /// <summary>Right trigger, value 0..1.</summary>
    public const string RightTrigger = "Pad.RightTrigger";

    /// <summary>Left stick horizontal axis, value -1..1.</summary>
    public const string LeftStickX = "Pad.LeftStickX";

    /// <summary>Left stick vertical axis, value -1..1.</summary>
    public const string LeftStickY = "Pad.LeftStickY";

    /// <summary>Right stick horizontal axis, value -1..1.</summary>
    public const string RightStickX = "Pad.RightStickX";

    /// <summary>Right stick vertical axis, value -1..1.</summary>
    public const string RightStickY = "Pad.RightStickY";
}

/// <summary>Value family and range of a <c>Pad.*</c> control.</summary>
public enum ControlKind
{
    /// <summary>Digital button, value must be exactly 0 or 1.</summary>
    Button,

    /// <summary>Digital D-pad direction, value must be exactly 0 or 1.</summary>
    DPad,

    /// <summary>Analog trigger, value 0..1 inclusive.</summary>
    Trigger,

    /// <summary>Analog stick axis, value -1..1 inclusive.</summary>
    Axis,
}

/// <summary>Outcome of <see cref="IntegrationControls.Validate"/> for one state frame.</summary>
/// <param name="IsValid">True only when every control in the frame is acceptable.</param>
/// <param name="ErrorCode">Protocol error code when invalid; otherwise null.</param>
/// <param name="Message">Human-readable summary when invalid; otherwise null.</param>
/// <param name="RejectedControls">Every rejected control id, ordinal-sorted.</param>
public sealed record ControlValidationResult(
    bool IsValid,
    string? ErrorCode,
    string? Message,
    IReadOnlyList<string> RejectedControls)
{
    /// <summary>A successful validation with no rejected controls.</summary>
    public static ControlValidationResult Valid { get; } =
        new(true, null, null, Array.Empty<string>());
}

/// <summary>Control id catalogue and state-frame validation for protocol version 1.</summary>
public static class IntegrationControls
{
    private static readonly IReadOnlySet<string> Buttons = new HashSet<string>(StringComparer.Ordinal)
    {
        Pad.FaceSouth,
        Pad.FaceEast,
        Pad.FaceWest,
        Pad.FaceNorth,
        Pad.LeftShoulder,
        Pad.RightShoulder,
        Pad.MenuBack,
        Pad.MenuStart,
        Pad.SystemGuide,
        Pad.LeftStickClick,
        Pad.RightStickClick,
    };

    private static readonly IReadOnlySet<string> DPadControls = new HashSet<string>(StringComparer.Ordinal)
    {
        Pad.DPadUp,
        Pad.DPadDown,
        Pad.DPadLeft,
        Pad.DPadRight,
    };

    private static readonly IReadOnlySet<string> Triggers = new HashSet<string>(StringComparer.Ordinal)
    {
        Pad.LeftTrigger,
        Pad.RightTrigger,
    };

    private static readonly IReadOnlySet<string> Axes = new HashSet<string>(StringComparer.Ordinal)
    {
        Pad.LeftStickX,
        Pad.LeftStickY,
        Pad.RightStickX,
        Pad.RightStickY,
    };

    private static readonly IReadOnlySet<string> RightStickAxes = new HashSet<string>(StringComparer.Ordinal)
    {
        Pad.RightStickX,
        Pad.RightStickY,
    };

    /// <summary>Every control id defined by protocol version 1.</summary>
    public static IReadOnlySet<string> AllControls { get; } = new HashSet<string>(StringComparer.Ordinal)
    {
        Pad.FaceSouth,
        Pad.FaceEast,
        Pad.FaceWest,
        Pad.FaceNorth,
        Pad.LeftShoulder,
        Pad.RightShoulder,
        Pad.MenuBack,
        Pad.MenuStart,
        Pad.SystemGuide,
        Pad.LeftStickClick,
        Pad.RightStickClick,
        Pad.DPadUp,
        Pad.DPadDown,
        Pad.DPadLeft,
        Pad.DPadRight,
        Pad.LeftTrigger,
        Pad.RightTrigger,
        Pad.LeftStickX,
        Pad.LeftStickY,
        Pad.RightStickX,
        Pad.RightStickY,
    };

    /// <summary>Returns whether <paramref name="controlId"/> is a known <c>Pad.*</c> control id.</summary>
    public static bool IsKnownControl(string? controlId) =>
        controlId is not null && AllControls.Contains(controlId);

    /// <summary>Resolves the value family for a known control id.</summary>
    public static bool TryGetControlKind(string controlId, out ControlKind kind)
    {
        if (Buttons.Contains(controlId))
        {
            kind = ControlKind.Button;
            return true;
        }

        if (DPadControls.Contains(controlId))
        {
            kind = ControlKind.DPad;
            return true;
        }

        if (Triggers.Contains(controlId))
        {
            kind = ControlKind.Trigger;
            return true;
        }

        if (Axes.Contains(controlId))
        {
            kind = ControlKind.Axis;
            return true;
        }

        kind = default;
        return false;
    }

    /// <summary>
    /// Returns the control ids the granted capabilities permit in a <c>state.set</c> frame.
    /// <c>pad.full</c> is a superset of <c>pad.analog.right</c>; unknown capabilities grant
    /// nothing; <c>state.read</c> grants no controls.
    /// </summary>
    public static IReadOnlySet<string> GetAllowedControls(IReadOnlyCollection<string>? capabilities)
    {
        if (capabilities is null || capabilities.Count == 0)
        {
            return EmptySet;
        }

        if (capabilities.Contains(Capabilities.PadFull))
        {
            return AllControls;
        }

        if (capabilities.Contains(Capabilities.PadAnalogRight))
        {
            return RightStickAxes;
        }

        return EmptySet;
    }

    /// <summary>
    /// Validates a complete <c>state.set</c> control map against the granted capabilities.
    /// The frame is accepted whole or rejected whole: one bad entry rejects the frame, and
    /// every rejected entry is listed in <see cref="ControlValidationResult.RejectedControls"/>.
    /// </summary>
    public static ControlValidationResult Validate(
        IReadOnlyCollection<string>? capabilities,
        IReadOnlyDictionary<string, double>? controls)
    {
        if (controls is null || controls.Count == 0)
        {
            return ControlValidationResult.Valid;
        }

        if (controls.Count > IntegrationProtocol.MaxControlsPerState)
        {
            return new ControlValidationResult(
                false,
                ErrorCodes.InvalidState,
                "state contains " + controls.Count.ToString(CultureInfo.InvariantCulture)
                    + " controls; maximum is " + IntegrationProtocol.MaxControlsPerState.ToString(CultureInfo.InvariantCulture) + ".",
                Array.Empty<string>());
        }

        var allowed = GetAllowedControls(capabilities);
        List<string>? rejected = null;
        string? firstReason = null;

        foreach (var pair in controls)
        {
            var reason = CheckControl(pair.Key, pair.Value, allowed);
            if (reason is null)
            {
                continue;
            }

            rejected ??= new List<string>();
            rejected.Add(pair.Key);
            firstReason ??= pair.Key + " (" + reason + ")";
        }

        if (rejected is null)
        {
            return ControlValidationResult.Valid;
        }

        rejected.Sort(StringComparer.Ordinal);
        return new ControlValidationResult(
            false,
            ErrorCodes.InvalidState,
            "state rejected: " + firstReason + "; "
                + rejected.Count.ToString(CultureInfo.InvariantCulture) + " control(s) rejected.",
            rejected);
    }

    private static string? CheckControl(string controlId, double value, IReadOnlySet<string> allowed)
    {
        if (!TryGetControlKind(controlId, out var kind))
        {
            return "unknown control";
        }

        if (!allowed.Contains(controlId))
        {
            return "not granted";
        }

        if (double.IsNaN(value) || double.IsInfinity(value))
        {
            return "non-finite value";
        }

        return kind switch
        {
            ControlKind.Button or ControlKind.DPad => value is 0.0 or 1.0 ? null : "expected 0 or 1",
            ControlKind.Trigger => value is >= 0.0 and <= 1.0 ? null : "expected 0..1",
            ControlKind.Axis => value is >= -1.0 and <= 1.0 ? null : "expected -1..1",
            _ => "unknown control",
        };
    }

    private static readonly IReadOnlySet<string> EmptySet = new HashSet<string>(StringComparer.Ordinal);
}
