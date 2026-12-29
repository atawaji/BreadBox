namespace Bread.Desktop.Tests;

using Bread.Application;
using Bread.Application.Tests;
using Bread.Core.Domain;
using Bread.Core.Input;
using Bread.Desktop.ViewModels;

public class VisualMapperPhase5CTests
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
            Profile = Host.ActiveMappingProfile;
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

    private static PhysicalInputId KeyId(InputKey key) =>
        new("keyboard", InputKind.Key, (int)key, $"Key.{key}");

    [Fact]
    public void AddContext_CreatesValidContextAndSavesWithProfile()
    {
        using var ctx = new TestContext();
        Assert.Empty(ctx.Vm.Contexts);

        ctx.Vm.AddContextCommand.Execute(null);

        var row = Assert.IsType<MappingContextRowViewModel>(ctx.Vm.SelectedContext);
        Assert.Equal("context-1", row.Id);
        Assert.Equal(10, row.Priority);
        Assert.Equal(new[] { InputKey.LeftAlt }, row.Context.Modifiers);
        Assert.Empty(ctx.Profile.Validate());
        Assert.True(ctx.Vm.HasUnsavedChanges);

        row.Name = "Sprint";
        row.Priority = 25;
        row.ActivationIndex = (int)MappingContextActivationKind.Toggle;
        row.ModifiersText = "LeftShift, LeftControl";
        row.Enabled = true;

        Assert.Equal("Sprint", row.Context.Name);
        Assert.Equal(25, row.Context.Priority);
        Assert.Equal(MappingContextActivationKind.Toggle, row.Context.Activation);
        Assert.Equal(new[] { InputKey.LeftShift, InputKey.LeftControl }, row.Context.Modifiers);
        Assert.Empty(ctx.Profile.Validate());

        ctx.Vm.SaveProfileCommand.Execute(null);
        Assert.False(ctx.Vm.HasUnsavedChanges);

        var reloaded = Assert.Single(ctx.Host.MappingProfileStore.Load(), p => p.ProfileId == ctx.Profile.ProfileId);
        var loaded = Assert.Single(reloaded.Contexts);
        Assert.Equal("Sprint", loaded.Name);
        Assert.Equal(25, loaded.Priority);
        Assert.Equal(MappingContextActivationKind.Toggle, loaded.Activation);
        Assert.Equal(new[] { InputKey.LeftShift, InputKey.LeftControl }, loaded.Modifiers);
    }

    [Fact]
    public void ContextMapping_AddReplacesDuplicateSourceAndRemoveDropsIt()
    {
        using var ctx = new TestContext();
        ctx.Vm.AddContextCommand.Execute(null);
        var row = ctx.Vm.SelectedContext!;

        ctx.Vm.SelectedContextSourceKey = InputKey.K;
        var targetA = ctx.Vm.ContextTargetOptions.First(option => option.Action.SemanticId == "Pad.FaceSouth");
        ctx.Vm.SelectedContextTargetOption = targetA;
        ctx.Vm.AddContextMappingCommand.Execute(null);

        var mapping = Assert.Single(row.Context.Mappings);
        Assert.Equal("Key.K", mapping.SourceInputId.SemanticId);
        Assert.Equal("Pad.FaceSouth", mapping.TargetAction.SemanticId);
        Assert.Equal(MappingDirection.KeyboardToGamepad, mapping.Direction);
        Assert.Single(row.Mappings);
        Assert.True(ctx.Vm.HasUnsavedChanges);

        // Adding the same source again updates the existing entry rather than duplicating it.
        var targetB = ctx.Vm.ContextTargetOptions.First(option => option.Action.SemanticId == "Pad.FaceEast");
        ctx.Vm.SelectedContextTargetOption = targetB;
        ctx.Vm.AddContextMappingCommand.Execute(null);
        var updated = Assert.Single(row.Context.Mappings);
        Assert.Equal("Pad.FaceEast", updated.TargetAction.SemanticId);
        Assert.Equal(mapping.MappingId, updated.MappingId);

        var mappingRow = Assert.Single(row.Mappings);
        mappingRow.Enabled = false;
        Assert.False(updated.Enabled);
        Assert.Contains("blocks inherited", mappingRow.StatusBadge, StringComparison.OrdinalIgnoreCase);

        mappingRow.RemoveCommand.Execute(null);
        Assert.Empty(row.Context.Mappings);
        Assert.Empty(row.Mappings);
    }

    [Fact]
    public void ModifiersText_InvalidTokenKeepsPriorModifiersAndReportsError()
    {
        using var ctx = new TestContext();
        ctx.Vm.AddContextCommand.Execute(null);
        var row = ctx.Vm.SelectedContext!;

        row.ModifiersText = "LeftShift, NotAKey";
        Assert.True(row.HasModifiersError);
        Assert.Contains("NotAKey", row.ModifiersError!, StringComparison.Ordinal);
        Assert.Equal(new[] { InputKey.LeftAlt }, row.Context.Modifiers);

        row.ModifiersText = "LeftShift+LeftControl";
        Assert.False(row.HasModifiersError);
        Assert.Equal(new[] { InputKey.LeftShift, InputKey.LeftControl }, row.Context.Modifiers);
        Assert.Empty(ctx.Profile.Validate());
    }

    [Fact]
    public void ApplicationStateFlags_WriteRequiredStatesAndValidate()
    {
        using var ctx = new TestContext();
        ctx.Vm.AddContextCommand.Execute(null);
        var row = ctx.Vm.SelectedContext!;
        row.ActivationIndex = (int)MappingContextActivationKind.ApplicationState;
        Assert.True(row.UsesApplicationStates);
        Assert.False(row.UsesModifiers);

        // Conversion to ApplicationState keeps the existing default required state.
        Assert.True(row.RequireEmulationRunning);
        row.RequireGameProfileActive = true;
        row.RequireCaptureRunning = true;
        Assert.Equal(
            MappingApplicationStates.EmulationRunning | MappingApplicationStates.CaptureRunning | MappingApplicationStates.GameProfileActive,
            row.Context.RequiredStates);

        row.RequireEmulationRunning = false;
        row.RequireCaptureRunning = false;
        row.RequireGameProfileActive = false;
        Assert.Equal(MappingApplicationStates.None, row.Context.RequiredStates);
        Assert.NotEmpty(ctx.Profile.Validate());
        Assert.Contains(ctx.Vm.ConflictPreview, entry => entry.Contains("application state", StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public void LiveContext_ReadoutFollowsHostAndCancelAndFocusLossRestoreBase()
    {
        using var fixture = new HostFixture();
        fixture.Monitor.KeyboardsList.Add(TestDevices.CreateKeyboard(1));
        fixture.Monitor.MiceList.Add(TestDevices.CreateMouse(11));
        using var host = fixture.CreateHost();
        var status = new StatusRecorder();
        using var store = new InputStateStore();
        using var vm = new VisualMapperViewModel(host, status.Report, store, new VisualLayoutRegistry(), host.ActiveMappingProfile);

        host.ActiveMappingProfile.AddOrUpdate(new InputMapping(
            "base-k",
            KeyId(InputKey.K),
            new TargetAction(TargetActionType.VirtualGamepadButton, (uint)XboxButton.A, "A") { SemanticId = "Pad.FaceSouth" },
            MappingDirection.KeyboardToGamepad));
        vm.AddContextCommand.Execute(null);
        var row = vm.SelectedContext!;
        row.ModifiersText = "LeftShift";
        row.ActivationIndex = (int)MappingContextActivationKind.Toggle;
        vm.SelectedContextSourceKey = InputKey.K;
        vm.SelectedContextTargetOption = vm.ContextTargetOptions.First(option => option.Action.SemanticId == "Pad.FaceWest");
        vm.AddContextMappingCommand.Execute(null);
        vm.SaveProfileCommand.Execute(null);

        host.StartEmulation();
        try
        {
            Assert.Equal("Base", vm.ActiveContextLabel);
            Assert.False(vm.IsContextLayerActive);
            Assert.Equal("1 effective mapping", vm.EffectiveMappingSummary);

            // Toggle chord: press and release activates the layer until cancelled.
            host.InputStateStore.UpdateKeyboard(KeyId(InputKey.LeftShift), true);
            host.InputStateStore.UpdateKeyboard(KeyId(InputKey.LeftShift), false);
            Assert.True(vm.IsContextLayerActive);
            Assert.Contains("Context 1", vm.ActiveContextLabel, StringComparison.Ordinal);
            Assert.Contains("context-1", vm.ActiveContextLabel, StringComparison.Ordinal);
            Assert.Equal("1 effective mapping", vm.EffectiveMappingSummary);
            var effective = Assert.Single(vm.EffectiveMappingRows);
            Assert.Contains("X", effective, StringComparison.Ordinal);

            vm.CancelContextCommand.Execute(null);
            Assert.Equal("Base", vm.ActiveContextLabel);
            Assert.False(vm.IsContextLayerActive);
            var baseRow = Assert.Single(vm.EffectiveMappingRows);
            Assert.Contains("A", baseRow, StringComparison.Ordinal);

            // Toggle again, then lose focus: base restored immediately.
            host.InputStateStore.UpdateKeyboard(KeyId(InputKey.LeftShift), true);
            host.InputStateStore.UpdateKeyboard(KeyId(InputKey.LeftShift), false);
            Assert.True(vm.IsContextLayerActive);
            host.SetApplicationFocused(false);
            Assert.False(vm.IsContextLayerActive);
            Assert.Equal("Base", vm.ActiveContextLabel);
        }
        finally
        {
            host.StopEmulation();
        }
    }

    [Fact]
    public void UndoRedo_RestoresContextAddRemove()
    {
        using var ctx = new TestContext();
        ctx.Vm.AddContextCommand.Execute(null);
        Assert.Single(ctx.Profile.Contexts);
        var row = ctx.Vm.SelectedContext!;
        row.Name = "Layer";

        ctx.Vm.RemoveContextCommand.Execute(null);
        Assert.Empty(ctx.Profile.Contexts);
        Assert.Null(ctx.Vm.SelectedContext);
        Assert.False(ctx.Vm.RemoveContextCommand.CanExecute(null));

        ctx.Vm.UndoCommand.Execute(null);
        Assert.Single(ctx.Profile.Contexts);
        Assert.Equal("Layer", Assert.Single(ctx.Vm.Contexts).Name);

        ctx.Vm.RedoCommand.Execute(null);
        Assert.Empty(ctx.Profile.Contexts);
    }
}
