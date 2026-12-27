namespace Bread.Core.Tests;

using Bread.Core.Domain;
using Bread.Core.Input;
using Bread.Core.Preset;

public class ContractValueTests
{
    [Fact]
    public void NumericContracts_MatchLegacyNativeAndPersistedValues()
    {
        Assert.Equal(0x0001u, (uint)XboxAxis.X);
        Assert.Equal(0x0002u, (uint)XboxAxis.Y);
        Assert.Equal(0x0004u, (uint)XboxAxis.Rx);
        Assert.Equal(0x0008u, (uint)XboxAxis.Ry);

        Assert.Equal(0x10000u, (uint)XboxTrigger.Left);
        Assert.Equal(0x20000u, (uint)XboxTrigger.Right);

        Assert.Equal(0x0010u, (uint)XboxButton.Start);
        Assert.Equal(0x0020u, (uint)XboxButton.Back);
        Assert.Equal(0x0040u, (uint)XboxButton.LeftThumb);
        Assert.Equal(0x0080u, (uint)XboxButton.RightThumb);
        Assert.Equal(0x0100u, (uint)XboxButton.LeftBumper);
        Assert.Equal(0x0200u, (uint)XboxButton.RightBumper);
        Assert.Equal(0x0400u, (uint)XboxButton.Guide);
        Assert.Equal(0x1000u, (uint)XboxButton.A);
        Assert.Equal(0x2000u, (uint)XboxButton.B);
        Assert.Equal(0x4000u, (uint)XboxButton.X);
        Assert.Equal(0x8000u, (uint)XboxButton.Y);

        Assert.Equal((short)-32768, (short)XboxAxisPosition.Min);
        Assert.Equal((short)0, (short)XboxAxisPosition.Center);
        Assert.Equal((short)32767, (short)XboxAxisPosition.Max);

        Assert.Equal(0x1, (int)XboxDpadDirection.Up);
        Assert.Equal(0x2, (int)XboxDpadDirection.Down);
        Assert.Equal(0x4, (int)XboxDpadDirection.Left);
        Assert.Equal(0x8, (int)XboxDpadDirection.Right);

        Assert.Equal(0x0001u, (uint)XboxCustomFunction.Dpad_Up);
        Assert.Equal(0x0008u, (uint)XboxCustomFunction.Dpad_Right);
        Assert.Equal(0x0010u, (uint)XboxCustomFunction.Button_Start);
        Assert.Equal(0x0400u, (uint)XboxCustomFunction.Button_Guide);
        Assert.Equal(0x1000u, (uint)XboxCustomFunction.Button_A);
        Assert.Equal(0x8000u, (uint)XboxCustomFunction.Button_Y);
        Assert.Equal(0x0010000u, (uint)XboxCustomFunction.Left_Trigger);
        Assert.Equal(0x0020000u, (uint)XboxCustomFunction.Right_Trigger);
        Assert.Equal(0x0100000u, (uint)XboxCustomFunction.Axis_X_Min);
        Assert.Equal(0x0200000u, (uint)XboxCustomFunction.Axis_X_Max);
        Assert.Equal(0x0400000u, (uint)XboxCustomFunction.Axis_Y_Min);
        Assert.Equal(0x0800000u, (uint)XboxCustomFunction.Axis_Y_Max);
        Assert.Equal(0x1000000u, (uint)XboxCustomFunction.Axis_Rx_Min);
        Assert.Equal(0x2000000u, (uint)XboxCustomFunction.Axis_Rx_Max);
        Assert.Equal(0x4000000u, (uint)XboxCustomFunction.Axis_Ry_Min);
        Assert.Equal(0x8000000u, (uint)XboxCustomFunction.Axis_Ry_Max);

        Assert.Equal(0x00, (ushort)KeyState.Down);
        Assert.Equal(0x01, (ushort)KeyState.Up);
        Assert.Equal(0x02, (ushort)KeyState.E0);
        Assert.Equal(0x04, (ushort)KeyState.E1);
        Assert.Equal(0x08, (ushort)KeyState.TermsrvSetLED);
        Assert.Equal(0x10, (ushort)KeyState.TermsrvShadow);
        Assert.Equal(0x20, (ushort)KeyState.TermsrvVKPacket);

        Assert.Equal(0, (int)FunctionType.Button);
        Assert.Equal(1, (int)FunctionType.Trigger);
        Assert.Equal(2, (int)FunctionType.Axis);
        Assert.Equal(3, (int)FunctionType.Dpad);
        Assert.Equal(4, (int)FunctionType.Custom);

        Assert.Equal(0, (int)SlotInvalidationReason.None);
        Assert.Equal(1, (int)SlotInvalidationReason.VirtualBus_Not_Installed);
        Assert.Equal(2, (int)SlotInvalidationReason.Additional_Drivers_Not_Installed);
        Assert.Equal(3, (int)SlotInvalidationReason.VirtualBus_Full);
        Assert.Equal(4, (int)SlotInvalidationReason.Controller_Already_Plugged_In);
        Assert.Equal(5, (int)SlotInvalidationReason.Controller_In_Use);
        Assert.Equal(6, (int)SlotInvalidationReason.Keyboard_Unplugged);
        Assert.Equal(7, (int)SlotInvalidationReason.Mouse_Unplugged);
        Assert.Equal(8, (int)SlotInvalidationReason.Presets_Parse_Failed);
        Assert.Equal(9, (int)SlotInvalidationReason.Controller_Plug_In_Failed);
        Assert.Equal(10, (int)SlotInvalidationReason.XinputBus_Full);
        Assert.Equal(11, (int)SlotInvalidationReason.Controller_Unplugged);
        Assert.Equal(12, (int)SlotInvalidationReason.No_Input_Device_Selected);
    }

    [Fact]
    public void AllCustomFunctionValues_AreHandledByHelper()
    {
        foreach (var function in Enum.GetValues<XboxCustomFunction>())
        {
            var type = CustomFunctionHelper.GetFunctionType(function);
            Assert.True(Enum.IsDefined(typeof(FunctionType), type));

            switch (type)
            {
                case FunctionType.Button:
                    Assert.Equal((XboxButton)function, CustomFunctionHelper.GetXboxButton(function));
                    Assert.Equal(CustomFunctionHelper.GetFunction(CustomFunctionHelper.GetXboxButton(function)), function);
                    break;
                case FunctionType.Trigger:
                    Assert.Equal((XboxTrigger)function, CustomFunctionHelper.GetXboxTrigger(function));
                    break;
                case FunctionType.Dpad:
                    Assert.Equal((XboxDpadDirection)function, CustomFunctionHelper.GetDpadDirection(function));
                    break;
                case FunctionType.Axis:
                    var axis = CustomFunctionHelper.GetXboxAxis(function, out var position);
                    Assert.True(Enum.IsDefined(typeof(XboxAxis), axis));
                    Assert.Contains(position, new[] { XboxAxisPosition.Min, XboxAxisPosition.Max });
                    break;
                default:
                    Assert.Fail($"Unexpected function type {type} for {function}.");
                    break;
            }
        }
    }
}

public class KeysHelperTests
{
    [Theory]
    [InlineData(InputKey.MouseWheelUp, true, false, false)]
    [InlineData(InputKey.MouseWheelDown, true, false, false)]
    [InlineData(InputKey.MouseWheelLeft, true, false, false)]
    [InlineData(InputKey.MouseWheelRight, true, false, false)]
    [InlineData(InputKey.MouseMoveLeft, false, true, false)]
    [InlineData(InputKey.MouseMoveRight, false, true, false)]
    [InlineData(InputKey.MouseMoveUp, false, true, false)]
    [InlineData(InputKey.MouseMoveDown, false, true, false)]
    [InlineData(InputKey.MouseLeftButton, false, false, true)]
    [InlineData(InputKey.MouseRightButton, false, false, true)]
    [InlineData(InputKey.MouseMiddleButton, false, false, true)]
    [InlineData(InputKey.MouseExtraLeft, false, false, true)]
    [InlineData(InputKey.MouseExtraRight, false, false, true)]
    [InlineData(InputKey.S, false, false, false)]
    public void MouseKeyClassification_MatchesLegacyBehavior(
        InputKey key,
        bool isWheel,
        bool isMove,
        bool isClick)
    {
        Assert.Equal(isWheel, KeysHelper.IsMouseWheelKey(key));
        Assert.Equal(isMove, KeysHelper.IsMouseMoveKey(key));
        Assert.Equal(isClick, KeysHelper.IsMouseClickKey(key));
    }

    [Theory]
    [InlineData(InputKey.Q, InputKey.MediaPreviousTrack)]
    [InlineData(InputKey.G, InputKey.MediaPlayPause)]
    [InlineData(InputKey.P, InputKey.MediaNextTrack)]
    [InlineData(InputKey.B, InputKey.VolumeUp)]
    [InlineData(InputKey.C, InputKey.VolumeDown)]
    [InlineData(InputKey.D, InputKey.VolumeMute)]
    [InlineData(InputKey.Numpad0, InputKey.Insert)]
    [InlineData(InputKey.Numpad1, InputKey.End)]
    [InlineData(InputKey.Numpad2, InputKey.Down)]
    [InlineData(InputKey.Numpad3, InputKey.PageDown)]
    [InlineData(InputKey.Numpad4, InputKey.Left)]
    [InlineData(InputKey.Numpad6, InputKey.Right)]
    [InlineData(InputKey.Numpad7, InputKey.Home)]
    [InlineData(InputKey.Numpad8, InputKey.Up)]
    [InlineData(InputKey.Numpad9, InputKey.PageUp)]
    [InlineData(InputKey.NumpadAsterisk, InputKey.PrintScreen)]
    [InlineData(InputKey.NumpadDelete, InputKey.Delete)]
    [InlineData(InputKey.LeftControl, InputKey.RightControl)]
    [InlineData(InputKey.LeftAlt, InputKey.RightAlt)]
    [InlineData(InputKey.Menu, InputKey.Menu)]
    [InlineData((InputKey)120, InputKey.Oem13)]
    [InlineData(InputKey.E, InputKey.Oem2)]
    [InlineData(InputKey.I, InputKey.Oem3)]
    [InlineData((InputKey)95, InputKey.Oem5)]
    [InlineData(InputKey.Nine, InputKey.Oem6)]
    [InlineData(InputKey.M, InputKey.Oem7)]
    [InlineData(InputKey.LeftWindows, InputKey.LeftWindows)]
    [InlineData((InputKey)110, InputKey.Oem4)]
    [InlineData(InputKey.LeftShift, InputKey.ShiftModifier)]
    [InlineData(InputKey.ScrollLock, InputKey.Break)]
    [InlineData(InputKey.Escape, InputKey.Oem0)]
    [InlineData(InputKey.ForwardSlashQuestionMark, InputKey.NumpadDivide)]
    [InlineData(InputKey.RightWindows, InputKey.RightWindows)]
    [InlineData(InputKey.Enter, InputKey.NumpadEnter)]
    public void GetCorrectedKey_E0Mappings_MatchLegacy(InputKey raw, InputKey expected)
    {
        Assert.Equal(expected, KeysHelper.GetCorrectedKey(raw, KeyState.E0 | KeyState.Down));
        Assert.Equal(expected, KeysHelper.GetCorrectedKey(raw, KeyState.E0 | KeyState.Up));
    }

    [Theory]
    [InlineData(KeyState.Down)]
    [InlineData(KeyState.Up)]
    public void GetCorrectedKey_PlainDownUp_ReturnsSameKey(KeyState state)
    {
        Assert.Equal(InputKey.Q, KeysHelper.GetCorrectedKey(InputKey.Q, state));
        Assert.Equal(InputKey.Left, KeysHelper.GetCorrectedKey(InputKey.Left, state));
    }

    [Theory]
    [InlineData(KeyState.E1 | KeyState.Down)]
    [InlineData(KeyState.E1 | KeyState.Up)]
    public void GetCorrectedKey_E1LeftControl_IsPause(KeyState state)
    {
        Assert.Equal(InputKey.Pause, KeysHelper.GetCorrectedKey(InputKey.LeftControl, state));
    }

    [Fact]
    public void GetCorrectedKey_UnknownCombinations_ReturnUnknown()
    {
        // KeyState.Down is 0, so E0 alone is the same flags value as E0 + KeyDown.
        Assert.Equal(InputKey.MediaPreviousTrack, KeysHelper.GetCorrectedKey(InputKey.Q, KeyState.E0));
        Assert.Equal(InputKey.Unknown, KeysHelper.GetCorrectedKey(InputKey.A, KeyState.E0 | KeyState.Down));
        Assert.Equal(InputKey.Unknown, KeysHelper.GetCorrectedKey(InputKey.A, KeyState.E1 | KeyState.Down));
        Assert.Equal(InputKey.Unknown, KeysHelper.GetCorrectedKey(InputKey.A, KeyState.E0 | KeyState.E1));
        Assert.Equal(InputKey.Unknown, KeysHelper.GetCorrectedKey(InputKey.Q, KeyState.E1 | KeyState.Down));
        Assert.Equal(InputKey.Unknown, KeysHelper.GetCorrectedKey(InputKey.Q, KeyState.E1 | KeyState.Up));
        Assert.Equal(InputKey.Unknown, KeysHelper.GetCorrectedKey(InputKey.Q, KeyState.E0 | KeyState.E1 | KeyState.Down));
    }
}
