namespace Bread.Desktop.Tests;

using Bread.Application;
using Bread.Application.Tests;
using Bread.Core.Domain;
using Bread.Core.Emulation;
using Bread.Core.Input;
using Bread.Desktop.ViewModels;

public class VisualMapperPhase4Tests
{
    private sealed class Phase4Context : IDisposable
    {
        public Phase4Context(bool twoSlots = false, params uint[] mouseDeviceIds)
        {
            Fixture = new HostFixture();
            Fixture.Monitor.KeyboardsList.Add(TestDevices.CreateKeyboard(1));
            foreach (var id in mouseDeviceIds.Length == 0 ? new uint[] { 11 } : mouseDeviceIds)
            {
                var mouse = TestDevices.CreateMouse(id);
                Fixture.Monitor.MiceList.Add(mouse);
                MiceById[id] = mouse;
            }

            Options = twoSlots ? TwoSlotOptions(Fixture) : Fixture.Options;
            Host = Fixture.CreateHost(Options);
            Status = new StatusRecorder();
            Registry = new VisualLayoutRegistry();
            Vm = new VisualMapperViewModel(
                Host,
                Status.Report,
                Host.InputStateStore,
                Registry,
                Host.ActiveMappingProfile,
                null,
                OnConfirm);
        }

        public HostFixture Fixture { get; }

        public BreadHostOptions Options { get; }

        public BreadHost Host { get; }

        public StatusRecorder Status { get; }

        public VisualLayoutRegistry Registry { get; }

        public VisualMapperViewModel Vm { get; }

        public Dictionary<uint, Mouse> MiceById { get; } = new();

        public List<string> Prompts { get; } = new();

        public bool ConfirmResult { get; set; } = true;

        public Mouse Mouse(uint id) => MiceById[id];

        private bool OnConfirm(string message)
        {
            Prompts.Add(message);
            return ConfirmResult;
        }

        public static BreadHostOptions TwoSlotOptions(HostFixture fixture) => new()
        {
            PresetsFilePath = fixture.Options.PresetsFilePath,
            GameProfilesFilePath = fixture.Options.GameProfilesFilePath,
            MappingProfilesFilePath = fixture.Options.MappingProfilesFilePath,
            GameProfilePollInterval = fixture.Options.GameProfilePollInterval,
            InitialSlotCount = 2,
            EmulationManagerOptions = new EmulationManagerOptions
            {
                SuggestInputDevicesForNewSlots = true,
                MinimumStartStopInterval = TimeSpan.Zero,
            },
        };

        public void Dispose()
        {
            Vm.Dispose();
            Host.Dispose();
            Fixture.Dispose();
        }
    }

    private static void MapMouseToControl(VisualMapperViewModel vm, string mouseControlId, string controllerControlId)
    {
        vm.StartMapping(MappingDirection.MouseToGamepad);
        vm.SelectMouseControl(mouseControlId);
        vm.SelectControl(controllerControlId);
    }

    private static void MapKeyToControl(VisualMapperViewModel vm, InputKey key, string controllerControlId)
    {
        vm.StartMapping(MappingDirection.KeyboardToGamepad);
        vm.SelectKey(key);
        vm.SelectControl(controllerControlId);
    }

    private static MappingProfile CreateAlternateProfile()
    {
        var alternate = new MappingProfile(
            "alternate",
            "Alternate Profile",
            AnsiKeyboardLayout.LayoutId,
            XboxControllerLayout.LayoutId);
        alternate.AddOrUpdate(new InputMapping(
            "alt-x-west",
            new PhysicalInputId("keyboard", InputKind.Key, (int)InputKey.X, "Key.X"),
            new TargetAction(TargetActionType.VirtualGamepadButton, (uint)XboxButton.X, "X")
            {
                SemanticId = "Pad.FaceWest",
            },
            MappingDirection.KeyboardToGamepad));
        return alternate;
    }

    [Fact]
    public void VisibleMouseControls_DefaultCatalog_HidesHorizontalWheelAndAxesUntilShowAll()
    {
        using var context = new Phase4Context();
        var vm = context.Vm;

        Assert.Equal(12, vm.MouseStates.Count);
        Assert.Equal(8, vm.VisibleMouseControls.Count);
        Assert.DoesNotContain(vm.VisibleMouseControls, state => state.ControlId == MouseControls.WheelLeft);
        Assert.DoesNotContain(vm.VisibleMouseControls, state => state.ControlId == MouseControls.WheelRight);
        Assert.DoesNotContain(vm.VisibleMouseControls, state => state.ControlId == MouseControls.MoveX);
        Assert.DoesNotContain(vm.VisibleMouseControls, state => state.ControlId == MouseControls.MoveY);
        Assert.Contains(vm.VisibleMouseControls, state =>
            state.ControlId == MouseControls.Movement && state.IsPseudoMovement);
        Assert.All(vm.VisibleMouseControls, state => Assert.True(state.IsAvailable));

        vm.ShowAllMouseControls = true;

        Assert.Equal(10, vm.VisibleMouseControls.Count);
        Assert.Contains(vm.VisibleMouseControls, state =>
            state.ControlId == MouseControls.WheelLeft && state.IsHorizontalWheel);
        Assert.Contains(vm.VisibleMouseControls, state => state.ControlId == MouseControls.WheelRight);
        Assert.DoesNotContain(vm.VisibleMouseControls, state => state.ControlId == MouseControls.MoveX);
        Assert.DoesNotContain(vm.VisibleMouseControls, state => state.ControlId == MouseControls.MoveY);

        vm.ShowAllMouseControls = false;
        Assert.Equal(8, vm.VisibleMouseControls.Count);
    }

    [Fact]
    public void MouseLayout_OverrideResetUndoRedo_HideAndUnhide()
    {
        using var context = new Phase4Context();
        var vm = context.Vm;

        Assert.Equal(11, vm.MouseLayoutRows.Count);
        var row = vm.MouseLayoutRows.Single(candidate => candidate.ControlId == MouseControls.Button5);
        Assert.Equal("button_3.obj", row.DefaultPartFileName);
        Assert.False(row.IsOverride);
        Assert.Contains(row.PartFileOptions, option => option.FileName == "button_6.obj");
        Assert.False(vm.HasUnsavedChanges);

        row.SelectedPartFileName = "button_6.obj";

        Assert.Equal("button_6.obj", vm.MouseLayout.PartOverrides[MouseControls.Button5]);
        Assert.True(row.IsOverride);
        Assert.True(vm.HasUnsavedChanges);
        Assert.True(vm.CanUndo);

        // Setting the bundled default back removes the override instead of storing a no-op.
        row.SelectedPartFileName = "button_3.obj";
        Assert.False(row.IsOverride);
        Assert.False(vm.MouseLayout.PartOverrides.ContainsKey(MouseControls.Button5));
        Assert.False(vm.HasUnsavedChanges);

        row.SelectedPartFileName = "button_6.obj";
        vm.ResetMouseLayoutCommand.Execute(null);
        Assert.False(vm.MouseLayout.PartOverrides.ContainsKey(MouseControls.Button5));
        Assert.Equal("Mouse layout reset to the bundled model.", vm.StatusMessage);
        Assert.True(vm.CanUndo);

        vm.UndoCommand.Execute(null);
        Assert.Equal("button_6.obj", vm.MouseLayout.PartOverrides[MouseControls.Button5]);
        Assert.Equal("Undo.", vm.StatusMessage);
        Assert.True(vm.CanRedo);
        Assert.True(vm.MouseLayoutRows.Single(candidate => candidate.ControlId == MouseControls.Button5).IsOverride);

        vm.RedoCommand.Execute(null);
        Assert.False(vm.MouseLayout.PartOverrides.ContainsKey(MouseControls.Button5));
        Assert.Equal("Redo.", vm.StatusMessage);

        vm.ResetMouseLayoutCommand.Execute(null);
        Assert.Equal("Mouse layout is already using the bundled model.", vm.StatusMessage);

        var leftRow = vm.MouseLayoutRows.Single(candidate => candidate.ControlId == MouseControls.Left);
        leftRow.IsHidden = true;
        Assert.True(leftRow.IsHidden);
        Assert.Contains(MouseControls.Left, vm.MouseLayout.HiddenControls);
        Assert.Equal(7, vm.VisibleMouseControls.Count);
        Assert.DoesNotContain(vm.VisibleMouseControls, state => state.ControlId == MouseControls.Left);
        var statusBeforeHiddenSelect = vm.StatusMessage;
        vm.SelectMouseControl(MouseControls.Left);
        Assert.Equal(statusBeforeHiddenSelect, vm.StatusMessage);
        Assert.Null(vm.SelectedMouseControl);

        vm.MouseLayoutRows.Single(candidate => candidate.ControlId == MouseControls.Left).IsHidden = false;
        Assert.Equal(8, vm.VisibleMouseControls.Count);
        vm.SelectMouseControl(MouseControls.Left);
        Assert.Equal(MouseControls.Left, vm.SelectedMouseControl?.ControlId);
        Assert.Equal("Selected: Left button", vm.StatusMessage);

        vm.ResetMouseLayoutCommand.Execute(null);
        Assert.Empty(vm.MouseLayout.HiddenControls);
    }

    [Theory]
    [InlineData(MouseControls.Left, "face_a", TargetActionType.VirtualGamepadButton, "Pad.FaceSouth", "A")]
    [InlineData(MouseControls.Right, "right_trigger", TargetActionType.VirtualGamepadTrigger, "Pad.RightTrigger", "RT")]
    [InlineData(MouseControls.Middle, "left_stick", TargetActionType.VirtualGamepadAxis, "Pad.LeftStickX", "Left Stick X")]
    public void MouseToGamepad_MapsButtonsTriggersAndStickAxes_ForSelectedMouse(
        string mouseControlId,
        string controllerControlId,
        TargetActionType expectedType,
        string expectedSemantic,
        string expectedLabel)
    {
        using var context = new Phase4Context();
        var vm = context.Vm;
        var selectedMouseId = MouseControls.GetStateDeviceId(context.Mouse(11));

        MapMouseToControl(vm, mouseControlId, controllerControlId);

        var mapping = Assert.Single(vm.Mappings);
        Assert.Equal(MappingDirection.MouseToGamepad, mapping.Direction);
        Assert.Equal(MouseControls.GetDeviceKey(context.Mouse(11)), MouseControls.GetDeviceKey(new Mouse(0, "HID\\VID_MOUSE_11", "x", "x")));
        Assert.Equal(selectedMouseId, mapping.SourceInputId.DeviceId);
        Assert.Equal(mouseControlId, mapping.SourceInputId.SemanticId);
        Assert.Equal(expectedType, mapping.TargetAction.Type);
        Assert.Equal(expectedSemantic, mapping.TargetAction.SemanticId);
        Assert.Equal(expectedLabel, mapping.TargetAction.Label);
        Assert.True(mapping.Enabled);
        Assert.False(vm.HasConflicts);
        Assert.True(vm.HasUnsavedChanges);
        Assert.True(vm.CanUndo);
    }

    [Fact]
    public void MouseToGamepad_StickAxisSelection_TargetsXThenYForLeftAndRightSticks()
    {
        using var context = new Phase4Context();
        var vm = context.Vm;

        MapMouseToControl(vm, MouseControls.Left, "left_stick");
        vm.SelectedStickAxisIndex = 1;
        MapMouseToControl(vm, MouseControls.Right, "left_stick");
        vm.SelectedStickAxisIndex = 0;
        MapMouseToControl(vm, MouseControls.Middle, "right_stick");

        var left = vm.Mappings.Single(mapping => mapping.SourceInputId.SemanticId == MouseControls.Left);
        var right = vm.Mappings.Single(mapping => mapping.SourceInputId.SemanticId == MouseControls.Right);
        var middle = vm.Mappings.Single(mapping => mapping.SourceInputId.SemanticId == MouseControls.Middle);
        Assert.Equal(TargetActionType.VirtualGamepadAxis, left.TargetAction.Type);
        Assert.Equal("Pad.LeftStickX", left.TargetAction.SemanticId);
        Assert.Equal("Pad.LeftStickY", right.TargetAction.SemanticId);
        Assert.Equal("Pad.RightStickX", middle.TargetAction.SemanticId);
        Assert.Equal(0, vm.SelectedStickAxisIndex);
    }

    [Fact]
    public void MouseMovement_MapsBothAxesToStick_RejectsNonStickAndRemapsStick()
    {
        using var context = new Phase4Context();
        var vm = context.Vm;
        var deviceId = MouseControls.GetStateDeviceId(context.Mouse(11));

        MapMouseToControl(vm, MouseControls.Movement, "left_stick");

        Assert.Equal(2, vm.Mappings.Count);
        var moveX = vm.Mappings.Single(mapping => mapping.SourceInputId.SemanticId == MouseControls.MoveX);
        var moveY = vm.Mappings.Single(mapping => mapping.SourceInputId.SemanticId == MouseControls.MoveY);
        Assert.Equal(deviceId, moveX.SourceInputId.DeviceId);
        Assert.Equal(deviceId, moveY.SourceInputId.DeviceId);
        Assert.Equal(MappingDirection.MouseToGamepad, moveX.Direction);
        Assert.Equal(MappingDirection.MouseToGamepad, moveY.Direction);
        Assert.Equal(TargetActionType.VirtualGamepadAxis, moveX.TargetAction.Type);
        Assert.Equal("Pad.LeftStickX", moveX.TargetAction.SemanticId);
        Assert.Equal("Pad.LeftStickY", moveY.TargetAction.SemanticId);
        Assert.Equal("Mapped: Movement → Left Stick", vm.StatusMessage);
        Assert.False(vm.HasConflicts);

        var idsBefore = vm.Mappings.Select(mapping => mapping.MappingId).OrderBy(id => id).ToArray();
        MapMouseToControl(vm, MouseControls.Movement, "face_a");
        Assert.Equal("Mouse movement can only be mapped to a controller stick axis.", vm.StatusMessage);
        Assert.Equal(idsBefore, vm.Mappings.Select(mapping => mapping.MappingId).OrderBy(id => id).ToArray());

        MapMouseToControl(vm, MouseControls.Movement, "right_stick");
        Assert.Equal(2, vm.Mappings.Count);
        var remappedX = vm.Mappings.Single(mapping => mapping.SourceInputId.SemanticId == MouseControls.MoveX);
        var remappedY = vm.Mappings.Single(mapping => mapping.SourceInputId.SemanticId == MouseControls.MoveY);
        Assert.Equal("Pad.RightStickX", remappedX.TargetAction.SemanticId);
        Assert.Equal("Pad.RightStickY", remappedY.TargetAction.SemanticId);
        Assert.Equal("Mapped: Movement → Right Stick", vm.StatusMessage);

        var movementBinding = vm.BindingRows.Single(row => row.IsAssigned && row.IsMouse
            && row.SourceLabel == "Mouse movement" && row.Mapping?.SourceInputId.SemanticId == MouseControls.MoveX);
        Assert.Contains("Mouse movement", movementBinding.SourceLabel, StringComparison.Ordinal);
    }

    [Fact]
    public void Detect_MouseButtonAndMovement_IgnoreUnselectedMouse_AndAcceptAnyMouse()
    {
        using var context = new Phase4Context(false, 11, 12);
        var vm = context.Vm;
        var selectedMouse = context.Mouse(11);
        var foreignMouse = context.Mouse(12);

        Assert.Equal("Test Mouse 1", vm.SelectedMouseOption?.DisplayName);
        Assert.False(vm.IsAnyMouseSelected);

        vm.DetectInputCommand.Execute(null);
        Assert.True(vm.IsCapturing);
        Assert.Equal("Detect mode: waiting for physical input...", vm.StatusMessage);

        context.Fixture.Monitor.RaiseInput(foreignMouse, InputKey.MouseRightButton, true);
        Assert.True(vm.IsCapturing);
        Assert.Equal("Detect mode: waiting for physical input...", vm.StatusMessage);
        Assert.False(vm.MouseStates.Single(state => state.ControlId == MouseControls.Right).IsPressed);
        context.Fixture.Monitor.RaiseInput(foreignMouse, InputKey.MouseRightButton, false);

        context.Fixture.Monitor.RaiseInput(selectedMouse, InputKey.MouseRightButton, true);
        Assert.False(vm.IsCapturing);
        Assert.Equal("Detected: Right button. Choose a controller control as target.", vm.StatusMessage);
        Assert.Equal(MouseControls.Right, vm.SelectedMouseControl?.ControlId);
        Assert.Equal(MappingEditorMode.SelectingTarget, vm.EditorMode);
        context.Fixture.Monitor.RaiseInput(selectedMouse, InputKey.MouseRightButton, false);

        vm.CancelCommand.Execute(null);
        vm.DetectInputCommand.Execute(null);
        context.Fixture.Monitor.RaiseMouseMovement(foreignMouse, 25, 0);
        Assert.True(vm.IsCapturing);
        Assert.False(vm.IsMouseMoving);
        Assert.Equal(0, vm.LastMouseDeltaX);

        context.Fixture.Monitor.RaiseMouseMovement(selectedMouse, 12, 0);
        Assert.False(vm.IsCapturing);
        Assert.Equal("Detected: Mouse movement. Choose a controller control as target.", vm.StatusMessage);
        Assert.Equal(MouseControls.Movement, vm.SelectedMouseControl?.ControlId);
        Assert.Equal(MappingEditorMode.SelectingTarget, vm.EditorMode);
        vm.CancelCommand.Execute(null);

        // Switching to "Any mouse" accepts input from every device.
        vm.SelectedMouseOption = vm.MouseDeviceOptions.Single(option => option.IsAny);
        Assert.True(vm.IsAnyMouseSelected);
        Assert.Equal(MouseControls.DeviceId, vm.SelectedMouseDeviceId);
        vm.DetectInputCommand.Execute(null);
        context.Fixture.Monitor.RaiseInput(foreignMouse, InputKey.MouseLeftButton, true);
        Assert.False(vm.IsCapturing);
        Assert.Equal("Detected: Left button. Choose a controller control as target.", vm.StatusMessage);
        Assert.Equal(MouseControls.Left, vm.SelectedMouseControl?.ControlId);
        context.Fixture.Monitor.RaiseInput(foreignMouse, InputKey.MouseLeftButton, false);
    }

    [Fact]
    public void Detect_KeyboardKeyMissingFromVisualLayout_IsDetectedAndMapped()
    {
        using var context = new Phase4Context();
        var vm = context.Vm;
        var keyboard = context.Fixture.Monitor.KeyboardsList[0];

        // Media keys are valid InputKey values that the ANSI visual layout does not draw.
        Assert.DoesNotContain(vm.KeyStates, state => state.InputKey == InputKey.MediaPlayPause);

        vm.DetectInputCommand.Execute(null);
        Assert.True(vm.IsCapturing);

        context.Fixture.Monitor.RaiseInput(keyboard, InputKey.MediaPlayPause, true);

        Assert.False(vm.IsCapturing);
        Assert.Equal("Detected: MediaPlayPause. Choose a controller control as target.", vm.StatusMessage);
        Assert.Equal(MappingEditorMode.SelectingTarget, vm.EditorMode);
        context.Fixture.Monitor.RaiseInput(keyboard, InputKey.MediaPlayPause, false);

        vm.SelectControl("face_a");

        var mapping = Assert.Single(vm.Mappings);
        Assert.Equal(InputKind.Key, mapping.SourceInputId.InputKind);
        Assert.Equal("Key.MediaPlayPause", mapping.SourceInputId.SemanticId);
        Assert.Equal((int)InputKey.MediaPlayPause, mapping.SourceInputId.NativeCode);
        Assert.Equal(MappingDirection.KeyboardToGamepad, mapping.Direction);
        Assert.Equal(TargetActionType.VirtualGamepadButton, mapping.TargetAction.Type);
        Assert.Equal("Pad.FaceSouth", mapping.TargetAction.SemanticId);
        Assert.False(vm.HasConflicts);
    }

    [Fact]
    public void Detect_IgnoresUnknownMouseMoveAndNoneFallbackKeys_ThenAcceptsValidKey()
    {
        using var context = new Phase4Context();
        var vm = context.Vm;
        var keyboard = context.Fixture.Monitor.KeyboardsList[0];

        vm.DetectInputCommand.Execute(null);
        Assert.True(vm.IsCapturing);

        context.Fixture.Monitor.RaiseInput(keyboard, InputKey.Unknown, true);
        context.Fixture.Monitor.RaiseInput(keyboard, InputKey.None, true);
        context.Fixture.Monitor.RaiseInput(keyboard, InputKey.MouseMoveUp, true);

        Assert.True(vm.IsCapturing);
        Assert.Empty(vm.Mappings);
        Assert.DoesNotContain(
            "Unknown",
            vm.StatusMessage ?? string.Empty,
            StringComparison.OrdinalIgnoreCase);

        // A real key that is off the visual layout is still detected afterwards.
        context.Fixture.Monitor.RaiseInput(keyboard, InputKey.MediaPlayPause, true);
        Assert.False(vm.IsCapturing);
        Assert.Equal("Detected: MediaPlayPause. Choose a controller control as target.", vm.StatusMessage);
    }

    [Fact]
    public void Detect_SnapshotPath_IgnoresSentinelAndPseudoKeys_ThenAcceptsValidKey()
    {
        using var context = new Phase4Context();
        var vm = context.Vm;
        var store = context.Host.InputStateStore;

        vm.DetectInputCommand.Execute(null);
        Assert.True(vm.IsCapturing);

        // The host records every key it sees in the state store; sentinel, undefined and
        // mouse-move pseudo keys must not be detected from the snapshot path either.
        foreach (var key in new[] { InputKey.Unknown, InputKey.None, InputKey.MouseMoveUp })
        {
            store.UpdateKeyboard(
                new PhysicalInputId(
                    "keyboard:snapshot-test",
                    InputKind.Key,
                    (int)key,
                    semanticId: $"Key.{key}"),
                true);
        }

        Assert.True(vm.IsCapturing);
        Assert.Empty(vm.Mappings);
        Assert.DoesNotContain(
            "Unknown",
            vm.StatusMessage ?? string.Empty,
            StringComparison.OrdinalIgnoreCase);

        store.UpdateKeyboard(
            new PhysicalInputId(
                "keyboard:snapshot-test",
                InputKind.Key,
                (int)InputKey.MediaPlayPause,
                semanticId: "Key.MediaPlayPause"),
            true);

        Assert.False(vm.IsCapturing);
        Assert.Equal("Detected: MediaPlayPause. Choose a controller control as target.", vm.StatusMessage);
    }

    [Fact]
    public void SaveProfile_PersistsMappingsAndMouseLayoutInSchemaV4_AndReloads()
    {
        using var context = new Phase4Context();
        var vm = context.Vm;
        var statusCountBefore = context.Status.Entries.Count;

        MapMouseToControl(vm, MouseControls.Left, "face_a");
        vm.MouseLayoutRows.Single(row => row.ControlId == MouseControls.Button5).SelectedPartFileName = "button_6.obj";
        vm.MouseLayoutRows.Single(row => row.ControlId == MouseControls.Button4).IsHidden = true;
        Assert.True(vm.HasUnsavedChanges);

        vm.SaveProfileCommand.Execute(null);

        Assert.Equal("Profile 'Default Profile' saved.", vm.StatusMessage);
        Assert.False(vm.HasUnsavedChanges);
        Assert.True(context.Status.Entries.Count > statusCountBefore);
        Assert.Equal("Mapping profile 'Default Profile' saved.", context.Status.Last.Message);
        Assert.False(context.Status.Last.IsError);

        var json = File.ReadAllText(context.Options.MappingProfilesFilePath);
        Assert.Contains($"\"schemaVersion\": {MappingProfileStore.CurrentSchemaVersion}", json);
        Assert.Contains("\"Mouse.Left\"", json);
        Assert.Contains("\"Pad.FaceSouth\"", json);
        Assert.Contains("\"partOverrides\"", json);
        Assert.Contains("\"Mouse.Button5\"", json);
        Assert.Contains("\"button_6.obj\"", json);
        Assert.Contains("\"hiddenControls\"", json);
        Assert.Contains("\"Mouse.Button4\"", json);
        Assert.Contains("HID\\\\VID_MOUSE_11", json);

        var reloaded = new MappingProfileStore(context.Options.MappingProfilesFilePath).Load();
        var profile = Assert.Single(reloaded, candidate => candidate.ProfileId == "default");
        var mapping = Assert.Single(profile.Mappings);
        Assert.Equal(MouseControls.GetStateDeviceId(context.Mouse(11)), mapping.SourceInputId.DeviceId);
        Assert.Equal(MouseControls.Left, mapping.SourceInputId.SemanticId);
        Assert.Equal(MappingDirection.MouseToGamepad, mapping.Direction);
        Assert.Equal(TargetActionType.VirtualGamepadButton, mapping.TargetAction.Type);
        Assert.Equal("Pad.FaceSouth", mapping.TargetAction.SemanticId);
        Assert.Equal("button_6.obj", profile.MouseLayout.PartOverrides[MouseControls.Button5]);
        Assert.Contains(MouseControls.Button4, profile.MouseLayout.HiddenControls);
        Assert.Empty(profile.Validate());
    }

    [Fact]
    public void Conflicts_FilteringSearchCopyPasteAndBindingRowSelection_ShareOneEditor()
    {
        using var context = new Phase4Context();
        var vm = context.Vm;

        MapMouseToControl(vm, MouseControls.Left, "face_a");
        MapKeyToControl(vm, InputKey.S, "face_a");

        Assert.True(vm.HasConflicts);
        Assert.Equal("1 conflict", vm.ConflictSummary);
        Assert.Contains("Shared target: A is targeted by 2 inputs.", vm.ConflictPreview);

        Assert.Equal(2, vm.Mappings.Count);
        Assert.Equal(2, vm.BindingRows.Count(row => row.IsAssigned));

        vm.BindingFilter = BindingFilterMode.Assigned;
        Assert.Equal(2, vm.BindingRows.Count);
        Assert.All(vm.BindingRows, row => Assert.True(row.IsAssigned));
        Assert.All(vm.BindingRows, row => Assert.NotNull(row.Mapping));

        vm.BindingFilter = BindingFilterMode.Unassigned;
        Assert.NotEmpty(vm.BindingRows);
        Assert.All(vm.BindingRows, row => Assert.False(row.IsAssigned));

        vm.BindingFilter = BindingFilterMode.All;
        vm.BindingSearchText = "Left button";
        var mouseRow = vm.BindingRows.Single(row => row.IsMouse && row.SourceLabel == "Left button");
        Assert.Equal(MouseControls.Left, mouseRow.MouseControlId);
        Assert.NotNull(mouseRow.Mapping);

        vm.BindingSearchText = "S";
        Assert.Contains(vm.BindingRows, row => row.IsAssigned && row.KeySource == InputKey.S);

        vm.BindingSearchText = "NotARealControlName";
        Assert.Empty(vm.BindingRows);
        Assert.Equal("0 rows", vm.BindingRowCountText);

        vm.BindingSearchText = string.Empty;
        Assert.False(vm.CanPaste);
        var assignedMouseRow = vm.BindingRows.Single(row => row.IsMouse && row.IsAssigned
            && row.SourceLabel == "Left button");
        vm.SelectedBindingRow = assignedMouseRow;
        Assert.Equal(MouseControls.Left, vm.SelectedMouseControl?.ControlId);
        Assert.Equal("Selected: Left button", vm.StatusMessage);

        vm.CopyBindingsCommand.Execute(null);
        Assert.True(vm.CanPaste);
        Assert.Equal("Copied 1 binding(s).", vm.StatusMessage);

        vm.ClearSelectedMappingWithConfirmCommand.Execute(null);
        Assert.Equal("Clear mapping for Left button?", context.Prompts[^1]);
        Assert.Equal("Cleared mapping for Left button.", vm.StatusMessage);
        Assert.Single(vm.Mappings);

        vm.PasteBindingsCommand.Execute(null);
        Assert.Equal("Pasted 1 binding(s).", vm.StatusMessage);
        Assert.Equal(2, vm.Mappings.Count);
        var restored = vm.Mappings.Single(mapping => mapping.SourceInputId.SemanticId == MouseControls.Left);
        Assert.Equal("Pad.FaceSouth", restored.TargetAction.SemanticId);
        Assert.Equal(MouseControls.GetStateDeviceId(context.Mouse(11)), restored.SourceInputId.DeviceId);

        context.ConfirmResult = false;
        vm.ClearAllMappingsWithConfirmCommand.Execute(null);
        Assert.Equal("Clear all 2 mapping(s) from 'Default Profile'?", context.Prompts[^1]);
        Assert.Equal(2, vm.Mappings.Count);

        context.ConfirmResult = true;
        vm.ClearAllMappingsWithConfirmCommand.Execute(null);
        Assert.Equal("All mappings cleared.", vm.StatusMessage);
        Assert.Empty(vm.Mappings);
        Assert.False(vm.HasConflicts);
        Assert.Equal("No conflicts", vm.ConflictSummary);
        Assert.False(vm.HasUnsavedChanges);
        Assert.True(vm.CanUndo);
    }

    [Fact]
    public void LiveFeedback_MouseButtonsAndWheel_HighlightSelectedMouseOnly()
    {
        using var context = new Phase4Context(false, 11, 12);
        var vm = context.Vm;
        var selectedMouse = context.Mouse(11);
        var foreignMouse = context.Mouse(12);

        var left = vm.MouseStates.Single(state => state.ControlId == MouseControls.Left);
        var right = vm.MouseStates.Single(state => state.ControlId == MouseControls.Right);
        var wheelUp = vm.MouseStates.Single(state => state.ControlId == MouseControls.WheelUp);
        var wheelDown = vm.MouseStates.Single(state => state.ControlId == MouseControls.WheelDown);

        context.Fixture.Monitor.RaiseInput(selectedMouse, InputKey.MouseLeftButton, true);
        Assert.True(left.IsPressed);
        Assert.False(right.IsPressed);
        context.Fixture.Monitor.RaiseInput(selectedMouse, InputKey.MouseLeftButton, false);
        Assert.False(left.IsPressed);

        context.Fixture.Monitor.RaiseInput(selectedMouse, InputKey.MouseWheelUp, true);
        Assert.True(wheelUp.IsPressed);
        Assert.False(wheelDown.IsPressed);
        context.Fixture.Monitor.RaiseInput(selectedMouse, InputKey.MouseWheelUp, false);
        Assert.False(wheelUp.IsPressed);

        context.Fixture.Monitor.RaiseInput(selectedMouse, InputKey.MouseWheelDown, true);
        Assert.True(wheelDown.IsPressed);
        context.Fixture.Monitor.RaiseInput(selectedMouse, InputKey.MouseWheelDown, false);

        // A second mouse must not light buttons or the wheel on the selected model.
        context.Fixture.Monitor.RaiseInput(foreignMouse, InputKey.MouseRightButton, true);
        Assert.False(right.IsPressed);
        context.Fixture.Monitor.RaiseInput(foreignMouse, InputKey.MouseWheelUp, true);
        Assert.False(wheelUp.IsPressed);
        context.Fixture.Monitor.RaiseInput(foreignMouse, InputKey.MouseRightButton, false);
        context.Fixture.Monitor.RaiseInput(foreignMouse, InputKey.MouseWheelUp, false);

        // "Any mouse" listens to every device.
        vm.SelectedMouseOption = vm.MouseDeviceOptions.Single(option => option.IsAny);
        context.Fixture.Monitor.RaiseInput(foreignMouse, InputKey.MouseLeftButton, true);
        Assert.True(left.IsPressed);
        context.Fixture.Monitor.RaiseInput(foreignMouse, InputKey.MouseLeftButton, false);
        Assert.False(left.IsPressed);
    }

    [Fact]
    public async Task LiveMovement_UpdatesVectorReadout_IgnoresOtherMice_AndAutoResets()
    {
        using var context = new Phase4Context(false, 11, 12);
        var vm = context.Vm;
        var selectedMouse = context.Mouse(11);
        var foreignMouse = context.Mouse(12);
        var movement = vm.MouseStates.Single(state => state.ControlId == MouseControls.Movement);

        Assert.Equal("Idle", vm.MouseDirectionLabel);
        Assert.False(vm.IsMouseMoving);

        context.Fixture.Monitor.RaiseMouseMovement(selectedMouse, 20, -10);

        Assert.True(vm.IsMouseMoving);
        Assert.Equal(20, vm.LastMouseDeltaX);
        Assert.Equal(-10, vm.LastMouseDeltaY);
        Assert.Equal(0.5, vm.MouseVectorX, 3);
        Assert.Equal(-0.25, vm.MouseVectorY, 3);
        Assert.Equal("Up-Right", vm.MouseDirectionLabel);
        Assert.StartsWith("+20, -10", vm.MouseVectorReadout);
        Assert.EndsWith("Up-Right", vm.MouseVectorReadout);
        Assert.Equal(109.0, vm.MouseVectorEndX, 3);
        Assert.Equal(65.5, vm.MouseVectorEndY, 3);
        Assert.True(movement.IsPressed);
        Assert.Contains("Mouse movement", vm.BindingRows.Single(row => row.IsMouse && row.SourceLabel == "Mouse movement").SourceLabel);

        context.Fixture.Monitor.RaiseMouseMovement(foreignMouse, 99, 99);
        Assert.Equal(20, vm.LastMouseDeltaX);
        Assert.Equal(-10, vm.LastMouseDeltaY);

        var deadline = DateTime.UtcNow.AddSeconds(4);
        while (vm.IsMouseMoving && DateTime.UtcNow < deadline)
        {
            await Task.Delay(25);
        }

        Assert.False(vm.IsMouseMoving);
        Assert.Equal(0, vm.LastMouseDeltaX);
        Assert.Equal(0, vm.LastMouseDeltaY);
        Assert.Equal(0.0, vm.MouseVectorX);
        Assert.Equal(0.0, vm.MouseVectorY);
        Assert.Equal("Idle", vm.MouseDirectionLabel);
        Assert.Equal("0, 0 · Idle", vm.MouseVectorReadout);
        Assert.False(movement.IsPressed);
        Assert.Equal(0.0, movement.AnalogValue);
    }

    [Fact]
    public void MouseDeviceOptions_PreserveSelectionAcrossReconnectAndFallBackWhenRemoved()
    {
        using var context = new Phase4Context(false, 11, 12);
        var vm = context.Vm;
        var mouse1 = context.Mouse(11);
        var mouse2 = context.Mouse(12);

        Assert.Equal(3, vm.MouseDeviceOptions.Count);
        Assert.True(vm.MouseDeviceOptions[0].IsAny);
        Assert.Equal("Any mouse", vm.MouseDeviceOptions[0].DisplayName);
        Assert.Equal("Test Mouse 1", vm.MouseDeviceOptions[1].DisplayName);
        Assert.Equal("Test Mouse 2", vm.MouseDeviceOptions[2].DisplayName);
        Assert.Equal(MouseControls.GetStateDeviceId(mouse1), vm.MouseDeviceOptions[1].DeviceId);
        Assert.Equal(MouseControls.GetDeviceKey(mouse1), vm.MouseDeviceOptions[1].DeviceKey);
        Assert.Same(vm.MouseDeviceOptions[1], vm.SelectedMouseOption);
        Assert.Equal(MouseControls.GetStateDeviceId(mouse1), vm.SelectedMouseDeviceId);

        vm.SelectedMouseOption = vm.MouseDeviceOptions[2];
        Assert.Equal(MouseControls.GetStateDeviceId(mouse2), vm.SelectedMouseDeviceId);
        Assert.Equal("Test Mouse 2", vm.SelectedMouseDeviceLabel);

        // Removing the other mouse keeps the selected mouse selected even when option order shifts.
        context.Fixture.Monitor.MiceList.Remove(mouse1);
        context.Fixture.Monitor.RaiseDeviceChanged(mouse1, isRemoved: true);
        Assert.Equal(2, vm.MouseDeviceOptions.Count);
        Assert.Equal(MouseControls.GetStateDeviceId(mouse2), vm.SelectedMouseDeviceId);
        Assert.Equal("Test Mouse 2", vm.SelectedMouseOption?.DisplayName);

        // Reconnecting a mouse to an earlier slot in the list does not steal the selection.
        context.Fixture.Monitor.MiceList.Insert(0, mouse1);
        context.Fixture.Monitor.RaiseDeviceChanged(mouse1, isRemoved: false);
        Assert.Equal(3, vm.MouseDeviceOptions.Count);
        Assert.Equal(MouseControls.GetStateDeviceId(mouse2), vm.SelectedMouseDeviceId);

        // Removing the selected mouse falls back to the first concrete mouse.
        context.Fixture.Monitor.MiceList.Remove(mouse2);
        context.Fixture.Monitor.RaiseDeviceChanged(mouse2, isRemoved: true);
        Assert.Equal(2, vm.MouseDeviceOptions.Count);
        Assert.Equal(MouseControls.GetStateDeviceId(mouse1), vm.SelectedMouseDeviceId);

        // Reconnect restores the option; selecting by stable device id works again.
        context.Fixture.Monitor.MiceList.Add(mouse2);
        context.Fixture.Monitor.RaiseDeviceChanged(mouse2, isRemoved: false);
        var reconnected = vm.MouseDeviceOptions.Single(option =>
            string.Equals(option.DeviceId, MouseControls.GetStateDeviceId(mouse2), StringComparison.OrdinalIgnoreCase));
        vm.SelectedMouseOption = reconnected;
        Assert.Equal(MouseControls.GetStateDeviceId(mouse2), vm.SelectedMouseDeviceId);
    }

    [Fact]
    public void Targets_SwitchSlotAndProfile_WithDirtyPrompts_AndKeepEditsOnRefusal()
    {
        using var context = new Phase4Context(twoSlots: true);
        var vm = context.Vm;
        var alternate = CreateAlternateProfile();
        context.Host.SaveMappingProfile(alternate);
        context.Host.AssignMappingProfileToSlot(2, alternate.ProfileId);
        vm.RefreshTargetOptions();

        Assert.Equal(2, vm.SlotOptions.Count);
        Assert.Equal(1u, vm.SelectedSlotOption?.SlotNumber);
        Assert.Equal("default", vm.SelectedMappingProfileOption?.ProfileId);
        Assert.Equal("Controller 1", vm.SelectedSlotDisplay);
        Assert.Contains("Controller 1", vm.TargetSummary);
        Assert.Contains("Default Profile", vm.TargetSummary);
        Assert.Contains("default", vm.TargetSummary);
        Assert.False(vm.SelectedSlotOption!.SlotNumber == 0);

        // Clean switch to Controller 2 adopts its assigned profile and mapping.
        vm.SelectedSlotOption = vm.SlotOptions.Single(option => option.SlotNumber == 2);
        Assert.Equal(2u, context.Host.SelectedSlot);
        Assert.Equal(2u, vm.SelectedSlotOption?.SlotNumber);
        Assert.Equal("alternate", context.Host.ActiveMappingProfile.ProfileId);
        Assert.Equal("alternate", vm.SelectedMappingProfileOption?.ProfileId);
        Assert.Equal("Alternate Profile", context.Host.ActiveMappingProfile.Name);
        Assert.Single(vm.Mappings);
        Assert.False(vm.HasUnsavedChanges);
        Assert.Contains("Editing Controller 2", vm.StatusMessage);
        Assert.Contains("Alternate Profile", vm.StatusMessage);
        Assert.Contains("Controller 2", vm.TargetSummary);
        Assert.Contains("Alternate Profile", vm.TargetSummary);
        Assert.Empty(context.Prompts);

        // Dirty the profile, refuse the discard, and verify nothing moved.
        MapMouseToControl(vm, MouseControls.Left, "face_a");
        Assert.True(vm.HasUnsavedChanges);
        var profileBefore = context.Host.ActiveMappingProfile;
        context.ConfirmResult = false;
        vm.SelectedSlotOption = vm.SlotOptions.Single(option => option.SlotNumber == 1);
        Assert.Contains("Discard unsaved changes to mapping profile 'Alternate Profile' before switching controller?", context.Prompts[^1]);
        Assert.Equal(2u, context.Host.SelectedSlot);
        Assert.Equal(2u, vm.SelectedSlotOption?.SlotNumber);
        Assert.Same(profileBefore, context.Host.ActiveMappingProfile);
        Assert.Equal(2, vm.Mappings.Count);
        Assert.True(vm.HasUnsavedChanges);

        // Accepting the discard moves to Controller 1 and its default profile.
        context.ConfirmResult = true;
        vm.SelectedSlotOption = vm.SlotOptions.Single(option => option.SlotNumber == 1);
        Assert.Equal(1u, context.Host.SelectedSlot);
        Assert.Equal(1u, vm.SelectedSlotOption?.SlotNumber);
        Assert.Equal("default", context.Host.ActiveMappingProfile.ProfileId);
        Assert.Equal("default", vm.SelectedMappingProfileOption?.ProfileId);
        Assert.Empty(vm.Mappings);
        Assert.False(vm.HasUnsavedChanges);

        // Profile switch inside the selected controller prompts when dirty, and applies when accepted.
        MapMouseToControl(vm, MouseControls.Left, "face_a");
        context.ConfirmResult = false;
        var alternateOption = vm.MappingProfileOptions.Single(option => option.ProfileId == "alternate");
        vm.SelectedMappingProfileOption = alternateOption;
        Assert.Contains("Discard unsaved changes to mapping profile 'Default Profile' before switching profile?", context.Prompts[^1]);
        Assert.Equal("default", vm.SelectedMappingProfileOption?.ProfileId);
        Assert.Equal("default", context.Host.ActiveMappingProfile.ProfileId);
        Assert.Single(vm.Mappings);
        Assert.True(vm.HasUnsavedChanges);

        context.ConfirmResult = true;
        vm.SelectedMappingProfileOption = vm.MappingProfileOptions.Single(option => option.ProfileId == "alternate");
        Assert.Equal("alternate", context.Host.GetAssignedMappingProfileId(1));
        Assert.Equal("alternate", context.Host.ActiveMappingProfile.ProfileId);
        Assert.Equal("alternate", vm.SelectedMappingProfileOption?.ProfileId);
        Assert.Single(vm.Mappings);
        Assert.Equal("Pad.FaceWest", vm.Mappings[0].TargetAction.SemanticId);
        Assert.False(vm.HasUnsavedChanges);
        Assert.Contains("Mapping profile:", vm.StatusMessage);
        Assert.Contains("Alternate Profile", vm.StatusMessage);
        var document = context.Host.MappingProfileStore.LoadDocument();
        Assert.Equal("alternate", document.SlotProfiles[1]);
        Assert.Equal("alternate", document.SlotProfiles[2]);
    }

    [Fact]
    public void Targets_ExternalHostSlotAndProfileChanges_AreReflectedInTheMapper()
    {
        using var context = new Phase4Context(twoSlots: true);
        var vm = context.Vm;
        var alternate = CreateAlternateProfile();
        context.Host.SaveMappingProfile(alternate);
        context.Host.AssignMappingProfileToSlot(2, alternate.ProfileId);

        context.Host.SetSelectedSlot(2);
        Assert.Equal(2u, vm.SelectedSlotOption?.SlotNumber);
        Assert.Equal("alternate", vm.SelectedMappingProfileOption?.ProfileId);
        Assert.Single(vm.Mappings);
        Assert.Contains("Controller 2", vm.TargetSummary);
        Assert.Contains("Alternate Profile", vm.TargetSummary);

        context.Host.SetSelectedSlot(1);
        Assert.Equal(1u, vm.SelectedSlotOption?.SlotNumber);
        Assert.Equal("default", vm.SelectedMappingProfileOption?.ProfileId);
        Assert.Empty(vm.Mappings);

        // A host-side profile reassignment on the selected slot is adopted when there are no edits.
        context.Host.AssignMappingProfileToSlot(1, alternate.ProfileId);
        Assert.Equal("alternate", vm.SelectedMappingProfileOption?.ProfileId);
        Assert.Single(vm.Mappings);
        Assert.Equal("Pad.FaceWest", vm.Mappings[0].TargetAction.SemanticId);
        Assert.False(vm.HasUnsavedChanges);
    }

    [Fact]
    public void SourceModels_WideLayoutShowsAllThree_AndNarrowSwitchTogglesKeyboardAndMouse()
    {
        using var context = new Phase4Context();
        var vm = context.Vm;

        Assert.False(vm.IsWideLayout);
        Assert.True(vm.ShowKeyboardSourceSwitch);
        Assert.True(vm.ShowKeyboardModel);
        Assert.False(vm.ShowMouseModel);
        Assert.True(vm.IsKeyboardSourceModelSelected);
        Assert.False(vm.IsMouseSourceModelSelected);

        vm.IsMouseSourceModelSelected = true;
        Assert.True(vm.ShowMouseModel);
        Assert.False(vm.ShowKeyboardModel);
        Assert.True(vm.IsMouseSourceModelSelected);
        Assert.False(vm.IsKeyboardSourceModelSelected);

        vm.IsKeyboardSourceModelSelected = true;
        Assert.True(vm.ShowKeyboardModel);
        Assert.False(vm.ShowMouseModel);

        vm.SetWideLayout(true);
        Assert.True(vm.IsWideLayout);
        Assert.False(vm.ShowKeyboardSourceSwitch);
        Assert.True(vm.ShowKeyboardModel);
        Assert.True(vm.ShowMouseModel);

        vm.SetWideLayout(false);
        Assert.False(vm.IsWideLayout);
        Assert.True(vm.ShowKeyboardSourceSwitch);
        Assert.True(vm.ShowKeyboardModel);
        Assert.False(vm.ShowMouseModel);

        Assert.Contains("no numpad", vm.CurrentKeyboardModelLabel);
        Assert.Contains(vm.SelectedKeyboardLayout.DisplayName, vm.CurrentKeyboardModelLabel);
    }
}
