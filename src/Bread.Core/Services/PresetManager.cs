namespace Bread.Core.Services;

using System.Collections.ObjectModel;
using Bread.Core.Domain;
using Bread.Core.Emulation;
using Bread.Core.Preset;
using Microsoft.Extensions.Logging;

/// <summary>
/// UI-agnostic equivalent of the legacy <c>PresetDataManager</c>: loads, backs up and persists
/// user presets while keeping built-in (immutable) presets in memory.
/// </summary>
public sealed class PresetManager
{
    public const string PresetsFileName = "splitter_presets.xml";

    public const string BackupFileName = "splitter_presets_backup.xml";

    private readonly ILogger<PresetManager>? _logger;
    private PresetData _data;

    public PresetManager(string presetsFilePath, ILogger<PresetManager>? logger = null)
    {
        if (string.IsNullOrWhiteSpace(presetsFilePath))
        {
            throw new ArgumentException("A presets file path is required.", nameof(presetsFilePath));
        }

        PresetsFilePath = presetsFilePath;
        BackupFilePath = Path.Combine(
            Path.GetDirectoryName(Path.GetFullPath(presetsFilePath)) ?? string.Empty,
            BackupFileName);
        _logger = logger;
        _data = new PresetData();
    }

    /// <summary>
    /// Raised after a malformed presets file was detected. Subscribers (UI) can show a notification.
    /// </summary>
    public event EventHandler<PresetLoadFailedEventArgs>? LoadFailed;

    public string PresetsFilePath { get; }

    public string BackupFilePath { get; }

    public Exception? LastLoadError { get; private set; }

    public ObservableCollection<Preset> Presets => _data.Presets;

    /// <summary>
    /// Reads the presets file. A missing file is not an error (built-in presets are returned).
    /// A malformed file is backed up and replaced by built-in presets in memory.
    /// </summary>
    /// <param name="slots">
    /// Optional emulation slots that get invalidated with <see cref="SlotInvalidationReason.Presets_Parse_Failed"/>
    /// when the presets file is malformed.
    /// </param>
    /// <returns><see langword="true"/> when the file was loaded successfully or does not exist.</returns>
    public bool Load(IEnumerable<IEmulationSlot>? slots = null)
    {
        _data = new PresetData();
        LastLoadError = null;

        if (!File.Exists(PresetsFilePath))
        {
            return true;
        }

        try
        {
            _data = PresetData.Deserialize(PresetsFilePath);
            return true;
        }
        catch (Exception exception)
        {
            LastLoadError = exception;
            _logger?.LogError(exception, "Reading presets file [{File}] failed", PresetsFilePath);

            var isBackupCreated = TryCreateBackup();

            if (slots is not null)
            {
                foreach (var slot in slots)
                {
                    slot.InvalidateReason = SlotInvalidationReason.Presets_Parse_Failed;
                }
            }

            LoadFailed?.Invoke(this, new PresetLoadFailedEventArgs(exception, isBackupCreated, BackupFilePath));
            return false;
        }
    }

    /// <summary>
    /// Persists the current presets to <see cref="PresetsFilePath"/> using an atomic
    /// write (temp file then rename) and creates a backup before modification.
    /// </summary>
    public void Save()
    {
        ValidatePresets();
        EnsureDirectoryFor(PresetsFilePath);
        CreateBackupIfMissing();
        _data.Serialize(PresetsFilePath);
    }

    /// <summary>
    /// Persists the current presets to <paramref name="fileFullPath"/> using an atomic
    /// write (temp file then rename).
    /// </summary>
    public void Save(string fileFullPath)
    {
        ValidatePresets();
        EnsureDirectoryFor(fileFullPath);
        _data.Serialize(fileFullPath);
    }

    private void ValidatePresets()
    {
        foreach (var preset in _data.Presets)
        {
            var errors = PresetValidator.Validate(preset);
            if (errors.Count > 0)
            {
                throw new InvalidOperationException(
                    $"Preset '{preset.Name}' is invalid: {string.Join("; ", errors)}");
            }
        }
    }

    private static void EnsureDirectoryFor(string filePath)
    {
        var directory = Path.GetDirectoryName(Path.GetFullPath(filePath));
        if (!string.IsNullOrEmpty(directory))
        {
            Directory.CreateDirectory(directory);
        }
    }

    private void CreateBackupIfMissing()
    {
        if (!File.Exists(PresetsFilePath) || File.Exists(BackupFilePath))
        {
            return;
        }

        try
        {
            File.Copy(PresetsFilePath, BackupFilePath);
            _logger?.LogInformation("Presets backup created at {BackupFile}", BackupFilePath);
        }
        catch (Exception exception)
        {
            _logger?.LogWarning(exception, "Presets backup failed before save");
        }
    }

    public void AddPreset(Preset preset)
    {
        ArgumentNullException.ThrowIfNull(preset);
        _data.Presets.Add(preset);
    }

    public bool DeletePreset(Preset preset)
    {
        ArgumentNullException.ThrowIfNull(preset);
        if (IsProtectedPreset(preset.Name))
        {
            return false;
        }

        return _data.Presets.Remove(preset);
    }

    public bool IsProtectedPreset(string? presetName) =>
        presetName is not null
        && Preset.ImmutablePresets.Any(x => string.Equals(x.Name, presetName, StringComparison.InvariantCultureIgnoreCase));

    public Preset? FindPreset(string presetName) =>
        Presets.FirstOrDefault(x => string.Equals(x.Name, presetName, StringComparison.OrdinalIgnoreCase));

    /// <summary>
    /// Compares a preset against the copy stored on disk.
    /// </summary>
    public bool IsPresetChanged(Preset preset)
    {
        ArgumentNullException.ThrowIfNull(preset);

        if (IsProtectedPreset(preset.Name))
        {
            return false;
        }

        if (!Presets.Contains(preset))
        {
            throw new InvalidOperationException(
                "The following preset does not exist in the current preset data: " + preset);
        }

        if (!File.Exists(PresetsFilePath))
        {
            return true;
        }

        try
        {
            var fileData = PresetData.Deserialize(PresetsFilePath);
            var original = fileData.Presets.FirstOrDefault(x => string.Equals(x.Name, preset.Name, StringComparison.Ordinal));
            if (original is null)
            {
                return true;
            }

            return !string.Equals(original.ToXml(), preset.ToXml(), StringComparison.Ordinal);
        }
        catch (Exception exception)
        {
            _logger?.LogWarning(exception, "Could not compare preset [{Preset}] with the file copy", preset.Name);
            return true;
        }
    }

    private bool TryCreateBackup()
    {
        if (!File.Exists(PresetsFilePath) || File.Exists(BackupFilePath))
        {
            // Nothing to back up, or an earlier backup is already preserved.
            return false;
        }

        try
        {
            File.Copy(PresetsFilePath, BackupFilePath);
            _logger?.LogWarning("Backup of presets file created at {BackupFile}", BackupFilePath);
            return true;
        }
        catch (Exception exception)
        {
            _logger?.LogError(exception, "Presets file backup failed");
            return false;
        }
    }
}
