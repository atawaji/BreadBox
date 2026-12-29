namespace Bread.Core.Tests;

using Bread.Core.Analog;
using Bread.Core.Domain;
using Bread.Core.Input;

public class MappingCompositionPhase5DTests
{
    private static PhysicalInputId KeyId(InputKey key) =>
        new("keyboard", InputKind.Key, (int)key, $"Key.{key}");

    private static TargetAction Button(string semantic, string label, uint id) =>
        new(TargetActionType.VirtualGamepadButton, id, label) { SemanticId = semantic };

    private static InputMapping KeyMapping(
        string id,
        InputKey key,
        string semantic = "Pad.FaceSouth",
        string label = "A",
        uint controlId = (uint)XboxButton.A,
        bool enabled = true,
        int priority = 0) =>
        new(id, KeyId(key), Button(semantic, label, controlId), MappingDirection.KeyboardToGamepad, enabled, priority);

    private static MappingProfile Profile(string id, string? parent = null, params InputMapping[] mappings)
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

    [Fact]
    public void Resolver_AppliesRootThenChildGroupsThenOwn_AndLaterMappingWinsSameSource()
    {
        var root = Profile("root", null, KeyMapping("root-k", InputKey.K, priority: 1));
        root.MappingGroupIds.Add("g-root");
        var child = Profile("child", "root", KeyMapping("own-k", InputKey.K, "Pad.FaceNorth", "Y", (uint)XboxButton.Y, priority: 9));
        child.MappingGroupIds.Add("g-child");
        child.AnalogCalibration = Calibration(0.1);

        var rootGroup = new MappingGroup
        {
            Id = "g-root",
            Name = "Root group",
            Mappings =
            {
                KeyMapping("grp-root-k", InputKey.K, "Pad.FaceEast", "B", (uint)XboxButton.B, priority: 3),
                KeyMapping("grp-root-l", InputKey.L, "Pad.FaceWest", "X", (uint)XboxButton.X),
            },
        };
        var childGroup = new MappingGroup
        {
            Id = "g-child",
            Name = "Child group",
            Mappings = { KeyMapping("grp-child-j", InputKey.J, "Pad.RightShoulder", "RB", (uint)XboxButton.RightBumper) },
        };
        var parentCalibration = Calibration(0.2);
        var parentConfig = new AnalogConfigDefinition { Id = "cfg-parent", Name = "Parent config", Calibration = parentCalibration };
        root.AnalogConfigId = "cfg-parent";

        var resolution = MappingCompositionResolver.Resolve(
            child,
            new[] { root, child },
            new[] { rootGroup, childGroup },
            new[] { parentConfig });

        Assert.False(resolution.HasErrors, string.Join("; ", resolution.Errors));
        Assert.Equal(new[] { "root", "child" }, resolution.InheritanceChain);
        Assert.Equal(new[] { "g-root", "g-child" }, resolution.AppliedGroupIds);
        Assert.Equal("cfg-parent", resolution.AppliedAnalogConfigId);
        Assert.Contains("grp-root-k", resolution.OverriddenMappingIds);
        Assert.Contains("root-k", resolution.OverriddenMappingIds);

        var resolved = resolution.ResolvedProfile;
        Assert.Null(resolved.ParentProfileId);
        Assert.Empty(resolved.MappingGroupIds);
        Assert.Equal("own-k", resolved.Mappings.Single(m => m.SourceInputId == KeyId(InputKey.K)).MappingId);
        Assert.Equal("grp-root-l", resolved.Mappings.Single(m => m.SourceInputId == KeyId(InputKey.L)).MappingId);
        Assert.Equal("grp-child-j", resolved.Mappings.Single(m => m.SourceInputId == KeyId(InputKey.J)).MappingId);
        Assert.Equal(3, resolved.Mappings.Count);
        Assert.Equal(0.2, resolved.AnalogCalibration.LeftStick.RadialDeadzone);
        Assert.NotSame(parentCalibration, resolved.AnalogCalibration);
        Assert.Empty(resolved.Contexts);
    }

    [Fact]
    public void Resolver_LaterGroupInListOverridesEarlierGroup_AndEmitsConflictWarning()
    {
        var profile = Profile("p");
        profile.MappingGroupIds.Add("first");
        profile.MappingGroupIds.Add("second");
        var first = new MappingGroup
        {
            Id = "first",
            Name = "First",
            Mappings = { KeyMapping("first-k", InputKey.K, "Pad.FaceSouth", "A", (uint)XboxButton.A, priority: 5) },
        };
        var second = new MappingGroup
        {
            Id = "second",
            Name = "Second",
            Mappings = { KeyMapping("second-k", InputKey.K, "Pad.FaceNorth", "Y", (uint)XboxButton.Y, priority: 6) },
        };

        var resolution = MappingCompositionResolver.Resolve(profile, null, new[] { first, second });

        Assert.False(resolution.HasErrors, string.Join("; ", resolution.Errors));
        var mapping = Assert.Single(resolution.ResolvedProfile.Mappings);
        Assert.Equal("second-k", mapping.MappingId);
        Assert.Contains("first-k", resolution.OverriddenMappingIds);
        var warning = Assert.Single(resolution.Warnings);
        Assert.Contains("first", warning, StringComparison.Ordinal);
        Assert.Contains("second", warning, StringComparison.Ordinal);
    }

    [Fact]
    public void Resolver_DisabledMappingBlocksInheritedSource()
    {
        var parent = Profile("parent", null, KeyMapping("parent-k", InputKey.K));
        var child = Profile("child", "parent", KeyMapping("child-k-off", InputKey.K, enabled: false));
        child.MappingGroupIds.Add("g");
        var group = new MappingGroup
        {
            Id = "g",
            Name = "Group",
            Mappings = { KeyMapping("group-l", InputKey.L) },
        };

        var resolution = MappingCompositionResolver.Resolve(child, new[] { parent, child }, new[] { group });

        Assert.False(resolution.HasErrors, string.Join("; ", resolution.Errors));
        Assert.DoesNotContain(resolution.ResolvedProfile.Mappings, m => m.SourceInputId == KeyId(InputKey.K));
        var only = Assert.Single(resolution.ResolvedProfile.Mappings);
        Assert.Equal("group-l", only.MappingId);
        Assert.Contains("child-k-off", resolution.DisabledMappingIds);
        Assert.Contains("parent-k", resolution.OverriddenMappingIds);
    }

    [Fact]
    public void Resolver_AnalogConfigInheritance_ChildWinsThenNearestAncestorThenInline()
    {
        var rootConfig = new AnalogConfigDefinition { Id = "cfg-root", Name = "Root", Calibration = Calibration(0.11) };
        var midConfig = new AnalogConfigDefinition { Id = "cfg-mid", Name = "Mid", Calibration = Calibration(0.22) };
        var childConfig = new AnalogConfigDefinition { Id = "cfg-child", Name = "Child", Calibration = Calibration(0.33) };
        var configs = new[] { rootConfig, midConfig, childConfig };

        var root = Profile("root");
        root.AnalogConfigId = "cfg-root";
        root.AnalogCalibration = Calibration(0.9);
        var mid = Profile("mid", "root");
        mid.AnalogConfigId = "cfg-mid";
        mid.AnalogCalibration = Calibration(0.8);
        var plainMid = Profile("plain-mid", "root");
        plainMid.AnalogCalibration = Calibration(0.77);
        var childOfPlain = Profile("child-of-plain", "plain-mid");
        childOfPlain.AnalogCalibration = Calibration(0.66);
        var childWithConfig = Profile("child-with-config", "mid");
        childWithConfig.AnalogConfigId = "cfg-child";
        childWithConfig.AnalogCalibration = Calibration(0.55);
        var standalone = Profile("standalone");
        standalone.AnalogCalibration = Calibration(0.44);

        var all = new[] { root, mid, plainMid, childOfPlain, childWithConfig, standalone };

        var inherited = MappingCompositionResolver.Resolve(childOfPlain, all, null, configs);
        Assert.Equal("cfg-root", inherited.AppliedAnalogConfigId);
        Assert.Equal(0.11, inherited.ResolvedProfile.AnalogCalibration.LeftStick.RadialDeadzone);

        var childWins = MappingCompositionResolver.Resolve(childWithConfig, all, null, configs);
        Assert.Equal("cfg-child", childWins.AppliedAnalogConfigId);
        Assert.Equal(0.33, childWins.ResolvedProfile.AnalogCalibration.LeftStick.RadialDeadzone);

        var inline = MappingCompositionResolver.Resolve(standalone, all, null, configs);
        Assert.Null(inline.AppliedAnalogConfigId);
        Assert.Equal(0.44, inline.ResolvedProfile.AnalogCalibration.LeftStick.RadialDeadzone);
        Assert.NotSame(standalone.AnalogCalibration, inline.ResolvedProfile.AnalogCalibration);
        Assert.NotSame(rootConfig.Calibration, inherited.ResolvedProfile.AnalogCalibration);
    }

    [Fact]
    public void Resolver_CircularAndMissingReferences_ReportErrorsWithoutThrowing()
    {
        var self = Profile("self");
        self.ParentProfileId = "self";
        self.MappingGroupIds.Add("missing-group");
        self.AnalogConfigId = "missing-config";
        var selfResolution = MappingCompositionResolver.Resolve(self, new[] { self });
        Assert.True(selfResolution.HasErrors);
        Assert.Contains(selfResolution.Errors, e => e.Contains("inherit from itself", StringComparison.OrdinalIgnoreCase));
        Assert.Contains(selfResolution.Errors, e => e.Contains("missing mapping group 'missing-group'", StringComparison.OrdinalIgnoreCase));
        Assert.Contains(selfResolution.Errors, e => e.Contains("missing analogue configuration 'missing-config'", StringComparison.OrdinalIgnoreCase));

        var a = Profile("a", "b");
        var b = Profile("b", "a");
        var cycle = MappingCompositionResolver.Resolve(a, new[] { a, b });
        Assert.True(cycle.HasErrors);
        Assert.Contains(cycle.Errors, e => e.Contains("Circular profile inheritance", StringComparison.OrdinalIgnoreCase));

        var orphan = Profile("orphan", "ghost");
        var orphanResolution = MappingCompositionResolver.Resolve(orphan, new[] { orphan });
        Assert.Contains(orphanResolution.Errors, e => e.Contains("missing parent profile 'ghost'", StringComparison.OrdinalIgnoreCase));
        Assert.Equal(new[] { "orphan" }, orphanResolution.InheritanceChain);

        var duplicateGroup = Profile("dup");
        duplicateGroup.MappingGroupIds.Add("g");
        duplicateGroup.MappingGroupIds.Add("g");
        duplicateGroup.MappingGroupIds.Add(" ");
        var duplicate = MappingCompositionResolver.Resolve(
            duplicateGroup,
            new[] { duplicateGroup },
            new[] { new MappingGroup { Id = "g", Name = "G" } });
        Assert.Contains(duplicate.Errors, e => e.Contains("more than once", StringComparison.OrdinalIgnoreCase));
        Assert.Contains(duplicate.Errors, e => e.Contains("empty mapping group id", StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public void Resolver_ValidateErrorsOnMappingAndCalibration_AreSurfaced()
    {
        var profile = Profile("p", null, KeyMapping("bad", InputKey.K));
        profile.MappingGroupIds.Add("g");
        profile.AnalogConfigId = "cfg";
        var group = new MappingGroup
        {
            Id = "g",
            Name = "G",
            Mappings =
            {
                new InputMapping(
                    "bad-group",
                    new PhysicalInputId("", InputKind.Key, 0, ""),
                    Button("Pad.FaceSouth", "A", (uint)XboxButton.A),
                    MappingDirection.KeyboardToGamepad),
            },
        };
        var config = new AnalogConfigDefinition
        {
            Id = "cfg",
            Name = "Invalid",
            Calibration = new AnalogCalibrationProfile
            {
                LeftStick = new AnalogStickCalibration { RadialDeadzone = 2 },
            },
        };

        var resolution = MappingCompositionResolver.Resolve(profile, null, new[] { group }, new[] { config });

        Assert.True(resolution.HasErrors);
        Assert.Contains(resolution.Errors, e => e.Contains("Analogue configuration 'Invalid'", StringComparison.OrdinalIgnoreCase));
        Assert.Contains(resolution.Errors, e => e.Contains("bad-group", StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public void Resolver_ResultIsCloned_SoEditingPreviewDoesNotAliasAuthoredLayers()
    {
        var parent = Profile("parent", null, KeyMapping("parent-k", InputKey.K));
        var child = Profile("child", "parent", KeyMapping("child-l", InputKey.L));
        child.MappingGroupIds.Add("g");
        var group = new MappingGroup { Id = "g", Name = "G", Mappings = { KeyMapping("group-j", InputKey.J) } };

        var resolution = MappingCompositionResolver.Resolve(child, new[] { parent, child }, new[] { group });
        resolution.ResolvedProfile.Find("parent-k")!.Enabled = false;
        resolution.ResolvedProfile.Find("child-l")!.Priority = 42;
        resolution.ResolvedProfile.AnalogCalibration = Calibration(0.5);

        Assert.True(parent.Find("parent-k")!.Enabled);
        Assert.Equal(0, child.Find("child-l")!.Priority);
        Assert.Equal(0.05, child.AnalogCalibration.LeftStick.RadialDeadzone);
        Assert.Single(parent.Mappings);
        Assert.Single(child.Mappings);
        Assert.Single(group.Mappings);
    }

    [Fact]
    public void ValidateLibraries_ReportsStructureMappingAndCalibrationErrors()
    {
        var errors = MappingCompositionResolver.ValidateLibraries(
            new[]
            {
                new MappingGroup { Id = "", Name = "", Mappings = { KeyMapping("dup", InputKey.K), KeyMapping("dup", InputKey.L) } },
                new MappingGroup { Id = "g", Name = "G" },
                new MappingGroup { Id = "G", Name = "Duplicate" },
            },
            new[]
            {
                new AnalogConfigDefinition { Id = "cfg", Name = "", Calibration = Calibration(5) },
                new AnalogConfigDefinition { Id = "cfg", Name = "Duplicate" },
                new AnalogConfigDefinition { Id = "nocfg", Name = "No calibration", Calibration = null! },
            });

        Assert.Contains(errors, e => e.Contains("must have an id", StringComparison.OrdinalIgnoreCase));
        Assert.Contains(errors, e => e.Contains("Duplicate mapping group id", StringComparison.OrdinalIgnoreCase));
        Assert.Contains(errors, e => e.Contains("must have a name", StringComparison.OrdinalIgnoreCase));
        Assert.Contains(errors, e => e.Contains("duplicate mapping id", StringComparison.OrdinalIgnoreCase));
        Assert.Contains(errors, e => e.Contains("Duplicate analogue configuration id", StringComparison.OrdinalIgnoreCase));
        Assert.Contains(errors, e => e.Contains("missing its calibration", StringComparison.OrdinalIgnoreCase));
        Assert.Contains(errors, e => e.Contains("radial deadzone", StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public void Store_RoundTripsSchemaSixLibrariesAndCompositionReferences()
    {
        using var temp = new TempDirectory();
        var store = new MappingProfileStore(temp.File("mapping_profiles.json"));
        var profile = Profile("child", "parent", KeyMapping("own-k", InputKey.K));
        profile.MappingGroupIds.Add("g-one");
        profile.MappingGroupIds.Add("g-two");
        profile.AnalogConfigId = "cfg-1";
        profile.AnalogCalibration = Calibration(0.3);
        var parent = Profile("parent");

        var document = new MappingProfileStoreDocument
        {
            SelectedSlot = 2,
            SlotProfiles = new Dictionary<uint, string> { [2] = "child" },
            Profiles = new List<MappingProfile> { parent, profile },
            MappingGroups = new List<MappingGroup>
            {
                new()
                {
                    Id = "g-one",
                    Name = "Group one",
                    Mappings = { KeyMapping("g1-k", InputKey.K, priority: 12) },
                },
            },
            AnalogConfigs = new List<AnalogConfigDefinition>
            {
                new() { Id = "cfg-1", Name = "Config one", Calibration = Calibration(0.25) },
            },
        };

        store.SaveDocument(document);
        var json = File.ReadAllText(store.FilePath);
        Assert.Contains($"\"schemaVersion\": {MappingProfileStore.CurrentSchemaVersion}", json);
        Assert.Contains("\"mappingGroups\"", json);
        Assert.Contains("\"analogConfigs\"", json);
        Assert.Contains("\"parentProfileId\": \"parent\"", json);
        Assert.Contains("\"mappingGroupIds\"", json);
        Assert.Contains("\"analogConfigId\": \"cfg-1\"", json);

        var loaded = store.LoadDocument();
        Assert.Equal(2u, loaded.SelectedSlot);
        Assert.Equal("child", loaded.SlotProfiles[2]);
        var group = Assert.Single(loaded.MappingGroups);
        Assert.Equal("g-one", group.Id);
        Assert.Equal(12, Assert.Single(group.Mappings).Priority);
        var config = Assert.Single(loaded.AnalogConfigs);
        Assert.Equal(0.25, config.Calibration.LeftStick.RadialDeadzone);
        var loadedChild = loaded.Profiles.Single(p => p.ProfileId == "child");
        Assert.Equal("parent", loadedChild.ParentProfileId);
        Assert.Equal(new[] { "g-one", "g-two" }, loadedChild.MappingGroupIds);
        Assert.Equal("cfg-1", loadedChild.AnalogConfigId);
        Assert.Equal(MappingProfileStore.CurrentSchemaVersion, loadedChild.SchemaVersion);
        Assert.Empty(loadedChild.Validate());
    }

    [Fact]
    public void Store_LegacySchemaFive_IgnoresLibrariesAndCompositionReferences()
    {
        const string legacyJson = """
            {
              "schemaVersion": 5,
              "mappingGroups": [
                {
                  "id": "g",
                  "name": "Group",
                  "mappings": [
                    {
                      "mappingId": "m",
                      "direction": "KeyboardToGamepad",
                      "enabled": true,
                      "sourceDeviceId": "keyboard",
                      "sourceInputKind": "Key",
                      "sourceNativeCode": 75,
                      "sourceSemanticId": "Key.K",
                      "targetType": "VirtualGamepadButton",
                      "targetControlId": 4096,
                      "targetLabel": "A",
                      "targetSemanticId": "Pad.FaceSouth"
                    }
                  ]
                }
              ],
              "analogConfigs": [
                { "id": "cfg", "name": "Config", "calibration": {} }
              ],
              "profiles": [
                {
                  "profileId": "legacy",
                  "name": "Legacy",
                  "keyboardLayoutId": "ansi-104",
                  "controllerVisualLayoutId": "xbox-360",
                  "parentProfileId": "ghost",
                  "mappingGroupIds": [ "g" ],
                  "analogConfigId": "cfg"
                }
              ]
            }
            """;

        var document = MappingProfileStore.FromJsonDocument(legacyJson);

        Assert.Equal(MappingProfileStore.CurrentSchemaVersion, document.SchemaVersion);
        Assert.Empty(document.MappingGroups);
        Assert.Empty(document.AnalogConfigs);
        var profile = Assert.Single(document.Profiles);
        Assert.Null(profile.ParentProfileId);
        Assert.Empty(profile.MappingGroupIds);
        Assert.Null(profile.AnalogConfigId);
        Assert.Equal(MappingProfileStore.CurrentSchemaVersion, profile.SchemaVersion);
    }

    [Fact]
    public void Store_CorruptMainRecoversFromBackup_AndReportsWhenBackupIsAlsoInvalid()
    {
        using var temp = new TempDirectory();
        var path = temp.File("mapping_profiles.json");
        var store = new MappingProfileStore(path);
        var first = Profile("first", null, KeyMapping("first-k", InputKey.K));
        var second = Profile("second", null, KeyMapping("second-k", InputKey.K));
        store.Save(new[] { first });
        store.Save(new[] { second });
        Assert.True(File.Exists(MappingProfileStore.GetBackupPath(path)));

        File.WriteAllText(path, "{ not valid json");
        var recovered = store.LoadDocument();
        Assert.True(store.LastLoadRecoveredFromBackup);
        Assert.Equal("first", Assert.Single(recovered.Profiles).ProfileId);

        File.WriteAllText(MappingProfileStore.GetBackupPath(path), "{ also broken");
        var exception = Assert.Throws<InvalidOperationException>(() => store.LoadDocument());
        Assert.Contains("backup is invalid", exception.Message, StringComparison.OrdinalIgnoreCase);
        Assert.False(store.TryLoadBackup(out _));

        Assert.True(store.TryCreateBackup());
        File.WriteAllText(path, "{ broken main");
        Assert.False(store.TryLoadBackup(out var backupDocument));
        Assert.Null(backupDocument);
    }

    [Fact]
    public void Exchange_ExportImportRoundTrip_PreservesLibrariesReferencesAndSlotState_AndComparesEqual()
    {
        var child = Profile("child", "parent", KeyMapping("own-k", InputKey.K));
        child.MappingGroupIds.Add("g");
        child.AnalogConfigId = "cfg";
        var document = new MappingProfileStoreDocument
        {
            SelectedSlot = 4,
            SlotProfiles = new Dictionary<uint, string> { [1] = "parent", [4] = "child" },
            Profiles = new List<MappingProfile> { Profile("parent", null, KeyMapping("parent-l", InputKey.L)), child },
            MappingGroups = new List<MappingGroup>
            {
                new() { Id = "g", Name = "G", Mappings = { KeyMapping("group-j", InputKey.J) } },
            },
            AnalogConfigs = new List<AnalogConfigDefinition>
            {
                new() { Id = "cfg", Name = "Cfg", Calibration = Calibration(0.31) },
            },
        };

        var json = MappingCompositionExchange.ExportDocument(document);
        Assert.Contains("\"format\": \"bread-mapping-composition\"", json);
        Assert.Contains($"\"schemaVersion\": {MappingCompositionExchange.CurrentSchemaVersion}", json);

        var imported = MappingCompositionExchange.Import(json);
        Assert.Equal(MappingCompositionExchange.FormatName, imported.Format);
        Assert.Equal(MappingCompositionExchange.CurrentSchemaVersion, imported.SchemaVersion);
        Assert.Equal(4u, imported.SelectedSlot);
        Assert.Equal("child", imported.SlotProfiles[4]);
        Assert.Equal(2, imported.Profiles.Count);
        Assert.Equal("g", Assert.Single(imported.MappingGroups).Id);
        Assert.Equal(0.31, Assert.Single(imported.AnalogConfigs).Calibration.LeftStick.RadialDeadzone);

        var reimported = imported.ToDocument();
        var comparison = MappingCompositionExchange.Compare(document, reimported);
        Assert.False(comparison.HasDifferences, string.Join("; ", comparison.Differences));

        reimported.Profiles.Single(p => p.ProfileId == "child").MappingGroupIds.Add("g-extra");
        reimported.MappingGroups[0].Mappings.Add(KeyMapping("group-z", InputKey.Z));
        reimported.AnalogConfigs[0].Calibration = Calibration(0.4);
        var changed = MappingCompositionExchange.Compare(document, reimported);
        Assert.True(changed.HasDifferences);
        Assert.Contains(changed.Differences, d => d.Contains("child", StringComparison.OrdinalIgnoreCase) && d.Contains("mapping groups differ", StringComparison.OrdinalIgnoreCase));
        Assert.Contains(changed.Differences, d => d.Contains("mapping group 'g'", StringComparison.OrdinalIgnoreCase));
        Assert.Contains(changed.Differences, d => d.Contains("analogue configuration 'cfg' calibration differs", StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public void Exchange_ImportFileExportFile_AndLegacySchemaFiveMappingDocument_Migrates()
    {
        using var temp = new TempDirectory();
        var path = temp.File("composition.json");
        var document = new MappingProfileStoreDocument
        {
            Profiles = new List<MappingProfile> { Profile("only", null, KeyMapping("only-k", InputKey.K)) },
            MappingGroups = new List<MappingGroup> { new() { Id = "g", Name = "G" } },
        };
        MappingCompositionExchange.ExportFile(document, path);
        var imported = MappingCompositionExchange.ImportFile(path);
        Assert.Equal("only", Assert.Single(imported.Profiles).ProfileId);
        Assert.Single(imported.MappingGroups);

        const string legacy = """
            {
              "schemaVersion": 5,
              "selectedSlot": 1,
              "slotProfiles": { "1": "legacy" },
              "profiles": [
                {
                  "profileId": "legacy",
                  "name": "Legacy",
                  "keyboardLayoutId": "ansi-104",
                  "controllerVisualLayoutId": "xbox-360",
                  "contexts": [
                    {
                      "id": "ctx",
                      "name": "Ctx",
                      "priority": 5,
                      "activation": "ModifiersHeld",
                      "modifiers": [ "LeftShift" ],
                      "requiredStates": "EmulationRunning",
                      "mappings": []
                    }
                  ]
                }
              ]
            }
            """;
        var migrated = MappingCompositionExchange.Import(legacy);
        Assert.Equal(MappingCompositionExchange.LegacyMappingFormatName, migrated.Format);
        Assert.Equal(5, migrated.SchemaVersion);
        Assert.Equal(1u, migrated.SelectedSlot);
        Assert.Equal("legacy", migrated.SlotProfiles[1]);
        var profile = Assert.Single(migrated.Profiles);
        Assert.Equal(MappingProfileStore.CurrentSchemaVersion, profile.SchemaVersion);
        Assert.Equal("ctx", Assert.Single(profile.Contexts).Id);
        Assert.Empty(migrated.MappingGroups);
        Assert.Empty(migrated.AnalogConfigs);
    }

    [Fact]
    public void Exchange_RejectsUnsupportedFormatFutureSchemaAndMalformedContent_AndNeverExecutesTypeMetadata()
    {
        Assert.Throws<InvalidOperationException>(() => MappingCompositionExchange.Import("   "));
        Assert.Throws<InvalidOperationException>(() => MappingCompositionExchange.Import("{ not json"));
        Assert.Throws<InvalidOperationException>(() => MappingCompositionExchange.Import("[1,2,3]"));
        Assert.Throws<InvalidDataException>(() => MappingCompositionExchange.Import(
            """{ "format": "something-else", "schemaVersion": 1, "profiles": [] }"""));
        Assert.Throws<InvalidDataException>(() => MappingCompositionExchange.Import(
            $$"""{ "format": "bread-mapping-composition", "schemaVersion": {{MappingCompositionExchange.CurrentSchemaVersion + 1}}, "profiles": [] }"""));
        Assert.Throws<InvalidDataException>(() => MappingCompositionExchange.Import(
            """{ "format": "bread-mapping-composition", "schemaVersion": "one", "profiles": [] }"""));
        Assert.Throws<InvalidDataException>(() => MappingCompositionExchange.Import(
            $$"""{ "schemaVersion": {{MappingProfileStore.CurrentSchemaVersion + 1}}, "profiles": [] }"""));

        // System.Text.Json concrete DTOs ignore "$type"; nothing in the payload is instantiated.
        const string withTypeMetadata = """
            {
              "format": "bread-mapping-composition",
              "schemaVersion": 1,
              "$type": "System.Diagnostics.Process, System.Diagnostics.Process",
              "profiles": [
                {
                  "profileId": "safe",
                  "name": "Safe",
                  "keyboardLayoutId": "ansi-104",
                  "controllerVisualLayoutId": "xbox-360",
                  "$type": "System.IO.FileInfo, System.Runtime",
                  "mappings": []
                }
              ]
            }
            """;
        var imported = MappingCompositionExchange.Import(withTypeMetadata);
        var profile = Assert.Single(imported.Profiles);
        Assert.Equal("safe", profile.ProfileId);
        Assert.IsType<MappingProfile>(profile);
    }
}
