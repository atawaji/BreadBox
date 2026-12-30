namespace Bread.Core.Tests;

using Bread.Core.Domain;
using Bread.Core.Emulation;
using Bread.Core.Input;

public sealed class IntegrationContributorTests
{
    private const string IntegrationPrefix = ControllerOutputService.IntegrationContributorPrefix;
    private const string AimAssist = "integration:aim-assist";
    private const string AutoFire = "integration:auto-fire";

    private const uint ButtonA = (uint)XboxButton.A;
    private const uint ButtonB = (uint)XboxButton.B;
    private const uint TriggerLeft = (uint)XboxTrigger.Left;
    private const uint AxisX = (uint)XboxAxis.X;
    private const uint AxisRx = (uint)XboxAxis.Rx;

    [Fact]
    public void PrefixConstant_IsIntegrationColon()
    {
        Assert.Equal("integration:", IntegrationPrefix);
        Assert.StartsWith(IntegrationPrefix, AimAssist, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(ControllerOutputService.OutputTestContributor)]
    [InlineData(ControllerOutputService.VisualProfileContributor)]
    [InlineData(ControllerOutputService.PresetContributor)]
    [InlineData(ControllerOutputService.PresetToggleContributor)]
    [InlineData(ControllerOutputService.PresetMacroContributor)]
    [InlineData("preset.chord:ab")]
    [InlineData("visual-profile:pad")]
    [InlineData("analog-motion")]
    [InlineData(ControllerOutputService.GamepadPassthroughContributor)]
    [InlineData("some-local-contributor")]
    public void EqualMagnitudeAxisTie_LosesToEveryLocalContributor(string localContributor)
    {
        var gamepad = new FakeVirtualGamepad(0);
        var output = new ControllerOutputService(gamepad);

        // Local contribution is set last at an equal magnitude with the opposite sign: the
        // local contributor must still win because integration has the lowest tie priority.
        output.SetAxis(AimAssist, AxisX, 12000);
        output.SetAxis(localContributor, AxisX, -12000);

        Assert.Equal((short)-12000, output.GetAxisState(AxisX));
        Assert.Equal((short)-12000, gamepad.GetAxisState(AxisX));

        // Removing the local contributor hands the axis back to the integration.
        output.ReleaseContributor(localContributor);
        Assert.Equal((short)12000, output.GetAxisState(AxisX));
        Assert.Equal((short)12000, gamepad.GetAxisState(AxisX));
    }

    [Fact]
    public void IntegrationWinsWhenItsMagnitudeIsLarger()
    {
        var gamepad = new FakeVirtualGamepad(0);
        var output = new ControllerOutputService(gamepad);

        output.SetAxis(ControllerOutputService.PresetContributor, AxisX, 4000);
        output.SetAxis(AimAssist, AxisX, -12000);

        Assert.Equal((short)-12000, output.GetAxisState(AxisX));

        output.SetAxis(AimAssist, AxisX, 0);
        Assert.Equal((short)4000, output.GetAxisState(AxisX));
        Assert.Equal((short)4000, gamepad.GetAxisState(AxisX));

        // Output-test and passthrough likewise only beat an integration on magnitude or tie.
        output.SetAxis(ControllerOutputService.OutputTestContributor, AxisRx, 10000);
        output.SetAxis(AimAssist, AxisRx, 20000);
        Assert.Equal((short)20000, output.GetAxisState(AxisRx));

        GamepadPassthrough.Apply(output, new[]
        {
            new GamepadInputReading(
                new PhysicalInputId("controller", InputKind.Button, 1, "Pad.LeftStickX"),
                isPressed: true,
                analogValue: 20000.0 / 32767.0),
        });
        output.SetAxis(AimAssist, AxisX, 10000);
        Assert.Equal((short)20000, output.GetAxisState(AxisX));
    }

    [Fact]
    public void TwoIntegrationClientsMergeDeterministically()
    {
        var gamepad = new FakeVirtualGamepad(0);
        var output = new ControllerOutputService(gamepad);

        // Buttons OR and triggers take the maximum regardless of contributor priority.
        output.SetButton(AimAssist, ButtonA, true);
        output.SetButton(AutoFire, ButtonA, true);
        output.SetButton(AutoFire, ButtonB, true);
        output.SetTrigger(AimAssist, TriggerLeft, 120);
        output.SetTrigger(AutoFire, TriggerLeft, 200);
        Assert.True(output.GetButtonState(ButtonA));
        Assert.True(output.GetButtonState(ButtonB));
        Assert.Equal(200, output.GetTriggerState(TriggerLeft));

        // Axis: larger magnitude wins.
        output.SetAxis(AimAssist, AxisX, 8000);
        output.SetAxis(AutoFire, AxisX, -15000);
        Assert.Equal((short)-15000, output.GetAxisState(AxisX));

        // Axis: equal magnitude and equal integration priority falls back to ordinal name.
        output.SetAxis(AutoFire, AxisRx, 5000);
        output.SetAxis(AimAssist, AxisRx, -5000);
        Assert.Equal((short)-5000, output.GetAxisState(AxisRx));

        // Setting the same values in the reverse order lands on the same merged output.
        var otherGamepad = new FakeVirtualGamepad(0);
        var other = new ControllerOutputService(otherGamepad);
        other.SetAxis(AimAssist, AxisRx, -5000);
        other.SetAxis(AutoFire, AxisRx, 5000);
        Assert.Equal(output.GetAxisState(AxisRx), other.GetAxisState(AxisRx));
        Assert.Equal(gamepad.GetAxisState(AxisRx), otherGamepad.GetAxisState(AxisRx));
    }

    [Fact]
    public void ReleasingOneIntegrationContributorLeavesTheOthersOutput()
    {
        var gamepad = new FakeVirtualGamepad(0);
        var output = new ControllerOutputService(gamepad);

        output.SetButton(AimAssist, ButtonA, true);
        output.SetButton(AutoFire, ButtonA, true);
        output.SetAxis(AimAssist, AxisX, 9000);
        output.SetAxis(AutoFire, AxisX, -9000);
        // Equal magnitude and equal integration priority: ordinal name picks aim-assist.
        Assert.Equal((short)9000, output.GetAxisState(AxisX));

        output.ReleaseContributor(AimAssist);

        // AutoFire is the only remaining axis contributor and still holds ButtonA.
        Assert.Equal((short)-9000, output.GetAxisState(AxisX));
        Assert.True(output.GetButtonState(ButtonA));
        Assert.False(output.GetButtonState(AimAssist, ButtonA));
        Assert.True(output.GetButtonState(AutoFire, ButtonA));

        output.ReleaseContributor(AutoFire);
        Assert.False(output.GetButtonState(ButtonA));
        Assert.Equal((short)0, output.GetAxisState(AxisX));
        Assert.Equal(0, output.ActiveContributorCount);
    }

    [Fact]
    public void ReleaseContributors_IntegrationPrefixReleasesOnlyIntegrationContributors()
    {
        var gamepad = new FakeVirtualGamepad(0);
        var output = new ControllerOutputService(gamepad);

        output.SetButton(ControllerOutputService.PresetContributor, ButtonA, true);
        output.SetButton(AimAssist, ButtonA, true);
        output.SetButton(AutoFire, ButtonB, true);
        output.SetAxis(AimAssist, AxisX, 10000);
        output.SetAxis(ControllerOutputService.PresetContributor, AxisX, 3000);
        output.SetAxis(AutoFire, AxisRx, -7000);

        output.ReleaseContributors(IntegrationPrefix);

        // Preset stays; every integration-owned contributor is gone and its unique controls release.
        Assert.True(output.GetButtonState(ButtonA));
        Assert.True(output.GetButtonState(ControllerOutputService.PresetContributor, ButtonA));
        Assert.False(output.GetButtonState(ButtonB));
        Assert.Equal((short)3000, output.GetAxisState(AxisX));
        Assert.Equal((short)0, output.GetAxisState(AxisRx));
        Assert.Equal(1, output.ActiveContributorCount);
        Assert.False(output.GetButtonState(AimAssist, ButtonA));
        Assert.False(output.GetButtonState(AutoFire, ButtonB));
    }

    [Fact]
    public void IntegrationContributor_RejectsBlankIdentifiers()
    {
        var output = new ControllerOutputService(new FakeVirtualGamepad(0));

        Assert.Throws<ArgumentException>(() => output.SetButton(" ", ButtonA, true));
        Assert.Throws<ArgumentException>(() => output.ReleaseContributor(""));
        Assert.Throws<ArgumentException>(() => output.ReleaseContributors(" "));
        Assert.Throws<ArgumentException>(() => output.SetAxis("", AxisX, 1000));
    }
}
