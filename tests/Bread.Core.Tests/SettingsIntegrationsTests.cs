namespace Bread.Core.Tests;

using Bread.Core.Settings;

public sealed class SettingsIntegrationsTests
{
    private static string CreateTempDirectory(string prefix)
    {
        var dir = Path.Combine(Path.GetTempPath(), prefix + "-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        return dir;
    }

    [Fact]
    public void FreshSettingsHaveIntegrationsDefaultsAndSchemaVersionOne()
    {
        var settings = new AppSettings();

        Assert.Equal(1, AppSettings.CurrentSchemaVersion);
        Assert.Equal(1, settings.SchemaVersion);
        Assert.NotNull(settings.Integrations);
        Assert.False(settings.Integrations.AutoStart);
        Assert.Equal(string.Empty, settings.Integrations.TargetProcess);
        Assert.Empty(settings.Validate());
    }

    [Fact]
    public void MissingSettingsFileStartsWithDefaultIntegrations()
    {
        var dir = CreateTempDirectory("bread-integrations");
        try
        {
            var path = Path.Combine(dir, SettingsStore.FileName);
            var store = new SettingsStore(path);

            var loaded = store.Load();

            Assert.False(File.Exists(path));
            Assert.NotNull(loaded.Integrations);
            Assert.False(loaded.Integrations.AutoStart);
            Assert.Equal(string.Empty, loaded.Integrations.TargetProcess);
            Assert.Null(store.LastLoadError);
            Assert.False(store.LastLoadRecoveredFromBackup);
        }
        finally
        {
            Directory.Delete(dir, recursive: true);
        }
    }

    [Fact]
    public void CloneDetachesIntegrationsSection()
    {
        var original = new AppSettings();
        original.Integrations.AutoStart = true;
        original.Integrations.TargetProcess = "shooter.exe";

        var clone = original.Clone();

        Assert.NotSame(original.Integrations, clone.Integrations);
        Assert.True(clone.Integrations.AutoStart);
        Assert.Equal("shooter.exe", clone.Integrations.TargetProcess);

        clone.Integrations.AutoStart = false;
        clone.Integrations.TargetProcess = "other.exe";

        Assert.True(original.Integrations.AutoStart);
        Assert.Equal("shooter.exe", original.Integrations.TargetProcess);
    }

    [Fact]
    public void ValidateRejectsOverlongTargetProcessAndFillsNullSection()
    {
        var settings = new AppSettings();

        settings.Integrations.TargetProcess = new string('a', 260);
        Assert.Empty(settings.Validate());

        settings.Integrations.TargetProcess = new string('a', 261);
        Assert.Contains(settings.Validate(), error => error.Contains("Integrations target process"));

        // A null target process is normalized to empty rather than failing validation.
        settings.Integrations.TargetProcess = null!;
        Assert.Empty(settings.Validate());
        Assert.Equal(string.Empty, settings.Integrations.TargetProcess);

        // A null section is filled with defaults by Validate.
        settings.Integrations = null!;
        Assert.Empty(settings.Validate());
        Assert.NotNull(settings.Integrations);
        Assert.False(settings.Integrations.AutoStart);
        Assert.Equal(string.Empty, settings.Integrations.TargetProcess);
    }

    [Fact]
    public void NormalizeTrimsTargetProcess()
    {
        var settings = new AppSettings();
        settings.Integrations.TargetProcess = "   C:\\Games\\Shooter\\shooter.exe   ";

        settings.Normalize();

        Assert.Equal("C:\\Games\\Shooter\\shooter.exe", settings.Integrations.TargetProcess);

        // Validate fills a null target process so Normalize does not throw afterwards.
        settings.Integrations.TargetProcess = null!;
        Assert.Empty(settings.Validate());
        settings.Normalize();
        Assert.Equal(string.Empty, settings.Integrations.TargetProcess);
    }

    [Fact]
    public void LegacyDocumentWithoutIntegrationsSectionMigratesFromSetup()
    {
        var dir = CreateTempDirectory("bread-integrations");
        try
        {
            var path = Path.Combine(dir, SettingsStore.FileName);
            var store = new SettingsStore(path);

            // Legacy profile: setup opted into integrations with a target process, no integrations section.
            File.WriteAllText(
                path,
                """
                {
                  "schemaVersion": 1,
                  "general": { "uiMode": "Expert" },
                  "setup": {
                    "completed": true,
                    "scenario": "custom",
                    "targetProcess": "  shooter.exe  ",
                    "integrationsEnabled": true,
                    "resumeStep": 6
                  }
                }
                """);
            var migrated = store.Load();

            Assert.True(migrated.Integrations.AutoStart);
            Assert.Equal("shooter.exe", migrated.Integrations.TargetProcess);
            Assert.True(migrated.Setup.IntegrationsEnabled);
            Assert.Equal("shooter.exe", migrated.Setup.TargetProcess);
            Assert.Null(store.LastLoadError);

            // Legacy profile that declined the opt-in migrates to AutoStart false and empty target.
            File.WriteAllText(
                path,
                """
                {
                  "schemaVersion": 1,
                  "setup": { "completed": true, "integrationsEnabled": false, "targetProcess": "" }
                }
                """);
            var declined = store.Load();
            Assert.False(declined.Integrations.AutoStart);
            Assert.Equal(string.Empty, declined.Integrations.TargetProcess);

            // Profile with neither setup nor integrations: legacy setup rule applies first, then
            // the integrations seed reads the upgraded (default) setup values.
            File.WriteAllText(path, "{ \"schemaVersion\": 1, \"general\": { \"theme\": \"Dark\" } }");
            var bare = store.Load();
            Assert.True(bare.Setup.Completed);
            Assert.False(bare.Integrations.AutoStart);
            Assert.Equal(string.Empty, bare.Integrations.TargetProcess);
            Assert.False(bare.Setup.IntegrationsEnabled);
        }
        finally
        {
            Directory.Delete(dir, recursive: true);
        }
    }

    [Fact]
    public void DocumentWithIntegrationsSectionKeepsItsOwnValues()
    {
        var dir = CreateTempDirectory("bread-integrations");
        try
        {
            var path = Path.Combine(dir, SettingsStore.FileName);
            var store = new SettingsStore(path);

            // The integrations section, once present, is authoritative even when it disagrees
            // with the setup wizard answers.
            File.WriteAllText(
                path,
                """
                {
                  "schemaVersion": 1,
                  "general": { "uiMode": "Simple" },
                  "setup": {
                    "completed": true,
                    "scenario": "custom",
                    "targetProcess": "setup-target.exe",
                    "integrationsEnabled": true
                  },
                  "integrations": {
                    "autoStart": false,
                    "targetProcess": "  integration-target.exe  "
                  }
                }
                """);
            var loaded = store.Load();

            Assert.False(loaded.Integrations.AutoStart);
            Assert.Equal("integration-target.exe", loaded.Integrations.TargetProcess);
            Assert.True(loaded.Setup.IntegrationsEnabled);
            Assert.Equal("setup-target.exe", loaded.Setup.TargetProcess);
            Assert.Null(store.LastLoadError);

            // Section name matching is case-insensitive, so an empty integrations object counts
            // as present and keeps its defaults instead of migrating from setup.
            File.WriteAllText(
                path,
                "{ \"schemaVersion\": 1, \"setup\": { \"integrationsEnabled\": true, \"targetProcess\": \"setup-target.exe\" }, \"Integrations\": { } }");
            var emptySection = store.Load();
            Assert.False(emptySection.Integrations.AutoStart);
            Assert.Equal(string.Empty, emptySection.Integrations.TargetProcess);
            Assert.True(emptySection.Setup.IntegrationsEnabled);

            // A null or malformed integrations value is not a section, so migration still applies.
            File.WriteAllText(
                path,
                "{ \"schemaVersion\": 1, \"setup\": { \"integrationsEnabled\": true, \"targetProcess\": \"setup-target.exe\" }, \"integrations\": null }");
            var nullSection = store.Load();
            Assert.True(nullSection.Integrations.AutoStart);
            Assert.Equal("setup-target.exe", nullSection.Integrations.TargetProcess);

            // A null target process inside the section is normalized to empty.
            File.WriteAllText(
                path,
                "{ \"schemaVersion\": 1, \"integrations\": { \"autoStart\": true, \"targetProcess\": null } }");
            var nullTarget = store.Load();
            Assert.True(nullTarget.Integrations.AutoStart);
            Assert.Equal(string.Empty, nullTarget.Integrations.TargetProcess);
            Assert.Null(store.LastLoadError);
        }
        finally
        {
            Directory.Delete(dir, recursive: true);
        }
    }

    [Fact]
    public void SavedProfileWritesIntegrationsSectionAndLeavesSetupFieldsUntouched()
    {
        var dir = CreateTempDirectory("bread-integrations");
        try
        {
            var path = Path.Combine(dir, SettingsStore.FileName);
            var store = new SettingsStore(path);

            var settings = new AppSettings();
            settings.Setup.Completed = true;
            settings.Setup.Scenario = SetupPreferences.ScenarioCustom;
            settings.Setup.TargetProcess = "setup-target.exe";
            settings.Setup.KeyboardBlockingEnabled = true;
            settings.Setup.IntegrationsEnabled = false;
            settings.Setup.ResumeStep = 6;
            settings.Integrations.AutoStart = true;
            settings.Integrations.TargetProcess = "  integration-target.exe  ";
            store.Save(settings);

            var json = File.ReadAllText(path);
            Assert.Contains("\"integrations\"", json);

            var loaded = store.Load();
            Assert.True(loaded.Integrations.AutoStart);
            Assert.Equal("integration-target.exe", loaded.Integrations.TargetProcess);
            Assert.True(loaded.Setup.Completed);
            Assert.Equal(SetupPreferences.ScenarioCustom, loaded.Setup.Scenario);
            Assert.Equal("setup-target.exe", loaded.Setup.TargetProcess);
            Assert.True(loaded.Setup.KeyboardBlockingEnabled);
            Assert.False(loaded.Setup.IntegrationsEnabled);
            Assert.Equal(6, loaded.Setup.ResumeStep);
            Assert.Null(store.LastLoadError);

            // Save -> edit -> Load: the second save becomes current and the first is the backup.
            var edited = loaded.Clone();
            edited.Integrations.AutoStart = false;
            edited.Integrations.TargetProcess = "other.exe";
            store.Save(edited);

            var reloaded = store.Load();
            Assert.False(reloaded.Integrations.AutoStart);
            Assert.Equal("other.exe", reloaded.Integrations.TargetProcess);
            Assert.Equal("setup-target.exe", reloaded.Setup.TargetProcess);
            Assert.False(reloaded.Setup.IntegrationsEnabled);

            var backup = new SettingsStore(SettingsStore.GetBackupPath(path));
            var fromBackup = backup.Load();
            Assert.True(fromBackup.Integrations.AutoStart);
            Assert.Equal("integration-target.exe", fromBackup.Integrations.TargetProcess);
        }
        finally
        {
            Directory.Delete(dir, recursive: true);
        }
    }

    [Fact]
    public void BackupRecoveryAppliesLegacyIntegrationsRuleWhenBackupLacksSection()
    {
        var dir = CreateTempDirectory("bread-integrations");
        try
        {
            var path = Path.Combine(dir, SettingsStore.FileName);
            var store = new SettingsStore(path);

            // Backup is a legacy document (no integrations section) with the wizard opt-in answered.
            File.WriteAllText(
                SettingsStore.GetBackupPath(path),
                """
                {
                  "schemaVersion": 1,
                  "general": { "theme": "Dark" },
                  "setup": {
                    "completed": true,
                    "scenario": "custom",
                    "targetProcess": "backup-target.exe",
                    "integrationsEnabled": true
                  }
                }
                """);
            File.WriteAllText(path, "{ not json");

            var recovered = store.Load();

            Assert.True(store.LastLoadRecoveredFromBackup);
            Assert.NotNull(store.LastLoadError);
            Assert.True(recovered.Integrations.AutoStart);
            Assert.Equal("backup-target.exe", recovered.Integrations.TargetProcess);
            Assert.True(recovered.Setup.IntegrationsEnabled);
            Assert.Equal("Dark", recovered.General.Theme);

            // When the backup already has an integrations section, recovery keeps its values.
            File.WriteAllText(
                SettingsStore.GetBackupPath(path),
                """
                {
                  "schemaVersion": 1,
                  "setup": { "completed": true, "integrationsEnabled": true, "targetProcess": "setup-target.exe" },
                  "integrations": { "autoStart": false, "targetProcess": "modern-target.exe" }
                }
                """);
            var modernRecovered = store.Load();
            Assert.True(store.LastLoadRecoveredFromBackup);
            Assert.False(modernRecovered.Integrations.AutoStart);
            Assert.Equal("modern-target.exe", modernRecovered.Integrations.TargetProcess);
            Assert.True(modernRecovered.Setup.IntegrationsEnabled);

            // Unreadable settings and backup fall back to defaults with the integrations section intact.
            File.WriteAllText(path, "{ not json");
            File.WriteAllText(SettingsStore.GetBackupPath(path), "{ also not json");
            var defaults = store.Load();
            Assert.NotNull(store.LastLoadError);
            Assert.NotNull(defaults.Integrations);
            Assert.False(defaults.Integrations.AutoStart);
            Assert.Equal(string.Empty, defaults.Integrations.TargetProcess);
        }
        finally
        {
            Directory.Delete(dir, recursive: true);
        }
    }
}
