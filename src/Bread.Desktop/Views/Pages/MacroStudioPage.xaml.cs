namespace Bread.Desktop.Views.Pages;

using System;
using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Threading;
using Bread.Desktop.Services;
using Bread.Desktop.ViewModels;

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
        _refreshTimer = new DispatcherTimer
        {
            Interval = TimeSpan.FromMilliseconds(150),
        };
        _refreshTimer.Tick += OnRefreshTimerTick;
        Loaded += OnLoaded;
        Unloaded += OnUnloaded;
    }

    private void OnLoaded(object? sender, RoutedEventArgs e)
    {
        if (DataContext is MainViewModel main)
        {
            DataContext = main.Macros;
        }

        _viewModel = DataContext as MacroStudioViewModel;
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
        _viewModel?.RefreshNow();
    }

    private async void OnBrowseExportClick(object? sender, RoutedEventArgs e)
    {
        if (_viewModel is null)
        {
            return;
        }

        var path = await FileDialogService.SaveFileAsync(
            TopLevel.GetTopLevel(this),
            "Export macro library",
            "JSON macro library",
            ".json",
            _viewModel.ExportPath);
        if (path is not null)
        {
            _viewModel.ExportPath = path;
        }
    }

    private async void OnBrowseImportClick(object? sender, RoutedEventArgs e)
    {
        if (_viewModel is null)
        {
            return;
        }

        var path = await FileDialogService.OpenFileAsync(
            TopLevel.GetTopLevel(this),
            "Import macro library",
            "JSON macro library",
            ".json");
        if (path is not null)
        {
            _viewModel.ImportPath = path;
        }
    }
}
