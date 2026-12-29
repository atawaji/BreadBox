namespace Bread.Application.Tests;

using System.Diagnostics;
using Bread.Core.Analog;
using Bread.Core.Domain;
using Bread.Core.Input;
using Bread.Core.Profiles;

public class BreadHostAnalogTests
{
    private static PhysicalInputId KeyId(InputKey key) =>
        new("keyboard", InputKind.Key, (int)key, $"Key.{key}");

    private static void AddDefaultDevices(HostFixture fixture)
    {
        fixture.Monitor.KeyboardsList.Add(TestDevices.CreateKeyboard(1));
        fixture.Monitor.MiceList.Add(TestDevices.CreateMouse(11));
    }

    private static MappingProfile AnalogProfile()
    {
        var profile = new MappingProfile(
            "analog-host",
            "Analog Host",
            AnsiKeyboardLayout.LayoutId,
            XboxControllerLayout.LayoutId);
        profile.AddOrUpdate(new InputMapping(
            "d-left-stick-x",
            KeyId(InputKey.D),
            new TargetAction(TargetActionType.VirtualGamepadAxis, 1, "Left Stick X")
            {
                SemanticId = "Pad.LeftStickX",
            },
            MappingDirection.KeyboardToGamepad));
        // Disable the default radial deadzone so the keyboard axis is directly observable.
        profile.AnalogCalibration = new AnalogCalibrationProfile
        {
            LeftStick = new AnalogStickCalibration { RadialDeadzone = 0 },
            RightStick = new AnalogStickCalibration { RadialDeadzone = 0 },
        };
        return profile;
    }

    [Fact]
    public void Host_MouseMovement_PublishesAnalogStickAndResetsOnStop()
    {
        using var fixture = new HostFixture();
        AddDefaultDevices(fixture);
        var host = fixture.CreateHost();
        try
        {
            host.StartEmulation();
            var slot = Assert.Single(host.EmulationManager.Slots);
            var gamepad = Assert.IsType<FakeVirtualGamepad>(slot.Gamepad);
            var mouse = fixture.Monitor.MiceList[0];
            var timestamp = Stopwatch.GetTimestamp();

            fixture.Monitor.RaiseMouseMovement(mouse, 12000, 0, timestamp);

            var rightX = gamepad.GetAxisState((uint)XboxAxis.Rx);
            Assert.True(rightX > 0, $"Expected right stick X to move, got {rightX}");
            Assert.Equal(0, gamepad.GetAxisState((uint)XboxAxis.X));
            Assert.True(host.AnalogRuntime.LastFrame.RightSample.OutputRawX > 0);
            Assert.Equal(AnalogSourceKind.Mouse, host.AnalogRuntime.LastFrame.Motion.RightStick.Owner);

            // Stopping emulation resets the analog pipeline and publishes neutral sticks.
            host.StopEmulation();
            Assert.Equal(0, gamepad.GetAxisState((uint)XboxAxis.Rx));
            Assert.Equal(0, gamepad.GetAxisState((uint)XboxAxis.Ry));
            Assert.Equal(0, host.AnalogRuntime.LastFrame.RightSample.OutputRawX);
            Assert.False(host.AnalogRuntime.LastFrame.Motion.RightStick.Active);
        }
        finally
        {
            host.Dispose();
        }
    }

    [Fact]
    public void Host_MouseMovement_IgnoresInputWhenEmulationStoppedOrDisposed()
    {
        using var fixture = new HostFixture();
        AddDefaultDevices(fixture);
        var host = fixture.CreateHost();
        var mouse = fixture.Monitor.MiceList[0];

        fixture.Monitor.RaiseMouseMovement(mouse, 5000, 0, Stopwatch.GetTimestamp());
        Assert.Equal(0, host.AnalogRuntime.LastFrame.RightSample.OutputRawX);

        host.StartEmulation();
        host.StopEmulation();
        fixture.Monitor.RaiseMouseMovement(mouse, 5000, 0, Stopwatch.GetTimestamp());
        Assert.Equal(0, host.AnalogRuntime.LastFrame.RightSample.OutputRawX);

        host.Dispose();
        fixture.Monitor.RaiseMouseMovement(mouse, 5000, 0, Stopwatch.GetTimestamp());
        Assert.Equal(0, host.AnalogRuntime.LastFrame.RightSample.OutputRawX);
    }

    [Fact]
    public void Host_MouseMovement_RejectsWrongDeviceAndTargetsConfiguredStick()
    {
        using var fixture = new HostFixture();
        AddDefaultDevices(fixture);
        var host = fixture.CreateHost();
        try
        {
            host.ActiveMappingProfile.MouseStick = new MouseStickOptions
            {
                TargetStick = AnalogStickId.Left,
                Deadzone = 0,
                CenterDecay = 0,
            };
            host.ActiveMappingProfile.AnalogCalibration = new AnalogCalibrationProfile
            {
                LeftStick = new AnalogStickCalibration { RadialDeadzone = 0 },
                RightStick = new AnalogStickCalibration { RadialDeadzone = 0 },
            };

            host.StartEmulation();
            var slot = Assert.Single(host.EmulationManager.Slots);
            var gamepad = Assert.IsType<FakeVirtualGamepad>(slot.Gamepad);
            var mouse = fixture.Monitor.MiceList[0];

            // A different mouse is filtered when the slot selects a specific device.
            slot.Mouse = mouse;
            var foreignMouse = TestDevices.CreateMouse(12);
            fixture.Monitor.RaiseMouseMovement(foreignMouse, 8000, 0, Stopwatch.GetTimestamp());
            Assert.Equal(0, gamepad.GetAxisState((uint)XboxAxis.X));

            fixture.Monitor.RaiseMouseMovement(mouse, 8000, 0, Stopwatch.GetTimestamp() + Stopwatch.Frequency);
            Assert.True(gamepad.GetAxisState((uint)XboxAxis.X) > 0);
            Assert.Equal(0, gamepad.GetAxisState((uint)XboxAxis.Rx));
        }
        finally
        {
            host.Dispose();
        }
    }

    [Fact]
    public void Host_MappedKeyboardAxis_FlowsThroughAnalogRuntimeInsteadOfDirectWrite()
    {
        using var fixture = new HostFixture();
        AddDefaultDevices(fixture);
        var host = fixture.CreateHost();
        try
        {
            var profile = host.ActiveMappingProfile;
            profile.AddOrUpdate(new InputMapping(
                "d-left-stick-x",
                KeyId(InputKey.D),
                new TargetAction(TargetActionType.VirtualGamepadAxis, 1, "Left Stick X")
                {
                    SemanticId = "Pad.LeftStickX",
                },
                MappingDirection.KeyboardToGamepad));
            profile.AnalogCalibration = new AnalogCalibrationProfile
            {
                LeftStick = new AnalogStickCalibration
                {
                    RadialDeadzone = 0,
                    X = new AnalogAxisCalibration { Invert = true },
                },
                RightStick = new AnalogStickCalibration { RadialDeadzone = 0 },
            };
            host.SaveMappingProfile(profile);

            host.StartEmulation();
            var slot = Assert.Single(host.EmulationManager.Slots);
            var gamepad = Assert.IsType<FakeVirtualGamepad>(slot.Gamepad);

            host.InputStateStore.UpdateKeyboard(KeyId(InputKey.D), true);
            Assert.Equal(short.MinValue, gamepad.GetAxisState((uint)XboxAxis.X));
            Assert.Equal(0, gamepad.GetAxisState((uint)XboxAxis.Y));
            Assert.Equal(AnalogSourceKind.Keyboard, host.AnalogRuntime.LastFrame.Motion.LeftStick.Owner);

            host.InputStateStore.UpdateKeyboard(KeyId(InputKey.D), false);
            Assert.Equal(0, gamepad.GetAxisState((uint)XboxAxis.X));
            Assert.False(host.AnalogRuntime.LastFrame.Motion.LeftStick.Active);
        }
        finally
        {
            host.Dispose();
        }
    }

    [Fact]
    public void Host_MappedKeyboardTrigger_UsesSoftwareTriggerCalibration()
    {
        using var fixture = new HostFixture();
        AddDefaultDevices(fixture);
        var host = fixture.CreateHost();
        try
        {
            var profile = host.ActiveMappingProfile;
            profile.AddOrUpdate(new InputMapping(
                "k-right-trigger",
                KeyId(InputKey.K),
                new TargetAction(TargetActionType.VirtualGamepadTrigger, (uint)XboxTrigger.Right, "RT")
                {
                    SemanticId = "Pad.RightTrigger",
                },
                MappingDirection.KeyboardToGamepad));
            profile.AnalogCalibration = new AnalogCalibrationProfile
            {
                RightTrigger = new TriggerCalibration { RangeMin = 0, RangeMax = 2.0 },
            };
            host.SaveMappingProfile(profile);

            host.StartEmulation();
            var slot = Assert.Single(host.EmulationManager.Slots);
            var gamepad = Assert.IsType<FakeVirtualGamepad>(slot.Gamepad);

            host.InputStateStore.UpdateKeyboard(KeyId(InputKey.K), true);
            // Software calibration halves a raw full-press mapped to 1.0 (range max 2.0).
            var calibrated = gamepad.GetTriggerState((uint)XboxTrigger.Right);
            Assert.InRange(calibrated, 120, 135);

            host.InputStateStore.UpdateKeyboard(KeyId(InputKey.K), false);
            Assert.Equal(0, gamepad.GetTriggerState((uint)XboxTrigger.Right));
        }
        finally
        {
            host.Dispose();
        }
    }

    [Fact]
    public void Host_PerGameMouseProfile_AppliesWhenGameProfileChanges()
    {
        using var fixture = new HostFixture();
        AddDefaultDevices(fixture);
        var host = fixture.CreateHost();
        try
        {
            var profile = host.ActiveMappingProfile;
            profile.MouseStick = new MouseStickOptions
            {
                TargetStick = AnalogStickId.Right,
                Deadzone = 0,
                CenterDecay = 0,
            };
            profile.SetGameMouseStick("Aim Trainer", new MouseStickOptions
            {
                TargetStick = AnalogStickId.Left,
                Deadzone = 0,
                CenterDecay = 0,
            });
            profile.AnalogCalibration = new AnalogCalibrationProfile
            {
                LeftStick = new AnalogStickCalibration { RadialDeadzone = 0 },
                RightStick = new AnalogStickCalibration { RadialDeadzone = 0 },
            };
            host.SaveMappingProfile(profile);

            host.StartEmulation();
            var gameProfile = new GameProfile { Name = "Aim Trainer" };
            host.ApplyGameProfile(gameProfile);
            Assert.Equal(AnalogStickId.Left, host.AnalogRuntime.MouseOptions.TargetStick);

            var slot = Assert.Single(host.EmulationManager.Slots);
            var gamepad = Assert.IsType<FakeVirtualGamepad>(slot.Gamepad);
            var mouse = fixture.Monitor.MiceList[0];
            fixture.Monitor.RaiseMouseMovement(mouse, 10000, 0, Stopwatch.GetTimestamp());
            Assert.True(gamepad.GetAxisState((uint)XboxAxis.X) > 0);
            Assert.Equal(0, gamepad.GetAxisState((uint)XboxAxis.Rx));

            host.ApplyGameProfile(null);
            Assert.Equal(AnalogStickId.Right, host.AnalogRuntime.MouseOptions.TargetStick);
        }
        finally
        {
            host.Dispose();
        }
    }

    [Fact]
    public void Host_OwnedAnalogLoop_DecaysIdleMouseOutputAndStopsWithEmulation()
    {
        using var fixture = new HostFixture();
        AddDefaultDevices(fixture);
        var host = fixture.CreateHost();
        try
        {
            var profile = host.ActiveMappingProfile;
            profile.MouseStick = new MouseStickOptions
            {
                TargetStick = AnalogStickId.Right,
                Deadzone = 0,
                CenterDecay = 1.0,
            };
            profile.AnalogCalibration = new AnalogCalibrationProfile
            {
                LeftStick = new AnalogStickCalibration { RadialDeadzone = 0 },
                RightStick = new AnalogStickCalibration { RadialDeadzone = 0 },
            };
            host.SaveMappingProfile(profile);

            host.StartEmulation();
            var slot = Assert.Single(host.EmulationManager.Slots);
            var gamepad = Assert.IsType<FakeVirtualGamepad>(slot.Gamepad);
            var mouse = fixture.Monitor.MiceList[0];
            var analogTimer = Assert.Single(fixture.Time.ActiveTimers, timer => timer.Period == TimeSpan.FromMilliseconds(8));

            // Start-up applied an initial snapshot with the host clock; advance past it.
            fixture.Time.Advance(TimeSpan.FromSeconds(1));
            analogTimer.Fire();
            fixture.Monitor.RaiseMouseMovement(mouse, 12000, 0, fixture.Time.Timestamp);
            var initial = gamepad.GetAxisState((uint)XboxAxis.Rx);
            Assert.True(initial > 0, $"Expected right stick X to move, got {initial}");

            // With CenterDecay = 1 the idle tick after one second clears the mouse output
            // even though no further raw input or snapshot arrived.
            fixture.Time.Advance(TimeSpan.FromSeconds(1));
            analogTimer.Fire();

            Assert.Equal(0, gamepad.GetAxisState((uint)XboxAxis.Rx));
            Assert.Equal(0, gamepad.GetAxisState((uint)XboxAxis.Ry));
            Assert.Equal(0, host.AnalogRuntime.LastFrame.RightSample.OutputRawX);

            host.StopEmulation();
            Assert.True(analogTimer.Disposed);
            Assert.DoesNotContain(analogTimer, fixture.Time.ActiveTimers);
        }
        finally
        {
            host.Dispose();
        }
    }

    [Fact]
    public void Host_Dispose_StopsAnalogLoop()
    {
        using var fixture = new HostFixture();
        AddDefaultDevices(fixture);
        var host = fixture.CreateHost();
        host.StartEmulation();
        var analogTimer = Assert.Single(fixture.Time.ActiveTimers, timer => timer.Period == TimeSpan.FromMilliseconds(8));
        Assert.False(analogTimer.Disposed);

        host.Dispose();

        Assert.True(analogTimer.Disposed);
        Assert.DoesNotContain(analogTimer, fixture.Time.ActiveTimers);
    }

    [Fact]
    public void Host_Dispose_ResetsAnalogOutputsOnTheVirtualGamepad()
    {
        using var fixture = new HostFixture();
        AddDefaultDevices(fixture);
        var host = fixture.CreateHost();
        host.StartEmulation();
        var slot = Assert.Single(host.EmulationManager.Slots);
        var gamepad = Assert.IsType<FakeVirtualGamepad>(slot.Gamepad);
        var mouse = fixture.Monitor.MiceList[0];
        fixture.Monitor.RaiseMouseMovement(mouse, 12000, 0, Stopwatch.GetTimestamp());
        Assert.True(gamepad.GetAxisState((uint)XboxAxis.Rx) > 0);

        host.Dispose();

        Assert.Equal(0, gamepad.GetAxisState((uint)XboxAxis.Rx));
        Assert.Equal(0, gamepad.GetAxisState((uint)XboxAxis.Ry));
        Assert.False(host.AnalogRuntime.LastFrame.Motion.RightStick.Active);
    }
}
