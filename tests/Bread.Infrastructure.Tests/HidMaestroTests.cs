namespace Bread.Infrastructure.Tests;

using HIDMaestro;
using Bread.Core.Domain;
using Bread.Core.Emulation;
using Bread.Infrastructure.HidMaestro;

public class HidMaestroTests
{
    private static readonly XboxButton[] AllXboxButtons =
    {
        XboxButton.Start,
        XboxButton.Back,
        XboxButton.LeftThumb,
        XboxButton.RightThumb,
        XboxButton.LeftBumper,
        XboxButton.RightBumper,
        XboxButton.Guide,
        XboxButton.A,
        XboxButton.B,
        XboxButton.X,
        XboxButton.Y
    };

    [Fact]
    public void NormalizeStickAxes_MapsFullRangeToUnitIntervalWithCorrectOrientation()
    {
        Assert.Equal(0f, HidMaestroStateMapper.NormalizeStickX(short.MinValue));
        Assert.Equal(1f, HidMaestroStateMapper.NormalizeStickX(short.MaxValue));
        Assert.Equal(0.5f, HidMaestroStateMapper.NormalizeStickX(0), precision: 4);

        // HID axes use 0 at the top: logical up (32767) is 0 and down (-32768) is 1.
        Assert.Equal(0f, HidMaestroStateMapper.NormalizeStickY(short.MaxValue));
        Assert.Equal(1f, HidMaestroStateMapper.NormalizeStickY(short.MinValue));
        Assert.Equal(0.5f, HidMaestroStateMapper.NormalizeStickY(0), precision: 4);
    }

    [Fact]
    public void NormalizeTrigger_MapsByteToUnitInterval()
    {
        Assert.Equal(0f, HidMaestroStateMapper.NormalizeTrigger(0));
        Assert.Equal(1f, HidMaestroStateMapper.NormalizeTrigger(255));
        Assert.Equal(128 / 255f, HidMaestroStateMapper.NormalizeTrigger(128));
    }

    [Fact]
    public void MapButtons_TranslatesEveryXboxButtonToHidMaestroFlag()
    {
        var map = new Dictionary<XboxButton, HMButton>
        {
            [XboxButton.Start] = HMButton.Start,
            [XboxButton.Back] = HMButton.Back,
            [XboxButton.LeftThumb] = HMButton.LeftStick,
            [XboxButton.RightThumb] = HMButton.RightStick,
            [XboxButton.LeftBumper] = HMButton.LeftBumper,
            [XboxButton.RightBumper] = HMButton.RightBumper,
            [XboxButton.Guide] = HMButton.Guide,
            [XboxButton.A] = HMButton.A,
            [XboxButton.B] = HMButton.B,
            [XboxButton.X] = HMButton.X,
            [XboxButton.Y] = HMButton.Y
        };

        Assert.Equal(HMButton.None, HidMaestroStateMapper.MapButtons(0));

        foreach (var (xboxButton, hidButton) in map)
        {
            var single = HidMaestroStateMapper.MapButtons((uint)xboxButton);
            Assert.Equal(hidButton, single);
        }

        var combinedMask = AllXboxButtons.Aggregate(0u, (mask, button) => mask | (uint)button);
        var all = HidMaestroStateMapper.MapButtons(combinedMask);
        Assert.Equal(
            HMButton.Start
                | HMButton.Back
                | HMButton.LeftStick
                | HMButton.RightStick
                | HMButton.LeftBumper
                | HMButton.RightBumper
                | HMButton.Guide
                | HMButton.A
                | HMButton.B
                | HMButton.X
                | HMButton.Y,
            all);

        // Bits that are not XboxButton flags are ignored.
        Assert.Equal(HMButton.A, HidMaestroStateMapper.MapButtons((uint)XboxButton.A | (1u << 20)));
    }

    [Theory]
    [InlineData(0, HMHat.None)]
    [InlineData((int)XboxDpadDirection.Up, HMHat.North)]
    [InlineData((int)(XboxDpadDirection.Up | XboxDpadDirection.Right), HMHat.NorthEast)]
    [InlineData((int)XboxDpadDirection.Right, HMHat.East)]
    [InlineData((int)(XboxDpadDirection.Down | XboxDpadDirection.Right), HMHat.SouthEast)]
    [InlineData((int)XboxDpadDirection.Down, HMHat.South)]
    [InlineData((int)(XboxDpadDirection.Down | XboxDpadDirection.Left), HMHat.SouthWest)]
    [InlineData((int)XboxDpadDirection.Left, HMHat.West)]
    [InlineData((int)(XboxDpadDirection.Up | XboxDpadDirection.Left), HMHat.NorthWest)]
    [InlineData((int)(XboxDpadDirection.Up | XboxDpadDirection.Down), HMHat.None)]
    [InlineData((int)(XboxDpadDirection.Left | XboxDpadDirection.Right), HMHat.None)]
    [InlineData(0xFF, HMHat.None)]
    public void MapHat_TranslatesDpadFlags(int dpad, HMHat expected)
    {
        Assert.Equal(expected, HidMaestroStateMapper.MapHat(dpad));
    }

    [Fact]
    public void CreateState_WithLoadedDefaultProfile_BuildsStandardAxesAndButtons()
    {
        using var context = new HMContext();
        var loaded = context.LoadDefaultProfiles();
        Assert.True(loaded > 0, "the bundled HIDMaestro profiles should load without a driver");

        var profile = context.GetProfile(HidMaestroBus.DefaultProfileId);
        Assert.NotNull(profile);

        var snapshot = new HidMaestroGamepadSnapshot(
            Buttons: (uint)(XboxButton.A | XboxButton.RightBumper | XboxButton.Start),
            LeftTrigger: 128,
            RightTrigger: 255,
            LeftX: short.MinValue,
            LeftY: short.MaxValue,
            RightX: short.MaxValue,
            RightY: short.MinValue,
            Dpad: (int)(XboxDpadDirection.Up | XboxDpadDirection.Right));

        var state = HidMaestroStateMapper.CreateState(profile, snapshot);

        Assert.NotNull(state.Axes);
        Assert.Equal(0f, state.Axes[HMAxis.X]);
        Assert.Equal(0f, state.Axes[HMAxis.Y]);
        Assert.Equal(1f, state.Axes[HMAxis.Rx]);
        Assert.Equal(1f, state.Axes[HMAxis.Ry]);
        Assert.Equal(128 / 255f, state.Axes[HMAxis.Vx], precision: 4);
        Assert.Equal(1f, state.Axes[HMAxis.Vy]);
        Assert.Equal(HMButton.A | HMButton.RightBumper | HMButton.Start, state.Buttons);
        Assert.Equal(HMHat.NorthEast, state.Hat);
    }

    [Fact]
    public void CreateState_RejectsNullProfile()
    {
        Assert.Throws<ArgumentNullException>(() =>
            HidMaestroStateMapper.CreateState(null!, default));
    }

    [Fact]
    public void GamepadState_MirrorsButtonsTriggersAxesAndDpad()
    {
        var state = new HidMaestroGamepadState();
        Assert.Equal(default, state.Snapshot());

        Assert.True(state.SetButtonState((uint)XboxButton.A, true));
        Assert.True(state.SetButtonState((uint)XboxButton.B, true));
        Assert.True(state.SetButtonState((uint)XboxButton.A, false));
        Assert.True(state.GetButtonState((uint)XboxButton.B));
        Assert.False(state.GetButtonState((uint)XboxButton.A));

        Assert.True(state.SetTriggerState((uint)XboxTrigger.Left, 200));
        Assert.True(state.SetTriggerState((uint)XboxTrigger.Right, 100));
        Assert.Equal((byte)200, state.GetTriggerState((uint)XboxTrigger.Left));
        Assert.Equal((byte)100, state.GetTriggerState((uint)XboxTrigger.Right));
        Assert.Equal((byte)0, state.GetTriggerState(999));

        state.SetAxisState((uint)XboxAxis.X, -1234);
        state.SetAxisState((uint)XboxAxis.Y, 2345);
        state.SetAxisState((uint)XboxAxis.Rx, 3456);
        state.SetAxisState((uint)XboxAxis.Ry, -4567);
        Assert.Equal((short)-1234, state.GetAxisState((uint)XboxAxis.X));
        Assert.Equal((short)2345, state.GetAxisState((uint)XboxAxis.Y));
        Assert.Equal((short)3456, state.GetAxisState((uint)XboxAxis.Rx));
        Assert.Equal((short)-4567, state.GetAxisState((uint)XboxAxis.Ry));
        Assert.Equal((short)0, state.GetAxisState(999));

        // Only the four D-pad direction bits are kept.
        state.SetDpadState(0x7F);
        Assert.Equal((int)(XboxDpadDirection.Up | XboxDpadDirection.Down | XboxDpadDirection.Left | XboxDpadDirection.Right), state.GetDpadState());
        state.SetDpadState((int)(XboxDpadDirection.Up | XboxDpadDirection.Right | (XboxDpadDirection)0x40));
        Assert.Equal((int)(XboxDpadDirection.Up | XboxDpadDirection.Right), state.GetDpadState());

        var snapshot = state.Snapshot();
        Assert.Equal((uint)XboxButton.B, snapshot.Buttons);
        Assert.Equal((byte)200, snapshot.LeftTrigger);
        Assert.Equal((byte)100, snapshot.RightTrigger);
        Assert.Equal((short)-1234, snapshot.LeftX);
        Assert.Equal((short)2345, snapshot.LeftY);
        Assert.Equal((short)3456, snapshot.RightX);
        Assert.Equal((short)-4567, snapshot.RightY);
        Assert.Equal((int)(XboxDpadDirection.Up | XboxDpadDirection.Right), snapshot.Dpad);

        state.Reset();
        Assert.Equal(default, state.Snapshot());
    }

    [Fact]
    public void GamepadState_ConcurrentButtonWrites_AreAllVisibleInSnapshot()
    {
        var state = new HidMaestroGamepadState();

        Parallel.ForEach(AllXboxButtons, button => state.SetButtonState((uint)button, true));
        var expectedMask = AllXboxButtons.Aggregate(0u, (mask, button) => mask | (uint)button);
        Assert.Equal(expectedMask, state.Snapshot().Buttons);

        Parallel.ForEach(AllXboxButtons, button => state.SetButtonState((uint)button, false));
        Assert.Equal(0u, state.Snapshot().Buttons);
    }

    [Fact]
    public void Gamepad_ConstructorsAndProperties_WorkWithoutADriver()
    {
        using var bus = new HidMaestroBus();
        Assert.Throws<ArgumentNullException>(() => new HidMaestroGamepad(1, null!));
        Assert.Throws<ArgumentException>(() => new HidMaestroGamepad(0, bus));
        Assert.Throws<ArgumentException>(() => new HidMaestroGamepad(5, bus));

        using var gamepad = new HidMaestroGamepad(2, bus);

        Assert.Equal(2u, gamepad.UserIndex);
        Assert.Equal("Virtual Xbox 360 Controller #2", gamepad.FriendlyName);
        Assert.False(gamepad.Exists);
        Assert.False(gamepad.IsOwned);
        Assert.Equal(0u, gamepad.LedNumber);
        Assert.Equal(TimeSpan.Zero, gamepad.ConnectionTime);

        var diagnostics = gamepad.Diagnostics;
        Assert.False(diagnostics.IsOwned);
        Assert.Equal(0, diagnostics.SubmittedStates);
        Assert.Equal(0, diagnostics.PumpFailures);
        Assert.Null(diagnostics.LastSubmitUtc);
        Assert.Equal(TimeSpan.Zero, diagnostics.ConnectionTime);

        gamepad.LedNumber = 3;
        Assert.Equal(3u, gamepad.LedNumber);
        Assert.Equal("Virtual Xbox 360 Controller #2 [Led #3]", gamepad.FriendlyName);

        gamepad.LedNumber = 0;
        Assert.Equal("Virtual Xbox 360 Controller #2", gamepad.FriendlyName);

        gamepad.LedNumber = 9;
        Assert.Equal("Virtual Xbox 360 Controller #2", gamepad.FriendlyName);
    }

    [Fact]
    public void Gamepad_StateAccessors_ValidateArgumentsAndMirrorWhenUnowned()
    {
        using var bus = new HidMaestroBus();
        using var gamepad = new HidMaestroGamepad(1, bus);

        // Calls before plug-in do not throw but return false and leave the mirrored state untouched.
        Assert.False(gamepad.SetButtonState((uint)XboxButton.A, true));
        Assert.False(gamepad.GetButtonState((uint)XboxButton.A));
        Assert.False(gamepad.SetButtonState((uint)0x80000000, true));
        Assert.False(gamepad.SetTriggerState((uint)XboxTrigger.Left, 100));
        Assert.Equal((byte)0, gamepad.GetTriggerState((uint)XboxTrigger.Left));
        Assert.False(gamepad.SetTriggerState(123, 50));
        Assert.False(gamepad.SetAxisState((uint)XboxAxis.X, 123));
        Assert.Equal((short)0, gamepad.GetAxisState((uint)XboxAxis.X));
        Assert.False(gamepad.SetAxisState(999, 1));
        Assert.False(gamepad.SetDpadState((int)XboxDpadDirection.Up));
        Assert.Equal(0, gamepad.GetDpadState());

        Assert.Throws<InvalidOperationException>(() => gamepad.GetButtonState(0x80000000));
        Assert.Throws<InvalidOperationException>(() => gamepad.GetTriggerState(123));
        Assert.Throws<InvalidOperationException>(() => gamepad.GetAxisState(999));
        Assert.Throws<InvalidOperationException>(() => gamepad.GetCustomFunctionState(0));
        Assert.Throws<InvalidOperationException>(() => gamepad.SetCustomFunctionState(0, true));

        Assert.False(gamepad.GetCustomFunctionState((uint)XboxCustomFunction.Button_A));
        Assert.False(gamepad.SetCustomFunctionState((uint)XboxCustomFunction.Button_A, true));
        Assert.False(gamepad.GetCustomFunctionState((uint)XboxCustomFunction.Button_A));

        Assert.False(gamepad.SetCustomFunctionState((uint)XboxCustomFunction.Axis_X_Max, true));
        Assert.Equal((short)0, gamepad.GetAxisState((uint)XboxAxis.X));
        Assert.False(gamepad.GetCustomFunctionState((uint)XboxCustomFunction.Axis_X_Max));

        Assert.False(gamepad.Unplug(true));
        Assert.False(gamepad.Unplug(false));
    }

    [Fact]
    public void Gamepad_Dispose_ReleasesStateAndRejectsFurtherUse()
    {
        using var bus = new HidMaestroBus();
        var gamepad = new HidMaestroGamepad(1, bus);

        gamepad.Dispose();
        gamepad.Dispose();

        Assert.False(gamepad.Exists);
        Assert.False(gamepad.IsOwned);
        Assert.False(gamepad.SetButtonState((uint)XboxButton.A, true));
        Assert.False(gamepad.SetTriggerState((uint)XboxTrigger.Left, 10));
        Assert.False(gamepad.SetAxisState((uint)XboxAxis.X, 10));
        Assert.False(gamepad.SetDpadState(1));
        Assert.Throws<ObjectDisposedException>(() => gamepad.PlugIn());
    }

    [Fact]
    public void OutputTester_AppliesDeterministicPatternsCyclically()
    {
        var gamepad = new TestVirtualGamepad();

        Assert.Equal(4, HidMaestroOutputTester.PatternCount);
        Assert.Contains("Neutral", HidMaestroOutputTester.DescribePattern(0));
        Assert.Contains("Left side", HidMaestroOutputTester.DescribePattern(1));
        Assert.Contains("Right side", HidMaestroOutputTester.DescribePattern(2));
        Assert.Contains("All buttons", HidMaestroOutputTester.DescribePattern(3));

        // Pattern 1: left side.
        HidMaestroOutputTester.ApplyPattern(gamepad, 1);
        Assert.True(gamepad.GetButtonState((uint)XboxButton.A));
        Assert.True(gamepad.GetButtonState((uint)XboxButton.LeftBumper));
        Assert.True(gamepad.GetButtonState((uint)XboxButton.LeftThumb));
        Assert.False(gamepad.GetButtonState((uint)XboxButton.B));
        Assert.False(gamepad.GetButtonState((uint)XboxButton.RightBumper));
        Assert.Equal(byte.MaxValue, gamepad.GetTriggerState((uint)XboxTrigger.Left));
        Assert.Equal((byte)0, gamepad.GetTriggerState((uint)XboxTrigger.Right));
        Assert.Equal((short)XboxAxisPosition.Min, gamepad.GetAxisState((uint)XboxAxis.X));
        Assert.Equal((short)XboxAxisPosition.Max, gamepad.GetAxisState((uint)XboxAxis.Y));
        Assert.Equal((short)XboxAxisPosition.Center, gamepad.GetAxisState((uint)XboxAxis.Rx));
        Assert.Equal((short)XboxAxisPosition.Center, gamepad.GetAxisState((uint)XboxAxis.Ry));
        Assert.Equal((int)(XboxDpadDirection.Up | XboxDpadDirection.Left), gamepad.GetDpadState());

        // Pattern 2 resets the previous pattern first.
        HidMaestroOutputTester.ApplyPattern(gamepad, 2);
        Assert.False(gamepad.GetButtonState((uint)XboxButton.A));
        Assert.True(gamepad.GetButtonState((uint)XboxButton.B));
        Assert.True(gamepad.GetButtonState((uint)XboxButton.RightBumper));
        Assert.True(gamepad.GetButtonState((uint)XboxButton.RightThumb));
        Assert.Equal((byte)0, gamepad.GetTriggerState((uint)XboxTrigger.Left));
        Assert.Equal(byte.MaxValue, gamepad.GetTriggerState((uint)XboxTrigger.Right));
        Assert.Equal((short)XboxAxisPosition.Center, gamepad.GetAxisState((uint)XboxAxis.X));
        Assert.Equal((short)XboxAxisPosition.Center, gamepad.GetAxisState((uint)XboxAxis.Y));
        Assert.Equal((short)XboxAxisPosition.Max, gamepad.GetAxisState((uint)XboxAxis.Rx));
        Assert.Equal((short)XboxAxisPosition.Min, gamepad.GetAxisState((uint)XboxAxis.Ry));
        Assert.Equal((int)(XboxDpadDirection.Down | XboxDpadDirection.Right), gamepad.GetDpadState());

        // Pattern 3: every button and both triggers.
        HidMaestroOutputTester.ApplyPattern(gamepad, 3);
        foreach (var button in AllXboxButtons)
        {
            Assert.True(gamepad.GetButtonState((uint)button), $"{button} should be pressed");
        }

        Assert.Equal(byte.MaxValue, gamepad.GetTriggerState((uint)XboxTrigger.Left));
        Assert.Equal(byte.MaxValue, gamepad.GetTriggerState((uint)XboxTrigger.Right));
        Assert.Equal((short)XboxAxisPosition.Max, gamepad.GetAxisState((uint)XboxAxis.X));
        Assert.Equal((short)XboxAxisPosition.Min, gamepad.GetAxisState((uint)XboxAxis.Y));
        Assert.Equal((short)XboxAxisPosition.Min, gamepad.GetAxisState((uint)XboxAxis.Rx));
        Assert.Equal((short)XboxAxisPosition.Max, gamepad.GetAxisState((uint)XboxAxis.Ry));
        Assert.Equal((int)XboxDpadDirection.Off, gamepad.GetDpadState());

        // Pattern 0 and any multiple of 4 are neutral.
        HidMaestroOutputTester.ApplyPattern(gamepad, 0);
        foreach (var button in AllXboxButtons)
        {
            Assert.False(gamepad.GetButtonState((uint)button), $"{button} should be released");
        }

        Assert.Equal(byte.MinValue, gamepad.GetTriggerState((uint)XboxTrigger.Left));
        Assert.Equal((byte)0, gamepad.GetTriggerState((uint)XboxTrigger.Right));
        Assert.Equal((short)0, gamepad.GetAxisState((uint)XboxAxis.X));
        Assert.Equal((int)0, gamepad.GetDpadState());

        HidMaestroOutputTester.ApplyPattern(gamepad, 7);
        Assert.True(gamepad.GetButtonState((uint)XboxButton.A));
        HidMaestroOutputTester.ApplyPattern(gamepad, -1);
        Assert.True(gamepad.GetButtonState((uint)XboxButton.X));

        HidMaestroOutputTester.Reset(gamepad);
        foreach (var button in AllXboxButtons)
        {
            Assert.False(gamepad.GetButtonState((uint)button), $"{button} should be released after reset");
        }

        Assert.Equal((int)XboxDpadDirection.Off, gamepad.GetDpadState());
        Assert.Throws<ArgumentNullException>(() => HidMaestroOutputTester.ApplyPattern(null!, 1));
        Assert.Throws<ArgumentNullException>(() => HidMaestroOutputTester.Reset(null!));
    }

    [Fact]
    public void Bus_ValidatesArgumentsAndExposesSettingsWithoutCreatingNativeContext()
    {
        Assert.Throws<ArgumentNullException>(() => new HidMaestroBus(profileId: null!));
        Assert.Throws<ArgumentException>(() => new HidMaestroBus(profileId: " "));

        using var bus = new HidMaestroBus(profileId: "custom-profile", identityPrefix: " ");
        Assert.Equal("custom-profile", bus.ProfileId);
        Assert.Equal(4, bus.MaxControllers);
        Assert.Equal(4, bus.EmptySlotsCount);
        Assert.IsAssignableFrom<IXInputBus>(bus);

        Assert.Throws<ArgumentException>(() => bus.CreateGamepad(0));
        Assert.Throws<ArgumentException>(() => bus.CreateGamepad(5));

        var factory = bus.CreateGamepadFactory();
        var gamepad = factory(4);
        try
        {
            Assert.IsType<HidMaestroGamepad>(gamepad);
            Assert.Equal(4u, gamepad.UserIndex);
            Assert.Equal("Virtual Xbox 360 Controller #4", gamepad.FriendlyName);
            Assert.False(gamepad.Exists);
        }
        finally
        {
            (gamepad as IDisposable)?.Dispose();
        }

        bus.ClearAllTags();
        bus.ClearTagForLed(3);
        bus.Dispose();
        bus.Dispose();

        Assert.Throws<ObjectDisposedException>(() => bus.CreateGamepad(1));
        Assert.Throws<ObjectDisposedException>(() => bus.InstallDriver());
        Assert.Equal(4, bus.EmptySlotsCount);
    }
}
