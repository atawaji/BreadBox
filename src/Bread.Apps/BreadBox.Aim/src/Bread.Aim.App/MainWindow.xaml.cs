using System.ComponentModel;
using System.Globalization;
using System.IO;
using System.Runtime.CompilerServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using Bread.Aim.Config;
using Bread.Aim.Class;
using Bread.Aim.Core;
using Bread.Aim.Extensions;
using Bread.Aim.Input;
using Bread.Aim.Localization;
using Bread.Aim.Other;
using Bread.Aim.UI.Pages;
using Bread.Aim.UI.UILibrary;
using Bread.Aim.UI.Visuality;
using Nextended.Core;
using Nextended.Core.Extensions;
using Nextended.UI.Input;
using Nextended.UI.WPF.Extensions;
using Application = System.Windows.Application;
using Brushes = System.Windows.Media.Brushes;
using Button = System.Windows.Controls.Button;

namespace Bread.Aim;

public partial class MainWindow
{
    #region Main Variables

    public static MainWindow? Instance => Application.Current?.Dispatcher?.Invoke(() => Application.Current.MainWindow as MainWindow);

    private bool _uiCreated;
    private FileManager _fileManager;
    private readonly Dictionary<string, UserControl> _pages = new(StringComparer.OrdinalIgnoreCase);
    private string _currentPage = "Home";

    #endregion

    #region Loading Window

    public AppConfig? Config { get; internal set; }

    public InputBindingManager? BindingManager { get; private set; }

    public FileManager FileManager => _fileManager;

    public string CurrentMenu => _currentPage;

    public MainWindow()
    {
        InitializeComponent();

        // Show a progress dialog while a (slow, silent) TensorRT engine build runs.
        HookTensorRtBuildUi();

        // Capture Console output for the Logs page.
        Console.SetOut(new ConsoleLog.Writer());
        while (App.Logs.Any())
            Console.WriteLine(App.Logs.Pop());

        // Same as original: ConfigLoaded rebuilds UI. LoadConfig sets _configLoadInProgress
        // so nested selection-changed loads cannot re-enter while CreateUI runs.
        AppConfig.ConfigLoaded += (_, _) => CreateUI();
        Console.WriteLine(Locale.InitUIMessage);
        Config = AppConfig.Load();
        DataContext = this;
        if (!_uiCreated)
            CreateUI();

        BuildPages();
        NavigateTo("Home");

        BreadBridgeService.StatusChanged += OnBreadStatusChanged;
        RefreshBreadUi(BreadBridgeService.Snapshot);

        LoadLastModel();

        Console.WriteLine(Locale.UICompleteMessage);
        Console.WriteLine("Compiled with Cuda: " + ApplicationConstants.IsCudaBuild);

        // Floating config-label tab — a separate window that sits just above the title bar.
        Loaded += (_, _) => ShowConfigLabelOverlay();
        LocationChanged += (_, _) => _configLabelOverlay?.Reposition();
        SizeChanged += (_, _) => _configLabelOverlay?.Reposition();
        StateChanged += (_, _) => _configLabelOverlay?.Reposition();
        Activated += (_, _) => _configLabelOverlay?.Reposition();
        IsVisibleChanged += (_, _) => _configLabelOverlay?.Reposition();
        InitTray();
        Closed += (_, _) =>
        {
            _configLabelOverlay?.Close();
            _configLabelOverlay = null;
            BreadBridgeService.StatusChanged -= OnBreadStatusChanged;
            foreach (var page in _pages.Values.OfType<IDisposable>())
            {
                try { page.Dispose(); } catch { /* ignore */ }
            }
            _fileManager?.Dispose();
            _tray?.Dispose();
            _tray = null;
        };
    }

    private void BuildPages()
    {
        _pages["Home"] = new HomePage();
        _pages["Aim"] = new AimPage();
        _pages["Models"] = new ModelsPage();
        _pages["Settings"] = new SettingsPage();
        _pages["Logs"] = new LogsPage();
        _pages["About"] = new AboutPage();
    }

    private void Nav_Click(object sender, RoutedEventArgs e)
    {
        if (EditorOverlay.Visibility == Visibility.Visible) return;
        if (sender is Button { Tag: string key })
            NavigateTo(key);
    }

    internal void NavigateTo(string key)
    {
        if (!_pages.TryGetValue(key, out var page))
            key = "Home";
        if (!_pages.TryGetValue(key, out page)) return;
        _currentPage = key;
        PageHost.Content = page;
        if (page is IPageRefresh refresh)
            refresh.OnNavigatedTo();
    }

    private bool _uiRebuildInProgress;

    private void CreateUI()
    {
        if (_uiRebuildInProgress) return;
        _uiRebuildInProgress = true;
        try
        {
            if (!string.IsNullOrEmpty(AppConfig.Current?.Language))
                Check.TryCatch<Exception>(() => CultureInfo.CurrentUICulture = new CultureInfo(AppConfig.Current.Language));

            _uiCreated = false;
            Check.TryCatch<Exception>(Bread.Aim.Input.GamepadManager.Init);
            Bread.Aim.UI.Theme.ThemeManager.Apply();

            _fileManager?.Dispose();
            _fileManager = new FileManager();
            if (!File.Exists(Path.Combine(ApplicationConstants.LabelsBasePath, "labels.txt")))
                File.WriteAllText(Path.Combine(ApplicationConstants.LabelsBasePath, "labels.txt"), "Enemy");

            if (BindingManager is not null)
            {
                BindingManager.OnBindingPressed -= BindingOnKeyPressed;
                BindingManager.OnBindingReleased -= BindingOnKeyReleased;
                BindingManager.Dispose();
            }

            // Gamepad input comes through GamepadManager (it owns and swaps the readers), not a reader of the manager's own.
            BindingManager = new InputBindingManager(enableGamepad: false);
            BindingManager.AttachGamepadReader(new GamepadManagerReader());
            OnPropertyChanged(nameof(BindingManager));

            var b = AppConfig.Current.BindingSettings;
            (string Id, StoredInputBinding Bind)[] keybindDefaults =
            [
                (nameof(b.MagnifierZoomInKeybind), b.MagnifierZoomInKeybind),
                (nameof(b.MagnifierZoomOutKeybind), b.MagnifierZoomOutKeybind),
                (nameof(b.DynamicFOVKeybind), b.DynamicFOVKeybind),
                (nameof(b.ModelSwitchKeybind), b.ModelSwitchKeybind),
                (nameof(b.AntiRecoilKeybind), b.AntiRecoilKeybind),
                (nameof(b.DisableAntiRecoilKeybind), b.DisableAntiRecoilKeybind),
                (nameof(b.Gun1Key), b.Gun1Key),
                (nameof(b.Gun2Key), b.Gun2Key),
            ];
            foreach (var (id, bind) in keybindDefaults)
                BindingManager.RegisterBinding(id, bind);

            LoadGlobalUI();
            RefreshPages();
            FillMenus();

            BindingManager.OnBindingPressed += BindingOnKeyPressed;
            BindingManager.OnBindingReleased += BindingOnKeyReleased;

            _uiCreated = true;
        }
        finally
        {
            _uiRebuildInProgress = false;
        }
    }

    internal void RebuildUi() => CreateUI();

    private void RefreshPages()
    {
        RefreshTopBarConfigMenu();
        foreach (var page in _pages.Values.OfType<IPageRefresh>())
        {
            try { page.RefreshUi(); } catch (Exception ex) { Console.WriteLine($"[UI] refresh failed: {ex.Message}"); }
        }
    }

    internal AIManager AIManager => AIManager.Instance;

    public bool IsModelLoaded => FileManager.AIManager?.IsModelLoaded ?? false;
    public bool IsNotModelLoaded => !IsModelLoaded;

    /// <summary>
    ///     Bottom status-strip text: the loaded model + its ACTIVE execution provider, or a
    ///     loading / failed / no-model state.
    /// </summary>
    public string ModelStatusText
    {
        get
        {
            var model = Config?.LastLoadedModel;
            if (string.IsNullOrEmpty(model)) model = "—";
            if (FileManager.CurrentlyLoadingModel) return $"{model}  ·  …";
            var pl = FileManager.AIManager?.PredictionLogic;
            if (pl is { IsLoaded: true }) return $"{model}  ·  {pl.ExecutionProvider}";
            if (!string.IsNullOrEmpty(pl?.LoadError)) return $"{model}  ·  {Locale.ModelLoadFailed}";
            return $"{model}  ·  —";
        }
    }

    /// <summary>
    ///     True while a model load is in flight (and at startup before the first load attempt resolves).
    /// </summary>
    public bool ModelLoadPending
    {
        get;
        private set
        {
            if (field != value)
            {
                field = value;
                OnPropertyChanged(nameof(ModelLoadPending));
            }
        }
    } = true;

    private void LoadGlobalUI()
    {
        TopCenterGrid.RemoveAll();
        TopCenterGrid.Add(new CaptureSourceSelect(), select =>
        {
            select.Selected += (sender, source) => LoadModel();
        });
        TopCenterGrid.AddToggleWithKeyBind(Locale.GlobalActive, nameof(Locale.GlobalActive), BindingManager!, toggle =>
        {
            toggle.WithInfo(Locale.GlobalActiveInfo);
            toggle.BindTo(() => AppConfig.Current.ToggleState.GlobalActive);
            toggle.Changed += (s, e) => SetActive(e.Value);
        }, border => border.Background = Brushes.Transparent, changer =>
        {
            changer.Margin = new Thickness(9, 0, 0, 0);
            changer.CanEditMinTime = true;
            // The Global Active hotkey must always work, even when the "keybinds only while Global
            // Active" gate is on — otherwise there'd be no way to switch it back on by hotkey.
            changer.IgnoreGlobalActiveGate = true;
        });
        TopCenterGrid.Children.Add(BuildAutoPausedChip());
    }

    private EventHandler? _autoPauseChipHandler;

    /// <summary>Next to Global Active: says that auto-pause holds the loop while this app has focus.</summary>
    private Border BuildAutoPausedChip()
    {
        var amber = System.Windows.Media.Color.FromRgb(0xFF, 0xC8, 0x60);
        var text = new StackPanel { Orientation = System.Windows.Controls.Orientation.Horizontal };
        text.Children.Add(new TextBlock
        {
            Text = "\uE7BA", FontFamily = new System.Windows.Media.FontFamily("Segoe Fluent Icons,Segoe MDL2 Assets"), FontSize = 11,
            Foreground = new System.Windows.Media.SolidColorBrush(amber), VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 6, 0)
        });
        text.Children.Add(new TextBlock
        {
            Text = Locale.AutoPausedHint, FontFamily = new System.Windows.Media.FontFamily("Segoe UI Variable Small"), FontSize = 11,
            Foreground = new System.Windows.Media.SolidColorBrush(amber), VerticalAlignment = VerticalAlignment.Center
        });
        var chip = new Border
        {
            Child = text,
            CornerRadius = new CornerRadius(8),
            Padding = new Thickness(8, 3, 9, 3),
            Margin = new Thickness(8, 0, 4, 0),
            VerticalAlignment = VerticalAlignment.Center,
            Background = new System.Windows.Media.SolidColorBrush(System.Windows.Media.Color.FromArgb(0x26, amber.R, amber.G, amber.B)),
            BorderBrush = new System.Windows.Media.SolidColorBrush(System.Windows.Media.Color.FromArgb(0x80, amber.R, amber.G, amber.B)),
            BorderThickness = new Thickness(1),
            ToolTip = Locale.AutoPausedTooltip,
            Visibility = AutoPauseManager.IsAutoPaused ? Visibility.Visible : Visibility.Collapsed,
        };
        if (_autoPauseChipHandler != null) AutoPauseManager.StateChanged -= _autoPauseChipHandler;
        _autoPauseChipHandler = (_, _) => Dispatcher.BeginInvoke(() =>
            chip.Visibility = AutoPauseManager.IsAutoPaused ? Visibility.Visible : Visibility.Collapsed);
        AutoPauseManager.StateChanged += _autoPauseChipHandler;
        return chip;
    }

    public void SetActive(bool active)
    {
        AppConfig.Current.ToggleState.GlobalActive = active;
        Bread.Aim.UI.Theme.ThemeManager.Apply();
    }

    public Visibility GetVisibilityFor(string feature)
    {
        return ApplicationConstants.DisabledFeatures.Contains(feature) ? Visibility.Collapsed : Visibility.Visible;
    }

    #endregion

    #region Bread status

    private void OnBreadStatusChanged(BridgeSnapshot snapshot)
    {
        Dispatcher.BeginInvoke(new Action(() =>
        {
            RefreshBreadUi(snapshot);
            if (_pages.TryGetValue("Home", out var home) && home is HomePage hp)
                hp.OnBridgeStatusChanged(snapshot);
        }));
    }

    internal void RefreshBreadUi(BridgeSnapshot snapshot)
    {
        string text;
        Brush dot;
        switch (snapshot.State)
        {
            case BridgeState.Approved:
                text = snapshot.IsContributing ? "Bread: Active" : "Bread: Approved";
                dot = new SolidColorBrush(System.Windows.Media.Color.FromRgb(0x3F, 0xB9, 0x50));
                break;
            case BridgeState.PendingApproval:
                text = "Bread: Awaiting approval";
                dot = new SolidColorBrush(System.Windows.Media.Color.FromRgb(0xFF, 0xC8, 0x60));
                break;
            case BridgeState.Connecting:
            case BridgeState.Reconnecting:
                text = snapshot.State == BridgeState.Connecting ? "Bread: Connecting…" : "Bread: Reconnecting…";
                dot = new SolidColorBrush(System.Windows.Media.Color.FromRgb(0xFF, 0xC8, 0x60));
                break;
            case BridgeState.Denied:
                text = "Bread: Denied";
                dot = new SolidColorBrush(System.Windows.Media.Color.FromRgb(0xD2, 0x3F, 0x31));
                break;
            case BridgeState.Revoked:
                text = "Bread: Revoked";
                dot = new SolidColorBrush(System.Windows.Media.Color.FromRgb(0xD2, 0x3F, 0x31));
                break;
            case BridgeState.Failed:
                text = "Bread: Failed";
                dot = new SolidColorBrush(System.Windows.Media.Color.FromRgb(0xD2, 0x3F, 0x31));
                break;
            default:
                text = "Bread: Disconnected";
                dot = new SolidColorBrush(System.Windows.Media.Color.FromRgb(0x8A, 0x8A, 0x8A));
                break;
        }

        if (BreadStatusText != null) BreadStatusText.Text = text;
        if (BreadStatusDot != null) BreadStatusDot.Fill = dot;
        if (BreadStatusPill != null)
            BreadStatusPill.ToolTip = string.IsNullOrEmpty(snapshot.ErrorMessage)
                ? $"Bread integration: {snapshot.State}"
                : $"Bread integration: {snapshot.State}\n{snapshot.ErrorCode}: {snapshot.ErrorMessage}";
        if (BottomBreadStatus != null)
        {
            BottomBreadStatus.Text = snapshot.State == BridgeState.Approved
                ? $"Bread pad · {BreadBridgeService.RateHz} Hz · slot {(snapshot.SelectedSlot?.ToString() ?? "—")}/{snapshot.SlotCount}"
                : $"Bread pad · {snapshot.State}";
        }
        if (SidebarRateText != null)
            SidebarRateText.Text = $"{BreadBridgeService.RateHz} Hz";
    }

    #endregion

    #region Config menu / pages

    private void RefreshTopBarConfigMenu()
    {
        if (MenuItemOpenCfg == null || _fileManager == null) return;
        MenuItemOpenCfg.Items.Clear();
        foreach (var cfg in _fileManager.Configs)
        {
            var name = cfg;
            var mi = new MenuItem { Header = name };
            mi.Click += (_, _) => LoadConfig(Path.Combine(Path.GetDirectoryName(AppConfig.DefaultConfigPath)!, name));
            MenuItemOpenCfg.Items.Add(mi);
        }
        MenuItemOpenCfg.IsEnabled = MenuItemOpenCfg.Items.Count > 0;
    }

    internal void FillMenus()
    {
        CallPropertyChanged(nameof(ModelStatusText));
        RefreshTopBarConfigMenu();
    }

    #endregion

    #region Notifications / PropertyChanged

    internal override void OnPropertyChanged([CallerMemberName] string? propertyName = null)
    {
        if (propertyName == nameof(IsModelLoaded))
        {
            OnPropertyChanged(nameof(IsNotModelLoaded));
            OnPropertyChanged(nameof(ModelStatusText)); // refresh the status-strip model/provider text
            ModelLoadPending = false; // the load attempt resolved (loaded or failed)
        }
        base.OnPropertyChanged(propertyName);
    }

    public void CallPropertyChanged(string name) => OnPropertyChanged(name);

    #endregion

    #region Editor hosting (Trigger / Aim profile / AntiRecoil profile)

    private enum EditorKind { None, Trigger, Aim, AntiRecoil }

    private EditorKind _editorKind = EditorKind.None;
    private string _editorReturnTo = "Aim";
    private bool _editorDirty;
    private bool _editorIsNew;
    private PropertyChangedEventHandler? _editorDirtyHandler;
    private Action<object?>? _editorCommit;

    private ActionTrigger? _triggerEditTarget;
    private AimProfile? _aimEditTarget;
    private AntiRecoilProfile? _antiRecoilEditTarget;

    private TriggerEdit? _triggerEditor;
    private AimProfileEdit? _aimEditor;
    private AntiRecoilProfileEdit? _antiRecoilEditor;

    public void OpenTriggerEditor(ActionTrigger target, bool isNew, Action<ActionTrigger?> commit)
    {
        _editorReturnTo = _currentPage;
        _editorKind = EditorKind.Trigger;
        _triggerEditTarget = target;
        _editorIsNew = isNew;
        _editorCommit = saved => commit(saved as ActionTrigger);
        if (!isNew) target.BeginEdit();
        EditorTitle.Text = isNew ? Locale.AddTrigger : Locale.EditTrigger;
        PrepareEditor(target, target.Name);
        if (_triggerEditor == null) _triggerEditor = new TriggerEdit();
        EditorHost.Content = _triggerEditor;
        _triggerEditor.Trigger = target;
        ShowEditorOverlay();
    }

    public void OpenAimEditor(AimProfile target, bool isNew, Action<AimProfile?> commit)
    {
        if (target == null) return;
        try
        {
            _editorReturnTo = _currentPage;
            _editorKind = EditorKind.Aim;
            _aimEditTarget = target;
            _editorIsNew = isNew;
            _editorCommit = saved => commit(saved as AimProfile);
            if (!isNew) target.BeginEdit();
            EditorTitle.Text = isNew ? Locale.AimAddProfile : Locale.AimProfileEdit;
            PrepareEditor(target, target.Name);
            if (_aimEditor == null) _aimEditor = new AimProfileEdit();
            EditorHost.Content = _aimEditor;
            _aimEditor.Profile = target;
            ShowEditorOverlay();
        }
        catch (Exception ex)
        {
            System.Diagnostics.Debug.WriteLine($"OpenAimEditor: {ex}");
            new NoticeBar(string.Format(Locale.AimEditorFailedFormat, ex.Message), 6000).Show();
            SetSidebarLocked(false);
        }
    }

    public void OpenAntiRecoilEditor(AntiRecoilProfile target, bool isNew, Action<AntiRecoilProfile?> commit)
    {
        _editorReturnTo = _currentPage;
        _editorKind = EditorKind.AntiRecoil;
        _antiRecoilEditTarget = target;
        _editorIsNew = isNew;
        _editorCommit = saved => commit(saved as AntiRecoilProfile);
        if (!isNew) target.BeginEdit();
        EditorTitle.Text = isNew ? Locale.AntiRecoilAddProfile : Locale.AntiRecoilProfileEdit;
        PrepareEditor(target, target.Name);
        if (_antiRecoilEditor == null) _antiRecoilEditor = new AntiRecoilProfileEdit();
        EditorHost.Content = _antiRecoilEditor;
        _antiRecoilEditor.Profile = target;
        ShowEditorOverlay();
    }

    private void PrepareEditor(object target, string? name)
    {
        EditorName.Text = name ?? "";
        _editorDirty = false;
        EditorDirty.Visibility = Visibility.Collapsed;
    }

    private void ShowEditorOverlay()
    {
        var target = CurrentEditorTarget();
        Dispatcher.BeginInvoke(new Action(() =>
        {
            if (!ReferenceEquals(target, CurrentEditorTarget()) || target == null) return;
            if (_editorDirtyHandler != null)
                ((INotifyPropertyChanged)target).PropertyChanged -= _editorDirtyHandler;
            _editorDirtyHandler = (_, e) =>
            {
                _editorDirty = true;
                EditorDirty.Visibility = Visibility.Visible;
                if (e.PropertyName == "Name")
                    EditorName.Text = CurrentEditorName();
            };
            ((INotifyPropertyChanged)target).PropertyChanged += _editorDirtyHandler;
        }), System.Windows.Threading.DispatcherPriority.Background);

        EditorOverlay.Visibility = Visibility.Visible;
        SetSidebarLocked(true);
    }

    private object? CurrentEditorTarget() => _editorKind switch
    {
        EditorKind.Trigger => _triggerEditTarget,
        EditorKind.Aim => _aimEditTarget,
        EditorKind.AntiRecoil => _antiRecoilEditTarget,
        _ => null,
    };

    private string CurrentEditorName() => _editorKind switch
    {
        EditorKind.Trigger => _triggerEditTarget?.Name ?? "",
        EditorKind.Aim => _aimEditTarget?.Name ?? "",
        EditorKind.AntiRecoil => _antiRecoilEditTarget?.Name ?? "",
        _ => "",
    };

    private void EditorBack_Click(object sender, RoutedEventArgs e) => CloseEditor(false);
    private void EditorCancel_Click(object sender, RoutedEventArgs e) => CloseEditor(false);
    private void EditorSave_Click(object sender, RoutedEventArgs e) => CloseEditor(true);

    private void CloseEditor(bool save)
    {
        if (_editorKind == EditorKind.None) return;
        var kind = _editorKind;
        var target = CurrentEditorTarget();
        var isNew = _editorIsNew;
        var commit = _editorCommit;
        var returnTo = _editorReturnTo;

        if (!save && _editorDirty)
        {
            var res = MessageDialog.Show(
                Locale.UnsavedChangesMessage, Locale.UnsavedChanges,
                MessageDialog.DialogButtons.YesNoCancel,
                MessageDialog.DialogIcon.Warning,
                owner: this,
                defaultResult: MessageDialog.DialogResult.Yes);
            if (res == MessageDialog.DialogResult.Cancel) return;
            if (res == MessageDialog.DialogResult.Yes) save = true;
        }

        if (target is INotifyPropertyChanged npc && _editorDirtyHandler != null)
            npc.PropertyChanged -= _editorDirtyHandler;
        _editorDirtyHandler = null;
        _editorDirty = false;
        EditorDirty.Visibility = Visibility.Collapsed;

        if (target is IEdit edit && !isNew)
        {
            if (save) edit.EndEdit();
            else edit.CancelEdit();
        }

        SetSidebarLocked(false);
        EditorOverlay.Visibility = Visibility.Collapsed;
        EditorHost.Content = null;
        _editorKind = EditorKind.None;
        _editorCommit = null;
        switch (kind)
        {
            case EditorKind.Trigger:
                _triggerEditTarget = null;
                if (_triggerEditor != null) _triggerEditor.Trigger = null!;
                break;
            case EditorKind.Aim:
                _aimEditTarget = null;
                break;
            case EditorKind.AntiRecoil:
                _antiRecoilEditTarget = null;
                break;
        }

        commit?.Invoke(save ? target : null);

        if (kind == EditorKind.Aim && save && target is AimProfile aim)
            AI.AimProfileManager.Instance.ReapplyIfEffective(aim);

        NavigateTo(returnTo);
    }

    private void SetSidebarLocked(bool locked)
    {
        if (Sidebar != null)
        {
            Sidebar.IsHitTestVisible = !locked;
            Sidebar.Opacity = locked ? 0.4 : 1.0;
        }
    }

    #endregion

    #region Benchmark

    internal async Task RunBenchmarkClick()
    {
        var modelFile = AppConfig.Current?.LastLoadedModel;
        if (string.IsNullOrWhiteSpace(modelFile) || modelFile == "N/A")
        {
            MessageDialog.Warn(Locale.BenchmarkNoModel, Locale.RunBenchmark, owner: this);
            return;
        }
        var modelPath = Path.Combine(Constants.ModelsBasePath, modelFile);
        if (!File.Exists(modelPath))
        {
            MessageDialog.Warn(Locale.BenchmarkNoModel, Locale.RunBenchmark, owner: this);
            return;
        }

        var notice = new NoticeBar(Locale.BenchmarkRunning, 60000);
        notice.Show();
        try
        {
            var result = await Bread.Aim.AI.PerformanceBenchmark.RunAsync(modelPath);
            notice.Close();

            var msg = Locale.BenchmarkRecommendedSize.FormatWith(result.RecommendedImageSize) + "\n\n";
            foreach (var s in result.Samples)
            {
                msg += $"• {s.ImageSize}px → {s.AvgFps:F1} fps ({s.AvgInferenceMs:F1} ms";
                if (s.GpuUtilizationPct > 0) msg += $", GPU {s.GpuUtilizationPct:F0}%";
                msg += ")\n";
            }
            if (!string.IsNullOrWhiteSpace(result.Notes)) msg += "\n" + result.Notes;

            MessageDialog.Show(
                msg, Locale.BenchmarkResult,
                MessageDialog.DialogButtons.OK,
                MessageDialog.DialogIcon.Info,
                owner: this);
        }
        catch (Exception ex)
        {
            notice.Close();
            MessageDialog.Error(ex.Message, Locale.RunBenchmark, owner: this);
        }
    }

    #endregion

    #region Key handling

    private void ValidateMagnificationFactor()
    {
        AppConfig.Current.SliderSettings.MagnificationFactor =
            AppConfig.Current.SliderSettings.MagnificationFactor switch
            {
                < ApplicationConstants.MinMagnificationFactor => ApplicationConstants.MinMagnificationFactor,
                > ApplicationConstants.MaxMagnificationFactor => ApplicationConstants.MaxMagnificationFactor,
                _ => AppConfig.Current.SliderSettings.MagnificationFactor
            };
    }

    private void BindingOnKeyReleased(string bindingId)
    {
        switch (bindingId)
        {
            case nameof(AppConfig.Current.BindingSettings.DynamicFOVKeybind):
                AppConfig.Current.SliderSettings.OnPropertyChanged(nameof(AppConfig.Current.SliderSettings.ActualFovSize));
                break;
        }
    }

    private void BindingOnKeyPressed(string bindingId)
    {
        if (AppConfig.Current?.ToggleState is { RequireGlobalActiveForKeybinds: true, GlobalActive: false })
            return;

        switch (bindingId)
        {
            case nameof(AppConfig.Current.BindingSettings.MagnifierZoomInKeybind):
                AppConfig.Current.SliderSettings.MagnificationFactor += AppConfig.Current.SliderSettings.MagnificationStepFactor;
                ValidateMagnificationFactor();
                break;
            case nameof(AppConfig.Current.BindingSettings.MagnifierZoomOutKeybind):
                AppConfig.Current.SliderSettings.MagnificationFactor -= AppConfig.Current.SliderSettings.MagnificationStepFactor;
                ValidateMagnificationFactor();
                break;
            case nameof(AppConfig.Current.BindingSettings.ModelSwitchKeybind):
                if (AppConfig.Current.BindingSettings.ModelSwitchKeybind.IsValid && !FileManager.CurrentlyLoadingModel && _fileManager != null)
                {
                    var models = _fileManager.Models;
                    if (models.Count > 0)
                    {
                        int idx = _fileManager.SelectedModel is { } sel ? models.IndexOf(sel) : -1;
                        int next = (idx + 1) % models.Count;
                        _fileManager.SelectModel(models[next]);
                    }
                }
                break;
            case nameof(AppConfig.Current.BindingSettings.DynamicFOVKeybind):
                AppConfig.Current.SliderSettings.OnPropertyChanged(nameof(AppConfig.Current.SliderSettings.ActualFovSize));
                break;
            case nameof(AppConfig.Current.BindingSettings.DisableAntiRecoilKeybind):
                if (AppConfig.Current.ToggleState.AntiRecoil)
                {
                    AppConfig.Current.ToggleState.AntiRecoil = false;
                    new NoticeBar(Locale.DisableAntiRecoilKeybindExt, 4000).Show();
                }
                break;
        }
    }

    #endregion

    #region TensorRT build UI

    private TensorRtBuildDialog? _trtDialog;
    private System.Windows.Threading.DispatcherTimer? _trtShowDelay;

    private void HookTensorRtBuildUi()
    {
        Bread.Aim.AI.TensorRtBuildCoordinator.BuildStarted += OnTensorRtBuildStarted;
        Bread.Aim.AI.TensorRtBuildCoordinator.BuildFinished += OnTensorRtBuildFinished;
    }

    private void OnTensorRtBuildStarted(string modelName) => Dispatcher.BeginInvoke(new Action(() =>
    {
        if (_trtDialog != null) return; // one at a time
        _trtShowDelay?.Stop();
        _trtShowDelay = new System.Windows.Threading.DispatcherTimer { Interval = TimeSpan.FromMilliseconds(1500) };
        _trtShowDelay.Tick += (_, _) =>
        {
            _trtShowDelay?.Stop();
            _trtShowDelay = null;
            if (_trtDialog != null) return;

            _trtDialog = new TensorRtBuildDialog(modelName) { Owner = this };
            TensorRtBuildDialog.BuildOutcome outcome;
            try { _trtDialog.ShowDialog(); outcome = _trtDialog.Outcome; }
            finally { _trtDialog = null; }

            if (outcome == TensorRtBuildDialog.BuildOutcome.SwitchToCuda)
            {
                AppConfig.Current.AISettings.PreferredExecutionProvider = ExecutionProviderPreference.Cuda;
                var model = Config?.LastLoadedModel;
                if (!string.IsNullOrEmpty(model) && _fileManager != null)
                    _ = _fileManager.LoadModel(model, Path.Combine(ApplicationConstants.ModelsBasePath, model), force: true);
            }
        };
        _trtShowDelay.Start();
    }));

    private void OnTensorRtBuildFinished() => Dispatcher.BeginInvoke(new Action(() =>
    {
        _trtShowDelay?.Stop();
        _trtShowDelay = null;
        _trtDialog?.Close();
    }));

    #endregion

    #region Config label overlay

    private ConfigLabelOverlay? _configLabelOverlay;

    private void ShowConfigLabelOverlay()
    {
        if (_configLabelOverlay != null) return;
        try
        {
            _configLabelOverlay = new ConfigLabelOverlay(this);
            _configLabelOverlay.Show();
            _configLabelOverlay.Reposition();
        }
        catch
        {
            // The tab is cosmetic — never let it break startup.
            _configLabelOverlay = null;
        }
    }

    #endregion
}

/// <summary>Implemented by pages that rebuild their content when the config/language changes.</summary>
public interface IPageRefresh
{
    void RefreshUi();
    void OnNavigatedTo();
}
