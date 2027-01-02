using System.Windows;
using System.Windows.Controls;
using Bread.Aim.Config;
using Bread.Aim.Extensions;
using Bread.Aim.Localization;
using Bread.Aim.UI.UILibrary;
using Bread.Aim.UI.Visuality;
using Nextended.Core.Extensions;
using Nextended.UI.WPF.Extensions;

namespace Bread.Aim.UI.Pages;

public partial class AimPage : UserControl, IPageRefresh
{
    private bool _built;

    public AimPage()
    {
        InitializeComponent();
        Loaded += (_, _) => EnsureBuilt();
    }

    public void RefreshUi()
    {
        _built = false;
        if (IsLoaded) EnsureBuilt();
    }

    public void OnNavigatedTo() => EnsureBuilt();

    private void EnsureBuilt()
    {
        var mw = MainWindow.Instance;
        if (mw?.BindingManager == null) return;

        LeftPanel.Children.Clear();
        RightPanel.Children.Clear();
        _built = true;

        // Spin up managers (keybind activation + OCR auto-switch). Idempotent.
        Bread.Aim.AI.AimProfileManager.EnsureInitialized();
        Bread.Aim.AI.AntiRecoilProfileManager.EnsureInitialized();

        BuildAimAssist();
        BuildTriggerBot();
        BuildRapidFire();
        BuildAntiRecoil();
        BuildEsp();

        BuildPrediction();
        BuildFov();
    }

    private static StackPanel Card(Panel parent)
    {
        var inner = new StackPanel();
        parent.Children.Add(new Border
        {
            Style = PageHelpers.FindStyle("FluentCard"),
            Child = inner,
        });
        return inner;
    }

    private void BuildAimAssist()
    {
        var mw = MainWindow.Instance!;
        var panel = Card(LeftPanel);
        panel.AddTitle(Locale.AimAssist, true);
        panel.AddToggleWithKeyBind(Locale.AimAssist, nameof(Locale.AimAssist), mw.BindingManager!)
            .WithInfo(Locale.AimAssistInfo)
            .BindTo(() => AppConfig.Current.ToggleState.AimAssist);

        var aimProfileList = new AimProfileList { Margin = new Thickness(4) };
        aimProfileList.BindTo(() => AppConfig.Current.AimSettings.Profiles);
        panel.Children.Add(aimProfileList);
        panel.AddButton(Locale.LiveTuning, b => b.WithInfo(Locale.LiveTuningInfo)).Reader.Click += (_, _) =>
            LiveTuningWindow.Open(mw);
        panel.AddSeparator();
        panel.Visibility = mw.GetVisibilityFor(nameof(Locale.AimAssist));
    }

    private void BuildTriggerBot()
    {
        var mw = MainWindow.Instance!;
        var panel = Card(LeftPanel);
        panel.AddTitle(Locale.AutoTrigger, true);
        panel.AddToggleWithKeyBind(Locale.AutoTrigger, nameof(Locale.AutoTrigger), mw.BindingManager!)
            .WithInfo(Locale.AutoTriggerInfo)
            .BindTo(() => AppConfig.Current.ToggleState.AutoTrigger);
        panel.Add<TriggerList>().BindTo(() => AppConfig.Current.Triggers);
        panel.AddSeparator();
        panel.Visibility = mw.GetVisibilityFor("TriggerBot");
    }

    private void BuildRapidFire()
    {
        var mw = MainWindow.Instance!;
        var panel = Card(LeftPanel);
        panel.AddTitle(Locale.RapidFire, true);
        panel.AddToggleWithKeyBind(Locale.RapidFire, nameof(Locale.RapidFire), mw.BindingManager!)
            .WithInfo(Locale.RapidFireInfo)
            .BindTo(() => AppConfig.Current.ToggleState.RapidFire);
        panel.AddMultiKeyChanger(Locale.RapidFireKeys, Locale.RapidFireKeysInfo).BindTo(() => AppConfig.Current.RapidFireSettings.Keys);
        panel.AddSlider(Locale.RapidFireRate, Locale.RapidFireRateUnit, 1, 1, 1, 25).WithInfo(Locale.RapidFireRateInfo)
            .BindTo(() => AppConfig.Current.RapidFireSettings.ShotsPerSecond);
        panel.AddDropdown(Locale.RapidFireMode, AppConfig.Current.RapidFireSettings.Mode, Enum.GetValues<RapidFireMode>(),
            v => AppConfig.Current.RapidFireSettings.Mode = v,
            toStringFn: m => m == RapidFireMode.Hold ? Locale.RapidFireModeHold : Locale.RapidFireModeToggle).WithInfo(Locale.RapidFireModeInfo);
        panel.AddSeparator();
        panel.Visibility = mw.GetVisibilityFor(nameof(Locale.RapidFire));
    }

    private void BuildAntiRecoil()
    {
        var mw = MainWindow.Instance!;
        var keybind = AppConfig.Current.BindingSettings;
        var panel = Card(LeftPanel);
        panel.AddTitle(Locale.AntiRecoil, true);
        panel.AddToggleWithKeyBind(Locale.AntiRecoil, nameof(Locale.AntiRecoil), mw.BindingManager!)
            .WithInfo(Locale.AntiRecoilInfo)
            .BindTo(() => AppConfig.Current.ToggleState.AntiRecoil);
        panel.AddKeyChanger(nameof(AppConfig.Current.BindingSettings.AntiRecoilKeybind), () => keybind.AntiRecoilKeybind, mw.BindingManager)
            .WithInfo(Locale.AntiRecoilKeybindInfo);
        panel.AddKeyChanger(nameof(AppConfig.Current.BindingSettings.DisableAntiRecoilKeybind), () => keybind.DisableAntiRecoilKeybind, mw.BindingManager)
            .WithInfo(Locale.DisableAntiRecoilKeybindInfo);

        var help = new Label
        {
            Foreground = PageHelpers.Brush("FluentTextSecondary", System.Windows.Media.Colors.Gray),
            FontFamily = new System.Windows.Media.FontFamily("Segoe UI Variable Text"),
            FontSize = 11,
            Padding = new Thickness(0),
            Margin = new Thickness(8, 4, 8, 4),
            Content = Locale.AntiRecoilProfilesHelp,
        };
        panel.Children.Add(help);

        var profileList = new AntiRecoilProfileList { Margin = new Thickness(4) };
        profileList.BindTo(() => AppConfig.Current.AntiRecoilSettings.Profiles);
        panel.Children.Add(profileList);

        panel.AddButton(Locale.RecoilPatternsMenuItem).WithInfo(Locale.RecoilPatternsInfo).Reader.Click += (_, _) =>
            new RecoilPatternsDialog { Owner = mw }.ShowDialog();
        panel.AddSeparator();
        panel.Visibility = mw.GetVisibilityFor(nameof(Locale.AntiRecoil));
    }

    private void BuildEsp()
    {
        var mw = MainWindow.Instance!;
        var panel = Card(LeftPanel);
        panel.AddTitle(Locale.ESPConfig, true);
        panel.AddToggleWithKeyBind(Locale.ShowDetectedPlayer, nameof(Locale.ShowDetectedPlayer), mw.BindingManager!)
            .WithInfo(Locale.ShowDetectedPlayerInfo).BindTo(() => AppConfig.Current.ToggleState.ShowDetectedPlayer);
        panel.AddSlider(Locale.AIMinimumConfidence, $"{Locale.PercentSign} {Locale.Confidence}", 1, 1, 1, 100)
            .WithInfo(Locale.EspMinConfidenceInfo).BindTo(() => AppConfig.Current.SliderSettings.ESPMinimumConfidence);
        panel.AddToggleWithKeyBind(Locale.ShowTriggerHeadArea, nameof(Locale.ShowTriggerHeadArea), mw.BindingManager!)
            .WithInfo(Locale.ShowTriggerHeadAreaInfo).BindTo(() => AppConfig.Current.ToggleState.ShowTriggerHeadArea);
        panel.AddToggleWithKeyBind(Locale.ShowAimArea, nameof(Locale.ShowAimArea), mw.BindingManager!)
            .WithInfo(Locale.ShowAimAreaInfo).BindTo(() => AppConfig.Current.ToggleState.ShowAimArea);
        panel.AddToggleWithKeyBind(Locale.ShowAIConfidence, nameof(Locale.ShowAIConfidence), mw.BindingManager!)
            .WithInfo(Locale.ShowAIConfidenceInfo).BindTo(() => AppConfig.Current.ToggleState.ShowAIConfidence);
        panel.AddToggleWithKeyBind(Locale.ShowTracers, nameof(Locale.ShowTracers), mw.BindingManager!)
            .WithInfo(Locale.ShowTracersInfo).BindTo(() => AppConfig.Current.ToggleState.ShowTracers);
        panel.AddToggleWithKeyBind(Locale.ShowPredictedAim, nameof(Locale.ShowPredictedAim), mw.BindingManager!,
                t => t.WithInfo(Locale.ShowPredictedAimTooltip))
            .BindTo(() => AppConfig.Current.ToggleState.ShowPredictedAim);
        var sizeToggle = panel.AddToggleWithKeyBind(Locale.ShowSizes, nameof(Locale.ShowSizes), mw.BindingManager!)
            .WithInfo(Locale.ShowSizesInfo).BindTo(() => AppConfig.Current.ToggleState.ShowSizes);
        sizeToggle.SetEnabled(AppConfig.Current.DropdownState.OverlayDrawingMethod != OverlayDrawingMethod.WpfWindowCanvas);

        NoticeBar? w1 = null;
        NoticeBar? w2 = null;
        panel.AddDropdown(Locale.DrawingMethod, AppConfig.Current.DropdownState.OverlayDrawingMethod, v =>
        {
            AppConfig.Current.DropdownState.OverlayDrawingMethod = v;
            sizeToggle.SetEnabled(v != OverlayDrawingMethod.WpfWindowCanvas);
            if (v == OverlayDrawingMethod.DesktopDC)
            {
                w1 = new NoticeBar(Locale.DrawingMethodWarning, 8000);
                w1.Closed += (_, _) => w1 = null;
                w1.Show();
                if (AppConfig.Current.ToggleState.GlobalActive && AppConfig.Current.ToggleState.ShowDetectedPlayer)
                {
                    AppConfig.Current.ToggleState.GlobalActive = false;
                    mw.SetActive(false);
                    w2 = new NoticeBar(Locale.DisabledActiveStateForSafety, 10000);
                    w2.Closed += (_, _) => w2 = null;
                    w2.Show();
                }
            }
            else
            {
                w1?.Close();
                w2?.Close();
            }
        }).WithInfo(Locale.DrawingMethodInfo);

        panel.AddColorChanger(Locale.DetectedPlayerColor).WithInfo(Locale.DetectedPlayerColorInfo)
            .BindTo(() => AppConfig.Current.ColorState.DetectedPlayerColor);
        panel.AddSlider(Locale.AIConfidenceFontSize, Locale.Size, 1, 1, 1, 30).WithInfo(Locale.AIConfidenceFontSizeInfo)
            .BindTo(() => AppConfig.Current.SliderSettings.AIConfidenceFontSize);
        panel.AddSlider(Locale.CornerRadius, Locale.Radius, 1, 1, 0, 100).WithInfo(Locale.CornerRadiusInfo)
            .BindTo(() => AppConfig.Current.SliderSettings.CornerRadius);
        panel.AddSlider(Locale.BorderThickness, Locale.Thickness, 0.1, 1, 0.1, 10).WithInfo(Locale.BorderThicknessInfo)
            .BindTo(() => AppConfig.Current.SliderSettings.BorderThickness);
        panel.AddSeparator();
        panel.Visibility = mw.GetVisibilityFor(nameof(Locale.ESPConfig));
    }

    private void BuildPrediction()
    {
        var mw = MainWindow.Instance!;
        var panel = Card(RightPanel);
        panel.AddTitle(Locale.PredictionConfig, true);
        panel.AddDropdown(Locale.DetectionAreaType, AppConfig.Current.DropdownState.DetectionAreaType,
                v => AppConfig.Current.DropdownState.DetectionAreaType = v)
            .WithInfo(Locale.DetectionAreaTypeInfo);
        panel.AddSlider(Locale.MaxInferenceFPS, Locale.FPS, 1, 5, 0, 240)
            .InitWith(s => s.WithInfo(Locale.MaxInferenceFPSHelp))
            .BindTo(() => AppConfig.Current.SliderSettings.MaxInferenceFPS);
        panel.AddButton(Locale.TargetClassesButton).WithInfo(Locale.TargetClassesInfo).Reader.Click += (_, _) =>
        {
            var classes = Other.FileManager.AIManager?.PredictionLogic?.ModelClasses
                          ?? new Dictionary<int, string>();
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

    private void BuildFov()
    {
        var mw = MainWindow.Instance!;
        var keybind = AppConfig.Current.BindingSettings;
        var panel = Card(RightPanel);
        panel.AddTitle(Locale.FOVConfig, true);

        var primaryBounds = System.Windows.Forms.Screen.PrimaryScreen?.Bounds
                            ?? new System.Drawing.Rectangle(0, 0, 1920, 1080);
        int fovMax = Math.Max(10, Math.Min(primaryBounds.Width, primaryBounds.Height));
        panel.AddSlider(Locale.FOVSize, Locale.Size, 1, 1, 10, fovMax).WithInfo(Locale.FOVSizeInfo)
            .BindTo(() => AppConfig.Current.SliderSettings.FOVSize);
        panel.AddToggleWithKeyBind(Locale.DynamicFOV, nameof(Locale.DynamicFOV), mw.BindingManager!)
            .WithInfo(Locale.DynamicFOVInfo).BindTo(() => AppConfig.Current.ToggleState.DynamicFOV);
        panel.AddKeyChanger(nameof(AppConfig.Current.BindingSettings.DynamicFOVKeybind), () => keybind.DynamicFOVKeybind, mw.BindingManager)
            .WithInfo(Locale.DynamicFOVKeybindInfo);
        panel.AddSlider(Locale.DynamicFOVSize, Locale.Size, 1, 1, 10, fovMax).WithInfo(Locale.DynamicFOVSizeInfo)
            .BindTo(() => AppConfig.Current.SliderSettings.DynamicFOVSize);
        panel.AddToggleWithKeyBind(Locale.ShowFovRing, nameof(Locale.FOV), mw.BindingManager!)
            .WithInfo(Locale.FOVInfo).BindTo(() => AppConfig.Current.ToggleState.FOV);
        panel.AddColorChanger(Locale.FOVColor).WithInfo(Locale.FOVColorInfo).BindTo(() => AppConfig.Current.ColorState.FOVColor);
        panel.AddSeparator();
        panel.Visibility = mw.GetVisibilityFor(nameof(Locale.FOVConfig));
    }
}
