namespace Bread.Core.Tests;

using Bread.Core.Domain;
using Bread.Core.Input;

public class MappingValidationAndEditorTests
{
    private static MappingProfile NewProfile() =>
        new("profile", "Profile", AnsiKeyboardLayout.LayoutId, XboxControllerLayout.LayoutId);

    private static InputMapping NewMapping(
        string id,
        int sourceCode,
        TargetAction target,
        MappingDirection direction = MappingDirection.KeyboardToGamepad,
        int priority = 0)
    {
        var source = direction == MappingDirection.KeyboardToGamepad
            ? new PhysicalInputId("keyboard", InputKind.Key, sourceCode, $"Key.{(InputKey)sourceCode}")
            : new PhysicalInputId("controller", InputKind.Button, sourceCode, "Pad.FaceEast");

        return new InputMapping(id, source, target, direction, enabled: true, priority: priority);
    }

    [Fact]
    public void Validate_ValidProfileCoversAllSupportedTargetKinds()
    {
        var profile = NewProfile();
        profile.AddOrUpdate(NewMapping(
            "button",
            31,
            new TargetAction(TargetActionType.VirtualGamepadButton, 4096, "A") { SemanticId = "Pad.FaceSouth" }));
        profile.AddOrUpdate(NewMapping(
            "dpad",
            30,
            new TargetAction(TargetActionType.VirtualGamepadDpad, 1, "D-pad Up") { SemanticId = "Pad.DPadUp" }));
        profile.AddOrUpdate(NewMapping(
            "trigger",
            18,
            new TargetAction(TargetActionType.VirtualGamepadTrigger, 65536, "LT") { SemanticId = "Pad.LeftTrigger" },
            priority: 100));
        profile.AddOrUpdate(NewMapping(
            "axis",
            17,
            new TargetAction(TargetActionType.VirtualGamepadAxis, 1, "Left Stick X") { SemanticId = "Pad.LeftStickX" }));
        profile.AddOrUpdate(NewMapping(
            "label-only",
            16,
            new TargetAction(TargetActionType.VirtualGamepadButton, 8192, "B")));
        profile.AddOrUpdate(NewMapping(
            "keyboard",
            2,
            new TargetAction(TargetActionType.KeyboardKey, (uint)InputKey.K, "K"),
            MappingDirection.GamepadToKeyboard));

        Assert.Empty(profile.Validate());
    }

    [Fact]
    public void Validate_ReportsMetadataDuplicateSourceAndPriorityErrors()
    {
        var profile = new MappingProfile(
            " ",
            " ",
            " ",
            " ",
            selectedPhysicalDeviceId: null);

        Assert.Contains(profile.Validate(), error => error.Contains("Profile id"));
        Assert.Contains(profile.Validate(), error => error.Contains("Profile name"));
        Assert.Contains(profile.Validate(), error => error.Contains("keyboard layout id"));
        Assert.Contains(profile.Validate(), error => error.Contains("controller layout id"));

        var valid = NewMapping(
            "one",
            31,
            new TargetAction(TargetActionType.VirtualGamepadButton, 4096, "A") { SemanticId = "Pad.FaceSouth" },
            priority: 101);
        var duplicateSource = NewMapping(
            "two",
            31,
            new TargetAction(TargetActionType.VirtualGamepadButton, 8192, "B") { SemanticId = "Pad.FaceEast" },
            priority: -1);

        valid.Enabled = false;
        profile.AddOrUpdate(valid);
        profile.AddOrUpdate(duplicateSource);

        var errors = profile.Validate();
        Assert.Contains(errors, error => error.Contains("Duplicate source assignment"));
        Assert.Contains(errors, error => error.Contains("priority 101") || error.Contains("priority 101;"));
        Assert.Contains(errors, error => error.Contains("priority -1"));
    }

    [Fact]
    public void Validate_ReportsDirectionAndTargetMismatches()
    {
        var profile = NewProfile();

        profile.AddOrUpdate(NewMapping(
            "keyboard-target-on-keyboard-direction",
            31,
            new TargetAction(TargetActionType.KeyboardKey, (uint)InputKey.K, "K")));

        profile.AddOrUpdate(NewMapping(
            "gamepad-to-controller-target",
            2,
            new TargetAction(TargetActionType.VirtualGamepadButton, 4096, "A") { SemanticId = "Pad.FaceSouth" },
            MappingDirection.GamepadToKeyboard));

        profile.AddOrUpdate(NewMapping(
            "unknown-key",
            30,
            new TargetAction(TargetActionType.KeyboardKey, 65000u, "Bogus"),
            MappingDirection.GamepadToKeyboard));

        profile.AddOrUpdate(NewMapping(
            "mismatched-semantic-type",
            17,
            new TargetAction(TargetActionType.VirtualGamepadButton, 4096, "LT") { SemanticId = "Pad.LeftTrigger" }));

        profile.AddOrUpdate(NewMapping(
            "unknown-semantic",
            16,
            new TargetAction(TargetActionType.VirtualGamepadAxis, 999u, "Mystery") { SemanticId = "Pad.Mystery" }));

        profile.AddOrUpdate(NewMapping(
            "zero-control",
            18,
            new TargetAction(TargetActionType.VirtualGamepadButton, 0u, "A") { SemanticId = "Pad.FaceSouth" }));

        profile.AddOrUpdate(NewMapping(
            "no-semantic-or-label",
            19,
            new TargetAction(TargetActionType.VirtualGamepadButton, 4096u, "Unrecognized")));

        var errors = profile.Validate();
        Assert.Contains(errors, error => error.Contains("cannot be KeyboardKey"));
        Assert.Contains(errors, error => error.Contains("must be KeyboardKey"));
        Assert.Contains(errors, error => error.Contains("unknown keyboard key"));
        Assert.Contains(errors, error => error.Contains("Pad.LeftTrigger") && error.Contains("type is"));
        Assert.Contains(errors, error => error.Contains("unknown controller control 'Pad.Mystery'"));
        Assert.Contains(errors, error => error.Contains("invalid target control id 0"));
        Assert.Contains(errors, error => error.Contains("no resolvable controller target"));
    }

    [Fact]
    public void SelectTarget_InvalidTargetRollsBackAndKeepsSelectionState()
    {
        var profile = NewProfile();
        var editor = new MappingEditorState(profile, new VisualLayoutRegistry());
        var source = new PhysicalInputId("keyboard", InputKind.Key, 31, "Key.S");

        editor.StartSelectingSource(MappingDirection.KeyboardToGamepad);
        Assert.True(editor.SelectSource(source).IsValid);
        Assert.Equal(MappingEditorMode.SelectingTarget, editor.Mode);

        var result = editor.SelectTarget(
            source,
            new TargetAction(TargetActionType.VirtualGamepadButton, 0u, "Invalid") { SemanticId = "Pad.FaceSouth" });

        Assert.False(result.IsValid);
        Assert.Contains("invalid target control id 0", result.ErrorMessage);
        Assert.Empty(profile.Mappings);
        Assert.Equal(MappingEditorMode.SelectingTarget, editor.Mode);
        Assert.Equal(source, editor.SelectedSource);
        Assert.Null(editor.EditingMapping);

        var valid = editor.SelectTarget(
            source,
            new TargetAction(TargetActionType.VirtualGamepadButton, 4096u, "A") { SemanticId = "Pad.FaceSouth" });

        Assert.True(valid.IsValid);
        Assert.Equal(MappingEditorMode.Idle, editor.Mode);
        Assert.Null(editor.SelectedSource);
        var created = Assert.Single(profile.Mappings);
        Assert.Equal(MappingDirection.KeyboardToGamepad, created.Direction);
        Assert.NotNull(editor.EditingMapping);
    }

    [Fact]
    public void SelectTarget_ReplacingExistingMappingRollsBackInvalidEditAndPreservesPriority()
    {
        var profile = NewProfile();
        var source = new PhysicalInputId("keyboard", InputKind.Key, 31, "Key.S");
        profile.AddOrUpdate(new InputMapping(
            "existing",
            source,
            new TargetAction(TargetActionType.VirtualGamepadButton, 4096u, "A") { SemanticId = "Pad.FaceSouth" },
            MappingDirection.KeyboardToGamepad,
            enabled: true,
            priority: 17));
        var editor = new MappingEditorState(profile, new VisualLayoutRegistry());

        editor.StartSelectingSource(MappingDirection.KeyboardToGamepad);
        Assert.True(editor.SelectSource(source).IsValid);

        var invalid = editor.SelectTarget(
            source,
            new TargetAction(TargetActionType.VirtualGamepadButton, 999u, "Mystery") { SemanticId = "Pad.Mystery" });

        Assert.False(invalid.IsValid);
        var preserved = Assert.Single(profile.Mappings);
        Assert.Equal("existing", preserved.MappingId);
        Assert.Equal("Pad.FaceSouth", preserved.TargetAction.SemanticId);
        Assert.Equal(4096u, preserved.TargetAction.ControlId);
        Assert.Equal(17, preserved.Priority);
        Assert.Equal(MappingEditorMode.SelectingTarget, editor.Mode);

        var valid = editor.SelectTarget(
            source,
            new TargetAction(TargetActionType.VirtualGamepadButton, 8192u, "B") { SemanticId = "Pad.FaceEast" });

        Assert.True(valid.IsValid);
        var replaced = Assert.Single(profile.Mappings);
        Assert.Equal("existing", replaced.MappingId);
        Assert.Equal(8192u, replaced.TargetAction.ControlId);
        Assert.Equal("Pad.FaceEast", replaced.TargetAction.SemanticId);
        Assert.Equal(17, replaced.Priority);
        Assert.Same(replaced, editor.EditingMapping);
    }

    [Fact]
    public void CompleteDetect_RejectsInvalidTargetAndCompletesValidDetection()
    {
        var profile = NewProfile();
        var editor = new MappingEditorState(profile, new VisualLayoutRegistry());
        var detected = new PhysicalInputId("controller", InputKind.Button, 3, "Pad.FaceEast");

        editor.StartDetecting("Pad.FaceSouth");
        var invalid = editor.CompleteDetect(
            detected,
            new TargetAction(TargetActionType.VirtualGamepadButton, 0u, "Invalid") { SemanticId = "Pad.FaceSouth" });
        Assert.False(invalid.IsValid);
        Assert.Empty(profile.Mappings);

        editor.StartDetecting("Pad.FaceSouth");
        var valid = editor.CompleteDetect(
            detected,
            new TargetAction(TargetActionType.KeyboardKey, (uint)InputKey.G, "G"));
        Assert.True(valid.IsValid);
        var mapping = Assert.Single(profile.Mappings);
        Assert.Equal(MappingDirection.GamepadToKeyboard, mapping.Direction);
        Assert.Equal(detected, mapping.SourceInputId);
        Assert.Equal((uint)InputKey.G, mapping.TargetAction.ControlId);
    }
}
