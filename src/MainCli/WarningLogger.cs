using Microsoft.Extensions.Logging;

namespace ScheduleLib.Cli;

/// <summary>
/// Also turns what a handler logs as a warning or worse into the messages a command reports.
/// </summary>
internal sealed class WarningLogger<T>(ILogger<T> log, Action<string> report) : ILogger<T>
{
    public IDisposable? BeginScope<TState>(TState state) where TState : notnull => log.BeginScope(state);

    public bool IsEnabled(LogLevel logLevel) => IsReported(logLevel) || log.IsEnabled(logLevel);

    public void Log<TState>(
        LogLevel logLevel,
        EventId eventId,
        TState state,
        Exception? exception,
        Func<TState, Exception?, string> formatter)
    {
        if (IsReported(logLevel))
        {
            report(formatter(state, exception));
        }

        log.Log(
            logLevel,
            eventId,
            state,
            exception,
            formatter);
    }

    private static bool IsReported(LogLevel logLevel) => logLevel is >= LogLevel.Warning and not LogLevel.None;
}
