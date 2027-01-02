using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Threading;
using Bread.Aim.Class;
using Bread.Aim.Config;
using Bread.Aim.Extensions;
using Bread.Aim.Input;
using Bread.Aim.Input.Gamepad;
using Bread.Aim.Localization;
using Bread.Aim.Types;
using Bread.Aim.UI.UILibrary;
using Bread.Aim.UI.Visuality;
using Nextended.Core.Extensions;
using Nextended.Core.Helper;
using Nextended.UI.WPF.Extensions;

namespace Bread.Aim.UI.Pages;

public partial class SettingsPage : UserControl, IPageRefresh, IDisposable
{
    private DispatcherTimer? _statsTimer;
    private readonly List<Label> _statLabels = new();

    public SettingsPage()
    {
        InitializeComponent();
        RefreshUi();
    }

    public void RefreshUi()
    {
        StopStats();
        _statLabels.Clear();
        Root.Children.Clear();
        var mw = MainWindow.Instance;
        if (mw?.BindingManager == null) return;

        BuildUiSettings(mw);
        BuildCaptureSettings(mw);
        BuildInputSettings(mw);
        BuildActiveProcesses();
        BuildOverlays(mw);
        BuildStats();
        BuildHudOcr(mw);

        // Apply the current state of overlays in case the config was loaded with them already enabled.
        if (AppConfig.Current.ToggleState.ShowDebugOverlay)
            DebugOverlay.ShowOrHide(true);
        if (AppConfig.Current.ToggleState.ShowCrosshairOverlay)
            CrosshairOverlay.ShowOrHide(true);
        if (AppConfig.Current.ToggleState.ShowOcrRegionsOverlay)
            OcrRegionsOverlay.ShowOrHide(true);
    }

    public void OnNavigatedTo()
    {
    }

    public void Dispose() => StopStats();

    private void StopStats()
    {
        _statsTimer?.Stop();
        _statsTimer = null;
    }

    private void BuildUiSettings(MainWindow mw)
    {
        var panel = Root.AddCard();
        panel.AddTitle(Locale.UISettings, true);

        panel.AddDropdown(Locale.Language, CultureInfo.CurrentUICulture, Cultures.All, culture =>
        {
            AppConfig.Current.Language = culture.Name;
            CultureInfo.CurrentUICulture = culture;
            mw.RebuildUi();
        }, toStringFn: info => info.EnglishName).WithInfo(Locale.LanguageInfo);

        // Accent colour is freely pickable; the named palettes survive as quick-fill swatches.
        var accentSwatches = ThemePalette.ByMode(false).Select(p => p.AccentColor).ToArray();

        var accentPicker = panel.AddColorChanger(Locale.AccentColor).WithInfo(Locale.AccentColorInfo);
        accentPicker.BindTo(() => AppConfig.Current.AccentColorValue);
        accentPicker.SetSwatches(accentSwatches);
        accentPicker.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(AColorChanger.Color))
                Bread.Aim.UI.Theme.ThemeManager.Apply();
        };

        var activeAccentPicker = panel.AddColorChanger(Locale.AccentColorWhenActive).WithInfo(Locale.AccentColorWhenActiveInfo);
        activeAccentPicker.BindTo(() => AppConfig.Current.ActiveAccentColorValue);
        activeAccentPicker.SetSwatches(accentSwatches);
        activeAccentPicker.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(AColorChanger.Color))
                Bread.Aim.UI.Theme.ThemeManager.Apply();
        };

        panel.AddDropdown<AppThemeMode>(Locale.ThemeMode, AppConfig.Current.ThemeMode, mode =>
        {
            if (mw.Config is not null)
                mw.Config.ThemeMode = mode;
            Bread.Aim.UI.Theme.ThemeManager.Apply();
        }).WithInfo(Locale.ThemeModeInfo);

        panel.AddToggle(Locale.UITopMost).WithInfo(Locale.UITopMostInfo).BindTo(() => AppConfig.Current.ToggleState.UITopMost);
        panel.AddToggle(Locale.CloseToTray).WithInfo(Locale.CloseToTrayInfo).BindTo(() => AppConfig.Current.ToggleState.CloseToTray);
        panel.AddToggle(Locale.ShowHelpTexts).WithInfo(Locale.ShowHelpTextsInfo).BindTo(() => AppConfig.Current.ToggleState.ShowHelpTexts);
        panel.AddToggle(Locale.ShowToggleNotifications)
            .InitWith(t => t.WithInfo(Locale.ShowToggleNotificationsTooltip))
            .BindTo(() => AppConfig.Current.ToggleState.ShowToggleNotifications);
        panel.AddToggle(Locale.RequireGlobalActiveForKeybinds)
            .InitWith(t => t.WithInfo(Locale.RequireGlobalActiveForKeybindsTooltip))
            .BindTo(() => AppConfig.Current.ToggleState.RequireGlobalActiveForKeybinds);

        var debugLogToggle = panel.AddToggle(Locale.EnableDebugLogging).WithInfo(Locale.EnableDebugLoggingInfo);
        debugLogToggle.BindTo(() => AppConfig.Current.ToggleState.EnableDebugLogging);
        panel.AddButton(Locale.OpenDebugLogPanel).WithInfo(Locale.OpenDebugLogPanelInfo).Reader.Click += (_, _) =>
            DebugLogPanel.ShowSingleton(mw);

        var hideCaptureToggle = panel.AddToggle(Locale.HideUIFromCapture).WithInfo(Locale.HideUIFromCaptureInfo);
        hideCaptureToggle.BindTo(() => AppConfig.Current.ToggleState.HideUIFromCapture);
        hideCaptureToggle.Changed += (_, e) =>
        {
            if (!e.Value)
            {
                var result = MessageDialog.Show(
                    Locale.DisableCaptureProtectionWarning,
                    Locale.DisableCaptureProtectionTitle,
                    MessageDialog.DialogButtons.YesNo,
                    MessageDialog.DialogIcon.Warning,
                    owner: mw,
                    defaultResult: MessageDialog.DialogResult.No);
                if (result != MessageDialog.DialogResult.Yes)
                {
                    AppConfig.Current.ToggleState.HideUIFromCapture = true;
                    hideCaptureToggle.Checked = true;
                    return;
                }
            }
            Bread.Aim.Class.Native.CaptureExclusion.ApplyCaptureExclusionToAllWindows();
            AppConfig.Current.Save();
        };
        panel.AddSeparator();
    }

    private void BuildCaptureSettings(MainWindow mw)
    {
        var panel = Root.AddCard();
        panel.AddTitle(Locale.CaptureSettings, true);
        panel.AddToggle(Locale.CollectDataWhilePlaying).WithInfo(Locale.CollectDataWhilePlayingInfo)
            .BindTo(() => AppConfig.Current.ToggleState.CollectDataWhilePlaying);
        panel.AddToggle(Locale.AutoLabelData).WithInfo(Locale.AutoLabelDataInfo)
            .BindTo(() => AppConfig.Current.ToggleState.AutoLabelData);
        panel.AddToggleWithKeyBind(Locale.EnsureCapturedProcessForeground, nameof(Locale.EnsureCapturedProcessForeground), mw.BindingManager!)
            .WithInfo(Locale.EnsureCaptureForegroundInfo).BindTo(() => AppConfig.Current.ToggleState.EnsureCaptureForeground);
        panel.AddToggleWithKeyBind(Locale.ShowCapturedArea, nameof(Locale.ShowCapturedArea), mw.BindingManager!)
            .WithInfo(Locale.ShowCapturedAreaInfo).BindTo(() => AppConfig.Current.ToggleState.ShowCapturedArea);
        panel.AddColorChanger(Locale.CapturedAreaBorderColor).WithInfo(Locale.CapturedAreaBorderColorInfo)
            .BindTo(() => AppConfig.Current.ColorState.CapturedAreaBorderColor);
        panel.AddSeparator();
    }

    private void BuildInputSettings(MainWindow mw)
    {
        var panel = Root.AddCard();
        panel.AddTitle(Locale.InputSettings, true);
        panel.AddCredit(Locale.FireMaxDelay, Locale.FireDelayInfo.FormatWith(Environment.NewLine));
        panel.AddSlider(Locale.FireMaxDelay, Locale.Seconds, 0.01, 0.1, 0.00, 2)
            .WithInfo(Locale.FireMaxDelayInfo)
            .BindTo(() => AppConfig.Current.SliderSettings.FirePressDelay);
        panel.AddSeparator();

        // Stick output → Bread virtual pad
        panel.AddHeading("Stick Output (Bread virtual pad)", 15);
        panel.AddSubtleText("Aim corrections are written to the virtual Xbox right stick (or left stick when Aim Stick Left is on). The physical controller is merged by Bread as the lowest-priority contributor, so neutral controls leave it in charge.", 11);

        panel.AddSlider("Game deadzone", "%", 1, 1, 0, 50)
            .WithInfo("The game's stick deadzone (%). Aim corrections are remapped above it. 0 = off.")
            .BindTo(() => AppConfig.Current.ControllerSettings.GameDeadzonePct);
        panel.AddSlider("Max aim output", "%", 1, 5, 5, 100)
            .WithInfo("Ceiling of the aim's stick deflection (%).")
            .BindTo(() => AppConfig.Current.ControllerSettings.MaxOutputPct);
        panel.AddSlider("Manual override", "%", 1, 5, 0, 100)
            .WithInfo("How much the physical stick takes over while aiming: blend = this % of stick deflection. 0 = aim only.")
            .BindTo(() => AppConfig.Current.ControllerSettings.ManualOverridePct);
        panel.AddSlider("Anti-strafe compensation", "%", 1, 1, 0, 50)
            .WithInfo("Counter the crosshair drift from strafing with the left stick, toward the target only.")
            .BindTo(() => AppConfig.Current.ControllerSettings.AntiStrafePct);

        panel.AddDropdown("Stick response curve", AppConfig.Current.ControllerSettings.ResponseCurve,
            Enum.GetValues<StickResponseCurve>(),
            v => AppConfig.Current.ControllerSettings.ResponseCurve = v,
            d => d.WithInfo("The game's stick response curve; the aim compensates with its inverse."));
        panel.AddToggle("Invert AI Y axis")
            .WithInfo("Flip the vertical aim correction if the game inverts the stick Y axis.")
            .BindTo(() => AppConfig.Current.ControllerSettings.InvertAiY);
        panel.AddToggle("Aim stick left (southpaw)")
            .WithInfo("Write aim corrections to the left stick instead of the right stick.")
            .BindTo(() => AppConfig.Current.ControllerSettings.AimStickLeft);

        panel.AddCredit("Stick test", "Use these with the game focused. They output on the aim stick while Bread is approved. Only works while Global Active is on and Bread is connected.");
        var row = panel.AddRow();
        var deadzoneBtn = row.AddActionButton("Test deadzone (3 s)", async () =>
        {
            if (!BreadBridgeService.IsRunning) { new NoticeBar("Bread bridge is not running.", 3000).Show(); return; }
            await InputSender.PlayStickPatternAsync(
                t => StickTestPatterns.DeadzoneCheck(t, AppConfig.Current.ControllerSettings.GameDeadzonePct), 3.0);
        });
        deadzoneBtn.WithInfo("Holds the aim stick exactly at the configured game deadzone. If the view still turns, lower the setting until it stays still.");
        var outputBtn = row.AddActionButton("Test output (6 s)", async () =>
        {
            if (!BreadBridgeService.IsRunning) { new NoticeBar("Bread bridge is not running.", 3000).Show(); return; }
            await InputSender.PlayStickPatternAsync(t => StickTestPatterns.OutputTest(t), 6.0);
        });
        outputBtn.WithInfo("Half-deflection circle once per two seconds plus a short right-bumper press at the start of each turn.");

        panel.AddCredit("Output", $"Bread integration bridge · {BreadBridgeService.RateHz} Hz · full pad frames (pad.full)");
        panel.AddSeparator();
    }

    private void BuildActiveProcesses()
    {
        var panel = Root.AddCard();
        panel.AddTitle(Locale.ActiveProcesses, true);
        panel.AddToggle(Locale.AutoPauseOnFocusLoss)
            .InitWith(t => t.WithInfo(Locale.AutoPauseOnFocusLossTooltip))
            .BindTo(() => AppConfig.Current.ActiveProcessSettings.AutoPauseOnFocusLoss);
        panel.AddToggle(Locale.AutoSwitchProfile)
            .InitWith(t => t.WithInfo(Locale.AutoSwitchProfileTooltip))
            .BindTo(() => AppConfig.Current.ActiveProcessSettings.AutoSwitchProfile);
        panel.AddCredit("", Locale.MatchPatternHelp);

        var whitelistInput = new TextBox
        {
            FontFamily = new FontFamily("Segoe UI Variable Text"),
            FontSize = 13,
            MinHeight = 32,
            Margin = new Thickness(2, 4, 2, 4),
            TextWrapping = TextWrapping.Wrap,
            AcceptsReturn = false,
            Text = string.Join(", ", AppConfig.Current.ActiveProcessSettings.GameProcessPatterns),
        };
        whitelistInput.WithInfo(Locale.GameProcessPatternsTooltip);
        whitelistInput.LostFocus += (_, _) =>
        {
            var list = AppConfig.Current.ActiveProcessSettings.GameProcessPatterns;
            list.Clear();
            foreach (var part in whitelistInput.Text.Split([',', '|'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
                list.Add(part);
        };
        panel.Children.Add(whitelistInput);
        panel.AddSeparator();
    }

    private void BuildOverlays(MainWindow mw)
    {
        var panel = Root.AddCard();
        panel.AddTitle(Locale.Overlays, true);
        panel.AddToggleWithKeyBind(Locale.ShowDebugOverlay, nameof(Locale.ShowDebugOverlay), mw.BindingManager!)
            .InitWith(t => t.WithInfo(Locale.ShowDebugOverlayTooltip))
            .BindTo(() => AppConfig.Current.ToggleState.ShowDebugOverlay);
        panel.AddToggleWithKeyBind("Crosshair overlay", "ShowCrosshairOverlay", mw.BindingManager!)
            .InitWith(t => t.WithInfo("Show the custom crosshair overlay."))
            .BindTo(() => AppConfig.Current.ToggleState.ShowCrosshairOverlay);
        panel.AddSeparator();
    }

    private void BuildStats()
    {
        var panel = Root.AddCard();
        panel.AddTitle(Locale.SessionStats, true);

        var labels = new[]
        {
            NewStatLabel(), NewStatLabel(), NewStatLabel(), NewStatLabel(),
            NewStatLabel(), NewStatLabel(), NewStatLabel(),
        };
        _statLabels.AddRange(labels);
        foreach (var l in labels) panel.Children.Add(l);

        _statsTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(250) };
        _statsTimer.Tick += (_, _) => UpdateStats();
        _statsTimer.Start();

        panel.AddButton(Locale.ResetStats).Reader.Click += (_, _) => SessionStats.Instance.Reset();
        panel.AddSeparator();
    }

    private static Label NewStatLabel() => new()
    {
        Padding = new Thickness(0),
        Foreground = PageHelpers.Brush("FluentTextSecondary", Colors.Gray),
        FontFamily = new FontFamily("Cascadia Mono,Consolas"),
        FontSize = 12,
        Margin = new Thickness(2, 1, 2, 1),
    };

    private void UpdateStats()
    {
        if (_statLabels.Count < 7) return;
        var s = SessionStats.Instance;
        _statLabels[0].Content = $"{Locale.StatFpsLabel,-19} {s.InstantFps:0.0}";
        _statLabels[1].Content = $"{Locale.StatInferenceTime,-19} {s.LastInferenceMs:0.0} ms";
        _statLabels[2].Content = $"{Locale.StatDetectionsLast,-19} {s.LastDetectionCount}";
        _statLabels[3].Content = $"{Locale.StatShotsFired,-19} {s.ShotsFired}";
        _statLabels[4].Content = $"{Locale.StatFramesProcessed,-19} {s.FramesProcessed}";
        _statLabels[5].Content = $"{Locale.StatTacticalActions,-19} {s.TacticalActionsUsed}";
        _statLabels[6].Content = $"{Locale.StatSession,-19} {s.Duration:hh\\:mm\\:ss}";
    }

    private void BuildHudOcr(MainWindow mw)
    {
        var panel = Root.AddCard();
        panel.AddTitle(Locale.HudOcr, true);
        panel.AddToggleWithKeyBind(Locale.EnableHudOcr, nameof(Locale.EnableHudOcr), mw.BindingManager!)
            .InitWith(t => t.WithInfo(Locale.EnableHudOcrTooltip))
            .BindTo(() => AppConfig.Current.OcrSettings.Enabled);
        panel.AddSlider(Locale.OcrInterval, Locale.MillisecondsShort, 50, 50, 100, 5000, true)
            .WithInfo(Locale.OcrIntervalInfo)
            .BindTo(() => AppConfig.Current.OcrSettings.IntervalMs);
        panel.AddToggleWithKeyBind(Locale.ShowOcrRegions, nameof(Locale.ShowOcrRegions), mw.BindingManager!)
            .InitWith(t => t.WithInfo(Locale.ShowOcrRegionsTooltip))
            .BindTo(() => AppConfig.Current.ToggleState.ShowOcrRegionsOverlay);
        panel.AddButton(Locale.ConfigureOcrRegions).WithInfo(Locale.ConfigureOcrRegionsInfo).Reader.Click += (_, _) =>
            new OcrRegionsDialog { Owner = mw }.ShowDialog();
        panel.AddSeparator();
    }
}
