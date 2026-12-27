namespace Bread.Core.Preset;

using System;
using Bread.Core.Domain;
using Bread.Core.Emulation;

public static class CustomFunctionHelper
{
    /// <summary>
    /// Applies the state of a custom function to a virtual gamepad.
    /// Releasing an axis function centers the axis; releasing a D-pad direction clears it.
    /// </summary>
    public static bool SetFunctionState(IVirtualGamepad gamepad, XboxCustomFunction function, bool newState)
    {
        ArgumentNullException.ThrowIfNull(gamepad);

        return GetFunctionType(function) switch
        {
            FunctionType.Button => gamepad.SetButtonState((uint)GetXboxButton(function), newState),

            FunctionType.Axis => gamepad.SetAxisState(
                (uint)GetXboxAxis(function, out var position),
                newState ? (short)position : (short)XboxAxisPosition.Center),

            FunctionType.Dpad => gamepad.SetDpadState(
                newState ? (int)GetDpadDirection(function) : (int)XboxDpadDirection.Off),

            FunctionType.Trigger => gamepad.SetTriggerState(
                (uint)GetXboxTrigger(function),
                newState ? byte.MaxValue : byte.MinValue),

            _ => throw new NotImplementedException($"Not implemented custom function: {function}")
        };
    }

    public static FunctionType GetFunctionType(XboxCustomFunction function)
    {
        return function switch
        {
            XboxCustomFunction.Button_Guide
            or XboxCustomFunction.Button_A
            or XboxCustomFunction.Button_B
            or XboxCustomFunction.Button_X
            or XboxCustomFunction.Button_Y
            or XboxCustomFunction.Left_Bumper
            or XboxCustomFunction.Right_Bumper
            or XboxCustomFunction.Button_Back
            or XboxCustomFunction.Button_Start
            or XboxCustomFunction.Left_Thumb
            or XboxCustomFunction.Right_Thumb => FunctionType.Button,

            XboxCustomFunction.Left_Trigger or XboxCustomFunction.Right_Trigger => FunctionType.Trigger,

            XboxCustomFunction.Dpad_Up or XboxCustomFunction.Dpad_Down
            or XboxCustomFunction.Dpad_Left or XboxCustomFunction.Dpad_Right => FunctionType.Dpad,

            XboxCustomFunction.Axis_X_Min or XboxCustomFunction.Axis_X_Max
            or XboxCustomFunction.Axis_Y_Min or XboxCustomFunction.Axis_Y_Max
            or XboxCustomFunction.Axis_Rx_Min or XboxCustomFunction.Axis_Rx_Max
            or XboxCustomFunction.Axis_Ry_Min or XboxCustomFunction.Axis_Ry_Max => FunctionType.Axis,

            _ => throw new NotImplementedException($"Not implemented custom function: {function}")
        };
    }

    public static XboxButton GetXboxButton(XboxCustomFunction function)
    {
        if (GetFunctionType(function) != FunctionType.Button)
            throw new InvalidOperationException("Passed function's control type is not button type");
        return (XboxButton)(int)function;
    }

    public static XboxDpadDirection GetDpadDirection(XboxCustomFunction function)
    {
        if (GetFunctionType(function) != FunctionType.Dpad)
            throw new InvalidOperationException("Passed function's control type is not dpad type");
        return (XboxDpadDirection)(int)function;
    }

    public static XboxTrigger GetXboxTrigger(XboxCustomFunction function)
    {
        if (GetFunctionType(function) != FunctionType.Trigger)
            throw new InvalidOperationException("Passed function's control type is not trigger type");
        return (XboxTrigger)(int)function;
    }

    public static XboxAxis GetXboxAxis(XboxCustomFunction function, out XboxAxisPosition position)
    {
        if (GetFunctionType(function) != FunctionType.Axis)
            throw new InvalidOperationException("Passed function's control type is not axis type");

        (XboxAxis axis, XboxAxisPosition pos) = function switch
        {
            XboxCustomFunction.Axis_X_Min => (XboxAxis.X, XboxAxisPosition.Min),
            XboxCustomFunction.Axis_X_Max => (XboxAxis.X, XboxAxisPosition.Max),
            XboxCustomFunction.Axis_Y_Min => (XboxAxis.Y, XboxAxisPosition.Min),
            XboxCustomFunction.Axis_Y_Max => (XboxAxis.Y, XboxAxisPosition.Max),
            XboxCustomFunction.Axis_Rx_Min => (XboxAxis.Rx, XboxAxisPosition.Min),
            XboxCustomFunction.Axis_Rx_Max => (XboxAxis.Rx, XboxAxisPosition.Max),
            XboxCustomFunction.Axis_Ry_Min => (XboxAxis.Ry, XboxAxisPosition.Min),
            XboxCustomFunction.Axis_Ry_Max => (XboxAxis.Ry, XboxAxisPosition.Max),
            _ => throw new NotImplementedException()
        };

        position = pos;
        return axis;
    }

    public static XboxCustomFunction GetFunction(XboxButton button)
    {
        return button switch
        {
            XboxButton.Start => XboxCustomFunction.Button_Start,
            XboxButton.Back => XboxCustomFunction.Button_Back,
            XboxButton.LeftThumb => XboxCustomFunction.Left_Thumb,
            XboxButton.RightThumb => XboxCustomFunction.Right_Thumb,
            XboxButton.LeftBumper => XboxCustomFunction.Left_Bumper,
            XboxButton.RightBumper => XboxCustomFunction.Right_Bumper,
            XboxButton.Guide => XboxCustomFunction.Button_Guide,
            XboxButton.A => XboxCustomFunction.Button_A,
            XboxButton.B => XboxCustomFunction.Button_B,
            XboxButton.X => XboxCustomFunction.Button_X,
            XboxButton.Y => XboxCustomFunction.Button_Y,
            _ => throw new NotImplementedException($"Not implemented xbox button: {button}")
        };
    }
}