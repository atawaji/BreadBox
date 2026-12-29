namespace Bread.Core.Tests;

using System.Text;
using System.Text.Json;
using Bread.Core.Domain;
using Bread.Core.Emulation;
using Bread.Core.Input;
using Bread.Core.Preset;
using Bread.Core.Testing;

public class ControllerTestStudioTests
{
    private static PhysicalInputId KeyId(InputKey key, string deviceId = "keyboard") =>
        new(deviceId, InputKind.Key, (int)key, $"Key.{key}");

    private static InputSnapshot KeyboardSnapshot(params InputKey[] keys)
    {
        var state = keys.ToDictionary(
            key => KeyId(key),
            key => new InputValue(KeyId(key), true, 0, 1000));
        return new InputSnapshot(
            state,
            new Dictionary<PhysicalInputId, InputValue>(),
            1000);
    }

    private static ControllerTestFrame Frame(
        uint slot,
        long timestamp = 0,
        ControllerVirtualState? virtualState = null,
        IReadOnlyList<ControllerInputAttribution>? attribution = null,
        bool simulated = false)
    {
        return new ControllerTestFrame(
            slot,
            timestamp,
            timestamp,
            "Controller",
            "Default (default)",
            XboxControllerLayout.LayoutId,
            XboxControllerLayout.DisplayName,
            IsEmulationStarted: true,
            IsVirtualControllerConnected: true,
            simulated,
            ControllerPhysicalState.Empty,
            virtualState ?? ControllerVirtualState.Neutral,
            attribution ?? Array.Empty<ControllerInputAttribution>());
    }

    private static InputMapping KeyButton(
        string id,
        InputKey key,
        string semanticId,
        XboxButton button) =>
        new(
            id,
            KeyId(key),
            new TargetAction(TargetActionType.VirtualGamepadButton, (uint)button, button.ToString())
            {
                SemanticId = semanticId,
            },
            MappingDirection.KeyboardToGamepad);

    [Fact]
    public void UpdateRateTracker_SlidingWindowAndSilentDecay()
    {
        var tracker = new ControllerUpdateRateTracker(1000, 1.0);
        tracker.Record(0);
        tracker.Record(100);
        tracker.Record(200);
        Assert.Equal(3.0, tracker.GetRateHz(200), 6);
        Assert.Equal(3.0, tracker.GetRateHz(999), 6);
        Assert.Equal(0.0, tracker.GetRateHz(1201), 6);
        Assert.Equal(0, tracker.SampleCount);
    }

    [Fact]
    public void Studio_PublishesLatestFramesAndSnapshotsPerSlot()
    {
        var studio = new ControllerTestStudio(1000);
        studio.Publish(Frame(2, 100));
        studio.Publish(Frame(1, 200));
        studio.Publish(Frame(2, 300));

        Assert.Equal(300L, studio.GetLatest(2)?.Sequence);
        Assert.Equal(2, studio.GetLatestFrames().Count);
        var snapshots = studio.GetSnapshots(300);
        Assert.Equal(new uint[] { 1, 2 }, snapshots.Select(snapshot => snapshot.SlotNumber));
        Assert.Equal(1.0, snapshots[0].UpdateRateHz, 6);
        Assert.Equal(2.0, snapshots[1].UpdateRateHz, 6);
        Assert.Equal(0.0, studio.GetUpdateRateHz(1, 1300), 6);
        Assert.Equal(1.0, studio.GetUpdateRateHz(2, 1300), 6);
    }

    [Fact]
    public void Recording_OnlyCapturesTargetSlot_AndStopsCleanly()
    {
        var studio = new ControllerTestStudio(1000);
        Assert.True(studio.StartRecording(1, 1000));
        Assert.False(studio.StartRecording(1, 1000));
        studio.Publish(Frame(2, 1000));
        studio.Publish(Frame(1, 1100));
        studio.Publish(Frame(1, 1250));
        Assert.Equal(2, studio.RecordingEventCount);
        Assert.True(studio.IsRecording);

        var recording = studio.StopRecording();
        Assert.NotNull(recording);
        Assert.False(studio.IsRecording);
        Assert.Equal(2, recording!.Events.Count);
        Assert.Equal(250, recording.DurationMs);
        Assert.Equal(new double[] { 100, 250 }, recording.Events.Select(e => e.OffsetMs));
        Assert.True(studio.HasRecording);
        Assert.Equal(2, studio.LastRecording!.Events.Count);

        Assert.True(studio.StartRecording(2, 0));
        studio.Publish(Frame(2, 0));
        studio.CancelRecording();
        Assert.False(studio.IsRecording);
        Assert.Equal(1u, studio.LastRecording!.SlotNumber);

        studio.ClearLastRecording();
        Assert.False(studio.HasRecording);
        Assert.Null(studio.LastRecording);
    }

    [Fact]
    public void Recording_TruncatesAtEventCapAndDurationCap()
    {
        var studio = new ControllerTestStudio(1000);
        Assert.True(studio.StartRecording(1, 0));
        for (var i = 0; i < ControllerTestStudio.MaxRecordingEvents + 5; i++)
        {
            studio.Publish(Frame(1, i));
        }

        var capped = studio.StopRecording()!;
        Assert.Equal(ControllerTestStudio.MaxRecordingEvents, capped.Events.Count);
        Assert.True(capped.IsTruncated);

        Assert.True(studio.StartRecording(1, 1000));
        studio.Publish(Frame(1, 1000));
        studio.Publish(Frame(1, 1000 + 121_000));
        var durationCapped = studio.StopRecording()!;
        Assert.Single(durationCapped.Events);
        Assert.True(durationCapped.IsTruncated);
    }

    [Fact]
    public void RemoveSlot_DropsLatestStateAndCancelsThatSlotsRecording()
    {
        var studio = new ControllerTestStudio(1000);
        studio.Publish(Frame(1, 100));
        studio.Publish(Frame(2, 100));
        Assert.True(studio.StartRecording(2, 0));
        studio.RemoveSlot(2);
        Assert.Null(studio.GetLatest(2));
        Assert.NotNull(studio.GetLatest(1));
        Assert.False(studio.IsRecording);
        Assert.False(studio.HasRecording);
    }

    [Fact]
    public void SimulatedReplay_SamplesOffsetsClampsAndMarksSimulated()
    {
        var studio = new ControllerTestStudio(1000);
        studio.StartRecording(1, 5000);
        var neutral = ControllerVirtualState.Neutral;
        var pressedA = neutral with { ButtonsMask = (uint)XboxButton.A };
        var pressedB = neutral with { ButtonsMask = (uint)XboxButton.B };
        studio.Publish(Frame(1, 5000, neutral));
        studio.Publish(Frame(1, 5100, pressedA));
        studio.Publish(Frame(1, 5250, pressedB));
        var recording = studio.StopRecording()!;

        var player = new SimulatedReplayPlayer(recording);
        Assert.Equal(250, player.DurationMs);
        player.Start();
        Assert.True(player.IsPlaying);
        player.Advance(50);
        Assert.Equal(50, player.PositionMs);
        var first = player.Sample()!;
        Assert.True(first.IsSimulated);
        Assert.Equal(5050, first.TimestampTicks);
        Assert.Equal(0u, first.Virtual.ButtonsMask);

        player.Advance(100);
        Assert.Equal(150, player.PositionMs);
        Assert.Equal((uint)XboxButton.A, player.Sample()!.Virtual.ButtonsMask);

        player.Advance(1000);
        Assert.False(player.IsPlaying);
        Assert.True(player.IsComplete);
        Assert.Equal(250, player.PositionMs);
        Assert.Equal((uint)XboxButton.B, player.Sample()!.Virtual.ButtonsMask);

        var clampedLow = player.SampleAt(-100)!;
        Assert.Equal(5000, clampedLow.TimestampTicks);
        Assert.True(clampedLow.IsSimulated);
        var clampedHigh = player.SampleAt(99_999)!;
        Assert.Equal(5250, clampedHigh.TimestampTicks);
        Assert.Equal((uint)XboxButton.B, clampedHigh.Virtual.ButtonsMask);
        Assert.False(recording.Events[0].Frame.IsSimulated);
    }

    [Fact]
    public void Validation_RejectsEmptyRecordingAndOutOfRangeSlots()
    {
        var studio = new ControllerTestStudio();
        var empty = new ControllerTestRecording(
            1,
            0,
            0,
            1000,
            false,
            Array.Empty<ControllerTestEvent>());
        var player = new SimulatedReplayPlayer(empty);
        player.Start();
        Assert.False(player.IsPlaying);
        Assert.Null(player.Sample());
        Assert.Throws<ArgumentOutOfRangeException>(() => studio.Publish(Frame(5)));
        Assert.Throws<ArgumentOutOfRangeException>(() => studio.StartRecording(0));
        Assert.Throws<ArgumentOutOfRangeException>(() => new ControllerTestStudio(0));
    }

    [Fact]
    public void StateReader_ReadPhysical_OnlyIncludesActiveReadings()
    {
        var snapshot = KeyboardSnapshot(InputKey.A);
        var axisId = new PhysicalInputId("pad", InputKind.Axis, 1, "Pad.LeftStickX");
        var zeroTriggerId = new PhysicalInputId("pad", InputKind.Trigger, 2, "Pad.LeftTrigger");
        var moved = new PhysicalInputId("pad", InputKind.Axis, 3, "Pad.RightStickY");
        snapshot = new InputSnapshot(
            snapshot.KeyboardState,
            new Dictionary<PhysicalInputId, InputValue>
            {
                [axisId] = new(axisId, false, 0, 1000),
                [zeroTriggerId] = new(zeroTriggerId, false, 0, 1000),
                [moved] = new(moved, false, 0.5, 1000),
            },
            1000);

        var physical = ControllerTestStateReader.ReadPhysical(snapshot);
        Assert.Equal("pad", physical.PhysicalGamepadId);
        Assert.Equal(new[] { "Key.A", "Pad.RightStickY" }, physical.Inputs.Select(input => input.SemanticId));
        Assert.True(physical.HasPressedInput);
        Assert.False(ControllerTestStateReader.ReadPhysical(
            new InputSnapshot(
                new Dictionary<PhysicalInputId, InputValue>(),
                new Dictionary<PhysicalInputId, InputValue>(),
                0)).HasPressedInput);
    }

    [Fact]
    public void MappingAttribution_MapsActivatedMappingsToVirtualControls()
    {
        var profile = new MappingProfile("p", "P", AnsiKeyboardLayout.LayoutId, XboxControllerLayout.LayoutId);
        profile.AddOrUpdate(KeyButton("a-south", InputKey.A, "Pad.FaceSouth", XboxButton.A));
        profile.AddOrUpdate(KeyButton("b-east", InputKey.B, "Pad.FaceEast", XboxButton.B));
        var executor = new MappingExecutor(profile);
        var output = new ControllerOutputService(new FakeVirtualGamepad(0));
        var snapshot = KeyboardSnapshot(InputKey.A);
        var result = executor.Apply(snapshot, output);

        var attributions = new List<ControllerInputAttribution>();
        ControllerTestAttributionBuilder.AddMappingAttributions(
            attributions,
            result,
            profile.Mappings,
            "Device layer",
            "Layer profile",
            "kbd:abc");

        var attribution = Assert.Single(attributions);
        Assert.Equal("Pad.FaceSouth", attribution.VirtualControlId);
        Assert.Equal("A", attribution.VirtualControlLabel);
        Assert.Equal("Device layer", attribution.Source);
        Assert.Equal("Layer profile", attribution.SourceId);
        Assert.Equal("kbd:abc", attribution.DeviceKey);
        Assert.Equal("Key.A @ keyboard", attribution.PhysicalInputId);
        Assert.Equal("A", attribution.PhysicalInputLabel);
    }

    [Fact]
    public void PresetAttribution_MatchesButtonsChordsTogglesAndAxes()
    {
        var preset = new Preset
        {
            Name = "Legacy",
        };
        preset.Buttons.Add(new PresetButton((uint)XboxButton.A, InputKey.S));
        preset.Chords.Add(new PresetChord((uint)XboxButton.B, InputKey.LeftControl, InputKey.Q));
        preset.Toggles.Add(new PresetToggle((uint)XboxButton.Start, InputKey.Tab));
        preset.Axes.Add(new PresetAxis((uint)XboxAxis.X, (short)XboxAxisPosition.Min, InputKey.Left));

        var snapshot = KeyboardSnapshot(
            InputKey.S,
            InputKey.LeftControl,
            InputKey.Q,
            InputKey.Tab,
            InputKey.Left);
        var state = new ControllerVirtualState(
            (uint)(XboxButton.A | XboxButton.B | XboxButton.Start),
            0,
            0,
            0,
            short.MinValue,
            0,
            0,
            0);

        var attributions = PresetInputAttributionResolver.Resolve(preset, snapshot, state);
        Assert.Contains(attributions, item =>
            item.VirtualControlId == "Pad.FaceSouth"
            && item.PhysicalInputId == "Key.S"
            && item.Source == "Preset"
            && item.SourceId == "Legacy");
        Assert.Contains(attributions, item =>
            item.VirtualControlId == "Pad.FaceEast"
            && item.PhysicalInputId == "Key.LeftControl+Key.Q"
            && item.PhysicalInputLabel == "LeftControl + Q");
        Assert.Contains(attributions, item =>
            item.VirtualControlId == "Pad.MenuStart"
            && item.PhysicalInputId == "Key.Tab");
        Assert.Contains(attributions, item =>
            item.VirtualControlId == "Pad.LeftStickX"
            && item.PhysicalInputId == "Key.Left");

        // Released virtual outputs produce no preset attribution.
        Assert.Empty(PresetInputAttributionResolver.Resolve(
            preset,
            snapshot,
            ControllerVirtualState.Neutral));
    }

    [Fact]
    public void Comparison_BuildsRowsWithAttributionAndUnattributedMarker()
    {
        var state = new ControllerVirtualState(
            (uint)XboxButton.A,
            0,
            128,
            0,
            16384,
            0,
            0,
            0);
        var attribution = new[]
        {
            new ControllerInputAttribution(
                "Pad.FaceSouth",
                "A",
                "Visual mapping",
                "Default",
                "keyboard",
                "Key.S @ keyboard",
                "S"),
            new ControllerInputAttribution(
                "Pad.FaceSouth",
                "A",
                "Preset",
                "Legacy",
                "",
                "Key.A",
                "A"),
        };
        var comparison = ControllerTestComparison.Build(Frame(1, 0, state, attribution));
        Assert.Equal(3, comparison.Count);

        var a = comparison.Single(row => row.VirtualControlId == "Pad.FaceSouth");
        Assert.True(a.HasPhysicalAttribution);
        Assert.Contains("S [Visual mapping: Default]", a.PhysicalInputs);
        Assert.Contains("A [Preset: Legacy]", a.PhysicalInputs);

        var lt = comparison.Single(row => row.VirtualControlId == "Pad.LeftTrigger");
        Assert.False(lt.HasPhysicalAttribution);
        Assert.Contains("unattributed", lt.PhysicalInputs);
        Assert.Contains("128/255", lt.VirtualValue);
        Assert.Contains("50%", lt.VirtualValue);

        var stick = comparison.Single(row => row.VirtualControlId == "Pad.LeftStickX");
        Assert.Contains("16384", stick.VirtualValue);
        Assert.Contains("0.50", stick.VirtualValue);
    }

    [Fact]
    public void Report_ExportsJsonAndMarkdownFilesWithoutBom()
    {
        var state = new ControllerVirtualState((uint)XboxButton.A, 0, 0, 0, 0, 0, 0, 0);
        var attribution = new[]
        {
            new ControllerInputAttribution(
                "Pad.FaceSouth",
                "A",
                "Visual mapping",
                "Default",
                "keyboard",
                "Key.A @ keyboard",
                "A"),
        };
        var frame = Frame(1, 100, state, attribution) with
        {
            Physical = new ControllerPhysicalState(
                "keyboard",
                new[]
                {
                    new PhysicalInputReading("kbd", "keyboard", "Key.A", true, 0, false),
                }),
        };
        var report = ControllerTestReportExporter.BuildSlotReport(frame, 12.5);
        Assert.Equal("Pad.FaceSouth", Assert.Single(report.Comparison).VirtualControlId);

        var events = Enumerable.Range(0, ControllerTestReportExporter.MaxReportEvents + 50)
            .Select(index => new ControllerTestEvent(index, frame))
            .ToList();
        var recording = new ControllerTestRecording(1, 100, 1050, 1000, false, events);
        var generatedAt = new DateTimeOffset(2026, 1, 2, 3, 4, 5, TimeSpan.Zero);

        var json = ControllerTestReportExporter.BuildJson(new[] { report }, recording, generatedAt);
        using var document = JsonDocument.Parse(json);
        var root = document.RootElement;
        Assert.Equal(JsonValueKind.Object, root.ValueKind);
        var slot = root.GetProperty("slots")[0];
        Assert.Equal(1u, slot.GetProperty("slotNumber").GetUInt32());
        Assert.Equal(12.5, slot.GetProperty("updateRateHz").GetDouble());
        Assert.Contains("Pad.FaceSouth", json);
        var recordingElement = root.GetProperty("recording");
        Assert.Equal(ControllerTestReportExporter.MaxReportEvents, recordingElement.GetProperty("exportedEventCount").GetInt32());
        Assert.True(recordingElement.GetProperty("isTruncated").GetBoolean());

        var markdown = ControllerTestReportExporter.BuildMarkdown(new[] { report }, recording, generatedAt);
        Assert.Contains("# Controller Test Report", markdown);
        Assert.Contains("## Slot 1: Controller", markdown);
        Assert.Contains("| A | A [Visual mapping: Default] | Pressed | yes |", markdown);
        Assert.Contains("simulated test environment only", markdown);
        Assert.Contains($"- Events: {events.Count}", markdown);

        var directory = Path.Combine(Path.GetTempPath(), "Bread.CoreTests", Guid.NewGuid().ToString("N"));
        try
        {
            var jsonPath = Path.Combine(directory, "nested", "report.json");
            var markdownPath = Path.Combine(directory, "report.md");
            ControllerTestReportExporter.ExportJson(jsonPath, new[] { report }, recording, generatedAt);
            ControllerTestReportExporter.ExportMarkdown(markdownPath, new[] { report }, recording, generatedAt);
            var jsonBytes = File.ReadAllBytes(jsonPath);
            var markdownBytes = File.ReadAllBytes(markdownPath);
            Assert.NotEqual(0xEF, jsonBytes[0]);
            Assert.Equal((byte)'{', jsonBytes[0]);
            Assert.Equal((byte)'#', markdownBytes[0]);
            Assert.Contains("Controller Test Report", Encoding.UTF8.GetString(markdownBytes));
        }
        finally
        {
            if (Directory.Exists(directory))
            {
                Directory.Delete(directory, recursive: true);
            }
        }
    }
}
