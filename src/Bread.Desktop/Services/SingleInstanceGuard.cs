namespace Bread.Desktop.Services;

/// <summary>
/// Enforces a single interactive Bread instance per user session. The first instance owns a
/// named mutex and listens on a named event; later launches signal that event so the running
/// window is restored, then exit.
/// </summary>
public sealed class SingleInstanceGuard : IDisposable
{
    public const string MutexName = @"Local\Bread.SingleInstance.Mutex";
    public const string ActivationEventName = @"Local\Bread.SingleInstance.Activate";

    private readonly Mutex _mutex;
    private readonly EventWaitHandle? _activationEvent;
    private readonly RegisteredWaitHandle? _wait;
    private bool _disposed;

    private SingleInstanceGuard(Mutex mutex, EventWaitHandle? activationEvent, RegisteredWaitHandle? wait)
    {
        _mutex = mutex;
        _activationEvent = activationEvent;
        _wait = wait;
    }

    public bool IsPrimary => _activationEvent is not null;

    /// <summary>Attempts to become the primary instance; returns null when another owns it.</summary>
    public static SingleInstanceGuard? TryAcquire(Action onActivate)
    {
        ArgumentNullException.ThrowIfNull(onActivate);
        Mutex mutex;
        bool createdNew;
        try
        {
            mutex = new Mutex(initiallyOwned: true, MutexName, out createdNew);
        }
        catch (UnauthorizedAccessException)
        {
            return null;
        }

        if (!createdNew)
        {
            mutex.Dispose();
            return null;
        }

        EventWaitHandle activationEvent;
        try
        {
            activationEvent = new EventWaitHandle(false, EventResetMode.AutoReset, ActivationEventName);
        }
        catch
        {
            mutex.ReleaseMutex();
            mutex.Dispose();
            throw;
        }

        var wait = ThreadPool.RegisterWaitForSingleObject(
            activationEvent,
            (_, _) => onActivate(),
            state: null,
            Timeout.Infinite,
            executeOnlyOnce: false);
        return new SingleInstanceGuard(mutex, activationEvent, wait);
    }

    /// <summary>Signals an already-running primary instance to show its window.</summary>
    public static bool SignalPrimaryInstance(TimeSpan timeout)
    {
        var deadline = DateTime.UtcNow + timeout;
        while (DateTime.UtcNow < deadline)
        {
            try
            {
                using var activationEvent = EventWaitHandle.OpenExisting(ActivationEventName);
                return activationEvent.Set();
            }
            catch (WaitHandleCannotBeOpenedException)
            {
                Thread.Sleep(50);
            }
        }

        return false;
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        _wait?.Unregister(null);
        _activationEvent?.Dispose();
        try
        {
            _mutex.ReleaseMutex();
        }
        catch (ApplicationException)
        {
        }

        _mutex.Dispose();
    }
}
