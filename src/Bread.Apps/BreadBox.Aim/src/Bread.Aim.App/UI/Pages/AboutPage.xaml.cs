using System.Diagnostics;
using System.Net.Http;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace Bread.Aim.UI.Pages;

public partial class AboutPage : UserControl, IPageRefresh, IDisposable
{
    private static readonly HttpClient Http = CreateHttp();

    private StackPanel? _releasesPanel;
    private TextBlock? _releasesStatus;
    private bool _releasesLoaded;
    private bool _releasesLoading;
    private CancellationTokenSource? _cts;

    public AboutPage()
    {
        InitializeComponent();
        RefreshUi();
    }

    private static HttpClient CreateHttp()
    {
        var http = new HttpClient { Timeout = TimeSpan.FromSeconds(15) };
        http.DefaultRequestHeaders.UserAgent.ParseAdd("BreadBox-Aim/" + (ApplicationConstants.ApplicationVersionStr.TrimStart('v')));
        return http;
    }

    public void RefreshUi()
    {
        Root.Children.Clear();

        Root.AddHeading(ApplicationConstants.ApplicationName, 26);
        Root.AddSubtleText($"{ApplicationConstants.ApplicationVersionStr} · {ApplicationConstants.BuildVariant} build · {ApplicationConstants.Copyright}");

        BuildLinks();
        BuildIntegration();
        BuildSystem();
        BuildLicenses();
        BuildReleases();
    }

    public void OnNavigatedTo()
    {
        if (!_releasesLoaded && !_releasesLoading)
            _ = LoadReleasesAsync();
    }

    public void Dispose()
    {
        _cts?.Cancel();
        _cts?.Dispose();
        _cts = null;
    }

    private void BuildLinks()
    {
        var panel = Root.AddCard();
        panel.AddHeading("BreadBox Aim", 17);
        panel.AddSubtleText("AI aim companion for Bread virtual controllers. BreadBox Aim reads the game capture, runs an ONNX detection model and contributes a full virtual Xbox controller state to Bread over its local integration bridge.");

        var row = panel.AddRow();
        row.Margin = new Thickness(0, 8, 0, 0);
        row.AddActionButton("GitHub repository", () => OpenUrl(ApplicationConstants.RepoUrl), accent: true);
        row.AddActionButton("Releases", () => OpenUrl(ApplicationConstants.ReleasesUrl));
        row.AddActionButton("Report an issue", () => OpenUrl(ApplicationConstants.ContactUrl));
    }

    private void BuildIntegration()
    {
        var panel = Root.AddCard();
        panel.AddHeading("Bread integration", 17);
        panel.AddSubtleText("BreadBox Aim has no direct mouse or gamepad output. It connects to the running Bread host through the local named-pipe bridge and sends complete pad frames (pad.full) plus state.read.");

        var row = panel.AddRow();
        row.Margin = new Thickness(0, 8, 0, 0);
        row.AddActionButton("Bread on GitHub", () => OpenUrl(ApplicationConstants.BreadUrl));
        row.AddActionButton("Open Bread integration status", () => MainWindow.Instance?.NavigateTo("Home"));
    }

    private void BuildSystem()
    {
        var panel = Root.AddCard();
        panel.AddHeading("System", 17);

        panel.AddMonoText("Processor: " + (MainWindow.GetProcessorName() ?? "?"));
        panel.AddMonoText("Graphics:  " + (MainWindow.GetVideoControllerName() ?? "?"));
        panel.AddMonoText("Memory:    " + MainWindow.GetFormattedMemorySize() + " GB");
        panel.AddMonoText("Runtime:   .NET " + Environment.Version);
        panel.AddMonoText("Process:   " + (Environment.ProcessPath ?? "?"));
    }

    private void BuildLicenses()
    {
        var panel = Root.AddCard();
        panel.AddHeading("License and attribution", 17);
        panel.AddSubtleText("BreadBox Aim is licensed under the PolyForm Noncommercial License 1.0.0. You may use, modify and share it for any noncommercial purpose; commercial use is not permitted.");

        panel.AddHeading("Upstream", 14);
        panel.AddSubtleText("BreadBox Aim is a derivative of Aimmy, the open-source AI aim-assist project by Babyhamsta and MarsQQ, and keeps its PolyForm Noncommercial 1.0.0 license and attribution.");

        var row = panel.AddRow();
        row.AddActionButton("Aimmy on GitHub", () => OpenUrl("https://github.com/Babyhamsta/Aimmy"));
        row.AddActionButton("PolyForm Noncommercial 1.0.0", () => OpenUrl("https://polyformproject.org/licenses/noncommercial/1.0.0/"));
    }

    private void BuildReleases()
    {
        var panel = Root.AddCard();
        panel.AddHeading("Releases", 17);
        _releasesStatus = panel.AddSubtleText("Loading releases…", 11);
        _releasesPanel = new StackPanel { Margin = new Thickness(0, 6, 0, 0) };
        panel.Children.Add(_releasesPanel);

        var row = panel.AddRow();
        row.AddActionButton("Open releases page", () => OpenUrl(ApplicationConstants.ReleasesUrl));
        row.AddActionButton("Refresh", () =>
        {
            _releasesLoaded = false;
            _ = LoadReleasesAsync();
        });
    }

    private async Task LoadReleasesAsync()
    {
        if (_releasesLoading || _releasesPanel == null) return;
        _releasesLoading = true;
        _cts?.Cancel();
        _cts?.Dispose();
        _cts = new CancellationTokenSource();
        var token = _cts.Token;

        if (_releasesStatus != null) _releasesStatus.Text = "Loading releases…";
        try
        {
            using var response = await Http.GetAsync(ApplicationConstants.ReleasesApiUrl, token);
            if (!response.IsSuccessStatusCode)
            {
                if (_releasesStatus != null)
                    _releasesStatus.Text = response.StatusCode == System.Net.HttpStatusCode.NotFound
                        ? "No releases have been published yet."
                        : $"Could not load releases ({(int)response.StatusCode}).";
                return;
            }

            var json = await response.Content.ReadAsStringAsync(token);
            using var doc = JsonDocument.Parse(json);
            if (doc.RootElement.ValueKind != JsonValueKind.Array)
            {
                if (_releasesStatus != null) _releasesStatus.Text = "Unexpected response from GitHub.";
                return;
            }

            int count = 0;
            foreach (var release in doc.RootElement.EnumerateArray())
            {
                if (count >= 10) break;
                if (release.TryGetProperty("draft", out var draft) && draft.GetBoolean()) continue;

                string tag = GetString(release, "tag_name");
                string name = GetString(release, "name");
                string html = GetString(release, "html_url");
                string published = GetString(release, "published_at");
                bool prerelease = release.TryGetProperty("prerelease", out var pre) && pre.GetBoolean();

                var row = _releasesPanel.AddRow();
                row.Margin = new Thickness(0, 2, 0, 2);
                var label = string.IsNullOrWhiteSpace(name) || name == tag ? tag : $"{tag} — {name}";
                if (prerelease) label += "  (pre-release)";
                if (DateTime.TryParse(published, out var dt))
                    label += $"  ·  {dt.ToLocalTime():yyyy-MM-dd}";

                var tb = new TextBlock
                {
                    Text = string.IsNullOrWhiteSpace(label) ? "(unnamed release)" : label,
                    VerticalAlignment = VerticalAlignment.Center,
                    FontFamily = new FontFamily("Segoe UI Variable Text"),
                    FontSize = 12,
                    Foreground = PageHelpers.Brush("FluentTextSecondary", Colors.Gray),
                    Margin = new Thickness(2, 0, 12, 0),
                };
                row.Children.Add(tb);
                if (!string.IsNullOrEmpty(html))
                {
                    var url = html;
                    row.AddActionButton("Open", () => OpenUrl(url));
                }
                count++;
            }

            if (_releasesStatus != null)
                _releasesStatus.Text = count == 0 ? "No releases have been published yet." : $"Latest {count} release{(count == 1 ? "" : "s")} from GitHub.";
            _releasesLoaded = true;
        }
        catch (OperationCanceledException)
        {
            // superseded or disposed
        }
        catch (Exception ex)
        {
            if (_releasesStatus != null) _releasesStatus.Text = "Could not load releases: " + ex.Message;
        }
        finally
        {
            _releasesLoading = false;
        }
    }

    private static string GetString(JsonElement element, string property)
        => element.TryGetProperty(property, out var value) && value.ValueKind == JsonValueKind.String
            ? value.GetString() ?? string.Empty
            : string.Empty;

    private static void OpenUrl(string url)
    {
        try
        {
            Process.Start(new ProcessStartInfo(url) { UseShellExecute = true });
        }
        catch (Exception ex)
        {
            new UI.Visuality.NoticeBar($"Could not open link: {ex.Message}", 4000).Show();
        }
    }
}
