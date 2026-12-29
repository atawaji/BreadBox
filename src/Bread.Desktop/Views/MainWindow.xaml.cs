namespace Bread.Desktop.Views;

using System.Collections.Specialized;
using System.ComponentModel;
using System.Windows;
using System.Windows.Threading;
using Bread.Desktop.ViewModels;
using Wpf.Ui.Controls;

/// <summary>
/// Main window code-behind. It handles view concerns (the collapsible activity log, tray
/// show/hide behavior and close/minimize interception) and leaves all state and commands to
/// <see cref="MainViewModel"/>.
/// </summary>
public partial class MainWindow : FluentWindow
{
    private MainViewModel? _viewModel;
    private FrameworkElement? _currentPage;
    private bool _logScrollPending;
    private bool _initialNavigationDone;
    private bool _exitRequested;

    public MainWindow()
    {
        InitializeComponent();
        RootNavigation.Navigated += OnNavigated;
        DataContextChanged += OnDataContextChanged;
        Loaded += OnLoaded;
        Closed += OnClosed;
        StateChanged += OnWindowStateChanged;
    }

    /// <summary>
    /// Allows the window to close for an intentional application exit (tray Exit, OS shutdown
    /// or application shutdown) instead of hiding to the tray.
    /// </summary>
    public void PrepareForExit() => _exitRequested = true;

    /// <summary>Shows and activates the window from the tray or a second-instance activation.</summary>
    public void ShowFromTray()
    {
        if (_exitRequested)
        {
            return;
        }

        ShowInTaskbar = true;
        Show();
        if (WindowState == WindowState.Minimized)
        {
            WindowState = WindowState.Normal;
        }

        Activate();
        Topmost = true;
        Topmost = false;
        Focus();
    }

    /// <summary>Hides the window to the system tray while capture, hotkeys and tray stay active.</summary>
    public void HideToTray()
    {
        if (_exitRequested)
        {
            return;
        }

        ShowInTaskbar = false;
        Hide();
        if (WindowState == WindowState.Minimized)
        {
            WindowState = WindowState.Normal;
        }
    }

    /// <summary>Toggles the main window between visible and hidden-to-tray.</summary>
    public void ToggleVisibilityFromTray()
    {
        if (IsVisible && WindowState != WindowState.Minimized)
        {
            HideToTray();
        }
        else
        {
            ShowFromTray();
        }
    }

    protected override void OnClosing(CancelEventArgs e)
    {
        if (!_exitRequested && _viewModel?.CurrentSettings.General.CloseToTray == true)
        {
            e.Cancel = true;
            HideToTray();
            return;
        }

        base.OnClosing(e);
    }

    private void OnWindowStateChanged(object? sender, EventArgs e)
    {
        if (_exitRequested
            || WindowState != WindowState.Minimized
            || _viewModel?.CurrentSettings.General.MinimizeToTray != true)
        {
            return;
        }

        // Wait for the minimize transition to settle before hiding the taskbar button.
        Dispatcher.BeginInvoke(
            DispatcherPriority.Background,
            new Action(() =>
            {
                if (!_exitRequested
                    && WindowState == WindowState.Minimized
                    && _viewModel?.CurrentSettings.General.MinimizeToTray == true)
                {
                    HideToTray();
                }
            }));
    }

    private void OnLoaded(object sender, RoutedEventArgs e)
    {
        if (_initialNavigationDone)
        {
            return;
        }

        _initialNavigationDone = true;
        // Fresh profiles start in Simple and land on Home; Expert profiles land on Controllers.
        var landing = _viewModel?.IsSimpleMode == true
            ? ShellNavigation.Home
            : ShellNavigation.Controllers;
        NavigateByKey(landing);
    }

    private void OnNavigationRequested(object? sender, string pageKey) =>
        Dispatcher.BeginInvoke(new Action(() => NavigateByKey(pageKey)));

    private void NavigateByKey(string pageKey)
    {
        if (!ShellNavigation.TryResolve(pageKey, out var pageType))
        {
            return;
        }

        if (_currentPage?.GetType() == pageType)
        {
            return;
        }

        RootNavigation.Navigate(pageType, DataContext);
    }

    /// <summary>
    /// Pages hosted by the NavigationView's frame do not inherit the window's data context,
    /// so each navigated page is given the shell's <see cref="FrameworkElement.DataContext"/>.
    /// </summary>
    private void OnNavigated(NavigationView sender, NavigatedEventArgs args)
    {
        _currentPage = args.Page as FrameworkElement;
        if (_currentPage is not null)
        {
            _currentPage.DataContext = DataContext;
        }
    }

    private void OnDataContextChanged(object sender, DependencyPropertyChangedEventArgs e)
    {
        DetachLogSubscriptions();
        _viewModel = DataContext as MainViewModel;
        if (_viewModel is not null)
        {
            _viewModel.LogEntries.CollectionChanged += OnLogEntriesChanged;
            _viewModel.NavigationRequested += OnNavigationRequested;
        }

        if (_currentPage is not null)
        {
            _currentPage.DataContext = DataContext;
        }
    }

    private void OnLogEntriesChanged(object? sender, NotifyCollectionChangedEventArgs e) => ScheduleLogScroll();

    private void OnToggleLogClick(object sender, RoutedEventArgs e)
    {
        var show = LogPanel.Visibility != Visibility.Visible;
        LogPanel.Visibility = show ? Visibility.Visible : Visibility.Collapsed;
        LogToggleButton.Content = show ? "Hide log" : "Activity log";
        if (show)
        {
            ScheduleLogScroll();
        }
    }

    /// <summary>
    /// Scrolls the activity log after the current dispatcher operation finishes. Calling
    /// <c>ScrollIntoView</c> on the log list directly from a CollectionChanged handler forces a
    /// nested layout pass while the ItemsControl is still applying the same change, which makes
    /// WPF throw "An ItemsControl is inconsistent with its items source".
    /// </summary>
    private void ScheduleLogScroll()
    {
        if (_logScrollPending || LogPanel.Visibility != Visibility.Visible)
        {
            return;
        }

        _logScrollPending = true;
        Dispatcher.BeginInvoke(
            DispatcherPriority.Background,
            new Action(() =>
            {
                _logScrollPending = false;
                if (_viewModel is null
                    || !IsLoaded
                    || LogPanel.Visibility != Visibility.Visible
                    || _viewModel.LogEntries.Count == 0
                    || LogList.Items.Count == 0)
                {
                    return;
                }

                LogList.ScrollIntoView(_viewModel.LogEntries[^1]);
            }));
    }

    private void OnClosed(object? sender, EventArgs e) => DetachLogSubscriptions();

    private void DetachLogSubscriptions()
    {
        if (_viewModel is not null)
        {
            _viewModel.LogEntries.CollectionChanged -= OnLogEntriesChanged;
            _viewModel.NavigationRequested -= OnNavigationRequested;
            _viewModel = null;
        }

        _logScrollPending = false;
    }
}
