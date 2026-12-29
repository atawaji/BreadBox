namespace Bread.Desktop.Views.Pages;

using System;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;
using Bread.Desktop.ViewModels;
using Microsoft.Win32;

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
        _refreshTimer = new DispatcherTimer(DispatcherPriority.Background)
        {
            Interval = TimeSpan.FromMilliseconds(ReplayStepMs),
        };
        _refreshTimer.Tick += OnRefreshTimerTick;
        Loaded += OnLoaded;
        Unloaded += OnUnloaded;
    }

    private void OnLoaded(object sender, RoutedEventArgs e)
    {
        if (DataContext is MainViewModel main)
        {
            DataContext = main.ControllerTesting;
        }

        _viewModel = DataContext as ControllerTestingViewModel;
        _viewModel?.RefreshNow();
        _refreshTimer.Start();
    }

    private void OnUnloaded(object sender, RoutedEventArgs e)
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

    private void OnBrowseJsonClick(object sender, RoutedEventArgs e) => BrowseExport(isMarkdown: false);

    private void OnBrowseMarkdownClick(object sender, RoutedEventArgs e) => BrowseExport(isMarkdown: true);

    private void BrowseExport(bool isMarkdown)
    {
        if (_viewModel is null)
        {
            return;
        }

        var current = isMarkdown ? _viewModel.MarkdownExportPath : _viewModel.JsonExportPath;
        var dialog = new SaveFileDialog
        {
            Title = isMarkdown
                ? "Export controller test report (Markdown)"
                : "Export controller test report (JSON)",
            Filter = isMarkdown
                ? "Markdown report (*.md)|*.md|All files (*.*)|*.*"
                : "JSON report (*.json)|*.json|All files (*.*)|*.*",
            DefaultExt = isMarkdown ? ".md" : ".json",
            AddExtension = true,
            OverwritePrompt = true,
            FileName = Path.GetFileName(current),
            InitialDirectory = Path.GetDirectoryName(current) ?? string.Empty,
        };
        if (dialog.ShowDialog() == true)
        {
            if (isMarkdown)
            {
                _viewModel.MarkdownExportPath = dialog.FileName;
            }
            else
            {
                _viewModel.JsonExportPath = dialog.FileName;
            }
        }
    }
}
