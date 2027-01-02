namespace Bread.Desktop.Services;

using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Input;
using Avalonia.Threading;
using Avalonia.VisualTree;

/// <summary>
/// Small UI-thread and clipboard bridge shared by view models. Keeps headless unit tests
/// (where no Avalonia application exists) running inline instead of requiring a dispatcher.
/// </summary>
public static class UiThread
{
    /// <summary>
    /// True only for a running desktop application. Avalonia's headless test session also
    /// creates an <see cref="Application"/> without a desktop lifetime; unit tests must keep
    /// executing inline there just like they did without a WPF application.
    /// </summary>
    public static bool HasApplication =>
        Application.Current?.ApplicationLifetime is IClassicDesktopStyleApplicationLifetime;

    public static void BeginInvoke(Action action)
    {
        ArgumentNullException.ThrowIfNull(action);
        if (!HasApplication)
        {
            action();
            return;
        }

        var dispatcher = Dispatcher.UIThread;
        if (dispatcher.CheckAccess())
        {
            action();
        }
        else
        {
            dispatcher.Post(action, DispatcherPriority.Background);
        }
    }

    public static void InvokeOrPost(Action action)
    {
        ArgumentNullException.ThrowIfNull(action);
        if (!HasApplication)
        {
            action();
            return;
        }

        var dispatcher = Dispatcher.UIThread;
        if (dispatcher.CheckAccess())
        {
            action();
        }
        else
        {
            dispatcher.Post(action, DispatcherPriority.Background);
        }
    }

    public static Window? MainWindow =>
        (Application.Current?.ApplicationLifetime as IClassicDesktopStyleApplicationLifetime)?.MainWindow;
}

/// <summary>Clipboard writer that works without tying view models to a specific window.</summary>
public static class UiClipboard
{
    public static void SetText(string text)
    {
        var clipboard = UiThread.MainWindow?.Clipboard ?? TopLevel.GetTopLevel(UiThread.MainWindow)?.Clipboard;
        if (clipboard is null)
        {
            return;
        }

        var data = new DataTransfer();
        data.Add(DataTransferItem.CreateText(text));
        _ = clipboard.SetDataAsync(data);
    }
}

/// <summary>Dispatcher timer wrapper with a simple start/stop surface for view models.</summary>
public sealed class UiTimer : IDisposable
{
    private readonly DispatcherTimer _timer = new();

    public UiTimer(TimeSpan interval)
    {
        _timer.Interval = interval;
        _timer.Tick += (_, e) => Tick?.Invoke(this, e);
    }

    public event EventHandler? Tick;

    public TimeSpan Interval
    {
        get => _timer.Interval;
        set => _timer.Interval = value;
    }

    public bool IsEnabled => _timer.IsEnabled;

    public void Start() => _timer.Start();

    public void Stop() => _timer.Stop();

    public void Dispose() => _timer.Stop();
}
