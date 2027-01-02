namespace Bread.Desktop.Views.Pages;

using System;
using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Threading;
using Bread.Desktop.Services;
using Bread.Desktop.ViewModels;

/// <summary>
/// Motion timeline page. Owns a lightweight polling timer that asks the view model to refresh
/// its bounded snapshot; recording, filtering and export live in <see cref="TimelineViewModel"/>,
/// <see cref="Bread.Application.BreadHost"/> and Core.
/// </summary>
public partial class TimelinePage : UserControl
{
    private readonly DispatcherTimer _refreshTimer;
    private TimelineViewModel? _viewModel;

    public TimelinePage()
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
            DataContext = main.Timeline;
        }

        _viewModel = DataContext as TimelineViewModel;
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
            "Export motion timeline",
            "JSON timeline",
            ".json",
            _viewModel.ExportPath);
        if (path is not null)
        {
            _viewModel.ExportPath = path;
        }
    }
}
