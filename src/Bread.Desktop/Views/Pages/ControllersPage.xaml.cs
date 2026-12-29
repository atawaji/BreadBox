using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;
using Bread.Desktop.ViewModels;

namespace Bread.Desktop.Views.Pages;

/// <summary>
/// Controller slots page: assigns keyboards, mice and presets to virtual controllers.
/// The page owns only the visual refresh timer for the slot cards' live stick previews.
/// </summary>
public partial class ControllersPage : UserControl
{
    private readonly DispatcherTimer _liveTimer;

    public ControllersPage()
    {
        InitializeComponent();
        _liveTimer = new DispatcherTimer(DispatcherPriority.Background)
        {
            Interval = TimeSpan.FromMilliseconds(50),
        };
        _liveTimer.Tick += OnLiveTimerTick;
        Loaded += OnLoaded;
        Unloaded += OnUnloaded;
    }

    private void OnLoaded(object sender, RoutedEventArgs e)
    {
        RefreshLive();
        _liveTimer.Start();
    }

    private void OnUnloaded(object sender, RoutedEventArgs e) => _liveTimer.Stop();

    private void OnLiveTimerTick(object? sender, EventArgs e) => RefreshLive();

    private void RefreshLive()
    {
        if (DataContext is not MainViewModel main)
        {
            return;
        }

        foreach (var slot in main.Slots)
        {
            slot.RefreshLive();
        }
    }
}
