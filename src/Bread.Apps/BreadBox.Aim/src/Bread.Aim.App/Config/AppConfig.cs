using System.Collections.ObjectModel;
using System.IO;
using System.Windows;
using System.Windows.Forms;
using Bread.Aim.Core;
using Bread.Aim.AI;
using Bread.Aim.Input;
using Bread.Aim.Input.Contracts;
using Bread.Aim.Types;
using Newtonsoft.Json;
using Nextended.UI.Input;
using Nextended.UI.Input.Gamepad;
using JsonSerializer = System.Text.Json.JsonSerializer;


namespace Bread.Aim.Config;

public class AppConfig : BaseSettings
{
    
    public const string DefaultConfigPath = $"{Constants.ConfigBasePath}\\Default.cfg";

    /// <summary>
    ///     Walks the loaded JSON and removes every <c>OcrConditionTree</c> /
    ///     <c>AntiOcrConditionTree</c> / <c>ConditionTree</c> property. Used as the fallback path
    ///     when a pre-polymorphism config can't be deserialized because its tree children are
    ///     empty <c>{}</c> objects with no <c>$type</c> discriminator. After stripping, the new
    ///     trees default-construct empty and <see cref="ActionTrigger.EnsureTreeMigrated"/> /
    ///     <see cref="AimDisengageRule.EnsureTreeMigrated"/> re-seed them from the legacy flat
    ///     <c>OcrConditions</c> / <c>RegionName</c> fields.
    /// </summary>
    private static string StripConditionTreesFromJson(string json)
    {
        try
        {
            var root = System.Text.Json.Nodes.JsonNode.Parse(json);
            if (root == null) return json;
            StripPropertyRecursive(root, "OcrConditionTree");
            StripPropertyRecursive(root, "AntiOcrConditionTree");
            StripPropertyRecursive(root, "ConditionTree");
            return root.ToJsonString(new System.Text.Json.JsonSerializerOptions { WriteIndented = true });
        }
        catch
        {
            return json;
        }
    }

    private static void StripPropertyRecursive(System.Text.Json.Nodes.JsonNode node, string propertyName)
    {
        switch (node)
        {
            case System.Text.Json.Nodes.JsonObject obj:
                if (obj.ContainsKey(propertyName)) obj.Remove(propertyName);
                foreach (var kv in obj.ToList())
                    if (kv.Value != null) StripPropertyRecursive(kv.Value, propertyName);
                break;
            case System.Text.Json.Nodes.JsonArray arr:
                foreach (var item in arr)
                    if (item != null) StripPropertyRecursive(item, propertyName);
                break;
        }
    }

    [JsonIgnore]
    public string? Path
    {
        get;
        set
        {
            if (SetField(ref field, value))
                OnPropertyChanged(nameof(EffectiveConfigLabel));
        }
    }

    /// <summary>
    ///     Optional user-facing display name for this config, shown (and inline-editable) in the
    ///     title bar above the source select. When empty, the UI falls back to the config file
    ///     name without extension via <see cref="EffectiveConfigLabel"/>.
    /// </summary>
    public string ConfigLabel
    {
        get;
        set
        {
            if (SetField(ref field, value))
                OnPropertyChanged(nameof(EffectiveConfigLabel));
        }
    } = "";

    /// <summary>
    ///     The label to display: <see cref="ConfigLabel"/> when set, otherwise the current config's
    ///     file name without extension (or "Default" when no path is known yet).
    /// </summary>
    [JsonIgnore]
    public string EffectiveConfigLabel =>
        !string.IsNullOrWhiteSpace(ConfigLabel)
            ? ConfigLabel
            : (!string.IsNullOrEmpty(Path) ? System.IO.Path.GetFileNameWithoutExtension(Path) : "Default");

    public static AppConfig Current { get; private set; }

    public string LastLoadedModel { get; set; } = "N/A";

    public string LastLoadedConfig = "N/A";
    public string SuggestedModelName => SliderSettings.SuggestedModel;
    
    /// <summary>User-chosen accent colour (ARGB hex). Drives the whole theme on top of the neutral base.</summary>
    public string AccentColorHex { get; set; } = ColorToHex(ThemePalette.PurplePalette.AccentColor);

    /// <summary>Accent colour used while the global "active" toggle is on (ARGB hex).</summary>
    public string ActiveAccentColorHex { get; set; } = ColorToHex(ThemePalette.GreenPalette.AccentColor);

    /// <summary><see cref="System.Windows.Media.Color"/> view over <see cref="AccentColorHex"/> for the picker.</summary>
    [JsonIgnore]
    public System.Windows.Media.Color AccentColorValue
    {
        get => HexToColor(AccentColorHex, ThemePalette.PurplePalette.AccentColor);
        set => AccentColorHex = ColorToHex(value);
    }

    [JsonIgnore]
    public System.Windows.Media.Color ActiveAccentColorValue
    {
        get => HexToColor(ActiveAccentColorHex, ThemePalette.GreenPalette.AccentColor);
        set => ActiveAccentColorHex = ColorToHex(value);
    }

    private static string ColorToHex(System.Windows.Media.Color c) => $"#{c.A:X2}{c.R:X2}{c.G:X2}{c.B:X2}";

    private static System.Windows.Media.Color HexToColor(string hex, System.Windows.Media.Color fallback)
    {
        try { return (System.Windows.Media.Color)System.Windows.Media.ColorConverter.ConvertFromString(hex); }
        catch { return fallback; }
    }

    public AppThemeMode ThemeMode { get; set; } = AppThemeMode.System;
    public BindingSettings BindingSettings { get; set; } = new();
    public SliderSettings SliderSettings { get; set; } = new();
    public ToggleState ToggleState { get; set; } = new();
    public MinimizeState MinimizeState { get; set; } = new();
    public DropdownState DropdownState { get; set; } = new();
    public ColorState ColorState { get; set; } = new();
    public AntiRecoilSettings AntiRecoilSettings { get; set; } = new();
    public FileLocationState FileLocationState { get; set; } = new();
    public AISettings AISettings { get; set; } = new();
    public AimSettings AimSettings { get; set; } = new();
    public ControllerSettings ControllerSettings { get; set; } = new();
    public ActiveProcessSettings ActiveProcessSettings { get; set; } = new();
    public CrosshairSettings CrosshairSettings { get; set; } = new();
    public OcrSettings OcrSettings { get; set; } = new();
    public RapidFireSettings RapidFireSettings { get; set; } = new();
    public LayoutConfiguration LayoutConfiguration { get; set; } = new();

    /// <summary>
    ///     Per-game rules that pause aim assist while a HUD OCR reading matches (e.g. "scoped",
    ///     "knife"). Evaluated by <see cref="Bread.Aim.AI.AimDisengage"/>.
    /// </summary>
    public ObservableCollection<AimDisengageRule> AimDisengageRules
    {
        get;
        set => SetField(ref field, value);
    } = new();

    public ObservableCollection<ActionTrigger> Triggers
    {
        get;
        set => SetField(ref field, value);
    } = new()
    {
        new ActionTrigger()
        {
            Name = "Primary Fire",
            Enabled = true,
            TriggerKeys = [GamepadSlider.LeftTrigger, MouseButtons.Right],
            TriggerKeysOperator = KeyOperator.Or,
            Delay = 0,
            BreakTime = 0,
            ExecutionIntersectionCheck = TriggerCheck.HeadIntersectingCenter,
            ExecutionIntersectionArea = RelativeRect.Default
        },
        new ActionTrigger()
        {
            Name = "Rapid Fire",
            Enabled = false,
            NeedsDetection = false,
            TriggerKeys = [GamepadSlider.LeftTrigger, MouseButtons.Right],
            TriggerKeysOperator = KeyOperator.Or,
            Actions = [MouseButtons.Left, GamepadSlider.RightTrigger],
            Delay = 0,
            BreakTime = 0,
            ExecutionIntersectionCheck = TriggerCheck.None,
        },
        new ActionTrigger()
        {
            Name = "Auto Throw",
            Enabled = false,
            NeedsDetection = true,
            AntiTriggerKeys = [GamepadSlider.LeftTrigger, MouseButtons.Right],
            AntiTriggerKeysOperator = KeyOperator.And,
            Actions = [Keys.O, GamepadButton.RightShoulder],
            Delay = 0,
            BreakTime = 0,
            ExecutionIntersectionCheck = TriggerCheck.IntersectingCenter,
        },
        new ActionTrigger()
        {
            Name = "Ping",
            Enabled = true,
            NeedsDetection = true,
            TriggerKeys = [GamepadSlider.LeftTrigger],
            TriggerKeysOperator = KeyOperator.And,
            Actions = [MouseButtons.Middle, GamepadButton.Up],
            Delay = 0,
            BreakTime = 1,
            ExecutionIntersectionCheck = TriggerCheck.IntersectingCenter,
        },
    };

    public string? Language
    {
        get;
        set => SetField(ref field, value);
    }

    public CaptureSource CaptureSource
    {
        get;
        set => SetField(ref field, value);
    } = AI.CaptureSource.MainScreen();

    public static AppConfig Load(string? path = null)
    {
        if (path == null)
        {
            path = GetLastConfigPath();
            if(path == null || !File.Exists(path))
                path = DefaultConfigPath;
        }
        try
        {
            if (File.Exists(path))
            {
                SaveLastConfigPath(path);
                string json = LegacyInputBindingMigration.Migrate(File.ReadAllText(path));
                json = LegacyInputBindingMigration.MigrateTriggerMinimums(json);

                try
                {
                    Current = JsonSerializer.Deserialize<AppConfig>(json);
                }
                catch (System.Text.Json.JsonException ex) when (ex.Message.Contains("Deserialization of interface or abstract types"))
                {
                    // Pre-polymorphism configs persisted OcrConditionNode children as empty {}
                    // objects (no type discriminator) — the abstract base can't deserialize them.
                    // Strip every *ConditionTree object from the JSON and retry; the legacy flat
                    // OcrConditions list survives untouched and the migration step below re-seeds
                    // the tree from it. The user loses nothing meaningful because those empty
                    // children carried no data in the first place.
                    Console.WriteLine($"[AppConfig] Stripping legacy abstract-typed condition trees from config: {ex.Message}");
                    json = StripConditionTreesFromJson(json);
                    Current = JsonSerializer.Deserialize<AppConfig>(json);
                }
                Current.Path = path;
                Current.LastLoadedConfig = path;
            }
            else
            {
                Current = new AppConfig();
            }
        }
        catch (Exception ex)
        {
            // A corrupt / forward-incompatible config (e.g. an unknown polymorphic $type from a renamed
            // type or a hand-edited file) must NOT silently vanish: back up the original before falling
            // back to defaults, because the next Save would otherwise overwrite it for good.
            Console.WriteLine($"Error loading configuration: {ex}");
            try
            {
                if (path != null && File.Exists(path))
                    File.Copy(path, path + ".corrupt.bak", overwrite: true);
            }
            catch { /* backup is best-effort */ }
            Current = new AppConfig();
        }
        // Migrations that translate older config schemas into the new shapes. Each MigrateXyz
        // method is idempotent (gated by its own schema-version field) so re-loading the same
        // config doesn't double-seed anything.
        Current.AntiRecoilSettings?.MigrateLegacyIfNeeded();
        Current.MigrateSmartNeuralSwitch();
        Current.ControllerSettings?.MigrateManualOverrideDefault();
        // Seed a Default aim profile from the live aim settings on first load under the profile
        // schema, and repair a dangling/empty active id. Idempotent.
        Current.AimSettings?.MigrateLegacyIfNeeded();
        Current.MigrateGlobalConfidence();

        // Triggers: migrate the legacy flat OcrConditions list into the new OcrConditionTree
        // (AND group by default). Idempotent — re-running on an already-migrated config is a no-op.
        if (Current.Triggers != null)
            foreach (var t in Current.Triggers) t?.EnsureTreeMigrated();

        // AimDisengageRule: each existing rule had a single (RegionName, Comparison, Value) row;
        // seed each rule's new ConditionTree with that single leaf if it hasn't been migrated yet.
        if (Current.AimDisengageRules != null)
            foreach (var r in Current.AimDisengageRules) r?.EnsureTreeMigrated();

        ConfigLoaded?.Invoke(null, new EventArgs<AppConfig>(Current));
        Current.RaiseAllPropertiesChanged();
        return Current;
    }

    /// <summary>
    ///     The global "Smart Neural Anti-Recoil" switch is gone; Smart Neural is a profile engine. On its own (no
    ///     profile at all) the switch compensated with Smart Neural, so that config gets an active Smart Neural
    ///     profile. Next to profiles it changed nothing beyond requiring itself for a Smart Neural profile, which
    ///     now works alone. Idempotent: the switch is cleared and not written back.
    /// </summary>
    internal void MigrateSmartNeuralSwitch()
    {
        if (ToggleState is not { LegacySmartNeuralAntiRecoil: true } toggles) return;
        toggles.LegacySmartNeuralAntiRecoil = false;
        if (AntiRecoilSettings is not { Profiles.Count: 0 } antiRecoil) return;
        var profile = new AntiRecoilProfile
        {
            Id = Guid.NewGuid().ToString("N"),
            Name = "Smart Neural",
            Mode = AntiRecoilMode.SmartNeural,
        };
        antiRecoil.Profiles.Add(profile);
        antiRecoil.ActiveProfileId = profile.Id;
    }

    /// <summary>
    ///     The minimum confidence was one global value; now every aim profile, every trigger and the ESP have
    ///     their own. A config that still carries the global value hands it to all of them, so it behaves as
    ///     before. Idempotent: the global value is cleared and not written back.
    /// </summary>
    internal void MigrateGlobalConfidence()
    {
        if (SliderSettings is not { LegacyAIMinimumConfidence: { } confidence } sliders) return;
        sliders.LegacyAIMinimumConfidence = null;
        sliders.ESPMinimumConfidence = confidence;
        if (AimSettings?.Profiles != null)
            foreach (var profile in AimSettings.Profiles) profile.MinConfidence = confidence;
        if (Triggers != null)
            foreach (var trigger in Triggers) trigger.MinConfidence = confidence;
    }

    public static void BindToDataContext(FrameworkElement element)
    {
        element.DataContext = Current;
        ConfigLoaded += (sender, e) => element.DataContext = e.Value;
    }

    public void Save(string? path = null)
    {
        path ??= Path ?? DefaultConfigPath;
        Save<AppConfig>(path);
    }

    public static event EventHandler<EventArgs<AppConfig>>? ConfigLoaded;

    private static void SaveLastConfigPath(string path)
    {
        var file = System.IO.Path.Combine(AppSettingsPath(), "LastConfigPath.cfg");
        File.WriteAllText(file, path);
    }

    /// <summary>
    ///     Root of the per-user state (last config, window settings, ...). Setting the
    ///     environment variable BREADBOX_AIM_PROFILE_DIR redirects it, so a test run can start like a first
    ///     install without touching the real profile.
    /// </summary>
    internal static string ProfileRoot() =>
        Environment.GetEnvironmentVariable("BREADBOX_AIM_PROFILE_DIR") is { Length: > 0 } dir
            ? dir
            : Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData);

    internal static string AppSettingsPath()
    {
        var folderPath = System.IO.Path.Combine(ProfileRoot(), "BreadBox", "Aim");
        Directory.CreateDirectory(folderPath);
        return folderPath;
    }

    private static string? GetLastConfigPath()
    {
        var file = System.IO.Path.Combine(AppSettingsPath(), "LastConfigPath.cfg");
        return File.Exists(file) ? File.ReadAllText(file) : null;
    }

}
