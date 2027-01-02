using System.Collections.Immutable;
using Microsoft.Extensions.Options;

namespace ScheduleService.Updates;

/// <summary>How the last checks of the website went.</summary>
public sealed class RefreshStatus
{
    public DateTimeOffset? LastCheckedAt { get; private set; }
    public DateTimeOffset? LastSucceededAt { get; private set; }

    /// <summary>What the last successful check couldn't get or read.</summary>
    public ImmutableArray<string> Problems { get; private set; } = [];

    public void RecordSuccess(DateTimeOffset at, ImmutableArray<string> problems)
    {
        Problems = problems;
        LastCheckedAt = at;
        LastSucceededAt = at;
    }

    public void RecordFailure(DateTimeOffset at)
    {
        LastCheckedAt = at;
    }
}

/// <summary>Checks the website for as long as the service runs.</summary>
public sealed partial class RefreshService(
    TimetableRefresher refresher,
    RefreshStatus status,
    TimeProvider time,
    IOptions<ServiceOptions> options,
    ILogger<RefreshService> logger) : BackgroundService
{
    public override async Task StartAsync(CancellationToken cancellationToken)
    {
        await refresher.LoadStoredAsync(cancellationToken);
        await base.StartAsync(cancellationToken);
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        while (!stoppingToken.IsCancellationRequested)
        {
            var succeeded = await TryRefreshAsync(stoppingToken);
            await Task.Delay(
                DelayAfter(succeeded),
                time,
                stoppingToken);
        }
    }

    private async Task<bool> TryRefreshAsync(CancellationToken cancellationToken)
    {
        ImmutableArray<string> problems;
        try
        {
            problems = await refresher.RefreshAsync(cancellationToken);
        }
        // Whatever is wrong with the website or its files, the last good timetable stays useful.
        catch (Exception e) when (!cancellationToken.IsCancellationRequested)
        {
            status.RecordFailure(time.GetUtcNow());
            LogFailure(e);
            return false;
        }
        status.RecordSuccess(time.GetUtcNow(), problems);
        return true;
    }

    private TimeSpan DelayAfter(bool succeeded)
    {
        var settings = options.Value;
        if (succeeded || settings.RetryInterval > settings.RefreshInterval)
        {
            return settings.RefreshInterval;
        }
        return settings.RetryInterval;
    }

    [LoggerMessage(LogLevel.Error, "The website's schedule can't be imported. The last good one stays in use")]
    private partial void LogFailure(Exception e);
}
