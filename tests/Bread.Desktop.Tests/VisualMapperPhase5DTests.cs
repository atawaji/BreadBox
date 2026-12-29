namespace Bread.Desktop.Tests;

using Bread.Application;
using Bread.Application.Tests;
using Bread.Core.Domain;
using Bread.Core.Input;
using Bread.Desktop.ViewModels;

public class VisualMapperPhase5DTests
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
    public void Groups_CreateSaveAssignReorderRemove_PersistThroughLibraryAndProfile()
    {
        using var ctx = new TestContext();
        var composition = ctx.Vm.Composition;
        Assert.Empty(composition.Groups);
        Assert.False(composition.HasSelectedGroup);

        composition.NewGroupName = "Shared face buttons";
        composition.NewGroupCommand.Execute(null);
        var first = Assert.IsType<MappingGroupRowViewModel>(composition.SelectedGroup);
        Assert.Equal("group-1", first.Id);
        Assert.True(first.HasUnsavedChanges);
        Assert.Single(composition.Groups);

        composition.NewGroupSourceKey = InputKey.K;
        composition.NewGroupTargetOption = composition.NewGroupTargetOptions.First(option => option.Label == "A");
        composition.AddGroupMappingCommand.Execute(null);
        var mapping = Assert.Single(first.Group.Mappings);
        Assert.Equal("Key.K", mapping.SourceInputId.SemanticId);
        Assert.Equal("Pad.FaceSouth", mapping.TargetAction.SemanticId);
        Assert.Single(first.Mappings);

        composition.SaveGroupCommand.Execute(null);
        Assert.Contains("Saved mapping group", composition.StatusMessage, StringComparison.Ordinal);
        var savedGroup = Assert.Single(ctx.Host.MappingGroups);
        Assert.Equal("group-1", savedGroup.Id);
        Assert.Equal("Shared face buttons", savedGroup.Name);
        Assert.Single(savedGroup.Mappings);
        Assert.False(composition.SelectedGroup!.HasUnsavedChanges);

        composition.NewGroupName = "Movement";
        composition.NewGroupCommand.Execute(null);
        Assert.Equal("group-2", composition.SelectedGroup!.Id);
        composition.NewGroupSourceKey = InputKey.L;
        composition.NewGroupTargetOption = composition.NewGroupTargetOptions.First(option => option.Label == "B");
        composition.AddGroupMappingCommand.Execute(null);
        composition.SaveGroupCommand.Execute(null);
        Assert.Equal(2, ctx.Host.MappingGroups.Count);

        var shared = composition.Groups.First(row => row.Id == "group-1");
        composition.SelectedGroup = shared;
        composition.AssignGroupCommand.Execute(null);
        Assert.Equal(new[] { "group-1" }, ctx.Profile.MappingGroupIds);
        Assert.Single(composition.AssignedGroups);
        Assert.True(ctx.Vm.HasUnsavedChanges);

        composition.SelectedGroup = composition.Groups.First(row => row.Id == "group-2");
        composition.AssignGroupCommand.Execute(null);
        Assert.Equal(new[] { "group-1", "group-2" }, ctx.Profile.MappingGroupIds);
        Assert.Equal(2, composition.AssignedGroups.Count);
        Assert.Equal(2, composition.PreviewMappings.Count);

        composition.AssignedGroups[1].MoveUpCommand.Execute(null);
        Assert.Equal(new[] { "group-2", "group-1" }, ctx.Profile.MappingGroupIds);
        Assert.Equal("group-2", composition.AssignedGroups[0].GroupId);

        ctx.Vm.SaveProfileCommand.Execute(null);
        Assert.False(ctx.Vm.HasUnsavedChanges);
        var reloadedDocument = ctx.Host.MappingProfileStore.LoadDocument();
        Assert.Equal(2, reloadedDocument.MappingGroups.Count);
        var reloadedProfile = reloadedDocument.Profiles.Single(profile => profile.ProfileId == ctx.Profile.ProfileId);
        Assert.Equal(new[] { "group-2", "group-1" }, reloadedProfile.MappingGroupIds);
        Assert.Equal(2, ctx.Host.ResolvedActiveMappingProfile.Mappings.Count);
        Assert.False(ctx.Host.ActiveMappingComposition.HasErrors, string.Join("; ", ctx.Host.ActiveMappingComposition.Errors));

        // Remove assigned then library entry.
        composition.AssignedGroups[0].RemoveCommand.Execute(null);
        Assert.Equal(new[] { "group-1" }, ctx.Profile.MappingGroupIds);
        composition.SelectedGroup = composition.Groups.First(row => row.Id == "group-1");
        composition.RemoveGroupCommand.Execute(null);
        Assert.Equal(new[] { "group-2" }, ctx.Host.MappingGroups.Select(group => group.Id));
        Assert.Empty(ctx.Profile.MappingGroupIds);
        Assert.Empty(composition.AssignedGroups);
    }

    [Fact]
    public void AnalogConfig_CreateEditCaptureSaveSelectAndRemove()
    {
        using var ctx = new TestContext();
        var composition = ctx.Vm.Composition;

        composition.NewAnalogConfigName = "Aggressive deadzone";
        composition.NewAnalogConfigCommand.Execute(null);
        var row = Assert.IsType<AnalogConfigRowViewModel>(composition.SelectedAnalogConfig);
        Assert.Equal("analog-config-1", row.Id);
        Assert.True(row.HasUnsavedChanges);

        row.Name = "Sprint sticks";
        row.LeftDeadzoneText = "0.2";
        row.RightDeadzoneText = "0.15";
        row.LeftTriggerThresholdText = "0.1";
        Assert.Equal(0.2, row.LeftDeadzone);
        Assert.Equal(0.15, row.RightDeadzone);
        Assert.Equal(0.1, row.LeftTriggerThreshold);

        // Out-of-range draft is rejected without mutating the library.
        row.LeftDeadzoneText = "1.5";
        composition.SaveAnalogConfigCommand.Execute(null);
        Assert.Contains("not saved", composition.StatusMessage, StringComparison.OrdinalIgnoreCase);
        Assert.Empty(ctx.Host.AnalogConfigs);

        row.LeftDeadzoneText = "0.25";
        composition.SaveAnalogConfigCommand.Execute(null);
        Assert.Contains("Saved analogue configuration", composition.StatusMessage, StringComparison.Ordinal);
        var saved = Assert.Single(ctx.Host.AnalogConfigs);
        Assert.Equal("Sprint sticks", saved.Name);
        Assert.Equal(0.25, saved.Calibration.LeftStick.RadialDeadzone);
        Assert.Equal(0.15, saved.Calibration.RightStick.RadialDeadzone);
        Assert.Equal(0.1, saved.Calibration.LeftTrigger.Threshold);
        Assert.False(composition.SelectedAnalogConfig!.HasUnsavedChanges);

        composition.SelectedAnalogConfigOption = composition.AnalogConfigOptions.First(option => option.ConfigId == saved.Id);
        Assert.Equal("analog-config-1", ctx.Profile.AnalogConfigId);
        Assert.True(ctx.Vm.HasUnsavedChanges);
        ctx.Vm.SaveProfileCommand.Execute(null);
        Assert.Equal(0.25, ctx.Host.ResolvedActiveMappingProfile.AnalogCalibration.LeftStick.RadialDeadzone);

        // Capture from active profile replaces numeric draft values from inline calibration.
        ctx.Profile.AnalogCalibration = new Bread.Core.Analog.AnalogCalibrationProfile
        {
            LeftStick = new Bread.Core.Analog.AnalogStickCalibration { RadialDeadzone = 0.42 },
        };
        composition.CaptureAnalogConfigCommand.Execute(null);
        var captured = composition.SelectedAnalogConfig!;
        Assert.Equal(0.42, captured.LeftDeadzone);
        Assert.True(captured.HasUnsavedChanges);
        composition.SaveAnalogConfigCommand.Execute(null);
        Assert.Equal(0.42, ctx.Host.AnalogConfigs.Single().Calibration.LeftStick.RadialDeadzone);

        composition.RemoveAnalogConfigCommand.Execute(null);
        Assert.Empty(ctx.Host.AnalogConfigs);
        Assert.Null(ctx.Profile.AnalogConfigId);
        Assert.Empty(composition.AnalogConfigs);
        Assert.True(ctx.Vm.HasUnsavedChanges);
        ctx.Vm.SaveProfileCommand.Execute(null);
        Assert.False(ctx.Vm.HasUnsavedChanges);
    }

    [Fact]
    public void ParentSelectorAndPreview_DiagnosticsAndWarnings_ReflectHostResolution()
    {
        using var ctx = new TestContext();
        ctx.Host.SaveMappingProfile(new MappingProfile(
            "parent",
            "Parent profile",
            ctx.Profile.KeyboardLayoutId,
            ctx.Profile.ControllerVisualLayoutId));
        ctx.Vm.Composition.RefreshFromHost();
        var parentOption = ctx.Vm.Composition.ParentOptions.First(option => option.ProfileId == "parent");
        ctx.Vm.Composition.SelectedParent = parentOption;

        Assert.Equal("parent", ctx.Profile.ParentProfileId);
        Assert.True(ctx.Vm.HasUnsavedChanges);
        Assert.Equal("parent -> default", ctx.Vm.Composition.ResolvedChainText);
        Assert.Empty(ctx.Vm.Composition.PreviewDiagnostics);

        // Missing group produces an error diagnostic and runtime fallback.
        ctx.Profile.MappingGroupIds.Add("missing-group");
        ctx.Vm.Composition.RefreshFromHost(rebuildLibraries: false);
        Assert.True(ctx.Vm.Composition.HasPreviewErrors);
        Assert.Contains(ctx.Vm.Composition.PreviewDiagnostics, line =>
            line.Contains("Error:", StringComparison.Ordinal)
            && line.Contains("missing-group", StringComparison.OrdinalIgnoreCase));
        Assert.Contains("runtime falls back", ctx.Vm.Composition.PreviewSummary, StringComparison.OrdinalIgnoreCase);
        ctx.Vm.SaveProfileCommand.Execute(null);
        Assert.True(ctx.Host.ActiveMappingComposition.HasErrors);
        Assert.Same(ctx.Host.ActiveMappingProfile, ctx.Host.ResolvedActiveMappingProfile);

        // Group conflict warning appears from the preview of the same profile.
        ctx.Profile.MappingGroupIds.Clear();
        ctx.Profile.ParentProfileId = null;
        ctx.Host.SaveMappingGroup(new MappingGroup
        {
            Id = "g-one",
            Name = "One",
            Mappings =
            {
                new InputMapping(
                    "one-k",
                    KeyId(InputKey.K),
                    new TargetAction(TargetActionType.VirtualGamepadButton, (uint)XboxButton.A, "A") { SemanticId = "Pad.FaceSouth" },
                    MappingDirection.KeyboardToGamepad),
            },
        });
        ctx.Host.SaveMappingGroup(new MappingGroup
        {
            Id = "g-two",
            Name = "Two",
            Mappings =
            {
                new InputMapping(
                    "two-k",
                    KeyId(InputKey.K),
                    new TargetAction(TargetActionType.VirtualGamepadButton, (uint)XboxButton.B, "B") { SemanticId = "Pad.FaceEast" },
                    MappingDirection.KeyboardToGamepad),
            },
        });
        ctx.Vm.Composition.RefreshFromHost();
        ctx.Profile.MappingGroupIds.Add("g-one");
        ctx.Profile.MappingGroupIds.Add("g-two");
        ctx.Vm.Composition.RefreshFromHost(rebuildLibraries: false);
        Assert.True(ctx.Vm.Composition.HasPreviewWarnings);
        Assert.Contains(ctx.Vm.Composition.PreviewDiagnostics, line =>
            line.Contains("Warning:", StringComparison.Ordinal)
            && line.Contains("Conflicting overrides", StringComparison.OrdinalIgnoreCase));
        var resolved = Assert.Single(ctx.Vm.Composition.PreviewMappings);
        Assert.Contains("Pad.FaceEast", resolved, StringComparison.Ordinal);
        Assert.Contains("two-k", resolved, StringComparison.Ordinal);
    }

    [Fact]
    public void FileExchangeCommands_ExportCompareBackupAndImport_RoundTripAndReportErrors()
    {
        using var ctx = new TestContext();
        var composition = ctx.Vm.Composition;
        composition.NewGroupName = "Exchange group";
        composition.NewGroupCommand.Execute(null);
        composition.SaveGroupCommand.Execute(null);
        var exportPath = ctx.Fixture.Temp.File("composition-exchange.json");
        composition.CompositionFilePath = exportPath;

        composition.ExportCompositionCommand.Execute(null);
        Assert.Contains("Exported mapping composition", composition.StatusMessage, StringComparison.Ordinal);
        Assert.True(File.Exists(exportPath));
        Assert.Contains("\"format\": \"bread-mapping-composition\"", File.ReadAllText(exportPath));

        composition.CompareCompositionCommand.Execute(null);
        Assert.Contains("no differences", composition.StatusMessage, StringComparison.OrdinalIgnoreCase);

        composition.BackupMappingProfilesCommand.Execute(null);
        Assert.True(File.Exists(MappingProfileStore.GetBackupPath(ctx.Host.MappingProfileStore.FilePath)));
        Assert.Contains("Backed up mapping profiles", composition.StatusMessage, StringComparison.Ordinal);

        ctx.Vm.Composition.SelectedGroup = composition.Groups.Single();
        composition.RemoveGroupCommand.Execute(null);
        Assert.Empty(ctx.Host.MappingGroups);
        composition.CompareCompositionCommand.Execute(null);
        Assert.Contains("differences", composition.StatusMessage, StringComparison.OrdinalIgnoreCase);
        Assert.Contains(composition.PreviewDiagnostics, line => line.StartsWith("Compare:", StringComparison.Ordinal));

        composition.ImportCompositionCommand.Execute(null);
        Assert.Contains("Imported 1 profiles", composition.StatusMessage, StringComparison.Ordinal);
        Assert.Equal("group-1", Assert.Single(ctx.Host.MappingGroups).Id);
        Assert.Equal("group-1", Assert.Single(composition.Groups).Id);
        Assert.False(ctx.Vm.HasUnsavedChanges);

        composition.CompositionFilePath = ctx.Fixture.Temp.File("broken.json");
        File.WriteAllText(composition.CompositionFilePath, "{ not json");
        composition.ImportCompositionCommand.Execute(null);
        Assert.Contains("Import failed", composition.StatusMessage, StringComparison.Ordinal);
        composition.CompareCompositionCommand.Execute(null);
        Assert.Contains("Compare failed", composition.StatusMessage, StringComparison.Ordinal);

        composition.CompositionFilePath = ctx.Fixture.Temp.File("broken.txt");
        composition.ExportCompositionCommand.Execute(null);
        Assert.Contains("Export failed", composition.StatusMessage, StringComparison.Ordinal);
        composition.CompositionFilePath = "";
        composition.ExportCompositionCommand.Execute(null);
        Assert.Contains("Export failed", composition.StatusMessage, StringComparison.Ordinal);
    }
}
