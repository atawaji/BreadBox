using System.Collections.Specialized;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using Bread.Aim.Config;
using Bread.Aim.Extensions;
using Bread.Aim.Localization;
using Bread.Aim.Other;
using Bread.Aim.UI.UILibrary;
using Bread.Aim.UI.Visuality;
using Nextended.Core.Extensions;
using Nextended.UI.WPF.Extensions;

namespace Bread.Aim.UI.Pages;

public partial class ModelsPage : UserControl, IPageRefresh, IDisposable
{
    private FileManager? _fm;
    private ListBox? _modelsList, _configsList;
    private TextBlock? _modelNotice, _configNotice;
    private Button? _deleteModelButton, _deleteConfigButton;
    private bool _syncing;
    private bool _buildingModelDropdowns;

    public ModelsPage()
    {
        InitializeComponent();
        RefreshUi();
    }

    public void RefreshUi()
    {
        if (_fm != null)
        {
            _fm.StateChanged -= OnFileManagerChanged;
            _fm.Models.CollectionChanged -= OnCollectionChanged;
            _fm.Configs.CollectionChanged -= OnCollectionChanged;
        }

        Root.Children.Clear();
        var mw = MainWindow.Instance;
        if (mw?.BindingManager == null) return;
        _fm = mw.FileManager;
        _fm.StateChanged += OnFileManagerChanged;
        _fm.Models.CollectionChanged += OnCollectionChanged;
        _fm.Configs.CollectionChanged += OnCollectionChanged;

        BuildModelSettings();
        BuildPredictionConfig();
        BuildModelsCard();
        BuildConfigsCard();

        SyncSelection();
    }

    public void OnNavigatedTo() => SyncSelection();

    public void Dispose()
    {
        if (_fm == null) return;
        _fm.StateChanged -= OnFileManagerChanged;
        _fm.Models.CollectionChanged -= OnCollectionChanged;
        _fm.Configs.CollectionChanged -= OnCollectionChanged;
        _fm = null;
    }

    private void OnCollectionChanged(object? sender, NotifyCollectionChangedEventArgs e) => SyncSelection();

    private void OnFileManagerChanged() => SyncSelection();

    private void SyncSelection()
    {
        if (_fm == null) return;
        _syncing = true;
        try
        {
            if (_modelsList != null)
            {
                if (_fm.SelectedModel != null && _fm.Models.Contains(_fm.SelectedModel))
                    _modelsList.SelectedItem = _fm.SelectedModel;
                else if (_modelsList.SelectedItem is string s && !_fm.Models.Contains(s))
                    _modelsList.SelectedItem = null;
            }
            if (_configsList != null)
            {
                if (_fm.SelectedConfig != null && _fm.Configs.Contains(_fm.SelectedConfig))
                    _configsList.SelectedItem = _fm.SelectedConfig;
                else if (_configsList.SelectedItem is string c && !_fm.Configs.Contains(c))
                    _configsList.SelectedItem = null;
            }
        }
        finally
        {
            _syncing = false;
        }
        if (_modelNotice != null) _modelNotice.Text = _fm.ModelNotice;
        if (_configNotice != null) _configNotice.Text = _fm.ConfigNotice;
        if (_deleteModelButton != null) _deleteModelButton.IsEnabled = _modelsList?.SelectedItem is string;
        if (_deleteConfigButton != null) _deleteConfigButton.IsEnabled = _configsList?.SelectedItem is string;
    }

    private void BuildModelSettings()
    {
        var mw = MainWindow.Instance!;
        var keybind = AppConfig.Current.BindingSettings;
        var panel = Root.AddCard();

        panel.AddTitle(Locale.ModelSettings);
        panel.AddKeyChanger(nameof(AppConfig.Current.BindingSettings.ModelSwitchKeybind), () => keybind.ModelSwitchKeybind, mw.BindingManager)
            .WithInfo(Locale.ModelSwitchKeybindInfo);
        panel.AddCredit("", Locale.ModelKeyBindHelp);

        panel.AddSlider(Locale.ImageSizeOverride, Locale.Pixels, 32, 32, 192, 1280)
            .InitWith(s => s.WithInfo(Locale.ImageSizeOverrideHelp))
            .BindTo(() => AppConfig.Current.SliderSettings.ImageSize);

        _buildingModelDropdowns = true;
        try
        {
            var eps = new List<ExecutionProviderPreference> { ExecutionProviderPreference.Auto };
            if (ApplicationConstants.IsCudaBuild)
            {
                if (Bread.Aim.AI.Contracts.OnnxHelper.CanWork(Bread.Aim.AI.Contracts.OnnxExecutionProvider.Cuda))
                    eps.Add(ExecutionProviderPreference.Cuda);
                if (Bread.Aim.AI.TensorRtRuntime.SupportedInThisBuild())
                    eps.Add(ExecutionProviderPreference.Tensorrt);
            }
            else
            {
                eps.Add(ExecutionProviderPreference.DirectML);
            }
            eps.Add(ExecutionProviderPreference.Cpu);

            var epShown = eps.Contains(AppConfig.Current.AISettings.PreferredExecutionProvider)
                ? AppConfig.Current.AISettings.PreferredExecutionProvider
                : ExecutionProviderPreference.Auto;
            panel.AddDropdown(Locale.ExecutionProvider, epShown, eps, v =>
            {
                if (_buildingModelDropdowns || AppConfig.Current.AISettings.PreferredExecutionProvider == v) return;
                AppConfig.Current.AISettings.PreferredExecutionProvider = v;
                mw.LoadModel();
            }, d => d.WithInfo(Locale.ExecutionProviderHelp));

            panel.AddDropdown(Locale.ModelPrecisionLabel, AppConfig.Current.AISettings.Precision, v =>
            {
                if (_buildingModelDropdowns || AppConfig.Current.AISettings.Precision == v) return;
                AppConfig.Current.AISettings.Precision = v;
                mw.LoadModel();
            }, d => d.WithInfo(Locale.ModelPrecisionHelp));
        }
        finally
        {
            _buildingModelDropdowns = false;
        }

        if (Bread.Aim.AI.TensorRtRuntime.SupportedInThisBuild())
        {
            panel.AddButton(Locale.CudaSetupOpen).WithInfo(Locale.CudaSetupOpenInfo).Reader.Click += (_, _) =>
                new CudaSetupDialog(() => mw.LoadModel()) { Owner = mw }.ShowDialog();
        }

        var benchBtn = panel.AddButton(Locale.RunBenchmark).WithInfo(Locale.RunBenchmarkInfo);
        benchBtn.Reader.Click += async (_, _) =>
        {
            var original = benchBtn.Text;
            benchBtn.Text = Locale.BenchmarkRunning;
            benchBtn.IsEnabled = false;
            try { await mw.RunBenchmarkClick(); }
            finally { benchBtn.Text = original; benchBtn.IsEnabled = true; }
        };
        panel.AddSeparator();
    }

    private void BuildPredictionConfig()
    {
        var mw = MainWindow.Instance!;
        var panel = Root.AddCard();
        panel.AddTitle(Locale.PredictionConfig, true);
        panel.AddDropdown(Locale.DetectionAreaType, AppConfig.Current.DropdownState.DetectionAreaType, v =>
            AppConfig.Current.DropdownState.DetectionAreaType = v).WithInfo(Locale.DetectionAreaTypeInfo);
        panel.AddSlider(Locale.MaxInferenceFPS, Locale.FPS, 1, 5, 0, 240)
            .InitWith(s => s.WithInfo(Locale.MaxInferenceFPSHelp))
            .BindTo(() => AppConfig.Current.SliderSettings.MaxInferenceFPS);
        panel.AddButton(Locale.TargetClassesButton).WithInfo(Locale.TargetClassesInfo).Reader.Click += (_, _) =>
        {
            var classes = FileManager.AIManager?.PredictionLogic?.ModelClasses ?? new Dictionary<int, string>();
            new TargetClassDialog(classes) { Owner = mw }.ShowDialog();
        };
        panel.AddButton(Locale.DetectionMasksMenuItem).WithInfo(Locale.DetectionMasksInfo).Reader.Click += (_, _) =>
            new DetectionMasksDialog { Owner = mw }.ShowDialog();
        panel.AddButton(Locale.TeamColorFilter, b => b.WithInfo(Locale.TeamColorFilterInfo)).Reader.Click += (_, _) =>
            new TeamColorDialog { Owner = mw }.ShowDialog();
        panel.AddSlider(Locale.IgnoreMinOverlap, "%", 1, 5, 0, 100, false, 0, false)
            .InitWith(s => s.WithInfo(Locale.IgnoreMinOverlapTooltip))
            .BindTo(() => AppConfig.Current.AISettings.IgnoreMinOverlapPct);
        panel.AddToggle(Locale.CircularFov, t => t.WithInfo(Locale.CircularFovTooltip))
            .BindTo(() => AppConfig.Current.AISettings.CircularFov);
        panel.AddToggle(Locale.ThirdPerson, t => t.WithInfo(Locale.ThirdPersonTooltip))
            .BindTo(() => AppConfig.Current.AISettings.ThirdPerson);
        panel.AddSeparator();
        panel.Visibility = mw.GetVisibilityFor(nameof(Locale.PredictionConfig));
    }

    private Border ListCard(Panel parent, string title, out ListBox list, out TextBlock notice,
        SelectionChangedEventHandler onSelection, out Button deleteButton, string? subtitle = null)
    {
        var border = new Border { Style = PageHelpers.FindStyle("FluentCard") };
        var panelInner = new StackPanel();
        border.Child = panelInner;

        panelInner.AddHeading(title, 17);
        if (subtitle != null) panelInner.AddSubtleText(subtitle, 11);

        list = new ListBox
        {
            MinHeight = 120,
            MaxHeight = 240,
            Margin = new Thickness(2, 6, 2, 6),
            DisplayMemberPath = null,
        };
        list.SelectionChanged += onSelection;
        panelInner.Children.Add(list);

        notice = new TextBlock
        {
            FontFamily = new FontFamily("Segoe UI Variable Text"),
            FontSize = 12,
            Foreground = PageHelpers.Brush("FluentTextSecondary", Colors.Gray),
            Margin = new Thickness(2, 2, 2, 4),
        };
        panelInner.Children.Add(notice);

        var row = panelInner.AddRow();
        deleteButton = row.AddActionButton("Delete selected", () => { });
        deleteButton.IsEnabled = false;
        parent.Children.Add(border);
        return border;
    }

    private void BuildModelsCard()
    {
        var border = ListCard(Root, Locale.Models, out _modelsList, out _modelNotice,
            ModelsList_SelectionChanged, out _deleteModelButton,
            "Model files in bin\\models. Click one to load it; the bundled default model can always be restored from the Aim page.");
        _deleteModelButton.Click += (_, _) =>
        {
            if (_modelsList?.SelectedItem is string name)
                MainWindow.Instance?.DeleteModel(name);
        };
        _modelsList.ItemsSource = _fm?.Models;
        var refresh = new Button { Content = "Refresh", Style = PageHelpers.FindStyle("FluentSubtleButton") };
        refresh.Click += (_, _) => _fm?.RefreshModels();
        if (_deleteModelButton.Parent is Panel row) row.Children.Add(refresh);
    }

    private void BuildConfigsCard()
    {
        var border = ListCard(Root, Locale.Configs, out _configsList, out _configNotice,
            ConfigsList_SelectionChanged, out _deleteConfigButton,
            "Config files in bin\\configs. Click one to load it.");
        _deleteConfigButton.Click += (_, _) =>
        {
            if (_configsList?.SelectedItem is string name)
                MainWindow.Instance?.DeleteConfig(name);
        };
        _configsList.ItemsSource = _fm?.Configs;

        var panelInner = (StackPanel)border.Child;
        var saveRow = panelInner.AddRow();
        saveRow.AddActionButton(Locale.SaveConfig, () => new ConfigSaver { Owner = MainWindow.Instance }.ShowDialog());
        var refresh = new Button { Content = "Refresh", Style = PageHelpers.FindStyle("FluentSubtleButton") };
        refresh.Click += (_, _) => _fm?.RefreshConfigs();
        saveRow.Children.Add(refresh);
    }

    private void ModelsList_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_syncing || _fm == null) return;
        if (_modelsList?.SelectedItem is string name)
        {
            _syncing = true;
            try { _fm.SelectModel(name); }
            finally { _syncing = false; }
        }
        if (_deleteModelButton != null) _deleteModelButton.IsEnabled = _modelsList?.SelectedItem is string;
    }

    private void ConfigsList_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_syncing || _fm == null) return;
        if (_configsList?.SelectedItem is string name)
        {
            _syncing = true;
            try { _fm.SelectConfig(name); }
            finally { _syncing = false; }
        }
        if (_deleteConfigButton != null) _deleteConfigButton.IsEnabled = _configsList?.SelectedItem is string;
    }
}
