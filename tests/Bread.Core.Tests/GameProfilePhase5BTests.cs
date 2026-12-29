namespace Bread.Core.Tests;

using Bread.Core.Profiles;

public class GameProfilePhase5BTests
{
    private static List<GameProfile> RichProfiles() => new()
    {
        new GameProfile
        {
            Name = "Shooter",
            Priority = 5,
            Processes = { "shooter", "arena.exe" },
            Executables = { @"C:\Games\Shooter\shooter.exe" },
            Launchers = { "steam" },
            SlotNumbers = { 1, 2 },
            PresetName = "shooter"
        },
        new GameProfile
        {
            Name = "Fallback",
            Priority = -1,
            Processes = { "shooter" },
            PresetFile = "fallback.json"
        }
    };

    [Fact]
    public void Store_JsonRoundTrip_PreservesPrioritySlotsExecutablesAndLaunchers()
    {
        var json = GameProfileStore.ToJson(RichProfiles());
        Assert.Contains("\"schemaVersion\": 1", json, StringComparison.Ordinal);

        var loaded = GameProfileStore.FromJson(json);

        Assert.Equal(2, loaded.Count);
        var shooter = loaded[0];
        Assert.Equal(5, shooter.Priority);
        Assert.Equal(new[] { 1u, 2u }, shooter.SlotNumbers);
        Assert.Equal(new[] { "steam" }, shooter.Launchers);
        Assert.Equal(new[] { @"C:\Games\Shooter\shooter.exe" }, shooter.Executables);
        Assert.Equal(-1, loaded[1].Priority);
        Assert.Empty(loaded[1].SlotNumbers);
    }

    [Fact]
    public void Store_YamlRoundTrip_PreservesExtendedFields()
    {
        var yaml = GameProfileStore.ToYaml(RichProfiles());
        Assert.Contains("priority: 5", yaml, StringComparison.Ordinal);
        Assert.Contains("executables:", yaml, StringComparison.Ordinal);
        Assert.Contains("launchers:", yaml, StringComparison.Ordinal);
        Assert.Contains("slots:", yaml, StringComparison.Ordinal);

        var loaded = GameProfileStore.FromYaml(yaml);

        Assert.Equal("Shooter", loaded[0].Name);
        Assert.Equal(5, loaded[0].Priority);
        Assert.Equal(new[] { 1u, 2u }, loaded[0].SlotNumbers);
        Assert.Equal(new[] { "steam" }, loaded[0].Launchers);
        Assert.Equal(new[] { @"C:\Games\Shooter\shooter.exe" }, loaded[0].Executables);
        Assert.Equal(-1, loaded[1].Priority);
    }

    [Fact]
    public void Store_FromJson_RejectsFutureSchemaVersion()
    {
        var json = """{ "schemaVersion": 2, "profiles": [] }""";
        var error = Assert.Throws<InvalidDataException>(() => GameProfileStore.FromJson(json));
        Assert.Contains("newer", error.Message, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void Store_SaveKeepsBackupAndRecoversFromCorruptMain()
    {
        using var temp = new TempDirectory();
        var path = temp.File("profiles.yaml");
        var store = new GameProfileStore(new[]
        {
            new GameProfile { Name = "First", Processes = { "one" } }
        });
        store.Save(path);

        store.Profiles[0].Name = "Second";
        store.Profiles[0].Processes.Add("two");
        store.Save(path);

        var backup = GameProfileStore.GetBackupPath(path);
        Assert.True(File.Exists(backup));
        Assert.Contains("First", File.ReadAllText(backup), StringComparison.Ordinal);
        Assert.Contains("Second", File.ReadAllText(path), StringComparison.Ordinal);

        File.WriteAllText(path, "not: [valid yaml");
        var recovered = new GameProfileStore();
        recovered.Load(path);

        Assert.True(recovered.LastLoadRecoveredFromBackup);
        Assert.Equal("First", Assert.Single(recovered.Profiles).Name);
        Assert.NotNull(recovered.LastValidation);
    }

    [Fact]
    public void Store_LoadWithCorruptMainAndInvalidBackup_ThrowsAndPreservesBackup()
    {
        using var temp = new TempDirectory();
        var path = temp.File("profiles.yaml");
        var backup = GameProfileStore.GetBackupPath(path);
        File.WriteAllText(path, "not: [valid");
        File.WriteAllText(backup, "also: [broken");

        var store = new GameProfileStore();
        var error = Assert.Throws<InvalidOperationException>(() => store.Load(path));
        Assert.Contains("backup", error.Message, StringComparison.OrdinalIgnoreCase);
        Assert.Equal("also: [broken", File.ReadAllText(backup));
        Assert.Empty(store.Profiles);
    }

    [Fact]
    public void Store_SaveRejectsInvalidProfilesAndDoesNotWrite()
    {
        using var temp = new TempDirectory();
        var path = temp.File("profiles.json");
        var store = new GameProfileStore(new[]
        {
            new GameProfile { Name = "Same", Processes = { "one" } },
            new GameProfile { Name = "same", Processes = { "two" } }
        });

        var error = Assert.Throws<InvalidOperationException>(() => store.Save(path));
        Assert.Contains("duplicate profile name", error.Message, StringComparison.OrdinalIgnoreCase);
        Assert.False(File.Exists(path));
    }

    [Fact]
    public void Validator_ReportsErrorsAndWarnings()
    {
        var result = GameProfileValidator.Validate(new[]
        {
            new GameProfile { Name = "Game", Processes = { "game" }, Priority = 1 },
            new GameProfile { Name = "GAME", Processes = { "other" }, SlotNumbers = { 5 }, Priority = 1 },
            new GameProfile { Name = "", Processes = { "x" }, Priority = 1 },
            new GameProfile { Name = "Marker", Priority = 1 }
        });

        Assert.False(result.IsValid);
        Assert.Contains(result.Errors, error => error.Contains("duplicate profile name", StringComparison.OrdinalIgnoreCase));
        Assert.Contains(result.Errors, error => error.Contains("slot 5", StringComparison.OrdinalIgnoreCase));
        Assert.Contains(result.Errors, error => error.Contains("name is required", StringComparison.OrdinalIgnoreCase));
        Assert.Contains(result.Warnings, warning => warning.Contains("no process", StringComparison.OrdinalIgnoreCase));
        Assert.Contains(result.Warnings, warning => warning.Contains("same priority", StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public void Resolver_PriorityWinsThenListOrderAndHonorsSlotFilter()
    {
        var low = new GameProfile { Name = "Low", Priority = 1, Processes = { "game" } };
        var high = new GameProfile { Name = "High", Priority = 10, Processes = { "game" } };
        var tie = new GameProfile { Name = "Tie", Priority = 1, Processes = { "game" } };
        var slot2 = new GameProfile { Name = "Slot2", Priority = 50, Processes = { "game" }, SlotNumbers = { 2 } };
        var disabled = new GameProfile { Name = "Disabled", Priority = 99, Processes = { "game" }, Enabled = false };
        var profiles = new[] { low, high, tie, slot2, disabled };
        var snapshot = new[] { new RunningProcessInfo(10, "game") };

        Assert.Same(high, ProfileResolver.Resolve(profiles, snapshot, slotNumber: 1));
        Assert.Same(slot2, ProfileResolver.Resolve(profiles, snapshot, slotNumber: 2));
        Assert.Same(slot2, ProfileResolver.Resolve(profiles, snapshot));

        high.Priority = 0;
        slot2.Priority = 0;
        Assert.Same(low, ProfileResolver.Resolve(profiles, snapshot, slotNumber: 1));

        Assert.Null(ProfileResolver.Resolve(profiles, new[] { new RunningProcessInfo(1, "other") }, slotNumber: 1));
    }

    [Fact]
    public void Resolver_MatchesExecutablePathsAndLaunchers()
    {
        var byPath = new GameProfile { Name = "Path", Executables = { @"C:\Games\Arena\arena.exe" } };
        var byLauncher = new GameProfile { Name = "Launcher", Launchers = { "steam" } };
        var profiles = new[] { byPath, byLauncher };

        var pathMatch = ProfileResolver.Resolve(
            new[] { byPath },
            new[] { new RunningProcessInfo(1, "arena", @"c:\games\arena\ARENA.EXE") });
        Assert.Same(byPath, pathMatch);
        Assert.Null(ProfileResolver.Resolve(
            new[] { byPath },
            new[] { new RunningProcessInfo(1, "arena", @"C:\Other\arena.exe") }));

        var launcherMatch = ProfileResolver.Resolve(
            profiles,
            new[] { new RunningProcessInfo(2, "steam", @"C:\Program Files\Steam\steam.exe") });
        Assert.Same(byLauncher, launcherMatch);

        var bareExecutable = new GameProfile { Name = "Bare", Executables = { "retroarch.exe" } };
        Assert.Same(
            bareExecutable,
            ProfileResolver.Resolve(new[] { bareExecutable }, new[] { new RunningProcessInfo(3, "retroarch", @"D:\Emu\retroarch.exe") }));
    }

    [Fact]
    public void Resolver_ResolveAll_ReturnsOnlyMatchingSlots()
    {
        var first = new GameProfile { Name = "First", Processes = { "game" }, SlotNumbers = { 1 } };
        var profiles = new[] { first, new GameProfile { Name = "All", Processes = { "other" } } };
        var snapshot = new[] { new RunningProcessInfo(1, "GAME") };

        var result = ProfileResolver.ResolveAll(profiles, snapshot, new[] { 1u, 2u });

        Assert.Same(first, result[1]);
        Assert.False(result.ContainsKey(2));
    }
}
