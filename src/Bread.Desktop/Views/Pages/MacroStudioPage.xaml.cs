namespace Bread.Desktop.Views.Pages;

using System;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;
using Bread.Desktop.ViewModels;
using Microsoft.Win32;

/// <summary>
/// Macro studio page. Owns a lightweight polling timer that asks the view model to refresh
/// recording counters and active runs from the host; validation, recording, scheduling and
/// persistence live in <see cref="MacroStudioViewModel"/>,
/// <see cref="Bread.Application.BreadHost"/> and Core.
/// </summary>
public partial class MacroStudioPage : UserControl
{
    private readonly DispatcherTimer _refreshTimer;
    private MacroStudioViewModel? _viewModel;

    public MacroStudioPage()
    {
        InitializeComponent();
        _refreshTimer = new DispatcherTimer(DispatcherPriority.Background)
        {
            Interval = TimeSpan.FromMilliseconds(150),
        };
        _refreshTimer.Tick += OnRefreshTimerTick;
        Loaded += OnLoaded;
        Unloaded += OnUnloaded;
    }

    private void OnLoaded(object sender, RoutedEventArgs e)
    {
        if (DataContext is MainViewModel main)
        {
            DataContext = main.Macros;
        }

        _viewModel = DataContext as MacroStudioViewModel;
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
        _viewModel?.RefreshNow();
    }

    private void OnBrowseExportClick(object sender, RoutedEventArgs e)
    {
        if (_viewModel is null)
        {
            return;
        }

        var dialog = new SaveFileDialog
        {
            Title = "Export macro library",
            Filter = "JSON macro library (*.json)|*.json|All files (*.*)|*.*",
            DefaultExt = ".json",
            AddExtension = true,
            OverwritePrompt = true,
            FileName = Path.GetFileName(_viewModel.ExportPath),
            InitialDirectory = Path.GetDirectoryName(_viewModel.ExportPath) ?? string.Empty,
        };
        if (dialog.ShowDialog() == true)
        {
            _viewModel.ExportPath = dialog.FileName;
        }
    }

    private void OnBrowseImportClick(object sender, RoutedEventArgs e)
    {
        if (_viewModel is null)
        {
            return;
        }

        var dialog = new OpenFileDialog
        {
            Title = "Import macro library",
            Filter = "JSON macro library (*.json)|*.json|All files (*.*)|*.*",
            DefaultExt = ".json",
            CheckFileExists = true,
            FileName = Path.GetFileName(_viewModel.ImportPath),
            InitialDirectory = Path.GetDirectoryName(_viewModel.ImportPath) ?? string.Empty,
        };
        if (dialog.ShowDialog() == true)
        {
            _viewModel.ImportPath = dialog.FileName;
        }
    }
}
