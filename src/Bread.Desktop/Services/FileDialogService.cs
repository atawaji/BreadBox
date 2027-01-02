namespace Bread.Desktop.Services;

using System.IO;
using System.Threading.Tasks;
using Avalonia.Controls;
using Avalonia.Platform.Storage;

/// <summary>
/// Small wrapper over Avalonia's storage provider for the desktop pages that choose a local
/// import/export file. Returns a local path or null when the user cancels.
/// </summary>
public static class FileDialogService
{
    public static async Task<string?> OpenFileAsync(
        TopLevel? owner,
        string title,
        string description,
        string extension)
    {
        if (owner?.StorageProvider is not { } storage)
        {
            return null;
        }

        var files = await storage.OpenFilePickerAsync(new FilePickerOpenOptions
        {
            Title = title,
            AllowMultiple = false,
            FileTypeFilter = new[] { CreateFileType(description, extension) },
        });
        return files.Count > 0 ? files[0].TryGetLocalPath() : null;
    }

    public static async Task<string?> SaveFileAsync(
        TopLevel? owner,
        string title,
        string description,
        string extension,
        string suggestedPath)
    {
        if (owner?.StorageProvider is not { } storage)
        {
            return null;
        }

        var file = await storage.SaveFilePickerAsync(new FilePickerSaveOptions
        {
            Title = title,
            SuggestedFileName = Path.GetFileName(suggestedPath),
            SuggestedStartLocation = await TryGetStartFolderAsync(storage, suggestedPath),
            DefaultExtension = extension.TrimStart('.'),
            FileTypeChoices = new[] { CreateFileType(description, extension) },
            ShowOverwritePrompt = true,
        });
        return file?.TryGetLocalPath();
    }

    private static FilePickerFileType CreateFileType(string description, string extension) =>
        new(description)
        {
            Patterns = new[] { $"*{extension}" },
        };

    private static async Task<IStorageFolder?> TryGetStartFolderAsync(
        IStorageProvider storage,
        string suggestedPath)
    {
        try
        {
            var directory = Path.GetDirectoryName(suggestedPath);
            if (string.IsNullOrWhiteSpace(directory) || !Directory.Exists(directory))
            {
                return null;
            }

            return await storage.TryGetFolderFromPathAsync(directory);
        }
        catch
        {
            return null;
        }
    }
}
