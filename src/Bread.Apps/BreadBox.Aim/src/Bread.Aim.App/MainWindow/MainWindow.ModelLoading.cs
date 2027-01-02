using System.IO;
using System.Windows;
using Bread.Aim.Config;
using Bread.Aim.Core;
using Bread.Aim.Localization;
using Bread.Aim.Other;
using Bread.Aim.UI.Visuality;
using Nextended.Core.Extensions;

namespace Bread.Aim;

public partial class MainWindow
{
    internal void LoadModel(string? modelName = null)
    {
        // Do NOT dispose here. FileManager.LoadModel owns the atomic swap:
        // create new manager first, then dispose the previous one off the UI thread.
        LoadLastModel(modelName);
    }

    internal void LoadLastModel(string? modelName = null)
    {
        modelName ??= Config?.LastLoadedModel;
        // Resolve against the app base directory — relative paths fail when cwd differs.
        string modelsDir = Path.GetFullPath(Path.Combine(AppDomain.CurrentDomain.BaseDirectory, ApplicationConstants.ModelsBasePath));
        Directory.CreateDirectory(modelsDir);
        var lastLoaded = Path.Combine(modelsDir, modelName ?? string.Empty);
        var modelPath = File.Exists(lastLoaded)
            ? lastLoaded
            : Path.Combine(modelsDir, ApplicationConstants.DefaultModel);
        if (File.Exists(modelPath))
        {
            ModelLoadPending = true;
            if (_fileManager != null)
                _ = _fileManager.LoadModel(Path.GetFileName(modelPath), modelPath, force: FileManager.CurrentlyLoadingModel);
            else
                ModelLoadPending = false;
        }
        else if (!IsModelLoaded)
        {
            ModelLoadPending = false;
        }
        UpdateModelText();
    }

    /// <summary>
    ///     Copies the bundled default model (<c>Resources\default.onnx</c>, shipped next to the exe)
    ///     into <c>bin\models</c> if it isn't there yet, then loads it. Backs the "Load default
    ///     model" button on <see cref="Bread.Aim.UI.UILibrary.NoModelCard"/>.
    /// </summary>
    public async Task LoadDefaultModelAsync()
    {
        var baseDir = AppDomain.CurrentDomain.BaseDirectory;
        var modelsDir = Path.Combine(baseDir, "bin", "models");
        Directory.CreateDirectory(modelsDir);
        var dest = Path.Combine(modelsDir, ApplicationConstants.DefaultModel);

        if (!File.Exists(dest))
        {
            var src = Path.Combine(baseDir, "Resources", ApplicationConstants.DefaultModel);
            if (!File.Exists(src))
                throw new FileNotFoundException(Locale.LoadDefaultModelMissing);
            File.Copy(src, dest);
        }

        // Copy the FP16 sibling next to it too so Precision = Auto/FP16 can pick it up.
        const string fp16Name = "default.fp16.onnx";
        var fp16Dest = Path.Combine(modelsDir, fp16Name);
        if (!File.Exists(fp16Dest))
        {
            var fp16Src = Path.Combine(baseDir, "Resources", fp16Name);
            if (File.Exists(fp16Src))
                try { File.Copy(fp16Src, fp16Dest); } catch { /* fp16 optional — fall back to FP32 */ }
        }

        ModelLoadPending = true;
        if (_fileManager != null)
            await _fileManager.LoadModel(ApplicationConstants.DefaultModel,
                Path.Combine(ApplicationConstants.ModelsBasePath, ApplicationConstants.DefaultModel));
    }

    private void UpdateModelText() => CallPropertyChanged(nameof(ModelStatusText));

    internal void DeleteModel(string model, bool confirmed = false)
    {
        var path = Path.Combine(Constants.ModelsBasePath, model);
        if (File.Exists(path))
        {
            if (!confirmed)
            {
                var res = MessageDialog.Show(
                    Locale.ConfirmModelDelete.FormatWith(model), Locale.DeleteModel,
                    MessageDialog.DialogButtons.YesNo,
                    MessageDialog.DialogIcon.Question,
                    owner: this,
                    defaultResult: MessageDialog.DialogResult.No);
                if (res == MessageDialog.DialogResult.No)
                    return;
            }
            File.Delete(path);
        }
    }
}
