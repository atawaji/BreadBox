namespace Bread.Application;

using Bread.Core.Analog;
using Bread.Core.Emulation;
using Bread.Core.Input;
using Bread.Core.Macros;
using Bread.Core.Preset;
using Bread.Core.Services;
using Bread.Core.Translation;
using Bread.Infrastructure.Masking;

/// <summary>
/// Settings used to compose and configure a <see cref="BreadHost"/>.
/// </summary>
public sealed class BreadHostOptions
{
    public const string GameProfilesFileName = "game_profiles.yaml";

    /// <summary>
    /// Gets the default data directory (<c>%LocalAppData%\Bread</c>).
    /// </summary>
    public static string DefaultDataDirectory => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        "Bread");

    /// <summary>Gets the presets file path (legacy compatible UTF-16 XML).</summary>
    public string PresetsFilePath { get; init; } = Path.Combine(DefaultDataDirectory, PresetManager.PresetsFileName);

    /// <summary>Gets the game profiles file path (YAML or JSON by extension).</summary>
    public string GameProfilesFilePath { get; init; } = Path.Combine(DefaultDataDirectory, GameProfilesFileName);

    /// <summary>Gets the visual mapping profiles JSON file path.</summary>
    public string MappingProfilesFilePath { get; init; } = Path.Combine(DefaultDataDirectory, MappingProfileStore.FileName);

    /// <summary>Gets the analogue trajectory library JSON file path.</summary>
    public string TrajectoriesFilePath { get; init; } = Path.Combine(DefaultDataDirectory, TrajectoryLibraryStore.FileName);

    /// <summary>Gets the macro studio library JSON file path.</summary>
    public string MacrosFilePath { get; init; } = Path.Combine(DefaultDataDirectory, MacroLibraryStore.FileName);

    /// <summary>Gets how many macros may run at the same time (1-8).</summary>
    public int MaxConcurrentMacros { get; init; } = 2;

    /// <summary>Gets a value indicating whether the hidshim-style masking service is composed.</summary>
    public bool EnableHidMasking { get; init; } = true;

    /// <summary>Gets the options used to locate and invoke the masking proxy.</summary>
    public HidShimOptions HidShimOptions { get; init; } = new();

    /// <summary>Gets the options of the translation pipeline (async channel, watchdog, SOCD...).</summary>
    public SplitterOptions SplitterOptions { get; init; } = new();

    /// <summary>Gets the options of the emulation manager (slot limit, start/stop throttle...).</summary>
    public EmulationManagerOptions EmulationManagerOptions { get; init; } = new();

    /// <summary>Gets how many slots are created when the host starts (1-4).</summary>
    public int InitialSlotCount { get; init; } = 1;

    /// <summary>Gets the preset name assigned to new slots when available; falls back to the built-in default.</summary>
    public string DefaultPresetName { get; init; } = Preset.Default.Name;

    /// <summary>
    /// Gets how often running processes are polled to activate a matching game profile.
    /// Use <see cref="TimeSpan.Zero"/> to disable periodic polling.
    /// </summary>
    public TimeSpan GameProfilePollInterval { get; init; } = TimeSpan.FromSeconds(2);
}
