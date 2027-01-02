using System.Collections.Concurrent;

using Microsoft.Extensions.Logging;

namespace ConduitLLM.Tests.Admin.Endpoints;

internal sealed class IpFilterTestLogs : ILoggerProvider, ILogger
{
    public ConcurrentQueue<(LogLevel Level, Exception? Exception, string Message)> Entries { get; } = new();
    public string Text => string.Join("\n", Entries.Select(entry => entry.Message));

    public ILogger CreateLogger(string categoryName) => this;
    public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;
    public bool IsEnabled(LogLevel logLevel) => true;
    public void Dispose()
    {
    }

    public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception,
        Func<TState, Exception?, string> formatter)
    {
        var message = formatter(state, exception);
        if (state is IEnumerable<KeyValuePair<string, object?>> fields)
        {
            message += "\n" + string.Join("\n", fields.Select(pair => $"{pair.Key}={pair.Value}"));
        }
        Entries.Enqueue((logLevel, exception, $"{message}\n{exception}"));
    }
}
