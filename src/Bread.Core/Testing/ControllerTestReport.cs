namespace Bread.Core.Testing;

using System.Globalization;
using System.Text;
using System.Text.Json;

/// <summary>One row of the physical-input versus virtual-output comparison.</summary>
public sealed record ControllerTestComparisonRow(
    string VirtualControlId,
    string Label,
    string VirtualValue,
    string PhysicalInputs,
    bool HasPhysicalAttribution);

/// <summary>Exportable report for one virtual controller slot.</summary>
public sealed record ControllerTestSlotReport(
    uint SlotNumber,
    string ControllerName,
    string ControllerIdentity,
    string ControllerLayoutId,
    string ControllerLayoutName,
    bool IsEmulationStarted,
    bool IsVirtualControllerConnected,
    double UpdateRateHz,
    ControllerPhysicalState Physical,
    ControllerVirtualState Virtual,
    IReadOnlyList<ControllerInputAttribution> Attribution,
    IReadOnlyList<ControllerTestComparisonRow> Comparison);

/// <summary>Bounded recording events included in an exported report.</summary>
public sealed record ControllerTestRecordingEventSummary(
    double OffsetMs,
    ControllerVirtualState Virtual,
    IReadOnlyList<ControllerInputAttribution> Attribution);

/// <summary>Recording section of an exported report.</summary>
public sealed record ControllerTestRecordingSummary(
    uint SlotNumber,
    double DurationMs,
    int EventCount,
    int ExportedEventCount,
    bool IsTruncated,
    IReadOnlyList<ControllerTestRecordingEventSummary> Events);

/// <summary>Complete JSON report document.</summary>
public sealed record ControllerTestReportDocument(
    DateTimeOffset GeneratedAt,
    IReadOnlyList<ControllerTestSlotReport> Slots,
    ControllerTestRecordingSummary? Recording);

/// <summary>Builds the comparison view shared by the UI and exported reports.</summary>
public static class ControllerTestComparison
{
    public static IReadOnlyList<ControllerTestComparisonRow> Build(ControllerTestFrame frame)
    {
        ArgumentNullException.ThrowIfNull(frame);
        var rows = new List<ControllerTestComparisonRow>();
        var state = frame.Virtual;

        foreach (var button in Enum.GetValues<Bread.Core.Domain.XboxButton>())
        {
            if (!state.IsButtonPressed(button))
            {
                continue;
            }

            var controlId = VirtualControlCatalog.FromButton(button);
            if (controlId is not null)
            {
                AddRow(rows, frame, controlId, "Pressed");
            }
        }

        foreach (var trigger in new[] { Bread.Core.Domain.XboxTrigger.Left, Bread.Core.Domain.XboxTrigger.Right })
        {
            var value = trigger == Bread.Core.Domain.XboxTrigger.Left
                ? state.LeftTrigger
                : state.RightTrigger;
            if (value == 0)
            {
                continue;
            }

            var normalized = trigger == Bread.Core.Domain.XboxTrigger.Left
                ? state.NormalizedLeftTrigger
                : state.NormalizedRightTrigger;
            AddRow(
                rows,
                frame,
                VirtualControlCatalog.FromTrigger(trigger),
                $"{value}/255 ({normalized.ToString("0%", CultureInfo.InvariantCulture)})");
        }

        foreach (var direction in new[]
                 {
                     Bread.Core.Domain.XboxDpadDirection.Up,
                     Bread.Core.Domain.XboxDpadDirection.Down,
                     Bread.Core.Domain.XboxDpadDirection.Left,
                     Bread.Core.Domain.XboxDpadDirection.Right,
                 })
        {
            if (state.IsDpadPressed(direction))
            {
                AddRow(rows, frame, VirtualControlCatalog.FromDpad(direction), "Pressed");
            }
        }

        AddAxisRow(rows, frame, VirtualControlCatalog.FromAxis(Bread.Core.Domain.XboxAxis.X), state.LeftStickX, state.NormalizedLeftStickX);
        AddAxisRow(rows, frame, VirtualControlCatalog.FromAxis(Bread.Core.Domain.XboxAxis.Y), state.LeftStickY, state.NormalizedLeftStickY);
        AddAxisRow(rows, frame, VirtualControlCatalog.FromAxis(Bread.Core.Domain.XboxAxis.Rx), state.RightStickX, state.NormalizedRightStickX);
        AddAxisRow(rows, frame, VirtualControlCatalog.FromAxis(Bread.Core.Domain.XboxAxis.Ry), state.RightStickY, state.NormalizedRightStickY);

        return rows;
    }

    private static void AddAxisRow(
        List<ControllerTestComparisonRow> rows,
        ControllerTestFrame frame,
        string controlId,
        short raw,
        double normalized)
    {
        if (raw == 0)
        {
            return;
        }

        AddRow(
            rows,
            frame,
            controlId,
            $"{raw} (normalized {normalized.ToString("0.00", CultureInfo.InvariantCulture)})");
    }

    private static void AddRow(
        List<ControllerTestComparisonRow> rows,
        ControllerTestFrame frame,
        string controlId,
        string virtualValue)
    {
        var matches = frame.Attribution
            .Where(attribution => string.Equals(attribution.VirtualControlId, controlId, StringComparison.OrdinalIgnoreCase))
            .ToList();
        var physical = matches.Count == 0
            ? "(unattributed)"
            : string.Join(
                "; ",
                matches
                    .Select(attribution =>
                        $"{attribution.PhysicalInputLabel} [{attribution.Source}: {attribution.SourceId}]")
                    .Distinct(StringComparer.OrdinalIgnoreCase));
        rows.Add(new ControllerTestComparisonRow(
            controlId,
            ControllerTestFormatting.DescribeVirtualControl(controlId),
            virtualValue,
            physical,
            matches.Count > 0));
    }
}

/// <summary>Exports controller test reports as JSON or Markdown files.</summary>
public static class ControllerTestReportExporter
{
    public const int MaxReportEvents = 1000;

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true,
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
    };

    public static ControllerTestSlotReport BuildSlotReport(ControllerTestFrame frame, double updateRateHz)
    {
        ArgumentNullException.ThrowIfNull(frame);
        return new ControllerTestSlotReport(
            frame.SlotNumber,
            frame.ControllerName,
            frame.ControllerIdentity,
            frame.ControllerLayoutId,
            frame.ControllerLayoutName,
            frame.IsEmulationStarted,
            frame.IsVirtualControllerConnected,
            updateRateHz,
            frame.Physical,
            frame.Virtual,
            frame.Attribution,
            ControllerTestComparison.Build(frame));
    }

    public static string BuildJson(
        IReadOnlyList<ControllerTestSlotReport> slots,
        ControllerTestRecording? recording,
        DateTimeOffset generatedAt)
    {
        ArgumentNullException.ThrowIfNull(slots);
        var document = new ControllerTestReportDocument(
            generatedAt,
            slots,
            BuildRecordingSummary(recording));
        return JsonSerializer.Serialize(document, JsonOptions);
    }

    public static string BuildMarkdown(
        IReadOnlyList<ControllerTestSlotReport> slots,
        ControllerTestRecording? recording,
        DateTimeOffset generatedAt)
    {
        ArgumentNullException.ThrowIfNull(slots);
        var builder = new StringBuilder();
        builder.AppendLine("# Controller Test Report");
        builder.AppendLine();
        builder.AppendLine($"Generated: {generatedAt.ToString("u", CultureInfo.InvariantCulture)}");
        builder.AppendLine();

        foreach (var slot in slots)
        {
            builder.AppendLine($"## Slot {slot.SlotNumber}: {slot.ControllerName}");
            builder.AppendLine();
            builder.AppendLine($"- Identity: {slot.ControllerIdentity}");
            builder.AppendLine($"- Layout: {slot.ControllerLayoutName} ({slot.ControllerLayoutId})");
            builder.AppendLine($"- Emulation started: {(slot.IsEmulationStarted ? "yes" : "no")}");
            builder.AppendLine($"- Virtual controller connected: {(slot.IsVirtualControllerConnected ? "yes" : "no")}");
            builder.AppendLine($"- Update rate: {slot.UpdateRateHz.ToString("0.0", CultureInfo.InvariantCulture)} Hz");
            builder.AppendLine();

            builder.AppendLine("### Physical input");
            if (slot.Physical.Inputs.Count == 0)
            {
                builder.AppendLine("No active physical inputs.");
            }
            else
            {
                foreach (var input in slot.Physical.Inputs)
                {
                    var value = input.IsAnalog
                        ? input.AnalogValue.ToString("0.000", CultureInfo.InvariantCulture)
                        : input.IsPressed ? "pressed" : "released";
                    builder.AppendLine($"- {input.DisplayName} ({input.InputId}): {value}");
                }
            }

            builder.AppendLine();
            builder.AppendLine("### Virtual output");
            builder.AppendLine($"- Buttons mask: 0x{slot.Virtual.ButtonsMask:X8}");
            builder.AppendLine($"- D-pad mask: 0x{slot.Virtual.DpadMask:X8}");
            builder.AppendLine($"- Left trigger: {slot.Virtual.LeftTrigger}/255 (normalized {slot.Virtual.NormalizedLeftTrigger.ToString("0.000", CultureInfo.InvariantCulture)})");
            builder.AppendLine($"- Right trigger: {slot.Virtual.RightTrigger}/255 (normalized {slot.Virtual.NormalizedRightTrigger.ToString("0.000", CultureInfo.InvariantCulture)})");
            builder.AppendLine($"- Left stick: X={slot.Virtual.LeftStickX} ({slot.Virtual.NormalizedLeftStickX.ToString("0.000", CultureInfo.InvariantCulture)}), Y={slot.Virtual.LeftStickY} ({slot.Virtual.NormalizedLeftStickY.ToString("0.000", CultureInfo.InvariantCulture)})");
            builder.AppendLine($"- Right stick: X={slot.Virtual.RightStickX} ({slot.Virtual.NormalizedRightStickX.ToString("0.000", CultureInfo.InvariantCulture)}), Y={slot.Virtual.RightStickY} ({slot.Virtual.NormalizedRightStickY.ToString("0.000", CultureInfo.InvariantCulture)})");
            builder.AppendLine();

            builder.AppendLine("### Physical vs virtual comparison");
            if (slot.Comparison.Count == 0)
            {
                builder.AppendLine("No active virtual outputs.");
            }
            else
            {
                builder.AppendLine("| Control | Physical input | Virtual output | Attributed |");
                builder.AppendLine("|---|---|---|---|");
                foreach (var row in slot.Comparison)
                {
                    builder.AppendLine(
                        $"| {Escape(row.Label)} | {Escape(row.PhysicalInputs)} | {Escape(row.VirtualValue)} | {(row.HasPhysicalAttribution ? "yes" : "no")} |");
                }
            }

            builder.AppendLine();
            builder.AppendLine("### Attribution");
            if (slot.Attribution.Count == 0)
            {
                builder.AppendLine("No active attributions.");
            }
            else
            {
                builder.AppendLine("| Virtual control | Physical input | Source | Source id | Device |");
                builder.AppendLine("|---|---|---|---|---|");
                foreach (var attribution in slot.Attribution)
                {
                    builder.AppendLine(
                        $"| {Escape(attribution.VirtualControlLabel)} | {Escape(attribution.PhysicalInputLabel)} ({Escape(attribution.PhysicalInputId)}) | {Escape(attribution.Source)} | {Escape(attribution.SourceId)} | {Escape(string.IsNullOrEmpty(attribution.DeviceKey) ? "-" : attribution.DeviceKey)} |");
                }
            }

            builder.AppendLine();
        }

        builder.AppendLine("## Recording");
        if (recording is null || recording.Events.Count == 0)
        {
            builder.AppendLine("No recording captured.");
        }
        else
        {
            builder.AppendLine($"- Slot: {recording.SlotNumber}");
            builder.AppendLine($"- Duration: {recording.DurationMs.ToString("0.0", CultureInfo.InvariantCulture)} ms");
            builder.AppendLine($"- Events: {recording.Events.Count}");
            builder.AppendLine($"- Truncated: {(recording.IsTruncated ? "yes" : "no")}");
            builder.AppendLine("- Replay mode: simulated test environment only");
        }

        return builder.ToString();
    }

    public static void ExportJson(
        string path,
        IReadOnlyList<ControllerTestSlotReport> slots,
        ControllerTestRecording? recording,
        DateTimeOffset generatedAt)
    {
        WriteFile(path, BuildJson(slots, recording, generatedAt));
    }

    public static void ExportMarkdown(
        string path,
        IReadOnlyList<ControllerTestSlotReport> slots,
        ControllerTestRecording? recording,
        DateTimeOffset generatedAt)
    {
        WriteFile(path, BuildMarkdown(slots, recording, generatedAt));
    }

    private static ControllerTestRecordingSummary? BuildRecordingSummary(ControllerTestRecording? recording)
    {
        if (recording is null)
        {
            return null;
        }

        var exported = recording.Events
            .Take(MaxReportEvents)
            .Select(item => new ControllerTestRecordingEventSummary(
                item.OffsetMs,
                item.Frame.Virtual,
                item.Frame.Attribution))
            .ToList();
        return new ControllerTestRecordingSummary(
            recording.SlotNumber,
            recording.DurationMs,
            recording.Events.Count,
            exported.Count,
            recording.IsTruncated || exported.Count < recording.Events.Count,
            exported);
    }

    private static string Escape(string value) => value.Replace("|", "\\|", StringComparison.Ordinal);

    private static void WriteFile(string path, string content)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);
        var fullPath = Path.GetFullPath(path);
        var directory = Path.GetDirectoryName(fullPath);
        if (!string.IsNullOrEmpty(directory))
        {
            Directory.CreateDirectory(directory);
        }

        File.WriteAllText(fullPath, content, new UTF8Encoding(encoderShouldEmitUTF8Identifier: false));
    }
}
