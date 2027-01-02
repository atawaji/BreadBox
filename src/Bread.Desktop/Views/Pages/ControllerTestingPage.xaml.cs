namespace Bread.Desktop.Views.Pages;

using System;
using System.IO;
using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Threading;
using Bread.Desktop.Services;
using Bread.Desktop.ViewModels;

/// <summary>
/// Controller Testing Studio page. Owns only the 50 ms refresh timer and the report save
/// dialogs; frame sampling, recording, simulated replay and report export live in
/// <see cref="ControllerTestingViewModel"/> and the Core testing runtime.
/// </summary>
public partial class ControllerTestingPage : UserControl
{
    private const double ReplayStepMs = 50;

    private readonly DispatcherTimer _refreshTimer;
    private ControllerTestingViewModel? _viewModel;

    public ControllerTestingPage()
    {
        InitializeComponent();
        _refreshTimer = new DispatcherTimer
        {
            Interval = TimeSpan.FromMilliseconds(ReplayStepMs),
        };
        _refreshTimer.Tick += OnRefreshTimerTick;
        Loaded += OnLoaded;
        Unloaded += OnUnloaded;
    }

    private void OnLoaded(object? sender, RoutedEventArgs e)
    {
        if (DataContext is MainViewModel main)
        {
            DataContext = main.ControllerTesting;
        }

        _viewModel = DataContext as ControllerTestingViewModel;
        _viewModel?.RefreshNow();
        _refreshTimer.Start();
    }

    private void OnUnloaded(object? sender, RoutedEventArgs e)
    {
        _refreshTimer.Stop();
        _viewModel = null;
    }

    private void OnRefreshTimerTick(object? sender, EventArgs e)
    {
        if (_viewModel is null)
        {
            return;
        }

        _viewModel.RefreshNow();
        if (_viewModel.IsSimulated)
        {
            _viewModel.AdvanceReplay(ReplayStepMs);
        }
    }

    private async void OnBrowseJsonClick(object? sender, RoutedEventArgs e) => await BrowseExportAsync(isMarkdown: false);

    private async void OnBrowseMarkdownClick(object? sender, RoutedEventArgs e) => await BrowseExportAsync(isMarkdown: true);

    private async System.Threading.Tasks.Task BrowseExportAsync(bool isMarkdown)
    {
        if (_viewModel is null)
        {
            return;
        }

        var current = isMarkdown ? _viewModel.MarkdownExportPath : _viewModel.JsonExportPath;
        var path = await FileDialogService.SaveFileAsync(
            TopLevel.GetTopLevel(this),
            isMarkdown
                ? "Export controller test report (Markdown)"
                : "Export controller test report (JSON)",
            isMarkdown ? "Markdown report" : "JSON report",
            isMarkdown ? ".md" : ".json",
            current);
        if (path is not null)
        {
            if (isMarkdown)
            {
                _viewModel.MarkdownExportPath = path;
            }
            else
            {
                _viewModel.JsonExportPath = path;
            }
        }
    }
}
