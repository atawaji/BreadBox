namespace Bread.Application.Logging;

using Microsoft.Extensions.Logging;

/// <summary>
/// A single captured log record.
/// </summary>
public sealed record LogEntry(
    DateTimeOffset Timestamp,
    LogLevel Level,
    string Category,
    string Message,
    Exception? Exception = null)
{
    /// <summary>Gets the category shortened to its last namespace segment.</summary>
    public string ShortCategory
    {
        get
        {
            var index = Category.LastIndexOf('.');
            return index >= 0 && index + 1 < Category.Length ? Category[(index + 1)..] : Category;
        }
    }

    public override string ToString()
    {
        var line = $"{Timestamp.ToLocalTime():HH:mm:ss.fff} [{Level}] {ShortCategory}: {Message}";
        return Exception is null ? line : $"{line} | {Exception.GetType().Name}: {Exception.Message}";
    }
}

/// <summary>
/// Lightweight in-memory <see cref="ILoggerFactory"/> used by the UI layers and tests to
/// display a bounded rolling log without depending on a logging implementation package.
/// </summary>
public sealed class LogHub : ILoggerFactory
{
    private readonly object _sync = new();
    private readonly Queue<LogEntry> _entries = new();
    private readonly int _capacity;

    public LogHub(int capacity = 500, LogLevel minimumLevel = LogLevel.Information)
    {
        if (capacity <= 0)
        {
            throw new ArgumentOutOfRangeException(nameof(capacity), "Capacity must be positive.");
        }

        _capacity = capacity;
        MinimumLevel = minimumLevel;
    }

    /// <summary>Raised after an entry was appended, possibly from a background thread.</summary>
    public event EventHandler<LogEntry>? LogAdded;

    /// <summary>Gets the minimum level that is recorded.</summary>
    public LogLevel MinimumLevel { get; }

    /// <summary>Gets the current number of retained entries.</summary>
    public int Count
    {
        get
        {
            lock (_sync)
            {
                return _entries.Count;
            }
        }
    }

    public ILogger CreateLogger(string categoryName) => new HubLogger(this, categoryName);

    public void AddProvider(ILoggerProvider provider)
    {
        // The hub is its own provider; external providers are intentionally not supported.
        ArgumentNullException.ThrowIfNull(provider);
    }

    /// <summary>Returns the retained entries in chronological order.</summary>
    public IReadOnlyList<LogEntry> Snapshot()
    {
        lock (_sync)
        {
            return _entries.ToArray();
        }
    }

    /// <summary>Removes all retained entries.</summary>
    public void Clear()
    {
        lock (_sync)
        {
            _entries.Clear();
        }
    }

    public void Dispose()
    {
    }

    internal void Write(LogEntry entry)
    {
        lock (_sync)
        {
            _entries.Enqueue(entry);
            while (_entries.Count > _capacity)
            {
                _entries.Dequeue();
            }
        }

        LogAdded?.Invoke(this, entry);
    }

    private sealed class HubLogger : ILogger
    {
        private readonly LogHub _hub;
        private readonly string _category;

        public HubLogger(LogHub hub, string category)
        {
            _hub = hub;
            _category = category;
        }

        public IDisposable? BeginScope<TState>(TState state)
            where TState : notnull => null;

        public bool IsEnabled(LogLevel logLevel) =>
            logLevel != LogLevel.None && logLevel >= _hub.MinimumLevel;

        public void Log<TState>(
            LogLevel logLevel,
            EventId eventId,
            TState state,
            Exception? exception,
            Func<TState, Exception?, string> formatter)
        {
            ArgumentNullException.ThrowIfNull(formatter);
            if (!IsEnabled(logLevel))
            {
                return;
            }

            _hub.Write(new LogEntry(
                DateTimeOffset.UtcNow,
                logLevel,
                _category,
                formatter(state, exception),
                exception));
        }
    }
}
