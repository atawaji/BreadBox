namespace Bread.Core.Tests;

using Bread.Core.Domain;
using Bread.Core.Emulation;
using Bread.Core.Input;

public class GamepadPassthroughTests
{
    private const string Contributor = ControllerOutputService.GamepadPassthroughContributor;

    private static GamepadInputReading Reading(bool pressed, string semanticId, double analogValue = 0.0) =>
        new(new PhysicalInputId("controller", InputKind.Button, 1, semanticId), pressed, analogValue);

    private static GamepadInputReading Button(string semanticId, bool pressed = true) =>
        Reading(pressed, semanticId);

    private static GamepadInputReading Trigger(string semanticId, double analogValue) =>
        Reading(analogValue >= 0.01, semanticId, analogValue);

    private static GamepadInputReading Axis(string semanticId, double analogValue) =>
        Reading(analogValue != 0.0, semanticId, analogValue);

    [Fact]
    public void Apply_MapsAllButtonsDpadTriggersAndAxes()
    {
        var gamepad = new FakeVirtualGamepad(0);
        var output = new ControllerOutputService(gamepad);
        var readings = new[]
        {
            Button("Pad.FaceSouth"),
            Button("Pad.FaceEast"),
            Button("Pad.FaceWest"),
            Button("Pad.FaceNorth"),
            Button("Pad.LeftShoulder"),
            Button("Pad.RightShoulder"),
            Button("Pad.MenuBack"),
            Button("Pad.MenuStart"),
            Button("Pad.SystemGuide"),
            Button("Pad.LeftStickClick"),
            Button("Pad.RightStickClick"),
            Button("Pad.DPadUp"),
            Button("Pad.DPadDown"),
            Button("Pad.DPadLeft"),
            Button("Pad.DPadRight"),
            Trigger("Pad.LeftTrigger", 0.5),
            Trigger("Pad.RightTrigger", 1.0),
            Axis("Pad.LeftStickX", 0.5),
            Axis("Pad.LeftStickY", -1.0),
            Axis("Pad.RightStickX", -0.25),
            Axis("Pad.RightStickY", 1.0),
        };

        GamepadPassthrough.Apply(output, readings);

        Assert.True(gamepad.GetButtonState((uint)XboxButton.A));
        Assert.True(gamepad.GetButtonState((uint)XboxButton.B));
        Assert.True(gamepad.GetButtonState((uint)XboxButton.X));
        Assert.True(gamepad.GetButtonState((uint)XboxButton.Y));
        Assert.True(gamepad.GetButtonState((uint)XboxButton.LeftBumper));
        Assert.True(gamepad.GetButtonState((uint)XboxButton.RightBumper));
        Assert.True(gamepad.GetButtonState((uint)XboxButton.Back));
        Assert.True(gamepad.GetButtonState((uint)XboxButton.Start));
        Assert.True(gamepad.GetButtonState((uint)XboxButton.Guide));
        Assert.True(gamepad.GetButtonState((uint)XboxButton.LeftThumb));
        Assert.True(gamepad.GetButtonState((uint)XboxButton.RightThumb));
        Assert.Equal(
            (int)(XboxDpadDirection.Up | XboxDpadDirection.Down | XboxDpadDirection.Left | XboxDpadDirection.Right),
            gamepad.GetDpadState());
        Assert.Equal(128, gamepad.GetTriggerState((uint)XboxTrigger.Left));
        Assert.Equal(255, gamepad.GetTriggerState((uint)XboxTrigger.Right));
        Assert.Equal((short)16384, gamepad.GetAxisState((uint)XboxAxis.X));
        Assert.Equal((short)-32767, gamepad.GetAxisState((uint)XboxAxis.Y));
        Assert.Equal((short)-8192, gamepad.GetAxisState((uint)XboxAxis.Rx));
        Assert.Equal((short)32767, gamepad.GetAxisState((uint)XboxAxis.Ry));
    }

    [Fact]
    public void Apply_ClampsOutOfRangeAnalogValuesAndNaNAndUsesAwayFromZeroRounding()
    {
        var gamepad = new FakeVirtualGamepad(0);
        var output = new ControllerOutputService(gamepad);

        GamepadPassthrough.Apply(output, new[]
        {
            Trigger("Pad.LeftTrigger", -0.5),
            Trigger("Pad.RightTrigger", 2.5),
            Axis("Pad.LeftStickX", -3.0),
            Axis("Pad.LeftStickY", 3.0),
            Axis("Pad.RightStickX", double.NaN),
            Axis("Pad.RightStickY", 0.5),
        });

        Assert.Equal(0, gamepad.GetTriggerState((uint)XboxTrigger.Left));
        Assert.Equal(255, gamepad.GetTriggerState((uint)XboxTrigger.Right));
        Assert.Equal((short)-32767, gamepad.GetAxisState((uint)XboxAxis.X));
        Assert.Equal((short)32767, gamepad.GetAxisState((uint)XboxAxis.Y));
        Assert.Equal((short)0, gamepad.GetAxisState((uint)XboxAxis.Rx));
        Assert.Equal((short)16384, gamepad.GetAxisState((uint)XboxAxis.Ry));
    }

    [Fact]
    public void Apply_TriggerBelowPressThresholdMapsToZeroWhilePressedTriggerMapsThrough()
    {
        var gamepad = new FakeVirtualGamepad(0);
        var output = new ControllerOutputService(gamepad);

        GamepadPassthrough.Apply(output, new[]
        {
            new GamepadInputReading(
                new PhysicalInputId("controller", InputKind.Trigger, 1, "Pad.LeftTrigger"),
                isPressed: false,
                analogValue: 20.0 / 255.0),
            new GamepadInputReading(
                new PhysicalInputId("controller", InputKind.Trigger, 2, "Pad.RightTrigger"),
                isPressed: true,
                analogValue: 200.0 / 255.0),
        });

        Assert.Equal(0, gamepad.GetTriggerState((uint)XboxTrigger.Left));
        Assert.Equal(200, gamepad.GetTriggerState((uint)XboxTrigger.Right));
        Assert.False(output.GetTriggerState((uint)XboxTrigger.Left) != 0);
        Assert.Equal(200, output.GetTriggerState((uint)XboxTrigger.Right));
    }

    [Fact]
    public void Apply_MissingReadingsReleasePreviousControls()
    {
        var gamepad = new FakeVirtualGamepad(0);
        var output = new ControllerOutputService(gamepad);

        GamepadPassthrough.Apply(output, new[]
        {
            Button("Pad.FaceSouth"),
            Button("Pad.DPadLeft"),
            Trigger("Pad.LeftTrigger", 1.0),
            Axis("Pad.LeftStickY", -1.0),
        });

        // A partial snapshot only carries FaceEast: everything from the previous frame must
        // be released, not left stuck.
        GamepadPassthrough.Apply(output, new[] { Button("Pad.FaceEast") });

        Assert.False(gamepad.GetButtonState((uint)XboxButton.A));
        Assert.True(gamepad.GetButtonState((uint)XboxButton.B));
        Assert.Equal(0, gamepad.GetDpadState());
        Assert.Equal(0, gamepad.GetTriggerState((uint)XboxTrigger.Left));
        Assert.Equal((short)0, gamepad.GetAxisState((uint)XboxAxis.Y));
        Assert.True(output.GetButtonState(Contributor, (uint)XboxButton.B));
        Assert.False(output.GetButtonState(Contributor, (uint)XboxButton.A));

        // An empty snapshot releases the remaining controls.
        GamepadPassthrough.Apply(output, Array.Empty<GamepadInputReading>());
        Assert.False(gamepad.GetButtonState((uint)XboxButton.B));
        Assert.Equal(0, output.ActiveContributorCount);
    }

    [Fact]
    public void Apply_MergesWithPresetAndReleasesWithoutTouchingPresetState()
    {
        var gamepad = new FakeVirtualGamepad(0);
        var output = new ControllerOutputService(gamepad);
        output.SetButton(ControllerOutputService.PresetContributor, (uint)XboxButton.A, true);
        output.SetDpadDirection(ControllerOutputService.PresetContributor, (int)XboxDpadDirection.Up, true);
        output.SetTrigger(ControllerOutputService.PresetContributor, (uint)XboxTrigger.Left, 100);
        output.SetAxis(ControllerOutputService.PresetContributor, (uint)XboxAxis.X, 10000);

        GamepadPassthrough.Apply(output, new[]
        {
            Button("Pad.FaceSouth"),
            Button("Pad.FaceEast"),
            Button("Pad.DPadRight"),
            Trigger("Pad.LeftTrigger", 180.0 / 255.0),
            Axis("Pad.LeftStickX", -20000.0 / 32767.0),
        });

        // Buttons and D-pad OR.
        Assert.True(gamepad.GetButtonState((uint)XboxButton.A));
        Assert.True(gamepad.GetButtonState((uint)XboxButton.B));
        Assert.Equal((int)(XboxDpadDirection.Up | XboxDpadDirection.Right), gamepad.GetDpadState());
        // Triggers take the maximum.
        Assert.Equal(180, gamepad.GetTriggerState((uint)XboxTrigger.Left));
        // The largest-magnitude axis wins.
        Assert.Equal((short)-20000, gamepad.GetAxisState((uint)XboxAxis.X));

        GamepadPassthrough.Release(output);

        Assert.True(gamepad.GetButtonState((uint)XboxButton.A));
        Assert.False(gamepad.GetButtonState((uint)XboxButton.B));
        Assert.Equal((int)XboxDpadDirection.Up, gamepad.GetDpadState());
        Assert.Equal(100, gamepad.GetTriggerState((uint)XboxTrigger.Left));
        Assert.Equal((short)10000, gamepad.GetAxisState((uint)XboxAxis.X));
    }

    [Fact]
    public void Apply_SmallerPassthroughAxisLosesToLargerPresetAxis()
    {
        var gamepad = new FakeVirtualGamepad(0);
        var output = new ControllerOutputService(gamepad);
        output.SetAxis(ControllerOutputService.PresetContributor, (uint)XboxAxis.Rx, -25000);

        GamepadPassthrough.Apply(output, new[] { Axis("Pad.RightStickX", 0.25) });

        Assert.Equal((short)-25000, output.GetAxisState((uint)XboxAxis.Rx));

        GamepadPassthrough.Release(output);

        Assert.Equal((short)-25000, gamepad.GetAxisState((uint)XboxAxis.Rx));
    }

    [Fact]
    public void Release_RestoresAllControlsToNeutral()
    {
        var gamepad = new FakeVirtualGamepad(0);
        var output = new ControllerOutputService(gamepad);

        GamepadPassthrough.Apply(output, new[]
        {
            Button("Pad.FaceSouth"),
            Button("Pad.DPadDown"),
            Trigger("Pad.RightTrigger", 1.0),
            Axis("Pad.LeftStickX", -1.0),
            Axis("Pad.RightStickY", 1.0),
        });
        Assert.Equal(1, output.ActiveContributorCount);

        GamepadPassthrough.Release(output);

        Assert.Equal(0, output.ActiveContributorCount);
        Assert.False(gamepad.GetButtonState((uint)XboxButton.A));
        Assert.Equal(0, gamepad.GetDpadState());
        Assert.Equal(0, gamepad.GetTriggerState((uint)XboxTrigger.Right));
        Assert.Equal((short)0, gamepad.GetAxisState((uint)XboxAxis.X));
        Assert.Equal((short)0, gamepad.GetAxisState((uint)XboxAxis.Ry));

        // Releasing twice is a no-op.
        GamepadPassthrough.Release(output);
        Assert.Equal(0, output.ActiveContributorCount);
    }

    [Fact]
    public void Apply_IgnoresUnknownAndMissingSemanticIds()
    {
        var gamepad = new FakeVirtualGamepad(0);
        var output = new ControllerOutputService(gamepad);

        GamepadPassthrough.Apply(output, new[]
        {
            Button("pad.facesouth"),
            Button("Pad.Unknown"),
            new GamepadInputReading(
                new PhysicalInputId("controller", InputKind.Button, 42, semanticId: null),
                isPressed: true,
                analogValue: 1.0),
            Button("Pad.LeftStick", true),
        });

        Assert.Equal(0, output.ActiveContributorCount);
        Assert.Empty(gamepad.Calls);
        Assert.Equal(0, gamepad.GetDpadState());
        Assert.Equal(0, gamepad.GetTriggerState((uint)XboxTrigger.Left));
        Assert.Equal((short)0, gamepad.GetAxisState((uint)XboxAxis.X));
    }

    [Fact]
    public void Apply_ExplicitContributorUsesPassedContributorAndReleaseLeavesPassthroughIntact()
    {
        const string client = "integration:client";
        var gamepad = new FakeVirtualGamepad(0);
        var output = new ControllerOutputService(gamepad);

        // Passthrough holds A, D-pad Left, LeftTrigger and LeftStickX.
        GamepadPassthrough.Apply(output, new[]
        {
            Button("Pad.FaceSouth"),
            Button("Pad.DPadLeft"),
            Trigger("Pad.LeftTrigger", 180.0 / 255.0),
            Axis("Pad.LeftStickX", -20000.0 / 32767.0),
        });

        // The explicit integration contributor applies all control kinds under its own name.
        GamepadPassthrough.Apply(output, client, new[]
        {
            Button("Pad.FaceEast"),
            Button("Pad.FaceNorth"),
            Button("Pad.LeftShoulder"),
            Button("Pad.SystemGuide"),
            Button("Pad.DPadRight"),
            Trigger("Pad.RightTrigger", 1.0),
            Axis("Pad.RightStickX", -0.25),
            Axis("Pad.RightStickY", 1.0),
            Axis("Pad.LeftStickX", 0.5),
        });

        Assert.Equal(2, output.ActiveContributorCount);
        Assert.True(output.GetButtonState(client, (uint)XboxButton.B));
        Assert.True(output.GetButtonState(client, (uint)XboxButton.Y));
        Assert.True(output.GetButtonState(client, (uint)XboxButton.LeftBumper));
        Assert.True(output.GetButtonState(client, (uint)XboxButton.Guide));
        Assert.True(output.GetButtonState(Contributor, (uint)XboxButton.A));
        Assert.False(output.GetButtonState(client, (uint)XboxButton.A));
        Assert.False(output.GetButtonState(Contributor, (uint)XboxButton.B));

        // Buttons and D-pad OR across both contributors; triggers take the max.
        Assert.True(gamepad.GetButtonState((uint)XboxButton.A));
        Assert.True(gamepad.GetButtonState((uint)XboxButton.B));
        Assert.True(gamepad.GetButtonState((uint)XboxButton.Y));
        Assert.True(gamepad.GetButtonState((uint)XboxButton.LeftBumper));
        Assert.True(gamepad.GetButtonState((uint)XboxButton.Guide));
        Assert.Equal((int)(XboxDpadDirection.Left | XboxDpadDirection.Right), gamepad.GetDpadState());
        Assert.Equal(180, gamepad.GetTriggerState((uint)XboxTrigger.Left));
        Assert.Equal(255, gamepad.GetTriggerState((uint)XboxTrigger.Right));
        // Same axis merge semantics as any contributor: the larger magnitude (-20000) wins.
        Assert.Equal((short)-20000, output.GetAxisState((uint)XboxAxis.X));
        Assert.Equal((short)-8192, gamepad.GetAxisState((uint)XboxAxis.Rx));
        Assert.Equal((short)32767, gamepad.GetAxisState((uint)XboxAxis.Ry));

        // A partial snapshot on the explicit contributor releases only its own missing controls.
        GamepadPassthrough.Apply(output, client, new[] { Button("Pad.FaceEast") });

        Assert.False(output.GetButtonState(client, (uint)XboxButton.Y));
        Assert.False(output.GetButtonState(client, (uint)XboxButton.LeftBumper));
        Assert.False(output.GetButtonState(client, (uint)XboxButton.Guide));
        Assert.False(gamepad.GetButtonState((uint)XboxButton.Guide));
        Assert.True(output.GetButtonState(client, (uint)XboxButton.B));
        Assert.Equal(0, output.GetDpadState() & (int)XboxDpadDirection.Right);
        Assert.Equal(0, gamepad.GetTriggerState((uint)XboxTrigger.Right));
        Assert.Equal((short)0, gamepad.GetAxisState((uint)XboxAxis.Ry));

        // Release(output, contributor) removes only that contributor's contribution.
        GamepadPassthrough.Release(output, client);

        Assert.Equal(1, output.ActiveContributorCount);
        Assert.False(output.GetButtonState((uint)XboxButton.B));
        Assert.True(output.GetButtonState((uint)XboxButton.A));
        Assert.Equal((int)XboxDpadDirection.Left, gamepad.GetDpadState());
        Assert.Equal(0, gamepad.GetTriggerState((uint)XboxTrigger.Right));
        Assert.Equal(180, gamepad.GetTriggerState((uint)XboxTrigger.Left));
        Assert.Equal((short)0, gamepad.GetAxisState((uint)XboxAxis.Rx));
        Assert.Equal((short)-20000, gamepad.GetAxisState((uint)XboxAxis.X));

        // Releasing the explicit contributor again is a no-op and leaves passthrough alone.
        GamepadPassthrough.Release(output, client);
        Assert.Equal(1, output.ActiveContributorCount);
        Assert.True(output.GetButtonState(Contributor, (uint)XboxButton.A));

        // The legacy overload still owns the passthrough contributor.
        GamepadPassthrough.Release(output);
        Assert.Equal(0, output.ActiveContributorCount);
        Assert.False(gamepad.GetButtonState((uint)XboxButton.A));
        Assert.Equal(0, output.GetDpadState());
        Assert.Equal(0, output.GetTriggerState((uint)XboxTrigger.Left));
    }

    [Fact]
    public void Apply_LegacyOverloadStillUsesPassthroughContributor()
    {
        var gamepad = new FakeVirtualGamepad(0);
        var output = new ControllerOutputService(gamepad);

        GamepadPassthrough.Apply(output, new[] { Button("Pad.FaceWest"), Button("Pad.SystemGuide") });

        Assert.Equal(1, output.ActiveContributorCount);
        Assert.True(output.GetButtonState(Contributor, (uint)XboxButton.X));
        Assert.True(output.GetButtonState(Contributor, (uint)XboxButton.Guide));
        Assert.False(output.GetButtonState("integration:client", (uint)XboxButton.X));
        Assert.False(output.GetButtonState("integration:client", (uint)XboxButton.Guide));

        // A snapshot without Pad.SystemGuide releases Guide but keeps X.
        GamepadPassthrough.Apply(output, new[] { Button("Pad.FaceWest") });
        Assert.False(gamepad.GetButtonState((uint)XboxButton.Guide));
        Assert.True(gamepad.GetButtonState((uint)XboxButton.X));

        GamepadPassthrough.Apply(output, new[] { Button("Pad.FaceWest"), Button("Pad.SystemGuide") });
        GamepadPassthrough.Release(output);

        Assert.Equal(0, output.ActiveContributorCount);
        Assert.False(output.GetButtonState(Contributor, (uint)XboxButton.X));
        Assert.False(output.GetButtonState(Contributor, (uint)XboxButton.Guide));
        Assert.False(gamepad.GetButtonState((uint)XboxButton.Guide));
    }

    [Fact]
    public void Apply_RejectsNullArguments()
    {
        var output = new ControllerOutputService(new FakeVirtualGamepad(0));

        Assert.Throws<ArgumentNullException>(() => GamepadPassthrough.Apply(null!, Array.Empty<GamepadInputReading>()));
        Assert.Throws<ArgumentNullException>(() => GamepadPassthrough.Apply(output, null!));
        Assert.Throws<ArgumentNullException>(() => GamepadPassthrough.Release(null!));
        Assert.Throws<ArgumentNullException>(() => GamepadPassthrough.Apply(null!, "integration:client", Array.Empty<GamepadInputReading>()));
        Assert.Throws<ArgumentNullException>(() => GamepadPassthrough.Apply(output, "integration:client", null!));
        Assert.Throws<ArgumentNullException>(() => GamepadPassthrough.Release(null!, "integration:client"));
        Assert.Throws<ArgumentException>(() => GamepadPassthrough.Apply(output, " ", Array.Empty<GamepadInputReading>()));
        Assert.Throws<ArgumentException>(() => GamepadPassthrough.Release(output, ""));
    }
}
