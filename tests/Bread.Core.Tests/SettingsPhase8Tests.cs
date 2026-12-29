namespace Bread.Core.Tests;

using Bread.Core.Settings;
using Bread.Core.Translation;

public sealed class SettingsPhase8Tests
{
    [Theory]
    [InlineData("Ctrl+Alt+F9", "Ctrl+Alt+F9")]
    [InlineData("alt + shift + a", "Alt+Shift+A")]
    [InlineData("Win+Space", "Win+Space")]
    [InlineData("Ctrl+Num5", "Ctrl+Num5")]
    [InlineData("F12", "F12")]
    [InlineData("Control+PageUp", "Ctrl+PageUp")]
    public void GestureParsesAndNormalizesToCanonicalSpelling(string input, string expected)
    {
        Assert.True(HotkeyGesture.TryParse(input, out var gesture));
        Assert.Equal(expected, gesture.Normalized);
        Assert.True(gesture.IsValid);
    }

    [Theory]
    [InlineData("")]
    [InlineData("Ctrl+Alt")]
    [InlineData("A+B")]
    [InlineData("Ctrl+Shift+Ctrl")]
    [InlineData("Hyper+F1")]
    [InlineData("F25")]
    public void GestureRejectsInvalidChords(string input)
    {
        Assert.False(HotkeyGesture.TryParse(input, out _));
    }

    [Fact]
    public void GestureEqualityIgnoresModifierOrderForConflicts()
    {
        Assert.True(HotkeyGesture.TryParse("Ctrl+Alt+F9", out var first));
        Assert.True(HotkeyGesture.TryParse("Alt+Ctrl+F9", out var second));
        Assert.Equal(first, second);
        Assert.Equal(first.GetHashCode(), second.GetHashCode());
    }

    [Fact]
    public void ValidateRejectsDuplicateGesturesAndUnknownActions()
    {
        var settings = new AppSettings();
        settings.Hotkeys.Bindings["ToggleEmulation"] = "Ctrl+Alt+F9";
        settings.Hotkeys.Bindings["EmergencyStop"] = "Alt+Ctrl+F9";
        settings.Hotkeys.Bindings["NotAnAction"] = "Ctrl+F1";

        var errors = settings.Validate();

        Assert.Contains(errors, error => error.Contains("both ToggleEmulation and EmergencyStop"));
        Assert.Contains(errors, error => error.Contains("Unknown hotkey action"));
    }

    [Fact]
    public void ValidateFlagsOutOfRangeValuesAndUnknownTheme()
    {
        var settings = new AppSettings();
        settings.General.Theme = "Solarized";
        settings.General.Language = "fr-FR";
        settings.Performance.InputQueueCapacity = 2;
        settings.Performance.MovementQueueCapacity = 99999;
        settings.Performance.StuckKeyTimeoutSeconds = 0;
        settings.Input.MouseMoveDeadZone = 99;
        settings.Profiles.PollIntervalSeconds = 99;
        settings.Diagnostics.RefreshIntervalMs = 10;

        var errors = settings.Validate();

        Assert.Contains(errors, error => error.Contains("Theme"));
        Assert.Contains(errors, error => error.Contains("Language"));
        Assert.Contains(errors, error => error.Contains("Input queue capacity"));
        Assert.Contains(errors, error => error.Contains("Movement queue capacity"));
        Assert.Contains(errors, error => error.Contains("Stuck-key timeout"));
        Assert.Contains(errors, error => error.Contains("dead zone"));
        Assert.Contains(errors, error => error.Contains("poll interval"));
        Assert.Contains(errors, error => error.Contains("Diagnostics refresh"));
    }

    [Fact]
    public void StoreRoundTripsAndKeepsBackup()
    {
        var dir = Path.Combine(Path.GetTempPath(), "bread-settings-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        try
        {
            var path = Path.Combine(dir, SettingsStore.FileName);
            var store = new SettingsStore(path);
            var settings = new AppSettings();
            settings.General.Theme = "Dark";
            settings.General.StartMinimized = true;
            settings.Hotkeys.Bindings["ToggleEmulation"] = "alt+ctrl+f9";
            store.Save(settings);

            var loaded = store.Load();
            Assert.Equal("Dark", loaded.General.Theme);
            Assert.True(loaded.General.StartMinimized);
            Assert.Equal("Ctrl+Alt+F9", loaded.Hotkeys.Bindings["ToggleEmulation"]);
            Assert.False(store.LastLoadRecoveredFromBackup);

            settings.General.Theme = "Light";
            store.Save(settings);
            Assert.True(File.Exists(SettingsStore.GetBackupPath(path)));
            Assert.Equal("Dark", store.Load().General.Theme == "Light" ? "Dark" : "unexpected");

            File.WriteAllText(path, "{not json");
            var recovered = store.Load();
            Assert.True(store.LastLoadRecoveredFromBackup);
            Assert.Equal("Dark", recovered.General.Theme);
        }
        finally
        {
            Directory.Delete(dir, recursive: true);
        }
    }

    [Fact]
    public void StoreRejectsInvalidSettingsAndCorruptFilesFallBackToDefaults()
    {
        var dir = Path.Combine(Path.GetTempPath(), "bread-settings-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        try
        {
            var path = Path.Combine(dir, SettingsStore.FileName);
            var store = new SettingsStore(path);
            var invalid = new AppSettings();
            invalid.Performance.InputQueueCapacity = 1;
            Assert.Throws<InvalidDataException>(() => store.Save(invalid));
            Assert.False(File.Exists(path));

            File.WriteAllText(path, "{ bad");
            var loaded = store.Load();
            Assert.NotNull(store.LastLoadError);
            Assert.Equal("Asynchronous", loaded.Performance.ProcessingMode.ToString());
            Assert.Equal("System", loaded.General.Theme);
        }
        finally
        {
            Directory.Delete(dir, recursive: true);
        }
    }

    [Fact]
    public void UiModeDefaultsToSimpleForFreshProfilesAndClones()
    {
        var settings = new AppSettings();

        Assert.Equal(AppSettings.UiModeSimple, settings.General.UiMode);
        Assert.Empty(settings.Validate());

        settings.General.UiMode = AppSettings.UiModeExpert;
        var clone = settings.Clone();
        clone.General.UiMode = AppSettings.UiModeSimple;
        Assert.Equal(AppSettings.UiModeExpert, settings.General.UiMode);
    }

    [Fact]
    public void StoreUpgradesLegacyProfileWithoutUiModeToExpert()
    {
        var dir = Path.Combine(Path.GetTempPath(), "bread-uimode-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        try
        {
            var path = Path.Combine(dir, SettingsStore.FileName);
            File.WriteAllText(path, "{ \"schemaVersion\": 1, \"general\": { \"theme\": \"Dark\" } }");
            var store = new SettingsStore(path);

            var loaded = store.Load();

            Assert.Equal(AppSettings.UiModeExpert, loaded.General.UiMode);
            Assert.Equal("Dark", loaded.General.Theme);
            Assert.Null(store.LastLoadError);

            // Also applies when an old document has no general object at all.
            File.WriteAllText(path, "{ \"schemaVersion\": 1 }");
            Assert.Equal(AppSettings.UiModeExpert, store.Load().General.UiMode);
        }
        finally
        {
            Directory.Delete(dir, recursive: true);
        }
    }

    [Fact]
    public void StoreRoundTripsExplicitUiModeAndValidatesUnknownValues()
    {
        var dir = Path.Combine(Path.GetTempPath(), "bread-uimode-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        try
        {
            var path = Path.Combine(dir, SettingsStore.FileName);
            var store = new SettingsStore(path);

            // Saving a brand-new Simple profile writes the field, so reload keeps Simple.
            store.Save(new AppSettings());
            Assert.Contains("\"uiMode\": \"Simple\"", File.ReadAllText(path));
            Assert.Equal(AppSettings.UiModeSimple, store.Load().General.UiMode);

            var expert = new AppSettings();
            expert.General.UiMode = "expert";
            Assert.Empty(expert.Validate());
            expert.Normalize();
            Assert.Equal(AppSettings.UiModeExpert, expert.General.UiMode);
            store.Save(expert);
            Assert.Equal(AppSettings.UiModeExpert, store.Load().General.UiMode);

            var invalid = new AppSettings();
            invalid.General.UiMode = "Compact";
            Assert.Contains(invalid.Validate(), error => error.Contains("UI mode"));
        }
        finally
        {
            Directory.Delete(dir, recursive: true);
        }
    }

    [Fact]
    public void BuildSplitterOptionsUsesPersistedPerformanceValues()
    {
        var settings = new AppSettings();
        settings.Performance.ProcessingMode = ProcessingMode.LowLatency;
        settings.Performance.InputQueueCapacity = 128;
        settings.Performance.MovementQueueCapacity = 32;
        settings.Performance.StuckKeyTimeoutSeconds = 4;

        var options = settings.BuildSplitterOptions();

        Assert.Equal(ProcessingMode.LowLatency, options.Mode);
        Assert.Equal(128, options.InputQueueCapacity);
        Assert.Equal(32, options.MovementQueueCapacity);
        Assert.Equal(TimeSpan.FromSeconds(4), options.StuckKeyTimeout);
        Assert.Equal(TimeSpan.FromMilliseconds(100), options.StuckKeySweepInterval);
    }
}
