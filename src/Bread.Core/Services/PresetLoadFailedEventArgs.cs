namespace Bread.Core.Services;

/// <summary>
/// Raised when the presets file could not be read or parsed.
/// </summary>
public sealed class PresetLoadFailedEventArgs : EventArgs
{
    public PresetLoadFailedEventArgs(Exception exception, bool isBackupCreated, string backupFilePath)
    {
        Exception = exception ?? throw new ArgumentNullException(nameof(exception));
        IsBackupCreated = isBackupCreated;
        BackupFilePath = backupFilePath;
    }

    public Exception Exception { get; }

    public bool IsBackupCreated { get; }

    public string BackupFilePath { get; }
}
