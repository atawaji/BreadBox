using System.Collections.ObjectModel;
using System.IO;
using System.Windows;
using Bread.Aim.Config;
using Bread.Aim.Core;
using Bread.Aim.UI.Visuality;
using Nextended.Core.Extensions;

namespace Bread.Aim.Other;

/// <summary>
///     Owns the models / configs folders, their file watchers, and the model loading pipeline.
///     UI-agnostic: exposes observable collections + notices; pages bind or subscribe to <see cref="StateChanged"/>.
/// </summary>
public class FileManager : IDisposable
{
    public FileSystemWatcher? ModelFileWatcher;
    public FileSystemWatcher? ConfigFileWatcher;

    public bool InQuittingState = false;

    public static AIManager? AIManager;

    /// <summary>Model files (file names) currently present in <c>bin\models</c>.</summary>
    public ObservableCollection<string> Models { get; } = new();

    /// <summary>Config files (file names) currently present in <c>bin\configs</c>.</summary>
    public ObservableCollection<string> Configs { get; } = new();

    public string? SelectedModel { get; private set; }
    public string? SelectedConfig { get; private set; }

    public string ModelNotice { get; private set; } = string.Empty;
    public string ConfigNotice { get; private set; } = string.Empty;

    /// <summary>Raised on the UI thread after models/configs/notices change.</summary>
    public event Action? StateChanged;

    public FileManager()
    {
        CheckForRequiredFolders();
        InitializeFileWatchers();
        RefreshModels();
        RefreshConfigs();
    }

    private static void CheckForRequiredFolders()
    {
        string baseDir = AppDomain.CurrentDomain.BaseDirectory;
        string[] dirs = [Constants.ModelsBasePath, Constants.ImagesBasePath, Constants.LabelsBasePath, Constants.ConfigBasePath, Constants.AntiRecoilConfigBasePath];

        try
        {
            foreach (string dir in dirs)
            {
                string fullPath = Path.Combine(baseDir, dir);
                if (!Directory.Exists(fullPath))
                    Directory.CreateDirectory(fullPath);
            }
        }
        catch (Exception ex)
        {
            MessageDialog.Show($"Error creating a required directory: {ex}", icon: MessageDialog.DialogIcon.Error);
            Application.Current.Shutdown();
        }
    }

    public static volatile bool CurrentlyLoadingModel = false;

    // Load "generation": each LoadModel call bumps it; a load only applies its result if it's still the
    // latest — so a slower, superseded load (e.g. a still-building TensorRT engine after the user hit
    // "use CUDA") discards its result instead of clobbering the newer one.
    private static int _loadGeneration;
    private static readonly string[] LoadToggleKeys =
        { "Aim Assist", "Constant AI Tracking", "Auto Trigger", "Show Detected Player", "Show AI Confidence", "Show Tracers" };
    // Captured by the FIRST load of a burst, restored by the LAST (winning) one — so concurrent loads
    // don't capture each other's already-disabled toggles and then restore the wrong values.
    private static readonly object _toggleStateLock = new();
    private static Dictionary<string, object>? _savedToggleStates;

    /// <summary>A watcher refresh is re-filling a list: re-selecting the current item must not (re)load it.</summary>
    private bool _refreshingList;

    private static void OnUi(Action action)
    {
        var dispatcher = Application.Current?.Dispatcher;
        if (dispatcher == null) { action(); return; }
        if (dispatcher.CheckAccess()) action();
        else dispatcher.BeginInvoke(action);
    }

    private void NotifyStateChanged() => OnUi(() => StateChanged?.Invoke());

    /// <summary>User picked a model in the list. Loads it unless a load is already running.</summary>
    public async void SelectModel(string selectedModel)
    {
        if (string.IsNullOrWhiteSpace(selectedModel)) return;
        if (CurrentlyLoadingModel || selectedModel == SelectedModel && AIManager?.IsModelLoaded == true) return;

        SelectedModel = selectedModel;
        string modelsDir = Path.GetFullPath(Path.Combine(AppDomain.CurrentDomain.BaseDirectory, Constants.ModelsBasePath));
        Directory.CreateDirectory(modelsDir);
        string modelPath = Path.Combine(modelsDir, selectedModel);

        try
        {
            await LoadModel(selectedModel, modelPath);
        }
        catch (Exception ex)
        {
            CurrentlyLoadingModel = false;
            new NoticeBar(string.Format(Locale.ErrorStartingModelFormat, ex.Message), 6000).Show();
        }
    }

    public async Task LoadModel(string selectedModel, string modelPath, bool force = false)
    {
        // Normal re-entrancy guard. `force` (the "skip TensorRT, use CUDA" button) bypasses it to run a
        // concurrent load; the generation counter below then makes the NEWEST load win.
        if (CurrentlyLoadingModel && !force) return;
        int gen = System.Threading.Interlocked.Increment(ref _loadGeneration);

        CurrentlyLoadingModel = true;
        AppDebugLog.Info("Model", $"Load start: {selectedModel}", modelPath);
        AppConfig.Current.LastLoadedModel = selectedModel;
        AppConfig.Current.OnPropertyChanged(nameof(AppConfig.Current.LastLoadedModel));

        // Capture the user's toggle states once per burst, then disable them during the load so nothing
        // fires while the model swaps. The winning (latest-generation) load restores them.
        lock (_toggleStateLock)
        {
            _savedToggleStates ??= LoadToggleKeys.ToDictionary(key => key, key => AppConfig.Current.ToggleState[key]);
        }
        foreach (var key in LoadToggleKeys)
            AppConfig.Current.ToggleState[key] = false;

        try
        {
            // Let the AI finish the current frame and release the session gate before we
            // build the replacement. Too short and InferenceSession.Run races Dispose → crash.
            await Task.Delay(250);

            // Absolute path safety net (callers sometimes pass relative bin\models\...).
            if (!Path.IsPathRooted(modelPath))
                modelPath = Path.GetFullPath(Path.Combine(AppDomain.CurrentDomain.BaseDirectory, modelPath));

            if (!File.Exists(modelPath))
                throw new FileNotFoundException($"ONNX model not found: {modelPath}", modelPath);

            // Build off the UI thread — InferenceSession + EP init must never run on the dispatcher.
            // A first-time TensorRT engine build is especially slow and would freeze the window.
            var mgr = await global::AIManager.CreateAsync(modelPath, AppConfig.Current.CaptureSource);

            if (gen != _loadGeneration)
            {
                // A newer load superseded us. Discard our result rather than clobbering the newer one.
                mgr?.Dispose();
                return;
            }

            // Dispose previous manager OFF the UI thread. Dispose may Join the AI loop for up to
            // ~2s — doing that on the dispatcher freezes (and can crash) the window.
            var previous = AIManager;
            AIManager = mgr;
            if (previous != null)
            {
                _ = Task.Run(() =>
                {
                    try { previous.Dispose(); }
                    catch (Exception ex) { System.Diagnostics.Debug.WriteLine("[LoadModel] dispose: " + ex.Message); }
                });
            }

            // The session may have failed to load at the ONNX level (all providers fell through) —
            // CreateAsync still returns an AIManager, but IsModelLoaded is false. Surface the real
            // reason instead of a fake "loaded" toast.
            var loadError = AIManager?.PredictionLogic?.LoadError;
            if (!string.IsNullOrEmpty(loadError))
            {
                ModelNotice = Locale.ModelLoadFailed;
                new NoticeBar(string.Format(Locale.ErrorStartingModelFormat, loadError), 6000).Show();
            }
            else
            {
                string content = Locale.LoadedModel.FormatWith(selectedModel);
                ModelNotice = content;
                new NoticeBar(content, 2000).Show();
                AppDebugLog.Info("Model", $"Load OK: {selectedModel}",
                    "provider=" + (AIManager?.PredictionLogic?.ExecutionProvider.ToString() ?? "?"));
            }
        }
        catch (Exception ex)
        {
            AppDebugLog.Exception("Model", ex, "LoadModel " + selectedModel);
            // A hard failure must NOT leave the UI stuck on "loading" forever.
            if (gen == _loadGeneration)
            {
                ModelNotice = Locale.ModelLoadFailed;
                new NoticeBar(string.Format(Locale.ErrorStartingModelFormat, ex.Message), 6000).Show();
            }
        }
        finally
        {
            // Only the latest generation finalizes — restore toggles, clear the loading flag.
            if (gen == _loadGeneration)
            {
                lock (_toggleStateLock)
                {
                    if (_savedToggleStates != null)
                    {
                        foreach (var kv in _savedToggleStates)
                            AppConfig.Current.ToggleState[kv.Key] = kv.Value;
                        _savedToggleStates = null;
                    }
                }

                CurrentlyLoadingModel = false;
                SelectedModel = selectedModel;
                OnUi(() =>
                {
                    if (Application.Current?.MainWindow is MainWindow mw)
                        mw.CallPropertyChanged(nameof(mw.IsModelLoaded));
                    NotifyStateChanged();
                });
            }
        }
    }

    /// <summary>User picked a config in the list.</summary>
    public void SelectConfig(string selectedConfig)
    {
        if (string.IsNullOrWhiteSpace(selectedConfig)) return;
        SelectedConfig = selectedConfig;

        string configPath = Path.GetFullPath(Path.Combine(
            AppDomain.CurrentDomain.BaseDirectory, Constants.ConfigBasePath, selectedConfig));

        try
        {
            MainWindow.Instance?.LoadConfig(configPath);
            ConfigNotice = Locale.LoadedConfig.FormatWith(selectedConfig);
        }
        catch (Exception ex)
        {
            new NoticeBar(string.Format(Locale.ErrorFormat, ex.Message), 6000).Show();
        }
        NotifyStateChanged();
    }

    public void InitializeFileWatchers()
    {
        ModelFileWatcher = CreateWatcher(Constants.ModelsBasePath, Constants.ModelFileFilter, (_, _) => RefreshModels());
        ConfigFileWatcher = CreateWatcher(Constants.ConfigBasePath, Constants.ConfigFileFilter, (_, _) => RefreshConfigs());
    }

    /// <summary>
    ///     Builds a watcher that re-runs <paramref name="onChange"/> on any create/delete/change/rename
    ///     of matching files. Called once per watcher, so a plain subscribe (no defensive unsubscribe)
    ///     matches the previous behaviour.
    /// </summary>
    private static FileSystemWatcher CreateWatcher(string path, string filter, FileSystemEventHandler onChange)
    {
        string fullPath = Path.IsPathRooted(path)
            ? path
            : Path.GetFullPath(Path.Combine(AppDomain.CurrentDomain.BaseDirectory, path));
        Directory.CreateDirectory(fullPath);
        var watcher = new FileSystemWatcher { Path = fullPath, Filter = filter, EnableRaisingEvents = true };
        watcher.Changed += onChange;
        watcher.Created += onChange;
        watcher.Deleted += onChange;
        watcher.Renamed += (s, e) => onChange(s, e);
        return watcher;
    }

    public void RefreshModels() => RefreshList(Models, Constants.ModelsBasePath, Constants.ModelFileFilter,
        () => AppConfig.Current.LastLoadedModel, (last, list) =>
        {
            if (!_refreshingList)
                SelectedModel = list.Contains(last ?? "") ? last : SelectedModel;
            ModelNotice = string.IsNullOrEmpty(last) || last == "N/A" ? ModelNotice : Locale.LoadedModel.FormatWith(last);
        });

    public void RefreshConfigs() => RefreshList(Configs, Constants.ConfigBasePath, Constants.ConfigFileFilter,
        () => AppConfig.Current.LastLoadedConfig, (last, list) =>
        {
            if (!_refreshingList)
                SelectedConfig = list.Contains(last ?? "") ? last : SelectedConfig;
            ConfigNotice = string.IsNullOrEmpty(last) ? ConfigNotice : Locale.LoadedConfig.FormatWith(Path.GetFileName(last));
        });

    /// <summary>
    ///     Shared list refresh used by both watchers: re-list the <paramref name="filter"/> files
    ///     under <paramref name="dir"/> into <paramref name="target"/>. No-op while quitting; marshals onto the UI thread.
    /// </summary>
    private void RefreshList(ObservableCollection<string> target, string dir, string filter, Func<string?> getLastLoaded,
        Action<string?, ObservableCollection<string>> afterFill)
    {
        if (InQuittingState) return;
        var dispatcher = Application.Current?.Dispatcher;
        if (dispatcher != null && !dispatcher.CheckAccess())
        {
            dispatcher.BeginInvoke(new Action(() => RefreshList(target, dir, filter, getLastLoaded, afterFill)));
            return;
        }

        // Resolve relative content dirs against the app base directory (cwd is unreliable).
        string fullDir = Path.IsPathRooted(dir)
            ? dir
            : Path.GetFullPath(Path.Combine(AppDomain.CurrentDomain.BaseDirectory, dir));

        _refreshingList = true;
        try
        {
            target.Clear();
            if (Directory.Exists(fullDir))
            {
                foreach (string filePath in Directory.GetFiles(fullDir, filter).OrderBy(f => f, StringComparer.OrdinalIgnoreCase))
                    target.Add(Path.GetFileName(filePath));
            }
            afterFill(getLastLoaded(), target);
        }
        finally
        {
            _refreshingList = false;
        }
        NotifyStateChanged();
    }

    public void Dispose()
    {
        // Set first so any in-flight watcher callback short-circuits, then stop + dispose both
        // watchers. Disposing the watcher detaches its handlers, so no manual unsubscribe needed.
        InQuittingState = true;

        foreach (var watcher in new[] { ConfigFileWatcher, ModelFileWatcher })
        {
            if (watcher is null) continue;
            watcher.EnableRaisingEvents = false;
            watcher.Dispose();
        }
    }
}
