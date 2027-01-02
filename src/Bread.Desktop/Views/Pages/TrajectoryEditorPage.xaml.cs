namespace Bread.Desktop.Views.Pages;

using System;
using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Threading;
using Bread.Desktop.ViewModels;

/// <summary>
/// Trajectory editor page. Owns the local preview animation timer; validation, sampling,
/// persistence and playback live in <see cref="TrajectoryEditorViewModel"/>, Core and
/// <see cref="Bread.Application.BreadHost"/>.
/// </summary>
public partial class TrajectoryEditorPage : UserControl
{
    private readonly DispatcherTimer _previewTimer;
    private TrajectoryEditorViewModel? _viewModel;

    public TrajectoryEditorPage()
    {
        InitializeComponent();
        _previewTimer = new DispatcherTimer
        {
            Interval = TimeSpan.FromMilliseconds(33),
        };
        _previewTimer.Tick += OnPreviewTimerTick;
        Loaded += OnLoaded;
        Unloaded += OnUnloaded;
    }

    private void OnLoaded(object? sender, RoutedEventArgs e)
    {
        if (DataContext is MainViewModel main)
        {
            DataContext = main.Trajectories;
        }

        _viewModel = DataContext as TrajectoryEditorViewModel;
        _previewTimer.Start();
    }

    private void OnUnloaded(object? sender, RoutedEventArgs e)
    {
        _previewTimer.Stop();
        _viewModel = null;
    }

    private void OnPreviewTimerTick(object? sender, EventArgs e)
    {
        _viewModel?.AdvancePreview(TimeSpan.FromMilliseconds(33));
    }
}
