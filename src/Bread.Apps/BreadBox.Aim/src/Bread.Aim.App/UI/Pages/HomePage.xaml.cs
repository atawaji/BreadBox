using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using Bread.Aim.Config;
using Bread.Aim.Core;
using Bread.Aim.Extensions;
using Bread.Aim.Input;
using Bread.Aim.Localization;
using Bread.Aim.Other;

namespace Bread.Aim.UI.Pages;

public partial class HomePage : UserControl, IPageRefresh
{
    private TextBlock? _stateText, _approvalText, _hostText, _capsText, _errorText;
    private TextBlock? _modelText, _providerText;
    private Button? _connectButton, _disconnectButton;
    private BridgeSnapshot _snapshot = new();

    public HomePage()
    {
        InitializeComponent();
        RefreshUi();
    }

    public void RefreshUi()
    {
        Root.Children.Clear();

        Root.AddHeading(ApplicationConstants.ApplicationName, 26);
        Root.AddSubtleText("AI aim companion for the Bread virtual controller. All output goes through Bread's integration bridge.");
        Root.Children.Add(new Border { Height = 8, Background = Brushes.Transparent });

        BuildBreadCard();
        BuildGlobalCard();
        BuildModelCard();

        UpdateStatus(BreadBridgeService.Snapshot);
        UpdateModelInfo();
    }

    public void OnNavigatedTo()
    {
        UpdateStatus(BreadBridgeService.Snapshot);
        UpdateModelInfo();
        _ = BreadBridgeService.RefreshAsync();
    }

    public void OnBridgeStatusChanged(BridgeSnapshot snapshot) => UpdateStatus(snapshot);

    private void BuildBreadCard()
    {
        var panel = Root.AddCard();
        panel.AddHeading("Bread Integration", 17);
        panel.AddSubtleText("BreadBox Aim contributes a full virtual Xbox pad to Bread. Approve this client in Bread under Integrations; the grant is bound to this executable's path and SHA-256, and the client must run at the same integrity level as Bread.");

        _stateText = panel.AddMonoText("State: —");
        _approvalText = panel.AddMonoText("Approval: —");
        _hostText = panel.AddMonoText("Host: —");
        _capsText = panel.AddMonoText("Capabilities: —");
        _errorText = panel.AddMonoText("Error: —");
        _errorText.Foreground = PageHelpers.Brush("FluentTextSecondary", Colors.Orange);

        var row = panel.AddRow();
        row.Margin = new Thickness(0, 8, 0, 0);
        _connectButton = row.AddActionButton("Connect / Retry", async () => await BreadBridgeService.ConnectAsync(), accent: true);
        row.AddActionButton("Refresh", async () => await BreadBridgeService.RefreshAsync());
        _disconnectButton = row.AddActionButton("Disconnect", async () => await BreadBridgeService.DisconnectAsync());

        panel.AddSubtleText("Output is sent only while Bread has approved the integration. If approval was denied or revoked, re-approve BreadBox Aim in Bread and press Connect / Retry.", 11);
    }

    private void BuildGlobalCard()
    {
        var panel = Root.AddCard();
        var mw = MainWindow.Instance;
        if (mw?.BindingManager == null) return;
        panel.AddTitle(Locale.GlobalActive, true);
        panel.AddToggleWithKeyBind(Locale.GlobalActive, nameof(Locale.GlobalActive), mw.BindingManager, toggle =>
        {
            toggle.WithInfo(Locale.GlobalActiveInfo);
            toggle.BindTo(() => AppConfig.Current.ToggleState.GlobalActive);
            toggle.Changed += (_, e) => mw.SetActive(e.Value);
        }, null, changer =>
        {
            changer.CanEditMinTime = true;
            changer.IgnoreGlobalActiveGate = true;
        });
    }

    private void BuildModelCard()
    {
        var panel = Root.AddCard();
        panel.AddHeading("Current Model", 17);
        _modelText = panel.AddMonoText("Model: —");
        _providerText = panel.AddMonoText("Provider: —");
        panel.AddSubtleText("Output rate: " + BreadBridgeService.RateHz + " Hz");
        var row = panel.AddRow();
        row.Margin = new Thickness(0, 6, 0, 0);
        row.AddActionButton("Open Aim", () => MainWindow.Instance?.NavigateTo("Aim"));
        row.AddActionButton("Open Models", () => MainWindow.Instance?.NavigateTo("Models"));
        row.AddActionButton("Open Settings", () => MainWindow.Instance?.NavigateTo("Settings"));
    }

    private void UpdateModelInfo()
    {
        if (_modelText == null) return;
        var cfg = AppConfig.Current;
        _modelText.Text = "Model: " + (string.IsNullOrEmpty(cfg.LastLoadedModel) ? "—" : cfg.LastLoadedModel) +
                          (FileManager.CurrentlyLoadingModel ? " (loading…)" : "");
        var pl = FileManager.AIManager?.PredictionLogic;
        _providerText.Text = "Provider: " + (pl is { IsLoaded: true } ? pl.ExecutionProvider.ToString()
            : !string.IsNullOrEmpty(pl?.LoadError) ? "failed: " + pl.LoadError : "not loaded");
        CallPropertyChanged();
    }

    private static void CallPropertyChanged()
    {
        MainWindow.Instance?.CallPropertyChanged(nameof(MainWindow.ModelStatusText));
    }

    private void UpdateStatus(BridgeSnapshot s)
    {
        _snapshot = s;
        if (_stateText == null) return;

        _stateText.Text = "State: " + s.State + (BreadBridgeService.IsRunning ? $"  (pump {BreadBridgeService.RateHz} Hz)" : "");
        _approvalText.Text = "Approval: " + (s.IsApproved ? "approved" : "not approved") +
                             $"   Contributing: {(s.IsContributing ? "yes" : "no")}";
        _hostText.Text = $"Host: bridge {(s.BridgeEnabled ? "enabled" : "disabled")} · emulation {(s.EmulationRunning ? "running" : "stopped")}" +
                         $"{(s.TranslationPaused ? " · translation paused" : "")} · slot {(s.SelectedSlot?.ToString() ?? "—")}/{s.SlotCount}" +
                         $" · target gate {(s.TargetProcessGateOpen ? "open" : "closed")}";
        _capsText.Text = "Capabilities: " + (s.GrantedCapabilities.Count > 0 ? string.Join(", ", s.GrantedCapabilities) : "—");
        _errorText.Text = string.IsNullOrEmpty(s.ErrorMessage)
            ? "Error: —"
            : $"Error: {(string.IsNullOrEmpty(s.ErrorCode) ? "" : s.ErrorCode + ": ")}{s.ErrorMessage}";

        if (_connectButton != null)
            _connectButton.IsEnabled = s.State is not (BridgeState.Connecting or BridgeState.Approved);
        if (_disconnectButton != null)
            _disconnectButton.IsEnabled = s.State is not BridgeState.Disconnected;

        UpdateModelInfo();
    }
}
