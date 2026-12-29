namespace Bread.Core.Tests;

using Bread.Core.Domain;
using Bread.Core.Emulation;

public class ControllerOutputServiceTests
{
    private const uint ButtonA = (uint)XboxButton.A;
    private const uint ButtonB = (uint)XboxButton.B;
    private const uint TriggerLeft = (uint)XboxTrigger.Left;
    private const uint AxisX = (uint)XboxAxis.X;
    private const uint AxisRx = (uint)XboxAxis.Rx;

    [Fact]
    public void SetButton_OrsContributorsAndWritesOnlyChanges()
    {
        var gamepad = new FakeVirtualGamepad(0);
        var output = new ControllerOutputService(gamepad);

        output.SetButton("preset", ButtonA, true);
        output.SetButton("preset", ButtonA, true);
        output.SetButton("visual-profile", ButtonA, true);
        Assert.True(output.GetButtonState(ButtonA));
        Assert.True(output.GetButtonState("preset", ButtonA));
        Assert.True(output.GetButtonState("visual-profile", ButtonA));
        Assert.Equal(new[] { "Button(4096)=True" }, gamepad.Calls);

        // Releasing one contributor must not release a button still held by another.
        output.SetButton("preset", ButtonA, false);
        Assert.True(output.GetButtonState(ButtonA));
        Assert.False(output.GetButtonState("preset", ButtonA));
        Assert.Equal(new[] { "Button(4096)=True" }, gamepad.Calls);

        output.SetButton("visual-profile", ButtonA, false);
        Assert.False(output.GetButtonState(ButtonA));
        Assert.Equal(new[] { "Button(4096)=True", "Button(4096)=False" }, gamepad.Calls);
        Assert.Equal(0, output.ActiveContributorCount);
    }

    [Fact]
    public void SetButton_ReleasingUnknownContributorDoesNotWrite()
    {
        var gamepad = new FakeVirtualGamepad(0);
        var output = new ControllerOutputService(gamepad);

        output.SetButton("missing", ButtonA, false);
        output.SetTrigger("missing", TriggerLeft, 0);
        output.SetAxis("missing", AxisX, 0);
        output.SetDpadDirection("missing", (int)XboxDpadDirection.Up, false);
        output.SetDpadMask("missing", 0);

        Assert.Empty(gamepad.Calls);
        Assert.Equal(0, output.ActiveContributorCount);
        Assert.False(output.GetButtonState(ButtonA));
        Assert.Equal(0, output.GetTriggerState(TriggerLeft));
        Assert.Equal((short)XboxAxisPosition.Center, output.GetAxisState(AxisX));
        Assert.Equal(0, output.GetDpadState());
    }

    [Fact]
    public void SetTrigger_UsesMaximumValueAcrossContributors()
    {
        var gamepad = new FakeVirtualGamepad(0);
        var output = new ControllerOutputService(gamepad);

        output.SetTrigger("preset", TriggerLeft, 100);
        output.SetTrigger("macro", TriggerLeft, 220);
        output.SetTrigger("macro", TriggerLeft, 220);
        Assert.Equal(220, output.GetTriggerState(TriggerLeft));
        Assert.Equal(new[] { "Trigger(65536)=100", "Trigger(65536)=220" }, gamepad.Calls);

        output.ReleaseContributor("macro");
        Assert.Equal(100, output.GetTriggerState(TriggerLeft));

        output.SetTrigger("preset", TriggerLeft, 255);
        output.SetTrigger("preset", TriggerLeft, 0);
        Assert.Equal(0, output.GetTriggerState(TriggerLeft));
        Assert.Equal(
            new[]
            {
                "Trigger(65536)=100",
                "Trigger(65536)=220",
                "Trigger(65536)=100",
                "Trigger(65536)=255",
                "Trigger(65536)=0",
            },
            gamepad.Calls);
    }

    [Fact]
    public void SetAxis_UsesLargestMagnitudeRegardlessOfPriority()
    {
        var gamepad = new FakeVirtualGamepad(0);
        var output = new ControllerOutputService(gamepad);

        // Visual profile has the higher priority, but the preset contribution has a larger
        // magnitude so it wins under the axis merge rule.
        output.SetAxis(ControllerOutputService.VisualProfileContributor, AxisX, 4000);
        output.SetAxis(ControllerOutputService.PresetContributor, AxisX, -12000);
        Assert.Equal(-12000, output.GetAxisState(AxisX));
        Assert.Equal(-12000, gamepad.GetAxisState(AxisX));

        output.SetAxis(ControllerOutputService.PresetContributor, AxisX, 0);
        Assert.Equal(4000, output.GetAxisState(AxisX));
        Assert.Equal(4000, gamepad.GetAxisState(AxisX));

        // Re-submitting an unchanged contribution must not touch the gamepad again.
        var callCount = gamepad.Calls.Count;
        output.SetAxis(ControllerOutputService.VisualProfileContributor, AxisX, 4000);
        Assert.Equal(callCount, gamepad.Calls.Count);
    }

    [Fact]
    public void SetAxis_TiesBreakByPriorityThenOrdinalContributorName()
    {
        var gamepad = new FakeVirtualGamepad(0);
        var output = new ControllerOutputService(gamepad);

        output.SetAxis(ControllerOutputService.PresetContributor, AxisX, 8000);
        output.SetAxis(ControllerOutputService.VisualProfileContributor, AxisX, -8000);
        Assert.Equal(-8000, output.GetAxisState(AxisX));

        output.SetAxis(ControllerOutputService.PresetContributor, AxisX, 0);
        Assert.Equal(-8000, output.GetAxisState(AxisX));
        output.SetAxis(ControllerOutputService.VisualProfileContributor, AxisX, 0);
        Assert.Equal((short)XboxAxisPosition.Center, output.GetAxisState(AxisX));

        // Equal priority and magnitude fall back to ordinal contributor name.
        output.SetAxis("zeta", AxisX, 5000);
        output.SetAxis("alpha", AxisX, -5000);
        Assert.Equal(-5000, output.GetAxisState(AxisX));

        output.ReleaseContributor("alpha");
        Assert.Equal(5000, output.GetAxisState(AxisX));
    }

    [Fact]
    public void SetDpad_UnionsDirectionsAcrossContributors()
    {
        var gamepad = new FakeVirtualGamepad(0);
        var output = new ControllerOutputService(gamepad);

        output.SetDpadDirection("preset", (int)XboxDpadDirection.Up, true);
        output.SetDpadDirection("visual-profile", (int)XboxDpadDirection.Right, true);
        var expected = (int)(XboxDpadDirection.Up | XboxDpadDirection.Right);
        Assert.Equal(expected, output.GetDpadState());
        Assert.Equal(expected, gamepad.GetDpadState());

        output.SetDpadDirection("preset", (int)XboxDpadDirection.Up, false);
        Assert.Equal((int)XboxDpadDirection.Right, output.GetDpadState());

        // SetDpadMask replaces a contributor's whole mask rather than merging into it.
        output.SetDpadMask("visual-profile", (int)XboxDpadDirection.Down);
        Assert.Equal((int)XboxDpadDirection.Down, output.GetDpadState());

        output.SetDpadMask("visual-profile", 0);
        Assert.Equal(0, output.GetDpadState());
        Assert.Equal(0, output.ActiveContributorCount);
    }

    [Fact]
    public void SetCustomFunction_MapsOntoUnderlyingControllerControl()
    {
        var gamepad = new FakeVirtualGamepad(0);
        var output = new ControllerOutputService(gamepad);

        output.SetCustomFunction("preset", (uint)XboxCustomFunction.Button_A, true);
        output.SetCustomFunction("preset", (uint)XboxCustomFunction.Left_Trigger, true);
        output.SetCustomFunction("preset", (uint)XboxCustomFunction.Axis_X_Max, true);
        output.SetCustomFunction("preset", (uint)XboxCustomFunction.Dpad_Left, true);

        Assert.True(output.GetButtonState(ButtonA));
        Assert.Equal(255, output.GetTriggerState(TriggerLeft));
        Assert.Equal((short)XboxAxisPosition.Max, output.GetAxisState(AxisX));
        Assert.Equal((int)XboxDpadDirection.Left, output.GetDpadState());
        Assert.True(output.GetCustomFunctionState((uint)XboxCustomFunction.Button_A));

        output.ReleaseContributor("preset");
        Assert.False(output.GetButtonState(ButtonA));
        Assert.Equal(0, output.GetTriggerState(TriggerLeft));
        Assert.Equal((short)XboxAxisPosition.Center, output.GetAxisState(AxisX));
        Assert.Equal(0, output.GetDpadState());
    }

    [Fact]
    public void ReleaseContributors_MatchesPrefixAndKeepsSharedControls()
    {
        var gamepad = new FakeVirtualGamepad(0);
        var output = new ControllerOutputService(gamepad);

        output.SetButton(ControllerOutputService.PresetContributor, ButtonA, true);
        output.SetButton(ControllerOutputService.PresetToggleContributor, ButtonB, true);
        output.SetButton(ControllerOutputService.VisualProfileContributor, ButtonA, true);
        output.SetAxis(ControllerOutputService.PresetContributor, AxisRx, 30000);

        output.ReleaseContributors(ControllerOutputService.PresetContributorPrefix);

        Assert.True(output.GetButtonState(ButtonA));
        Assert.True(output.GetButtonState(ControllerOutputService.VisualProfileContributor, ButtonA));
        Assert.False(output.GetButtonState(ButtonB));
        Assert.Equal((short)XboxAxisPosition.Center, output.GetAxisState(AxisRx));
        Assert.Equal(1, output.ActiveContributorCount);
        Assert.Equal("Button(4096)=True", gamepad.Calls[0]);
        Assert.Contains("Axis(4)=30000", gamepad.Calls);
        Assert.Contains("Button(8192)=True", gamepad.Calls);
        Assert.Contains("Button(8192)=False", gamepad.Calls);
        Assert.Contains("Axis(4)=0", gamepad.Calls);
    }

    [Fact]
    public void ResetAll_ReleasesEverythingAndClearsContributors()
    {
        var gamepad = new FakeVirtualGamepad(0);
        var output = new ControllerOutputService(gamepad);

        output.SetButton("preset", ButtonA, true);
        output.SetTrigger("preset", TriggerLeft, 180);
        output.SetAxis("preset", AxisX, -16000);
        output.SetDpadMask("preset", (int)(XboxDpadDirection.Up | XboxDpadDirection.Left));

        output.ResetAll();

        Assert.Equal(0, output.ActiveContributorCount);
        Assert.False(output.GetButtonState(ButtonA));
        Assert.Equal(0, output.GetTriggerState(TriggerLeft));
        Assert.Equal((short)XboxAxisPosition.Center, output.GetAxisState(AxisX));
        Assert.Equal(0, output.GetDpadState());
        Assert.False(gamepad.GetButtonState(ButtonA));
        Assert.Equal(0, gamepad.GetTriggerState(TriggerLeft));
        Assert.Equal((short)XboxAxisPosition.Center, gamepad.GetAxisState(AxisX));
        Assert.Equal(0, gamepad.GetDpadState());
    }

    [Fact]
    public void ApplyOutputTestPattern_OverlaysOtherContributorsAndResetsIndependently()
    {
        var gamepad = new FakeVirtualGamepad(0);
        var output = new ControllerOutputService(gamepad);
        output.SetButton(ControllerOutputService.PresetContributor, ButtonB, true);

        output.ApplyOutputTestPattern(1);

        Assert.True(output.GetButtonState(ButtonA));
        Assert.True(output.GetButtonState(ButtonB));
        Assert.Equal(255, output.GetTriggerState(TriggerLeft));
        Assert.Equal((short)XboxAxisPosition.Min, output.GetAxisState(AxisX));
        Assert.Equal((int)(XboxDpadDirection.Up | XboxDpadDirection.Left), output.GetDpadState());
        Assert.False(output.GetButtonState(ControllerOutputService.OutputTestContributor, ButtonB));

        // Negative and out-of-range steps wrap modulo the four patterns; step 0 is neutral.
        output.ApplyOutputTestPattern(0);
        Assert.True(output.GetButtonState(ButtonA) == false);
        Assert.True(output.GetButtonState(ButtonB));
        Assert.Equal(0, output.GetDpadState());

        output.ApplyOutputTestPattern(-1);
        Assert.True(output.GetButtonState(ButtonA));
        Assert.True(output.GetButtonState(ButtonB));
        Assert.True(output.GetButtonState(ControllerOutputService.OutputTestContributor, (uint)XboxButton.Y));

        output.ResetOutputTest();
        Assert.False(output.GetButtonState(ButtonA));
        Assert.True(output.GetButtonState(ButtonB));
        Assert.Equal(0, output.GetTriggerState(TriggerLeft));
        Assert.Equal((short)XboxAxisPosition.Center, output.GetAxisState(AxisX));
        Assert.Equal(0, output.GetDpadState());
    }

    [Fact]
    public void Constructor_RejectsNullGamepad()
    {
        Assert.Throws<ArgumentNullException>(() => new ControllerOutputService(null!));
    }
}
