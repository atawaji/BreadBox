namespace Bread.Application.Tests;

using Bread.Core.Domain;
using Bread.Core.Input;

public class BreadHostMappingTests
{
    private static PhysicalInputId KeyId(InputKey key) =>
        new("keyboard", InputKind.Key, (int)key, $"Key.{key}");

    private static GamepadInputReading PadReading(string semanticId, bool pressed = true) =>
        new(new PhysicalInputId("controller", InputKind.Button, Math.Abs(semanticId.GetHashCode()) + 1, semanticId), pressed, 0);

    [Fact]
    public void Host_ComposesInputStateFromKeyboardAndGamepadAndLifetimeFollowsHost()
    {
        using var fixture = new HostFixture();
        var keyboard = TestDevices.CreateKeyboard(1);
        fixture.Monitor.KeyboardsList.Add(keyboard);
        var gamepadSource = new FakeGamepadInputSource();
        var keyboardOutput = new FakeKeyboardOutput();
        var host = fixture.CreateHost(gamepadSource: gamepadSource, keyboardOutput: keyboardOutput);
        var snapshots = new List<InputSnapshot>();
        host.InputStateStore.StateChanged += (_, snapshot) => snapshots.Add(snapshot);

        try
        {
            Assert.False(gamepadSource.IsRunning);
            host.Start();

            Assert.True(host.IsInputRunning);
            Assert.True(gamepadSource.IsRunning);
            Assert.Equal(1, gamepadSource.StartCount);
            Assert.Equal("controller", gamepadSource.ActiveDeviceId);

            fixture.Monitor.RaiseInput(keyboard, InputKey.K, isDown: true);
            Assert.True(host.InputStateStore.IsKeyboardPressed("Key.K"));
            Assert.Contains(snapshots, snapshot =>
                snapshot.TryGetKeyboardValue("Key.K", out var value) && value.IsPressed);

            fixture.Monitor.RaiseInput(keyboard, InputKey.K, isDown: false);
            Assert.False(host.InputStateStore.IsKeyboardPressed("Key.K"));

            gamepadSource.RaiseSnapshot(new GamepadInputSnapshot(
                0,
                "controller",
                isConnected: true,
                new[] { PadReading("Pad.FaceSouth") }));
            Assert.True(host.InputStateStore.IsGamepadPressed("Pad.FaceSouth"));
            Assert.Contains(snapshots, snapshot => snapshot.IsGamepadPressed("Pad.FaceSouth"));

            gamepadSource.RaiseSnapshot(GamepadInputSnapshot.Disconnected(0, "controller"));
            Assert.False(host.InputStateStore.IsGamepadPressed("Pad.FaceSouth"));
            Assert.DoesNotContain(snapshots[^1].GamepadState, pair => pair.Value.IsPressed);

            host.Stop();
            Assert.False(gamepadSource.IsRunning);
            Assert.Equal(1, gamepadSource.StopCount);
        }
        finally
        {
            host.Dispose();
        }

        Assert.True(gamepadSource.Disposed);
        Assert.Equal(1, gamepadSource.DisposeCount);
        Assert.True(keyboardOutput.Disposed);
    }

    [Fact]
    public void Host_AppliesActiveMappingProfileDuringEmulation()
    {
        using var fixture = new HostFixture();
        AddDefaultDevices(fixture);
        var gamepadSource = new FakeGamepadInputSource();
        var keyboardOutput = new FakeKeyboardOutput();
        var host = fixture.CreateHost(gamepadSource: gamepadSource, keyboardOutput: keyboardOutput);
        try
        {
            var profile = host.ActiveMappingProfile;
            Assert.Equal("default", profile.ProfileId);
            Assert.Empty(profile.Mappings);
            profile.AddOrUpdate(new InputMapping(
                "k-to-a",
                KeyId(InputKey.K),
                new TargetAction(TargetActionType.VirtualGamepadButton, 111u, "A")
                {
                    SemanticId = "Pad.FaceSouth",
                },
                MappingDirection.KeyboardToGamepad));
            profile.AddOrUpdate(new InputMapping(
                "b-to-g",
                new PhysicalInputId("controller", InputKind.Button, 222, "Pad.FaceEast"),
                new TargetAction(TargetActionType.KeyboardKey, (uint)InputKey.G, "G"),
                MappingDirection.GamepadToKeyboard));

            // Hold the mapped key before starting emulation: the mapping must apply
            // immediately on start instead of waiting for the next input change.
            host.InputStateStore.UpdateKeyboard(KeyId(InputKey.K), true);
            host.StartEmulation();
            var slot = Assert.Single(host.EmulationManager.Slots);
            var gamepad = Assert.IsType<FakeVirtualGamepad>(slot.Gamepad);
            Assert.True(gamepad.GetButtonState((uint)XboxButton.A));

            host.InputStateStore.UpdateKeyboard(KeyId(InputKey.K), false);
            Assert.False(gamepad.GetButtonState((uint)XboxButton.A));

            host.InputStateStore.UpdateKeyboard(KeyId(InputKey.K), true);
            Assert.True(gamepad.GetButtonState((uint)XboxButton.A));

            gamepadSource.RaiseSnapshot(new GamepadInputSnapshot(
                0,
                "controller",
                isConnected: true,
                new[] { PadReading("Pad.FaceEast") }));
            Assert.True(keyboardOutput.IsPressed(InputKey.G));

            // Stopping emulation releases outputs produced by the mapping engine.
            host.StopEmulation();
            Assert.False(keyboardOutput.IsPressed(InputKey.G));

            // A gamepad snapshot after emulation stops does not drive outputs.
            gamepadSource.RaiseSnapshot(new GamepadInputSnapshot(
                0,
                "controller",
                isConnected: true,
                new[] { PadReading("Pad.FaceEast") }));
            Assert.False(keyboardOutput.IsPressed(InputKey.G));
        }
        finally
        {
            host.Dispose();
        }
    }

    [Fact]
    public void Host_PersistsAndReloadsMappingProfiles()
    {
        using var fixture = new HostFixture();
        var profile = new MappingProfile(
            "visual-profile",
            "Visual Profile",
            IsoKeyboardLayout.LayoutId,
            DualSenseControllerLayout.LayoutId);
        profile.AddOrUpdate(new InputMapping(
            "s-to-cross",
            new PhysicalInputId("keyboard", InputKind.Key, 0x1F, "Key.S"),
            new TargetAction(TargetActionType.VirtualGamepadButton, 777u, "×")
            {
                SemanticId = "Pad.FaceSouth",
            },
            MappingDirection.KeyboardToGamepad));

        var host = fixture.CreateHost();
        try
        {
            host.SaveMappingProfile(profile);
            Assert.True(File.Exists(fixture.Options.MappingProfilesFilePath));
            Assert.Contains(host.MappingProfiles, candidate => candidate.ProfileId == "visual-profile");
        }
        finally
        {
            host.Dispose();
        }

        using var reloaded = fixture.CreateHost();
        var loaded = Assert.Single(reloaded.MappingProfiles, candidate => candidate.ProfileId == "visual-profile");
        Assert.Equal("Visual Profile", loaded.Name);
        Assert.Equal(IsoKeyboardLayout.LayoutId, loaded.KeyboardLayoutId);
        Assert.Equal(DualSenseControllerLayout.LayoutId, loaded.ControllerVisualLayoutId);
        var mapping = Assert.Single(loaded.Mappings);
        Assert.Equal("Key.S", mapping.SourceInputId.SemanticId);
        Assert.Equal("Pad.FaceSouth", mapping.TargetAction.SemanticId);
        Assert.Equal("×", mapping.TargetAction.Label);

        var invalid = new MappingProfile("invalid", "Invalid", AnsiKeyboardLayout.LayoutId, XboxControllerLayout.LayoutId);
        invalid.AddOrUpdate(new InputMapping(
            "zero-target",
            KeyId(InputKey.S),
            new TargetAction(TargetActionType.VirtualGamepadButton, 0u, "A"),
            MappingDirection.KeyboardToGamepad));
        Assert.Throws<InvalidOperationException>(() => reloaded.SaveMappingProfile(invalid));
        Assert.DoesNotContain(reloaded.MappingProfiles, candidate => candidate.ProfileId == "invalid");
    }

    [Fact]
    public void Host_CorruptMappingProfilesFile_FallsBackToDefaultProfile()
    {
        using var fixture = new HostFixture();
        File.WriteAllText(fixture.Options.MappingProfilesFilePath, "{ not valid json");

        using var host = fixture.CreateHost();

        var active = host.ActiveMappingProfile;
        Assert.Equal("default", active.ProfileId);
        Assert.Equal("Default Profile", active.Name);
        Assert.Empty(active.Mappings);
        Assert.Contains(host.MappingProfiles, profile => profile.ProfileId == "default");
    }

    private static void AddDefaultDevices(HostFixture fixture)
    {
        fixture.Monitor.KeyboardsList.Add(TestDevices.CreateKeyboard(1));
        fixture.Monitor.MiceList.Add(TestDevices.CreateMouse(11));
    }
}
