using System.Collections.Concurrent;
using Microsoft.Extensions.Logging;

namespace BuergerbusAPI.Tests;

/// <summary>Everything the application logs, with the text of the exceptions.</summary>
internal sealed class FullLog : ILoggerProvider, ILogger
{
    public ConcurrentQueue<string> Messages { get; } = [];

    public ILogger CreateLogger(string categoryName) => this;
    public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;
    public bool IsEnabled(LogLevel logLevel) => true;
    public void Dispose() { }

    public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter)
        => Messages.Enqueue($"{formatter(state, exception)} {exception}");
}
