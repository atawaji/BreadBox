namespace Bread.Desktop.Views.Pages;

using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;
using Bread.Desktop.ViewModels;

/// <summary>
/// Analog Lab page. Hosts the calibration laboratory, response curve editor, mouse-to-stick
/// tuning, arbitration controls and live stick monitors. The page only owns the visual refresh
/// timer; all analog calculation lives in <see cref="AnalogLabViewModel"/> and the Core runtime.
/// </summary>
public partial class AnalogLabPage : UserControl
{
    private readonly DispatcherTimer _liveTimer;
    private AnalogLabViewModel? _viewModel;

    public AnalogLabPage()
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
        if (DataContext is MainViewModel main)
        {
            DataContext = main.AnalogLab;
        }

        _viewModel = DataContext as AnalogLabViewModel;
        _viewModel?.RefreshLive();
        _liveTimer.Start();
    }

    private void OnUnloaded(object sender, RoutedEventArgs e)
    {
        _liveTimer.Stop();
        _viewModel = null;
    }

    private void OnLiveTimerTick(object? sender, EventArgs e)
    {
        _viewModel?.RefreshLive();
    }
}
