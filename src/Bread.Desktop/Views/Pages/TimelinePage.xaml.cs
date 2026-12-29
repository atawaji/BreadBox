namespace Bread.Desktop.Views.Pages;

using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;
using Bread.Desktop.ViewModels;
using Microsoft.Win32;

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
            DataContext = main.Timeline;
        }

        _viewModel = DataContext as TimelineViewModel;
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
            Title = "Export motion timeline",
            Filter = "JSON timeline (*.json)|*.json|All files (*.*)|*.*",
            DefaultExt = ".json",
            AddExtension = true,
            OverwritePrompt = true,
            FileName = System.IO.Path.GetFileName(_viewModel.ExportPath),
            InitialDirectory = System.IO.Path.GetDirectoryName(_viewModel.ExportPath) ?? string.Empty,
        };
        if (dialog.ShowDialog() == true)
        {
            _viewModel.ExportPath = dialog.FileName;
        }
    }
}
