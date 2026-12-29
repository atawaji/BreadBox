namespace Bread.Application.Tests;

using System.Diagnostics;
using Bread.Core.Domain;
using Bread.Core.Emulation;
using Bread.Core.Input;
using Bread.Core.Preset;
using Bread.Core.Testing;
using Bread.Core.Translation;

public class BreadHostControllerTestingTests
{
    private static PhysicalInputId KeyId(InputKey key, string deviceId = "keyboard") =>
        new(deviceId, InputKind.Key, (int)key, $"Key.{key}");

    private static InputMapping KeyButton(string id, InputKey key, string semanticId, XboxButton button) =>
        new(
            id,
            KeyId(key),
            new TargetAction(TargetActionType.VirtualGamepadButton, (uint)button, button.ToString())
            {
                SemanticId = semanticId,
            },
            MappingDirection.KeyboardToGamepad);

    private static MappingProfile ProfileWith(string id, params InputMapping[] mappings)
    {
        var profile = new MappingProfile(
            id,
            id,
            AnsiKeyboardLayout.LayoutId,
            XboxControllerLayout.LayoutId);
        foreach (var mapping in mappings)
        {
            profile.AddOrUpdate(mapping);
        }

        return profile;
    }

    private static BreadHostOptions HostOptions(HostFixture fixture, int initialSlotCount) => new()
    {
        PresetsFilePath = fixture.Options.PresetsFilePath,
        GameProfilesFilePath = fixture.Options.GameProfilesFilePath,
        MappingProfilesFilePath = fixture.Options.MappingProfilesFilePath,
        TrajectoriesFilePath = fixture.Options.TrajectoriesFilePath,
        MacrosFilePath = fixture.Options.MacrosFilePath,
        GameProfilePollInterval = fixture.Options.GameProfilePollInterval,
        InitialSlotCount = initialSlotCount,
        SplitterOptions = ProcessingModePresets.For(ProcessingMode.Synchronous),
        EmulationManagerOptions = new EmulationManagerOptions
        {
            SuggestInputDevicesForNewSlots = true,
            MinimumStartStopInterval = TimeSpan.Zero,
        },
    };

    private static BreadHostOptions TwoSlotOptions(HostFixture fixture) => HostOptions(fixture, 2);

    private static Preset EmptyPreset() => new() { Name = "Empty" };

    [Fact]
    public void Host_PublishesIdleAndLiveMappingFrames_WithIdentityRateAndAttribution()
    {
        using var fixture = new HostFixture();
        var keyboard = TestDevices.CreateKeyboard(1);
        fixture.Monitor.KeyboardsList.Add(keyboard);
        using var host = fixture.CreateHost(HostOptions(fixture, 1));
        try
        {
            host.SelectPresetForSlot(1, EmptyPreset());
            var idle = host.ControllerTesting.GetLatest(1);
            Assert.NotNull(idle);
            Assert.False(idle!.IsEmulationStarted);
            Assert.False(idle.IsVirtualControllerConnected);
            Assert.Equal(ControllerVirtualState.Neutral, idle.Virtual);
            Assert.Equal(XboxControllerLayout.LayoutId, idle.ControllerLayoutId);
            Assert.Empty(idle.Physical.Inputs);
            Assert.Empty(idle.Attribution);

            host.SaveMappingProfile(ProfileWith(
                "live",
                KeyButton("a-south", InputKey.A, "Pad.FaceSouth", XboxButton.A)));
            host.AssignMappingProfileToSlot(1, "live");
            Assert.True(host.AssignDeviceToSlot(1, keyboard).Success);
            Assert.True(host.SetSelectedSlot(1));
            host.StartEmulation();

            var started = host.ControllerTesting.GetLatest(1);
            Assert.NotNull(started);
            Assert.True(started!.IsEmulationStarted);
            Assert.True(started.IsVirtualControllerConnected);
            Assert.Equal("live (live)", started.ControllerIdentity);
            Assert.False(string.IsNullOrWhiteSpace(started.ControllerName));

            fixture.Monitor.RaiseInput(keyboard, InputKey.A, true, fixture.Time.Timestamp);
            var pressed = host.ControllerTesting.GetLatest(1);
            Assert.NotNull(pressed);
            Assert.True(pressed!.IsButtonPressed(XboxButton.A));
            Assert.False(pressed.IsSimulated);
            var physical = Assert.Single(pressed.Physical.Inputs);
            Assert.Equal("Key.A", physical.SemanticId);
            Assert.True(physical.IsPressed);
            var attribution = Assert.Single(pressed.Attribution);
            Assert.Equal("Pad.FaceSouth", attribution.VirtualControlId);
            Assert.Equal("A", attribution.VirtualControlLabel);
            Assert.Equal("Visual mapping", attribution.Source);
            Assert.Equal("live", attribution.SourceId);
            Assert.Equal("Key.A @ " + DeviceAssignmentIdentity.GetDeviceKey(keyboard), attribution.PhysicalInputId);
            Assert.Equal("A", attribution.PhysicalInputLabel);
            Assert.Equal(DeviceAssignmentIdentity.GetDeviceKey(keyboard), attribution.DeviceKey);

            var comparison = ControllerTestComparison.Build(pressed);
            var row = Assert.Single(comparison);
            Assert.Equal("Pad.FaceSouth", row.VirtualControlId);
            Assert.True(row.HasPhysicalAttribution);
            Assert.Contains("A [Visual mapping: live]", row.PhysicalInputs);

            var snapshot = host.ControllerTesting.GetSnapshots(fixture.Time.Timestamp).Single();
            Assert.Equal(1u, snapshot.SlotNumber);
            Assert.True(snapshot.UpdateRateHz > 0);
            var staleNow = fixture.Time.Timestamp + (long)(Stopwatch.Frequency * 2.0);
            Assert.Equal(0, host.ControllerTesting.GetUpdateRateHz(1, staleNow));

            fixture.Monitor.RaiseInput(keyboard, InputKey.A, false, fixture.Time.Timestamp);
            var released = host.ControllerTesting.GetLatest(1);
            Assert.NotNull(released);
            Assert.Equal(ControllerVirtualState.Neutral, released!.Virtual);
            Assert.Empty(released.Physical.Inputs);
            Assert.Empty(released.Attribution);
        }
        finally
        {
            host.Dispose();
        }
    }

    [Fact]
    public void Host_PublishesDeviceLayerAttribution_ForBoundDeviceOnly()
    {
        using var fixture = new HostFixture();
        var keyboard1 = TestDevices.CreateKeyboard(1);
        var keyboard2 = TestDevices.CreateKeyboard(2);
        fixture.Monitor.KeyboardsList.Add(keyboard1);
        fixture.Monitor.KeyboardsList.Add(keyboard2);
        using var host = fixture.CreateHost(TwoSlotOptions(fixture));
        try
        {
            host.SelectPresetForSlot(1, EmptyPreset());
            host.SelectPresetForSlot(2, EmptyPreset());
            host.SaveMappingProfile(ProfileWith("base"));
            host.SaveMappingProfile(ProfileWith(
                "layer",
                KeyButton("c-west", InputKey.C, "Pad.FaceWest", XboxButton.X)));
            host.AssignMappingProfileToSlot(1, "base");
            Assert.True(host.AssignDeviceToSlot(1, keyboard1, layerProfileId: "layer").Success);
            Assert.True(host.AssignDeviceToSlot(2, keyboard2).Success);
            Assert.True(host.SetSelectedSlot(1));
            host.StartEmulation();
            var slot1 = host.EmulationManager.Slots.Single(slot => slot.SlotNumber == 1);
            var gamepad1 = Assert.IsType<FakeVirtualGamepad>(slot1.Gamepad);

            fixture.Monitor.RaiseInput(keyboard1, InputKey.C, true, fixture.Time.Timestamp);
            Assert.True(gamepad1.GetButtonState((uint)XboxButton.X));
            var frame = host.ControllerTesting.GetLatest(1)!;
            Assert.True(frame.IsButtonPressed(XboxButton.X));
            var attribution = Assert.Single(frame.Attribution);
            Assert.Equal("Pad.FaceWest", attribution.VirtualControlId);
            Assert.Equal("X", attribution.VirtualControlLabel);
            Assert.Equal("Device layer", attribution.Source);
            Assert.Equal("layer", attribution.SourceId);
            Assert.Equal(DeviceAssignmentIdentity.GetDeviceKey(keyboard1), attribution.DeviceKey);
            Assert.Equal("Key.C @ " + DeviceAssignmentIdentity.GetDeviceKey(keyboard1), attribution.PhysicalInputId);
            fixture.Monitor.RaiseInput(keyboard1, InputKey.C, false, fixture.Time.Timestamp);

            fixture.Monitor.RaiseInput(keyboard2, InputKey.C, true, fixture.Time.Timestamp);
            Assert.False(gamepad1.GetButtonState((uint)XboxButton.X));
            var other = host.ControllerTesting.GetLatest(1)!;
            Assert.Equal(ControllerVirtualState.Neutral, other.Virtual);
            Assert.Empty(other.Attribution);
            Assert.False(host.ControllerTesting.GetLatest(2)!.IsButtonPressed(XboxButton.X));
            fixture.Monitor.RaiseInput(keyboard2, InputKey.C, false, fixture.Time.Timestamp);
        }
        finally
        {
            host.Dispose();
        }
    }

    [Fact]
    public void Host_PublishesPresetAttribution_ForLegacyPresetTranslation()
    {
        using var fixture = new HostFixture();
        var keyboard = TestDevices.CreateKeyboard(1);
        fixture.Monitor.KeyboardsList.Add(keyboard);
        using var host = fixture.CreateHost(HostOptions(fixture, 1));
        try
        {
            var preset = new Preset { Name = "Legacy A" };
            preset.Buttons.Add(new PresetButton((uint)XboxButton.A, InputKey.S));
            host.SelectPresetForSlot(1, preset);
            Assert.True(host.AssignDeviceToSlot(1, keyboard).Success);
            Assert.True(host.SetSelectedSlot(1));
            host.StartEmulation();
            Assert.Equal("Legacy A", host.SelectedPreset?.Name);

            fixture.Monitor.RaiseInput(keyboard, InputKey.S, true, fixture.Time.Timestamp);
            var frame = host.ControllerTesting.GetLatest(1)!;
            Assert.True(frame.IsButtonPressed(XboxButton.A));
            Assert.Contains(frame.Physical.Inputs, input => input.SemanticId == "Key.S" && input.IsPressed);
            var attribution = Assert.Single(frame.Attribution);
            Assert.Equal("Pad.FaceSouth", attribution.VirtualControlId);
            Assert.Equal("A", attribution.VirtualControlLabel);
            Assert.Equal("Preset", attribution.Source);
            Assert.Equal("Legacy A", attribution.SourceId);
            Assert.Equal("Key.S", attribution.PhysicalInputId);
            Assert.Equal("S", attribution.PhysicalInputLabel);

            fixture.Monitor.RaiseInput(keyboard, InputKey.S, false, fixture.Time.Timestamp);
            var released = host.ControllerTesting.GetLatest(1)!;
            Assert.False(released.IsButtonPressed(XboxButton.A));
            Assert.Empty(released.Attribution);
        }
        finally
        {
            host.Dispose();
        }
    }

    [Fact]
    public void Host_RecordingReplayAndReport_AreDrivenFromPublishedFrames()
    {
        using var fixture = new HostFixture();
        var keyboard = TestDevices.CreateKeyboard(1);
        fixture.Monitor.KeyboardsList.Add(keyboard);
        using var host = fixture.CreateHost(HostOptions(fixture, 1));
        try
        {
            host.SelectPresetForSlot(1, EmptyPreset());
            host.SaveMappingProfile(ProfileWith(
                "live",
                KeyButton("a-south", InputKey.A, "Pad.FaceSouth", XboxButton.A)));
            host.AssignMappingProfileToSlot(1, "live");
            Assert.True(host.AssignDeviceToSlot(1, keyboard).Success);
            Assert.True(host.SetSelectedSlot(1));
            host.StartEmulation();
            var slot1 = host.EmulationManager.Slots.Single(slot => slot.SlotNumber == 1);
            var gamepad = Assert.IsType<FakeVirtualGamepad>(slot1.Gamepad);

            Assert.True(host.ControllerTesting.StartRecording(1, fixture.Time.Timestamp));
            fixture.Monitor.RaiseInput(keyboard, InputKey.A, true, fixture.Time.Timestamp);
            fixture.Time.Advance(TimeSpan.FromMilliseconds(50));
            fixture.Monitor.RaiseInput(keyboard, InputKey.A, false, fixture.Time.Timestamp);
            var recording = host.ControllerTesting.StopRecording();
            Assert.NotNull(recording);
            Assert.False(host.ControllerTesting.IsRecording);
            Assert.True(recording!.DurationMs >= 50);
            Assert.True(recording.Events.Count >= 2);
            Assert.Contains(recording.Events, item => item.Frame.Virtual.IsButtonPressed(XboxButton.A));
            Assert.All(recording.Events, item => Assert.False(item.Frame.IsSimulated));

            var player = new SimulatedReplayPlayer(recording);
            player.Start();
            var first = player.SampleAt(0)!;
            var last = player.SampleAt(recording.DurationMs)!;
            Assert.True(first.IsSimulated);
            Assert.True(last.IsSimulated);
            Assert.False(gamepad.GetButtonState((uint)XboxButton.A));
            Assert.False(host.ControllerTesting.GetLatest(1)!.IsButtonPressed(XboxButton.A));

            var snapshot = host.ControllerTesting.GetSnapshots(fixture.Time.Timestamp).Single();
            var report = ControllerTestReportExporter.BuildSlotReport(snapshot.Frame!, snapshot.UpdateRateHz);
            var generatedAt = new DateTimeOffset(2026, 1, 1, 0, 0, 0, TimeSpan.Zero);
            var path = fixture.Temp.File("controller-report.json");
            ControllerTestReportExporter.ExportJson(path, new[] { report }, recording, generatedAt);
            var json = File.ReadAllText(path);
            Assert.Contains("\"controllerIdentity\": \"live (live)\"", json);
            Assert.Contains("\"slotNumber\": 1", json);
            Assert.Contains("\"events\"", json);

            var markdownPath = fixture.Temp.File("controller-report.md");
            ControllerTestReportExporter.ExportMarkdown(markdownPath, new[] { report }, recording, generatedAt);
            var markdown = File.ReadAllText(markdownPath);
            Assert.Contains("# Controller Test Report", markdown);
            Assert.Contains("## Recording", markdown);
            Assert.Contains("simulated test environment only", markdown);
        }
        finally
        {
            host.Dispose();
        }
    }

    [Fact]
    public void Host_StopPublishesNeutralFrames_AndRemovedOrResetSlotsArePruned()
    {
        using var fixture = new HostFixture();
        var keyboard1 = TestDevices.CreateKeyboard(1);
        var keyboard2 = TestDevices.CreateKeyboard(2);
        fixture.Monitor.KeyboardsList.Add(keyboard1);
        fixture.Monitor.KeyboardsList.Add(keyboard2);
        using var host = fixture.CreateHost(TwoSlotOptions(fixture));
        try
        {
            host.SaveMappingProfile(ProfileWith(
                "live",
                KeyButton("a-south", InputKey.A, "Pad.FaceSouth", XboxButton.A)));
            host.AssignMappingProfileToSlot(1, "live");
            Assert.True(host.AssignDeviceToSlot(1, keyboard1).Success);
            Assert.True(host.AssignDeviceToSlot(2, keyboard2).Success);
            Assert.True(host.SetSelectedSlot(1));
            host.StartEmulation();
            Assert.NotNull(host.ControllerTesting.GetLatest(2));

            fixture.Monitor.RaiseInput(keyboard1, InputKey.A, true, fixture.Time.Timestamp);
            Assert.True(host.ControllerTesting.GetLatest(1)!.IsButtonPressed(XboxButton.A));
            fixture.Monitor.RaiseInput(keyboard1, InputKey.A, false, fixture.Time.Timestamp);
            host.StopEmulation();

            var stopped = host.ControllerTesting.GetLatest(1)!;
            Assert.False(stopped.IsEmulationStarted);
            Assert.False(stopped.IsVirtualControllerConnected);
            Assert.Equal(ControllerVirtualState.Neutral, stopped.Virtual);
            Assert.Empty(stopped.Attribution);
            Assert.Equal(ControllerVirtualState.Neutral, host.ControllerTesting.GetLatest(2)!.Virtual);
            Assert.False(host.ControllerTesting.GetLatest(2)!.IsEmulationStarted);

            Assert.True(host.SetSelectedSlot(2));
            Assert.True(host.RemoveSlot());
            Assert.Null(host.ControllerTesting.GetLatest(2));
            Assert.NotNull(host.ControllerTesting.GetLatest(1));

            Assert.True(host.ResetSlot(1));
            var reset = host.ControllerTesting.GetLatest(1);
            Assert.NotNull(reset);
            Assert.Equal(1u, reset!.SlotNumber);
            Assert.Equal(ControllerVirtualState.Neutral, reset.Virtual);
            Assert.Empty(reset.Attribution);
            Assert.False(reset.IsEmulationStarted);
        }
        finally
        {
            host.Dispose();
        }
    }
}

internal static class ControllerTestFrameAssertions
{
    public static bool IsButtonPressed(this ControllerTestFrame frame, XboxButton button) =>
        frame.Virtual.IsButtonPressed(button);
}
