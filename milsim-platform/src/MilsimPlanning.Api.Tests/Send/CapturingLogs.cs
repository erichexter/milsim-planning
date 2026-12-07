using System.Collections.Concurrent;
using Microsoft.Extensions.Logging;

namespace MilsimPlanning.Api.Tests.Send;

/// <summary>
/// A log provider that keeps every line, with its exception text, for a test to search (#1049). It sees
/// the same lines the real log would, so "no secret in the log" is checked against what is written.
/// </summary>
public sealed class CapturingLogs : ILoggerProvider
{
    public ConcurrentQueue<string> Lines { get; } = new();

    public ILogger CreateLogger(string categoryName) => new Capture(this, categoryName);
    public void Dispose() { }

    private sealed class Capture(CapturingLogs owner, string category) : ILogger
    {
        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;
        public bool IsEnabled(LogLevel logLevel) => true;

        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter)
        {
            string line = $"[{logLevel}] {category}: {formatter(state, exception)}";
            // The structured values too: a secret passed as a log argument is in the state, not only in the text.
            if (state is IEnumerable<KeyValuePair<string, object?>> values)
                line += " | " + string.Join(", ", values.Select(v => $"{v.Key}={v.Value}"));
            if (exception is not null) line += " | " + exception;
            owner.Lines.Enqueue(line);
        }
    }
}
