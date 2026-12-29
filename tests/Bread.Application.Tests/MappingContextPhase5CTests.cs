namespace Bread.Application.Tests;

using Bread.Core.Domain;
using Bread.Core.Input;
using Bread.Core.Profiles;

public class MappingContextPhase5CTests
{
    private static PhysicalInputId KeyId(InputKey key) =>
        new("keyboard", InputKind.Key, (int)key, $"Key.{key}");

    private static TargetAction Button(string semantic, string label, uint id) =>
        new(TargetActionType.VirtualGamepadButton, id, label) { SemanticId = semantic };

    private static InputMapping KeyMapping(string id, InputKey key, string semantic, string label, uint controlId) =>
        new(id, KeyId(key), Button(semantic, label, controlId), MappingDirection.KeyboardToGamepad);

    private static void AddDefaultDevices(HostFixture fixture)
    {
        fixture.Monitor.KeyboardsList.Add(TestDevices.CreateKeyboard(1));
        fixture.Monitor.MiceList.Add(TestDevices.CreateMouse(11));
    }

    private static MappingProfile SetupProfile(HostFixture fixture, BreadHost host, Action<MappingProfile> configure)
    {
        var profile = host.ActiveMappingProfile;
        configure(profile);
        host.SaveMappingProfile(profile);
        Assert.Same(profile, host.ActiveMappingProfile);
        return profile;
    }

    [Fact]
    public void Host_ModifierContextOverridesBaseMappingLiveAndRestoresOnRelease()
    {
        using var fixture = new HostFixture();
        AddDefaultDevices(fixture);
        var gamepadSource = new FakeGamepadInputSource();
        var keyboardOutput = new FakeKeyboardOutput();
        var host = fixture.CreateHost(gamepadSource: gamepadSource, keyboardOutput: keyboardOutput);
        try
        {
            SetupProfile(fixture, host, profile =>
            {
                profile.AddOrUpdate(KeyMapping("base-k", InputKey.K, "Pad.FaceSouth", "A", (uint)XboxButton.A));
                profile.Contexts.Add(new MappingContext
                {
                    Id = "sprint",
                    Name = "Sprint layer",
                    Priority = 10,
                    Activation = MappingContextActivationKind.ModifiersHeld,
                    Modifiers = { InputKey.LeftShift },
                    Mappings = { KeyMapping("sprint-k", InputKey.K, "Pad.FaceWest", "X", (uint)XboxButton.X) },
                });
            });

            host.StartEmulation();
            var slot = Assert.Single(host.EmulationManager.Slots);
            var gamepad = Assert.IsType<FakeVirtualGamepad>(slot.Gamepad);

            host.InputStateStore.UpdateKeyboard(KeyId(InputKey.K), true);
            Assert.True(gamepad.GetButtonState((uint)XboxButton.A));
            Assert.False(gamepad.GetButtonState((uint)XboxButton.X));
            Assert.Equal(MappingContextResolution.BaseContextId, host.ActiveMappingContextId);

            host.InputStateStore.UpdateKeyboard(KeyId(InputKey.LeftShift), true);
            Assert.Equal("sprint", host.ActiveMappingContextId);
            var effective = Assert.Single(host.EffectiveMappings);
            Assert.Equal("sprint-k", effective.MappingId);
            Assert.False(gamepad.GetButtonState((uint)XboxButton.A));
            Assert.True(gamepad.GetButtonState((uint)XboxButton.X));

            host.InputStateStore.UpdateKeyboard(KeyId(InputKey.LeftShift), false);
            Assert.Equal(MappingContextResolution.BaseContextId, host.ActiveMappingContextId);
            Assert.Equal("base-k", Assert.Single(host.EffectiveMappings).MappingId);
            Assert.True(gamepad.GetButtonState((uint)XboxButton.A));
            Assert.False(gamepad.GetButtonState((uint)XboxButton.X));

            // Stopping emulation releases outputs and drops back to the base context.
            host.InputStateStore.UpdateKeyboard(KeyId(InputKey.LeftShift), true);
            Assert.Equal("sprint", host.ActiveMappingContextId);
            host.StopEmulation();
            Assert.Equal(MappingContextResolution.BaseContextId, host.ActiveMappingContextId);
            Assert.False(gamepad.GetButtonState((uint)XboxButton.X));
        }
        finally
        {
            host.Dispose();
        }
    }

    [Fact]
    public void Host_ToggleContextActivatesOnChordAndCancelOrFocusLossRestoresBase()
    {
        using var fixture = new HostFixture();
        AddDefaultDevices(fixture);
        var gamepadSource = new FakeGamepadInputSource();
        var keyboardOutput = new FakeKeyboardOutput();
        var host = fixture.CreateHost(gamepadSource: gamepadSource, keyboardOutput: keyboardOutput);
        try
        {
            SetupProfile(fixture, host, profile =>
            {
                profile.AddOrUpdate(KeyMapping("base-k", InputKey.K, "Pad.FaceSouth", "A", (uint)XboxButton.A));
                profile.Contexts.Add(new MappingContext
                {
                    Id = "toggle",
                    Name = "Toggle layer",
                    Activation = MappingContextActivationKind.Toggle,
                    Modifiers = { InputKey.CapsLock },
                    Mappings = { KeyMapping("toggle-k", InputKey.K, "Pad.FaceEast", "B", (uint)XboxButton.B) },
                });
            });

            host.StartEmulation();
            var slot = Assert.Single(host.EmulationManager.Slots);
            var gamepad = Assert.IsType<FakeVirtualGamepad>(slot.Gamepad);

            host.InputStateStore.UpdateKeyboard(KeyId(InputKey.CapsLock), true);
            host.InputStateStore.UpdateKeyboard(KeyId(InputKey.CapsLock), false);
            Assert.Equal("toggle", host.ActiveMappingContextId);

            host.InputStateStore.UpdateKeyboard(KeyId(InputKey.K), true);
            Assert.False(gamepad.GetButtonState((uint)XboxButton.A));
            Assert.True(gamepad.GetButtonState((uint)XboxButton.B));

            host.CancelMappingContext();
            Assert.Equal(MappingContextResolution.BaseContextId, host.ActiveMappingContextId);
            Assert.True(gamepad.GetButtonState((uint)XboxButton.A));
            Assert.False(gamepad.GetButtonState((uint)XboxButton.B));

            // Toggle again, then lose focus: base restored immediately.
            host.InputStateStore.UpdateKeyboard(KeyId(InputKey.CapsLock), true);
            host.InputStateStore.UpdateKeyboard(KeyId(InputKey.CapsLock), false);
            Assert.Equal("toggle", host.ActiveMappingContextId);

            host.SetApplicationFocused(false);
            Assert.False(host.IsApplicationFocused);
            Assert.Equal(MappingContextResolution.BaseContextId, host.ActiveMappingContextId);
            Assert.True(gamepad.GetButtonState((uint)XboxButton.A));

            host.SetApplicationFocused(true);
            Assert.True(host.IsApplicationFocused);
            Assert.Equal(MappingContextResolution.BaseContextId, host.ActiveMappingContextId);
        }
        finally
        {
            host.Dispose();
        }
    }

    [Fact]
    public void Host_ApplicationStateContextActivatesWhenGameProfileBecomesActive()
    {
        using var fixture = new HostFixture();
        AddDefaultDevices(fixture);
        var gamepadSource = new FakeGamepadInputSource();
        var keyboardOutput = new FakeKeyboardOutput();
        var host = fixture.CreateHost(gamepadSource: gamepadSource, keyboardOutput: keyboardOutput);
        try
        {
            SetupProfile(fixture, host, profile =>
            {
                profile.AddOrUpdate(KeyMapping("base-k", InputKey.K, "Pad.FaceSouth", "A", (uint)XboxButton.A));
                profile.Contexts.Add(new MappingContext
                {
                    Id = "ingame",
                    Name = "In game",
                    Activation = MappingContextActivationKind.ApplicationState,
                    RequiredStates = MappingApplicationStates.EmulationRunning | MappingApplicationStates.GameProfileActive,
                    Mappings = { KeyMapping("ingame-k", InputKey.K, "Pad.FaceNorth", "Y", (uint)XboxButton.Y) },
                });
            });

            host.StartEmulation();
            var slot = Assert.Single(host.EmulationManager.Slots);
            var gamepad = Assert.IsType<FakeVirtualGamepad>(slot.Gamepad);
            host.InputStateStore.UpdateKeyboard(KeyId(InputKey.K), true);
            Assert.True(gamepad.GetButtonState((uint)XboxButton.A));
            Assert.Equal(MappingContextResolution.BaseContextId, host.ActiveMappingContextId);

            host.ApplyGameProfile(new GameProfile { Name = "Test Game" });
            Assert.Equal("ingame", host.ActiveMappingContextId);
            Assert.False(gamepad.GetButtonState((uint)XboxButton.A));
            Assert.True(gamepad.GetButtonState((uint)XboxButton.Y));

            host.ApplyGameProfile(null);
            Assert.Equal(MappingContextResolution.BaseContextId, host.ActiveMappingContextId);
            Assert.True(gamepad.GetButtonState((uint)XboxButton.A));
            Assert.False(gamepad.GetButtonState((uint)XboxButton.Y));
        }
        finally
        {
            host.Dispose();
        }
    }
}
