namespace Bread.Core.Diagnostics;

/// <summary>Inputs to the pure hardware compatibility evaluation.</summary>
public sealed record HardwareCompatibilityInput(
    bool DriverReady,
    string? DriverDetail,
    bool InputCaptureRunning,
    int KeyboardCount,
    int MouseCount,
    int PhysicalControllerCount,
    bool MaskingAvailable,
    bool MaskingSuspended,
    int MaskingRuleCount,
    int SlotCount,
    bool EmulationStarted);

/// <summary>One area finding in a hardware compatibility report.</summary>
public sealed record HardwareCompatibilityFinding(
    string Area,
    string Status,
    string Summary,
    string Detail);

/// <summary>Software-detected hardware compatibility report. Never a hardware verification claim.</summary>
public sealed record HardwareCompatibilityReport(
    DateTimeOffset GeneratedUtc,
    string OverallStatus,
    string Summary,
    IReadOnlyList<HardwareCompatibilityFinding> Findings);

/// <summary>
/// Builds a software-detected compatibility report from enumeration state. It only reports
/// what the running process can observe; physical controller, driver and in-game behaviour
/// still requires a hardware session, which the report states explicitly.
/// </summary>
public static class HardwareCompatibilityEvaluator
{
    public static HardwareCompatibilityReport Evaluate(HardwareCompatibilityInput input, DateTimeOffset generatedUtc)
    {
        ArgumentNullException.ThrowIfNull(input);
        var findings = new List<HardwareCompatibilityFinding>();

        findings.Add(input.DriverReady
            ? new HardwareCompatibilityFinding(
                "Virtual controller driver",
                DiagnosticsStatus.Ok,
                "Driver ready",
                string.IsNullOrWhiteSpace(input.DriverDetail) ? "The virtual controller backend reports the driver as ready." : input.DriverDetail!)
            : new HardwareCompatibilityFinding(
                "Virtual controller driver",
                DiagnosticsStatus.Error,
                "Driver not available",
                string.IsNullOrWhiteSpace(input.DriverDetail)
                    ? "Virtual controllers cannot be plugged in until the driver is installed with explicit consent."
                    : input.DriverDetail!));

        if (!input.InputCaptureRunning)
        {
            findings.Add(new HardwareCompatibilityFinding(
                "Input capture",
                DiagnosticsStatus.Attention,
                "Capture stopped",
                "Start capture to observe Raw Input keyboards and mice."));
        }
        else if (input.KeyboardCount + input.MouseCount == 0)
        {
            findings.Add(new HardwareCompatibilityFinding(
                "Input capture",
                DiagnosticsStatus.Attention,
                "No keyboards or mice enumerated",
                "Capture is running but Raw Input reported no keyboard or mouse devices."));
        }
        else
        {
            findings.Add(new HardwareCompatibilityFinding(
                "Input capture",
                DiagnosticsStatus.Ok,
                $"{input.KeyboardCount} keyboard(s), {input.MouseCount} mouse/mice",
                "Raw Input capture is running and devices are enumerated."));
        }

        findings.Add(input.PhysicalControllerCount > 0
            ? new HardwareCompatibilityFinding(
                "Physical controllers",
                DiagnosticsStatus.Ok,
                $"{input.PhysicalControllerCount} XInput controller(s) detected",
                "Physical controllers are available for gamepad-to-keyboard or direct mapping tests.")
            : new HardwareCompatibilityFinding(
                "Physical controllers",
                DiagnosticsStatus.Info,
                "No physical XInput controller detected",
                "Keyboard/mouse to virtual-controller mapping does not require a physical controller."));

        findings.Add(input.MaskingAvailable
            ? new HardwareCompatibilityFinding(
                "HID masking",
                input.MaskingSuspended ? DiagnosticsStatus.Attention : DiagnosticsStatus.Ok,
                input.MaskingSuspended ? "Masking suspended" : $"{input.MaskingRuleCount} rule(s) configured",
                input.MaskingSuspended
                    ? "Masking was suspended by the host; rules are not active."
                    : "A masking helper was found and the adapter reports it available. Real per-game masking is still experimental.")
            : new HardwareCompatibilityFinding(
                "HID masking",
                DiagnosticsStatus.Unavailable,
                "No compatible hidshim helper found",
                "Masking is optional; mapping and emulation work without it."));

        findings.Add(input.SlotCount > 0
            ? new HardwareCompatibilityFinding(
                "Emulation slots",
                DiagnosticsStatus.Ok,
                input.EmulationStarted
                    ? $"{input.SlotCount} slot(s), emulation running"
                    : $"{input.SlotCount} slot(s) configured, emulation stopped",
                "Slot configuration is present and can be started from Controllers.")
            : new HardwareCompatibilityFinding(
                "Emulation slots",
                DiagnosticsStatus.Attention,
                "No emulation slots configured",
                "Add a slot from Controllers before starting emulation."));

        findings.Add(new HardwareCompatibilityFinding(
            "Hardware validation",
            DiagnosticsStatus.Info,
            "Software-detected assessment only",
            "This report reflects enumeration and configuration state observed by the app. Physical controllers, real drivers and in-game behaviour still require a hardware session."));

        var overall = findings.Any(finding => finding.Status == DiagnosticsStatus.Error)
            ? DiagnosticsStatus.Error
            : findings.Any(finding => finding.Status == DiagnosticsStatus.Attention)
                ? DiagnosticsStatus.Attention
                : DiagnosticsStatus.Ok;
        var summary = overall switch
        {
            DiagnosticsStatus.Error => "A required component is unavailable; see findings.",
            DiagnosticsStatus.Attention => "Compatible with attention items; see findings.",
            _ => "No blocking issues detected in software.",
        };

        return new HardwareCompatibilityReport(generatedUtc, overall, summary, findings);
    }
}
