using Microsoft.Extensions.Logging;

namespace ScheduleLib.Cli;

/// <summary>Turns what a handler logs as a warning or worse into the messages a command reports.</summary>
internal sealed class WarningLogger<T>(Action<string> report) : ILogger<T>
{
    public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;

    public bool IsEnabled(LogLevel logLevel) => logLevel is >= LogLevel.Warning and not LogLevel.None;

    public void Log<TState>(
        LogLevel logLevel,
        EventId eventId,
        TState state,
        Exception? exception,
        Func<TState, Exception?, string> formatter)
    {
        if (IsEnabled(logLevel))
        {
            report(formatter(state, exception));
        }
    }
}
