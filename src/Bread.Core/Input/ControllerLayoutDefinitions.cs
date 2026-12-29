namespace Bread.Core.Input;

/// <summary>
/// Factory for the Xbox-style controller layout definition.
/// </summary>
/// <remarks>
/// Uses stable semantic control IDs. Positions are in abstract layout units
/// within a normalized view box; the WPF renderer scales them to the
/// available space.
/// </remarks>
public static class XboxControllerLayout
{
    public const string LayoutId = "xbox";
    public const string DisplayName = "Xbox Controller";
    public const string ControllerFamily = "Xbox";

    public static ControllerLayoutDefinition Create()
    {
        var controls = new List<ControllerVisualControlDefinition>();

        // D-pad (left side)
        Add(controls, "dpad_up", "Pad.DPadUp", "D-pad Up", ControllerControlType.DpadDirection, 2.75, 5.5, 0.6, 0.6);
        Add(controls, "dpad_down", "Pad.DPadDown", "D-pad Down", ControllerControlType.DpadDirection, 2.75, 7.25, 0.6, 0.6);
        Add(controls, "dpad_left", "Pad.DPadLeft", "D-pad Left", ControllerControlType.DpadDirection, 2.0, 6.375, 0.6, 0.6);
        Add(controls, "dpad_right", "Pad.DPadRight", "D-pad Right", ControllerControlType.DpadDirection, 3.5, 6.375, 0.6, 0.6);

        // Left stick
        Add(controls, "left_stick", "Pad.LeftStick", "Left Stick", ControllerControlType.Stick, 3.25, 4.5, 1.1, 1.1,
            axisPair: new ControllerControl("left_stick_x", "Pad.LeftStickX", "Left Stick X", ControllerControlType.Stick),
            axisPairY: new ControllerControl("left_stick_y", "Pad.LeftStickY", "Left Stick Y", ControllerControlType.Stick));

        // Face buttons (right side, diamond layout)
        Add(controls, "face_a", "Pad.FaceSouth", "A", ControllerControlType.FaceButton, 6.25, 6.0, 0.65, 0.65);
        Add(controls, "face_b", "Pad.FaceEast", "B", ControllerControlType.FaceButton, 7.0, 6.75, 0.65, 0.65);
        Add(controls, "face_x", "Pad.FaceWest", "X", ControllerControlType.FaceButton, 5.5, 6.75, 0.65, 0.65);
        Add(controls, "face_y", "Pad.FaceNorth", "Y", ControllerControlType.FaceButton, 6.25, 7.5, 0.65, 0.65);

        // Shoulder buttons (top)
        Add(controls, "left_bumper", "Pad.LeftShoulder", "LB", ControllerControlType.ShoulderButton, 1.75, 1.5, 0.8, 0.45, isLeftSide: true);
        Add(controls, "right_bumper", "Pad.RightShoulder", "RB", ControllerControlType.ShoulderButton, 7.25, 1.5, 0.8, 0.45);

        // Triggers (top, deeper)
        Add(controls, "left_trigger", "Pad.LeftTrigger", "LT", ControllerControlType.Trigger, 1.0, 0.75, 1.1, 0.5, isLeftSide: true);
        Add(controls, "right_trigger", "Pad.RightTrigger", "RT", ControllerControlType.Trigger, 8.0, 0.75, 1.1, 0.5);

        // Menu buttons (center)
        Add(controls, "view", "Pad.MenuBack", "View", ControllerControlType.MenuButton, 3.5, 3.25, 0.5, 0.5);
        Add(controls, "menu", "Pad.MenuStart", "Menu", ControllerControlType.MenuButton, 5.5, 3.25, 0.5, 0.5);

        // System buttons
        Add(controls, "guide", "Pad.SystemGuide", "Xbox", ControllerControlType.SystemButton, 5.5, 2.25, 0.6, 0.6);

        // Stick clicks
        Add(controls, "left_stick_click", "Pad.LeftStickClick", "LS", ControllerControlType.StickClick, 3.25, 4.5, 1.1, 1.1);
        Add(controls, "right_stick_click", "Pad.RightStickClick", "RS", ControllerControlType.StickClick, 6.75, 6.375, 1.1, 1.1);

        // Right stick
        Add(controls, "right_stick", "Pad.RightStick", "Right Stick", ControllerControlType.Stick, 6.75, 6.375, 1.1, 1.1,
            axisPair: new ControllerControl("right_stick_x", "Pad.RightStickX", "Right Stick X", ControllerControlType.Stick),
            axisPairY: new ControllerControl("right_stick_y", "Pad.RightStickY", "Right Stick Y", ControllerControlType.Stick));

        return new ControllerLayoutDefinition(
            LayoutId,
            DisplayName,
            ControllerFamily,
            "xbox-controller.svg",
            viewBoxWidth: 10.0,
            viewBoxHeight: 9.0,
            controls: controls);
    }

    private static void Add(
        List<ControllerVisualControlDefinition> controls,
        string controlId,
        string semanticId,
        string displayLabel,
        ControllerControlType controlType,
        double centerX,
        double centerY,
        double radiusX,
        double radiusY,
        ControllerControl? axisPair = null,
        ControllerControl? axisPairY = null,
        bool isLeftSide = false)
    {
        controls.Add(new ControllerVisualControlDefinition(
            controlId,
            controlId,
            semanticId,
            displayLabel,
            controlType,
            centerX,
            centerY,
            radiusX,
            radiusY,
            axisPair,
            axisPairY,
            isLeftSide));
    }
}

/// <summary>
/// Factory for the Sony DualSense controller layout definition.
/// </summary>
public static class DualSenseControllerLayout
{
    public const string LayoutId = "dualsense";
    public const string DisplayName = "DualSense Controller";
    public const string ControllerFamily = "PlayStation";

    public static ControllerLayoutDefinition Create()
    {
        var controls = new List<ControllerVisualControlDefinition>();

        // D-pad (left side)
        Add(controls, "dpad_up", "Pad.DPadUp", "▲", ControllerControlType.DpadDirection, 2.25, 5.75, 0.6, 0.6);
        Add(controls, "dpad_down", "Pad.DPadDown", "▼", ControllerControlType.DpadDirection, 2.25, 7.5, 0.6, 0.6);
        Add(controls, "dpad_left", "Pad.DPadLeft", "◀", ControllerControlType.DpadDirection, 1.5, 6.625, 0.6, 0.6);
        Add(controls, "dpad_right", "Pad.DPadRight", "▶", ControllerControlType.DpadDirection, 3.0, 6.625, 0.6, 0.6);

        // Left stick
        Add(controls, "left_stick", "Pad.LeftStick", "L3", ControllerControlType.Stick, 2.75, 4.75, 1.1, 1.1,
            axisPair: new ControllerControl("left_stick_x", "Pad.LeftStickX", "Left Stick X", ControllerControlType.Stick),
            axisPairY: new ControllerControl("left_stick_y", "Pad.LeftStickY", "Left Stick Y", ControllerControlType.Stick));

        // Face buttons (right side, circle/cross/square/triangle)
        Add(controls, "face_cross", "Pad.FaceSouth", "×", ControllerControlType.FaceButton, 6.25, 6.25, 0.65, 0.65);
        Add(controls, "face_circle", "Pad.FaceEast", "○", ControllerControlType.FaceButton, 7.0, 7.0, 0.65, 0.65);
        Add(controls, "face_square", "Pad.FaceWest", "□", ControllerControlType.FaceButton, 5.5, 7.0, 0.65, 0.65);
        Add(controls, "face_triangle", "Pad.FaceNorth", "△", ControllerControlType.FaceButton, 6.25, 7.75, 0.65, 0.65);

        // Shoulder buttons
        Add(controls, "left_bumper", "Pad.LeftShoulder", "L1", ControllerControlType.ShoulderButton, 1.5, 1.5, 0.8, 0.45, isLeftSide: true);
        Add(controls, "right_bumper", "Pad.RightShoulder", "R1", ControllerControlType.ShoulderButton, 7.5, 1.5, 0.8, 0.45);

        // Triggers
        Add(controls, "left_trigger", "Pad.LeftTrigger", "L2", ControllerControlType.Trigger, 0.75, 0.75, 1.1, 0.5, isLeftSide: true);
        Add(controls, "right_trigger", "Pad.RightTrigger", "R2", ControllerControlType.Trigger, 8.25, 0.75, 1.1, 0.5);

        // Menu buttons (center)
        Add(controls, "create", "Pad.MenuBack", "Create", ControllerControlType.MenuButton, 3.0, 3.5, 0.55, 0.55);
        Add(controls, "options", "Pad.MenuStart", "Options", ControllerControlType.MenuButton, 6.0, 3.5, 0.55, 0.55);

        // System button
        Add(controls, "ps_button", "Pad.SystemGuide", "PS", ControllerControlType.SystemButton, 5.5, 2.5, 0.6, 0.6);

        // Stick clicks
        Add(controls, "left_stick_click", "Pad.LeftStickClick", "L3 Click", ControllerControlType.StickClick, 2.75, 4.75, 1.1, 1.1);
        Add(controls, "right_stick_click", "Pad.RightStickClick", "R3 Click", ControllerControlType.StickClick, 7.25, 6.625, 1.1, 1.1);

        // Right stick
        Add(controls, "right_stick", "Pad.RightStick", "R3", ControllerControlType.Stick, 7.25, 6.625, 1.1, 1.1,
            axisPair: new ControllerControl("right_stick_x", "Pad.RightStickX", "Right Stick X", ControllerControlType.Stick),
            axisPairY: new ControllerControl("right_stick_y", "Pad.RightStickY", "Right Stick Y", ControllerControlType.Stick));

        // Touchpad (center top)
        Add(controls, "touchpad", "Pad.Touchpad", "Touchpad", ControllerControlType.Touchpad, 4.5, 1.5, 2.5, 0.9);

        return new ControllerLayoutDefinition(
            LayoutId,
            DisplayName,
            ControllerFamily,
            "xbox-controller.svg",
            viewBoxWidth: 10.0,
            viewBoxHeight: 9.0,
            controls: controls);
    }

    private static void Add(
        List<ControllerVisualControlDefinition> controls,
        string controlId,
        string semanticId,
        string displayLabel,
        ControllerControlType controlType,
        double centerX,
        double centerY,
        double radiusX,
        double radiusY,
        ControllerControl? axisPair = null,
        ControllerControl? axisPairY = null,
        bool isLeftSide = false)
    {
        controls.Add(new ControllerVisualControlDefinition(
            controlId,
            controlId,
            semanticId,
            displayLabel,
            controlType,
            centerX,
            centerY,
            radiusX,
            radiusY,
            axisPair,
            axisPairY,
            isLeftSide));
    }
}



