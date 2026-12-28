namespace Bread.Desktop.Tests;

using Bread.Application;
using Bread.Application.Tests;
using Bread.Core.Domain;
using Bread.Core.Input;
using Bread.Desktop.ViewModels;

public class VisualMapperViewModelTests
{
    private sealed class TestContext : IDisposable
    {
        public TestContext()
        {
            Fixture = new HostFixture();
            Host = Fixture.CreateHost();
            Status = new StatusRecorder();
            Store = new InputStateStore();
            Registry = new VisualLayoutRegistry();
            Profile = new MappingProfile(
                "test-profile",
                "Test profile",
                AnsiKeyboardLayout.LayoutId,
                XboxControllerLayout.LayoutId);
            Vm = new VisualMapperViewModel(Host, Status.Report, Store, Registry, Profile);
        }

        public HostFixture Fixture { get; }

        public BreadHost Host { get; }

        public StatusRecorder Status { get; }

        public InputStateStore Store { get; }

        public VisualLayoutRegistry Registry { get; }

        public MappingProfile Profile { get; }

        public VisualMapperViewModel Vm { get; }

        public void Dispose()
        {
            Vm.Dispose();
            Store.Dispose();
            Host.Dispose();
            Fixture.Dispose();
        }
    }

    private static void CreateKeyboardToGamepadMapping(VisualMapperViewModel vm, InputKey key, string controlId)
    {
        vm.StartMapping(MappingDirection.KeyboardToGamepad);
        vm.SelectKey(key);
        vm.SelectControl(controlId);
    }

    private static uint Fnv1a(string text)
    {
        var hash = 2166136261u;
        foreach (var character in text)
        {
            hash ^= character;
            hash *= 16777619u;
        }

        return hash;
    }

    [Fact]
    public void Constructor_InitializesLayoutsAndStateCollections()
    {
        using var context = new TestContext();
        var vm = context.Vm;

        Assert.Equal(AnsiKeyboardLayout.LayoutId, vm.SelectedKeyboardLayout.LayoutId);
        Assert.Equal(AnsiKeyboardLayout.DisplayName, vm.SelectedKeyboardLayout.DisplayName);
        Assert.Equal(XboxControllerLayout.LayoutId, vm.SelectedControllerLayout.LayoutId);
        Assert.Equal(
            new[] { AnsiKeyboardLayout.LayoutId, IsoKeyboardLayout.LayoutId },
            vm.KeyboardLayouts.Select(layout => layout.LayoutId).OrderBy(id => id).ToArray());
        Assert.Equal(
            new[] { DualSenseControllerLayout.LayoutId, XboxControllerLayout.LayoutId },
            vm.ControllerLayouts.Select(layout => layout.LayoutId).OrderBy(id => id).ToArray());

        Assert.Equal(vm.SelectedKeyboardLayout.Keys.Count, vm.KeyStates.Count);
        Assert.Equal(vm.SelectedControllerLayout.Controls.Count, vm.ControlStates.Count);
        Assert.Equal(vm.KeyStates.Count, vm.KeyStates.Select(state => state.InputKey).Distinct().Count());
        Assert.Equal(vm.ControlStates.Count, vm.ControlStates.Select(state => state.ControlId).Distinct().Count());

        Assert.Null(vm.SelectedKey);
        Assert.Null(vm.SelectedControl);
        Assert.Equal("Ready.", vm.StatusMessage);
        Assert.StartsWith("Nothing selected", vm.SelectionSummary);
        Assert.Equal(MappingEditorMode.Idle, vm.EditorMode);
        Assert.Empty(vm.Mappings);
        Assert.All(vm.KeyStates, state =>
        {
            Assert.False(state.IsSelected);
            Assert.False(state.IsMapped);
            Assert.False(state.IsPressed);
            Assert.False(state.IsHovered);
        });
        Assert.All(vm.ControlStates, state =>
        {
            Assert.False(state.IsSelected);
            Assert.False(state.IsMapped);
            Assert.False(state.IsPressed);
            Assert.False(state.IsHovered);
        });
    }

    [Fact]
    public void SelectKeyAndControl_UpdateSelectionHighlightsAndSummary()
    {
        using var context = new TestContext();
        var vm = context.Vm;
        var keyState = vm.KeyStates.Single(state => state.InputKey == InputKey.S);
        var controlState = vm.ControlStates.Single(state => state.ControlId == "face_a");

        vm.SelectKey(InputKey.S);

        Assert.Same(keyState, vm.SelectedKey);
        Assert.Null(vm.SelectedControl);
        Assert.True(keyState.IsSelected);
        Assert.Equal("Selected: S", vm.StatusMessage);
        Assert.Equal("Keyboard key: S", vm.SelectionSummary);

        vm.SelectControl("face_a");

        Assert.Null(vm.SelectedKey);
        Assert.False(keyState.IsSelected);
        Assert.Same(controlState, vm.SelectedControl);
        Assert.True(controlState.IsSelected);
        Assert.Equal("Selected: A", vm.StatusMessage);
        Assert.Equal("Controller control: A", vm.SelectionSummary);

        vm.SelectControl("missing-control");
        Assert.Same(controlState, vm.SelectedControl);

        vm.SelectKey(unchecked((InputKey)999999));
        Assert.Same(controlState, vm.SelectedControl);
    }

    [Fact]
    public void KeyboardToGamepadFlow_EnforcesSidesAndCreatesMapping()
    {
        using var context = new TestContext();
        var vm = context.Vm;
        var sKey = vm.KeyStates.Single(state => state.InputKey == InputKey.S);
        var aControl = vm.ControlStates.Single(state => state.ControlId == "face_a");

        vm.StartMapping(MappingDirection.KeyboardToGamepad);

        Assert.Equal(MappingEditorMode.SelectingSource, vm.EditorMode);
        Assert.Equal("Select a keyboard key as source.", vm.StatusMessage);

        // A controller control cannot be the source of a keyboard-to-gamepad mapping.
        vm.SelectControl("face_a");
        Assert.Null(vm.SelectedControl);
        Assert.Null(vm.SelectedKey);
        Assert.False(aControl.IsSelected);
        Assert.Equal("Select a keyboard key as the source.", vm.StatusMessage);
        Assert.Equal(MappingEditorMode.SelectingSource, vm.EditorMode);

        vm.SelectKey(InputKey.S);

        Assert.Same(sKey, vm.SelectedKey);
        Assert.True(sKey.IsSelected);
        Assert.Equal(MappingEditorMode.SelectingTarget, vm.EditorMode);
        Assert.Equal("Source: S. Choose a controller control as target.", vm.StatusMessage);

        // Another keyboard key cannot be the target of a keyboard-to-gamepad mapping.
        vm.SelectKey(InputKey.A);
        Assert.Same(sKey, vm.SelectedKey);
        Assert.Equal("Choose a controller control as the target.", vm.StatusMessage);
        Assert.Empty(context.Profile.Mappings);

        vm.SelectControl("face_a");

        var mapping = Assert.Single(context.Profile.Mappings);
        Assert.Equal(MappingDirection.KeyboardToGamepad, mapping.Direction);
        Assert.Equal("Key.S", mapping.SourceInputId.SemanticId);
        Assert.Equal(InputKind.Key, mapping.SourceInputId.InputKind);
        Assert.Equal(TargetActionType.VirtualGamepadButton, mapping.TargetAction.Type);
        Assert.Equal(Fnv1a("face_a"), mapping.TargetAction.ControlId);
        Assert.Equal("A", mapping.TargetAction.Label);
        Assert.True(mapping.Enabled);
        Assert.Equal("Mapped: S → A", vm.StatusMessage);

        Assert.Equal(MappingEditorMode.Idle, vm.EditorMode);
        Assert.Null(vm.SelectedKey);
        Assert.Null(vm.SelectedControl);
        Assert.StartsWith("Nothing selected", vm.SelectionSummary);
        Assert.True(sKey.IsMapped);
        Assert.False(sKey.IsSelected);
        Assert.True(aControl.IsMapped);
        Assert.False(aControl.IsSelected);
    }

    [Fact]
    public void GamepadToKeyboardFlow_EnforcesSidesAndCreatesMapping()
    {
        using var context = new TestContext();
        var vm = context.Vm;
        var bControl = vm.ControlStates.Single(state => state.ControlId == "face_b");
        var kKey = vm.KeyStates.Single(state => state.InputKey == InputKey.K);

        vm.StartMapping(MappingDirection.GamepadToKeyboard);
        Assert.Equal("Select a controller control as source.", vm.StatusMessage);

        vm.SelectKey(InputKey.A);
        Assert.Null(vm.SelectedKey);
        Assert.Equal("Select a controller control as the source.", vm.StatusMessage);
        Assert.Equal(MappingEditorMode.SelectingSource, vm.EditorMode);

        vm.SelectControl("face_b");

        Assert.Same(bControl, vm.SelectedControl);
        Assert.True(bControl.IsSelected);
        Assert.Equal(MappingEditorMode.SelectingTarget, vm.EditorMode);
        Assert.Equal("Source: B. Choose a keyboard key as target.", vm.StatusMessage);

        vm.SelectControl("face_a");
        Assert.Same(bControl, vm.SelectedControl);
        Assert.Equal("Choose a keyboard key as the target.", vm.StatusMessage);
        Assert.Empty(context.Profile.Mappings);

        vm.SelectKey(InputKey.K);

        var mapping = Assert.Single(context.Profile.Mappings);
        Assert.Equal(MappingDirection.GamepadToKeyboard, mapping.Direction);
        Assert.Equal("Pad.FaceEast", mapping.SourceInputId.SemanticId);
        Assert.Equal(InputKind.Button, mapping.SourceInputId.InputKind);
        Assert.Equal(unchecked((int)Fnv1a("face_b")), mapping.SourceInputId.NativeCode);
        Assert.Equal(TargetActionType.KeyboardKey, mapping.TargetAction.Type);
        Assert.Equal((uint)InputKey.K, mapping.TargetAction.ControlId);
        Assert.Equal("K", mapping.TargetAction.Label);
        Assert.Equal("Mapped: B → K", vm.StatusMessage);

        Assert.Equal(MappingEditorMode.Idle, vm.EditorMode);
        Assert.Null(vm.SelectedKey);
        Assert.Null(vm.SelectedControl);
        Assert.True(bControl.IsMapped);
        Assert.True(kKey.IsMapped);
    }

    [Fact]
    public void MappedHighlights_SurviveLayoutSwitchesAndFollowSemanticIds()
    {
        using var context = new TestContext();
        var vm = context.Vm;
        CreateKeyboardToGamepadMapping(vm, InputKey.S, "face_a");
        Assert.Single(context.Profile.Mappings);

        var dualSenseLayout = vm.ControllerLayouts.Single(layout => layout.LayoutId == DualSenseControllerLayout.LayoutId);
        vm.SelectedControllerLayout = dualSenseLayout;

        Assert.Equal(DualSenseControllerLayout.LayoutId, vm.SelectedControllerLayout.LayoutId);
        Assert.Equal("Controller layout: DualSense Controller", vm.StatusMessage);
        Assert.Equal(dualSenseLayout.Controls.Count, vm.ControlStates.Count);

        var mappedControl = Assert.Single(vm.ControlStates, state => state.IsMapped);
        Assert.Equal("face_cross", mappedControl.ControlId);
        Assert.Equal("Pad.FaceSouth", mappedControl.SemanticId);

        var isoLayout = vm.KeyboardLayouts.Single(layout => layout.LayoutId == IsoKeyboardLayout.LayoutId);
        vm.SelectedKeyboardLayout = isoLayout;

        Assert.Equal(IsoKeyboardLayout.LayoutId, vm.SelectedKeyboardLayout.LayoutId);
        Assert.Equal("Keyboard layout: ISO / EU 105-key", vm.StatusMessage);
        var mappedKey = Assert.Single(vm.KeyStates, state => state.IsMapped);
        Assert.Equal(InputKey.S, mappedKey.InputKey);

        vm.SelectControl("face_cross");
        Assert.True(mappedControl.IsSelected);
        Assert.True(mappedControl.IsMapped);
        Assert.Equal("Controller control: ×", vm.SelectionSummary);

        vm.SelectKey(InputKey.S);
        Assert.True(mappedKey.IsSelected);
        Assert.True(mappedKey.IsMapped);
        Assert.Equal("Keyboard key: S", vm.SelectionSummary);
    }

    [Fact]
    public void ClearSelection_OnlyWorksInIdleMode()
    {
        using var context = new TestContext();
        var vm = context.Vm;

        vm.SelectKey(InputKey.A);
        vm.ClearSelection();

        Assert.Null(vm.SelectedKey);
        Assert.Null(vm.SelectedControl);
        Assert.StartsWith("Nothing selected", vm.SelectionSummary);
        Assert.Equal("Selection cleared.", vm.StatusMessage);
        Assert.DoesNotContain(vm.KeyStates, state => state.IsSelected);

        // Clearing again is a no-op and keeps the status message.
        vm.ClearSelection();
        Assert.Equal("Selection cleared.", vm.StatusMessage);

        vm.StartMapping(MappingDirection.KeyboardToGamepad);
        vm.SelectKey(InputKey.A);
        Assert.Equal(MappingEditorMode.SelectingTarget, vm.EditorMode);

        vm.ClearSelection();

        Assert.NotNull(vm.SelectedKey);
        Assert.Equal(InputKey.A, vm.SelectedKey!.InputKey);
        Assert.Equal(MappingEditorMode.SelectingTarget, vm.EditorMode);

        vm.CancelCommand.Execute(null);

        Assert.Null(vm.SelectedKey);
        Assert.Null(vm.SelectedControl);
        Assert.Equal(MappingEditorMode.Idle, vm.EditorMode);
        Assert.Equal("Mapping cancelled.", vm.StatusMessage);
    }

    [Fact]
    public void MappingReplacementAndCancel_KeepStateConsistent()
    {
        using var context = new TestContext();
        var vm = context.Vm;

        CreateKeyboardToGamepadMapping(vm, InputKey.S, "face_a");
        var first = Assert.Single(context.Profile.Mappings);

        // Mapping the same source again replaces the existing mapping instead of duplicating it.
        CreateKeyboardToGamepadMapping(vm, InputKey.S, "face_b");
        var second = Assert.Single(context.Profile.Mappings);
        Assert.Equal(first.MappingId, second.MappingId);
        Assert.Equal(Fnv1a("face_b"), second.TargetAction.ControlId);
        Assert.Equal("B", second.TargetAction.Label);

        var sKey = vm.KeyStates.Single(state => state.InputKey == InputKey.S);
        Assert.True(sKey.IsMapped);
        Assert.Equal("face_b", Assert.Single(vm.ControlStates, state => state.IsMapped).ControlId);

        vm.StartMapping(MappingDirection.GamepadToKeyboard);
        vm.SelectControl("face_b");
        vm.CancelCommand.Execute(null);

        Assert.Equal(MappingEditorMode.Idle, vm.EditorMode);
        Assert.All(vm.KeyStates, state => Assert.False(state.IsSelected));
        Assert.All(vm.ControlStates, state => Assert.False(state.IsSelected));
        Assert.True(sKey.IsMapped);
        Assert.True(vm.ControlStates.Single(state => state.ControlId == "face_b").IsMapped);
    }
}
