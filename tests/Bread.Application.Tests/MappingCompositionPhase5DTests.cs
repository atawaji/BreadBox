namespace Bread.Application.Tests;

using Bread.Core.Analog;
using Bread.Core.Domain;
using Bread.Core.Emulation;
using Bread.Core.Input;

public class MappingCompositionPhase5DTests
{
    private static PhysicalInputId KeyId(InputKey key) =>
        new("keyboard", InputKind.Key, (int)key, $"Key.{key}");

    private static TargetAction Button(string semantic, string label, uint id) =>
        new(TargetActionType.VirtualGamepadButton, id, label) { SemanticId = semantic };

    private static InputMapping KeyMapping(string id, InputKey key, string semantic, string label, uint controlId) =>
        new(id, KeyId(key), Button(semantic, label, controlId), MappingDirection.KeyboardToGamepad);

    private static MappingProfile Profile(string id, string? parent, params InputMapping[] mappings)
    {
        var profile = new MappingProfile(id, id, AnsiKeyboardLayout.LayoutId, XboxControllerLayout.LayoutId)
        {
            ParentProfileId = parent,
        };
        foreach (var mapping in mappings)
        {
            profile.AddOrUpdate(mapping);
        }

        return profile;
    }

    private static AnalogCalibrationProfile Calibration(double deadzone) =>
        new() { LeftStick = new AnalogStickCalibration { RadialDeadzone = deadzone } };

    private static void AddDefaultDevices(HostFixture fixture)
    {
        fixture.Monitor.KeyboardsList.Add(TestDevices.CreateKeyboard(1));
        fixture.Monitor.MiceList.Add(TestDevices.CreateMouse(11));
    }

    private static BreadHostOptions TwoSlotOptions(HostFixture fixture) => new()
    {
        PresetsFilePath = fixture.Options.PresetsFilePath,
        GameProfilesFilePath = fixture.Options.GameProfilesFilePath,
        MappingProfilesFilePath = fixture.Options.MappingProfilesFilePath,
        GameProfilePollInterval = TimeSpan.Zero,
        InitialSlotCount = 2,
        DefaultPresetName = fixture.Options.DefaultPresetName,
        EmulationManagerOptions = new EmulationManagerOptions
        {
            SuggestInputDevicesForNewSlots = true,
            MinimumStartStopInterval = TimeSpan.Zero,
        },
    };

    [Fact]
    public void Host_ComposesInheritedAndOwnMappingsForRuntime_WhileActiveProfileStaysAuthored()
    {
        using var fixture = new HostFixture();
        AddDefaultDevices(fixture);
        using var host = fixture.CreateHost();
        host.SaveMappingProfile(Profile(
            "parent",
            null,
            KeyMapping("parent-k", InputKey.K, "Pad.FaceSouth", "A", (uint)XboxButton.A)));
        host.SaveMappingProfile(Profile(
            "child",
            "parent",
            KeyMapping("child-l", InputKey.L, "Pad.FaceEast", "B", (uint)XboxButton.B)));
        Assert.True(host.AssignMappingProfileToSlot(1, "child"));

        var authored = host.ActiveMappingProfile;
        Assert.Equal("child", authored.ProfileId);
        Assert.Equal("parent", authored.ParentProfileId);
        var own = Assert.Single(authored.Mappings);
        Assert.Equal("child-l", own.MappingId);

        var resolved = host.ResolvedActiveMappingProfile;
        Assert.NotSame(authored, resolved);
        Assert.Same(resolved, host.MappingExecutor.Profile);
        Assert.Same(resolved, host.ActiveMappingComposition.ResolvedProfile);
        Assert.Equal(new[] { "parent", "child" }, host.ActiveMappingComposition.InheritanceChain);
        Assert.Equal(2, resolved.Mappings.Count);
        Assert.Contains(resolved.Mappings, mapping => mapping.MappingId == "parent-k");
        Assert.Contains(resolved.Mappings, mapping => mapping.MappingId == "child-l");
        Assert.Same(own, authored.Mappings.Single());

        var preview = host.PreviewMappingComposition();
        Assert.False(preview.HasErrors);
        Assert.Equal(2, preview.ResolvedProfile.Mappings.Count);

        host.StartEmulation();
        var gamepad = Assert.IsType<FakeVirtualGamepad>(Assert.Single(host.EmulationManager.Slots).Gamepad);
        host.InputStateStore.UpdateKeyboard(KeyId(InputKey.K), true);
        Assert.True(gamepad.GetButtonState((uint)XboxButton.A));
        host.InputStateStore.UpdateKeyboard(KeyId(InputKey.L), true);
        Assert.True(gamepad.GetButtonState((uint)XboxButton.B));
    }

    [Fact]
    public void Host_CompositionErrorsFallBackToAuthoredRuntime_AndPreviewShowsDiagnostics()
    {
        using var fixture = new HostFixture();
        using var host = fixture.CreateHost();
        var profile = host.ActiveMappingProfile;
        profile.AddOrUpdate(KeyMapping("own-k", InputKey.K, "Pad.FaceSouth", "A", (uint)XboxButton.A));
        profile.ParentProfileId = "ghost";
        profile.MappingGroupIds.Add("missing-group");
        profile.AnalogConfigId = "missing-config";
        host.SaveMappingProfile(profile);

        Assert.Equal("ghost", host.ActiveMappingProfile.ParentProfileId);
        Assert.Same(host.ActiveMappingProfile, host.ResolvedActiveMappingProfile);
        Assert.Same(host.ActiveMappingProfile, host.MappingExecutor.Profile);
        var resolution = host.ActiveMappingComposition;
        Assert.True(resolution.HasErrors);
        Assert.Contains(resolution.Errors, e => e.Contains("missing parent profile 'ghost'", StringComparison.OrdinalIgnoreCase));
        Assert.Contains(resolution.Errors, e => e.Contains("missing mapping group 'missing-group'", StringComparison.OrdinalIgnoreCase));
        Assert.Contains(resolution.Errors, e => e.Contains("missing analogue configuration 'missing-config'", StringComparison.OrdinalIgnoreCase));
        var preview = host.PreviewMappingComposition();
        Assert.True(preview.HasErrors);
        Assert.Contains(preview.Errors, e => e.Contains("missing parent profile 'ghost'", StringComparison.OrdinalIgnoreCase));

        profile.ParentProfileId = null;
        profile.MappingGroupIds.Clear();
        profile.AnalogConfigId = null;
        host.SaveMappingProfile(profile);

        Assert.Same(host.ActiveMappingProfile, host.ResolvedActiveMappingProfile);
        Assert.Same(host.ActiveMappingProfile, host.MappingExecutor.Profile);
        Assert.False(host.ActiveMappingComposition.HasErrors, string.Join("; ", host.ActiveMappingComposition.Errors));
        Assert.Equal("own-k", Assert.Single(host.ResolvedActiveMappingProfile.Mappings).MappingId);
    }

    [Fact]
    public void Host_LibrariesPersistAndReload_WithResolvedGroupAndAnalogConfig()
    {
        using var fixture = new HostFixture();
        var options = fixture.Options;
        using (var host = fixture.CreateHost(options))
        {
            host.SaveMappingGroup(new MappingGroup
            {
                Id = "g",
                Name = "Group",
                Mappings = { KeyMapping("group-j", InputKey.J, "Pad.FaceNorth", "Y", (uint)XboxButton.Y) },
            });
            host.SaveAnalogConfig(new AnalogConfigDefinition
            {
                Id = "cfg",
                Name = "Config",
                Calibration = Calibration(0.31),
            });

            var active = host.ActiveMappingProfile;
            active.AddOrUpdate(KeyMapping("own-k", InputKey.K, "Pad.FaceSouth", "A", (uint)XboxButton.A));
            active.MappingGroupIds.Add("g");
            active.AnalogConfigId = "cfg";
            host.SaveMappingProfile(active);

            Assert.Equal("g", Assert.Single(host.MappingGroups).Id);
            Assert.Equal("cfg", Assert.Single(host.AnalogConfigs).Id);
            var resolved = host.ResolvedActiveMappingProfile;
            Assert.Equal(2, resolved.Mappings.Count);
            Assert.Contains(resolved.Mappings, mapping => mapping.MappingId == "group-j");
            Assert.Contains(resolved.Mappings, mapping => mapping.MappingId == "own-k");
            Assert.Equal("cfg", resolved.AnalogConfigId);
            Assert.Equal(0.31, resolved.AnalogCalibration.LeftStick.RadialDeadzone);
            Assert.Equal("cfg", host.ActiveMappingComposition.AppliedAnalogConfigId);
            Assert.Equal(new[] { "g" }, host.ActiveMappingComposition.AppliedGroupIds);
        }

        using var secondFixture = new HostFixture();
        using var reloaded = secondFixture.CreateHost(options);
        Assert.Equal("g", Assert.Single(reloaded.MappingGroups).Id);
        Assert.Single(reloaded.MappingGroups[0].Mappings);
        Assert.Equal("cfg", Assert.Single(reloaded.AnalogConfigs).Id);
        var authored = reloaded.ActiveMappingProfile;
        Assert.Equal(new[] { "g" }, authored.MappingGroupIds);
        Assert.Equal("cfg", authored.AnalogConfigId);
        Assert.Single(authored.Mappings);
        var reloadedResolved = reloaded.ResolvedActiveMappingProfile;
        Assert.Equal(2, reloadedResolved.Mappings.Count);
        Assert.Equal(0.31, reloadedResolved.AnalogCalibration.LeftStick.RadialDeadzone);
        Assert.False(reloaded.ActiveMappingComposition.HasErrors);
        Assert.Same(reloadedResolved, reloaded.MappingExecutor.Profile);
    }

    [Fact]
    public void Host_RemovingReferencedLibraryLeavesDiagnosticsAndRuntimeFallback_AndRejectsInvalidLibraries()
    {
        using var fixture = new HostFixture();
        using var host = fixture.CreateHost();
        host.SaveMappingGroup(new MappingGroup
        {
            Id = "g",
            Name = "Group",
            Mappings = { KeyMapping("group-j", InputKey.J, "Pad.FaceNorth", "Y", (uint)XboxButton.Y) },
        });
        host.SaveAnalogConfig(new AnalogConfigDefinition
        {
            Id = "cfg",
            Name = "Config",
            Calibration = Calibration(0.31),
        });
        var active = host.ActiveMappingProfile;
        active.AddOrUpdate(KeyMapping("own-k", InputKey.K, "Pad.FaceSouth", "A", (uint)XboxButton.A));
        active.MappingGroupIds.Add("g");
        active.AnalogConfigId = "cfg";
        host.SaveMappingProfile(active);

        Assert.True(host.RemoveMappingGroup("g"));
        Assert.False(host.RemoveMappingGroup("g"));
        Assert.True(host.ActiveMappingComposition.HasErrors);
        Assert.Contains(host.ActiveMappingComposition.Errors, e => e.Contains("missing mapping group 'g'", StringComparison.OrdinalIgnoreCase));
        Assert.Same(host.ActiveMappingProfile, host.ResolvedActiveMappingProfile);

        Assert.True(host.RemoveAnalogConfig("cfg"));
        Assert.False(host.RemoveAnalogConfig("cfg"));
        Assert.Contains(host.ActiveMappingComposition.Errors, e => e.Contains("missing analogue configuration 'cfg'", StringComparison.OrdinalIgnoreCase));

        var groupError = Assert.Throws<InvalidOperationException>(() => host.SaveMappingGroup(new MappingGroup { Id = "bad", Name = "" }));
        Assert.Contains("must have a name", groupError.Message, StringComparison.OrdinalIgnoreCase);
        var configError = Assert.Throws<InvalidOperationException>(() => host.SaveAnalogConfig(new AnalogConfigDefinition
        {
            Id = "bad",
            Name = "Bad",
            Calibration = Calibration(4),
        }));
        Assert.Contains("invalid", configError.Message, StringComparison.OrdinalIgnoreCase);
        Assert.Empty(host.MappingGroups);
        Assert.Empty(host.AnalogConfigs);
    }

    [Fact]
    public void Host_ExportCompareImport_RoundTripsCompositionAndSlotState_AndAcceptsLegacyDocument()
    {
        using var fixture = new HostFixture();
        var options = TwoSlotOptions(fixture);
        using var host = fixture.CreateHost(options);
        host.SaveMappingGroup(new MappingGroup
        {
            Id = "g",
            Name = "Group",
            Mappings = { KeyMapping("group-j", InputKey.J, "Pad.FaceNorth", "Y", (uint)XboxButton.Y) },
        });
        host.SaveAnalogConfig(new AnalogConfigDefinition
        {
            Id = "cfg",
            Name = "Config",
            Calibration = Calibration(0.31),
        });
        var parent = Profile("parent", null, KeyMapping("parent-k", InputKey.K, "Pad.FaceSouth", "A", (uint)XboxButton.A));
        parent.AnalogConfigId = "cfg";
        host.SaveMappingProfile(parent);
        var child = Profile("child", "parent", KeyMapping("child-l", InputKey.L, "Pad.FaceEast", "B", (uint)XboxButton.B));
        child.MappingGroupIds.Add("g");
        host.SaveMappingProfile(child);
        Assert.True(host.AssignMappingProfileToSlot(1, "parent"));
        Assert.True(host.AssignMappingProfileToSlot(2, "child"));
        Assert.True(host.SetSelectedSlot(2));

        var exportPath = fixture.Temp.File("composition-export.json");
        host.ExportMappingCompositionFile(exportPath);
        Assert.True(File.Exists(exportPath));
        var exportJson = File.ReadAllText(exportPath);
        Assert.Contains($"\"format\": \"{MappingCompositionExchange.FormatName}\"", exportJson);

        var identical = host.CompareMappingCompositionFile(exportPath);
        Assert.False(identical.HasDifferences, string.Join("; ", identical.Differences));

        Assert.True(host.RemoveMappingGroup("g"));
        var changed = host.CompareMappingCompositionFile(exportPath);
        Assert.True(changed.HasDifferences);
        Assert.Contains(changed.Differences, difference =>
            difference.Contains("mapping group 'g'", StringComparison.OrdinalIgnoreCase)
            && difference.Contains("only in composition-export.json", StringComparison.OrdinalIgnoreCase));

        Assert.True(host.SetSelectedSlot(1));
        Assert.Equal("parent", host.ActiveMappingProfile.ProfileId);
        var imported = host.ImportMappingCompositionFile(exportPath);
        Assert.Equal(MappingCompositionExchange.FormatName, imported.Format);
        Assert.Equal(2u, host.SelectedSlot);
        Assert.Equal("child", host.ActiveMappingProfile.ProfileId);
        Assert.Equal("parent", host.ActiveMappingProfile.ParentProfileId);
        Assert.Equal("parent", host.GetAssignedMappingProfileId(1));
        Assert.Equal("child", host.GetAssignedMappingProfileId(2));
        Assert.Equal("g", Assert.Single(host.MappingGroups).Id);
        Assert.Equal("cfg", Assert.Single(host.AnalogConfigs).Id);
        Assert.False(host.ActiveMappingComposition.HasErrors, string.Join("; ", host.ActiveMappingComposition.Errors));
        Assert.Equal("cfg", host.ActiveMappingComposition.AppliedAnalogConfigId);
        var resolved = host.ResolvedActiveMappingProfile;
        Assert.Equal(3, resolved.Mappings.Count);
        Assert.Contains(resolved.Mappings, mapping => mapping.MappingId == "parent-k");
        Assert.Contains(resolved.Mappings, mapping => mapping.MappingId == "group-j");
        Assert.Contains(resolved.Mappings, mapping => mapping.MappingId == "child-l");
        Assert.Equal(0.31, resolved.AnalogCalibration.LeftStick.RadialDeadzone);
        var afterImport = host.CompareMappingCompositionFile(exportPath);
        Assert.False(afterImport.HasDifferences, string.Join("; ", afterImport.Differences));

        var legacyPath = fixture.Temp.File("legacy-mapping.json");
        File.WriteAllText(
            legacyPath,
            MappingProfileStore.ToJson(new[]
            {
                Profile("legacy-only", null, KeyMapping("legacy-k", InputKey.K, "Pad.FaceSouth", "A", (uint)XboxButton.A)),
            }));
        var legacy = host.ImportMappingCompositionFile(legacyPath);
        Assert.Equal(MappingCompositionExchange.LegacyMappingFormatName, legacy.Format);
        Assert.Contains(host.MappingProfiles, profile => profile.ProfileId == "legacy-only");
        Assert.Contains(host.MappingProfiles, profile => profile.ProfileId == "child");
    }

    [Fact]
    public void Host_ImportRejectsInvalidReferencesAndFutureSchema_WithoutMutatingCurrentDocument()
    {
        using var fixture = new HostFixture();
        using var host = fixture.CreateHost();
        var initialProfile = host.ActiveMappingProfile;
        initialProfile.AddOrUpdate(KeyMapping("own-k", InputKey.K, "Pad.FaceSouth", "A", (uint)XboxButton.A));
        host.SaveMappingProfile(initialProfile);
        var originalJson = File.ReadAllText(fixture.Options.MappingProfilesFilePath);

        var badSlotPath = fixture.Temp.File("bad-slot.json");
        File.WriteAllText(badSlotPath, """
            {
              "schemaVersion": 6,
              "selectedSlot": 1,
              "slotProfiles": { "1": "missing-profile" },
              "profiles": []
            }
            """);
        var slotError = Assert.Throws<InvalidOperationException>(() => host.ImportMappingCompositionFile(badSlotPath));
        Assert.Contains("unknown mapping profile 'missing-profile'", slotError.Message, StringComparison.OrdinalIgnoreCase);
        Assert.Equal(originalJson, File.ReadAllText(fixture.Options.MappingProfilesFilePath));
        Assert.Equal("default", Assert.Single(host.MappingProfiles).ProfileId);

        var badConfigPath = fixture.Temp.File("bad-config.json");
        File.WriteAllText(badConfigPath, """
            {
              "format": "bread-mapping-composition",
              "schemaVersion": 1,
              "analogConfigs": [
                { "id": "cfg", "name": "Bad", "calibration": { "leftStick": { "radialDeadzone": 4 } } }
              ],
              "profiles": []
            }
            """);
        var configError = Assert.Throws<InvalidOperationException>(() => host.ImportMappingCompositionFile(badConfigPath));
        Assert.Contains("libraries are invalid", configError.Message, StringComparison.OrdinalIgnoreCase);
        Assert.Empty(host.AnalogConfigs);
        Assert.Equal(originalJson, File.ReadAllText(fixture.Options.MappingProfilesFilePath));

        var futurePath = fixture.Temp.File("future.json");
        File.WriteAllText(futurePath, """{ "schemaVersion": 99, "profiles": [] }""");
        Assert.Throws<InvalidDataException>(() => host.ImportMappingCompositionFile(futurePath));
        Assert.Equal(originalJson, File.ReadAllText(fixture.Options.MappingProfilesFilePath));
        Assert.Equal("default", Assert.Single(host.MappingProfiles).ProfileId);
    }

    [Fact]
    public void Host_BackupMappingProfilesCreatesBackup_AndCorruptMainRecoversFromIt()
    {
        using var fixture = new HostFixture();
        var options = fixture.Options;
        using (var host = fixture.CreateHost(options))
        {
            var profile = host.ActiveMappingProfile;
            profile.AddOrUpdate(KeyMapping("persist-k", InputKey.K, "Pad.FaceSouth", "A", (uint)XboxButton.A));
            host.SaveMappingProfile(profile);
            var originalJson = File.ReadAllText(options.MappingProfilesFilePath);
            Assert.True(host.BackupMappingProfiles());
            var backupPath = MappingProfileStore.GetBackupPath(options.MappingProfilesFilePath);
            Assert.True(File.Exists(backupPath));
            Assert.Equal(originalJson, File.ReadAllText(backupPath));
        }

        File.WriteAllText(options.MappingProfilesFilePath, "{ corrupt main file");
        using var secondFixture = new HostFixture();
        using var reloaded = secondFixture.CreateHost(options);
        Assert.True(reloaded.MappingProfilesRecoveredFromBackup);
        var recovered = Assert.Single(reloaded.MappingProfiles);
        Assert.Contains(recovered.Mappings, mapping => mapping.MappingId == "persist-k");
    }
}
