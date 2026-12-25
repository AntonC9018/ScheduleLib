using Anton.Utilities.DependencyInjection.ScopePlans;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using ScheduleLib.Cli;
using ScheduleLib.OnlineRegistry;

/// <summary>A signed-in registry account with planned lesson changes, which ends with its command's scope.</summary>
internal abstract class FakeRegistrySession : IRegistryConnection, IRegistryLessonPlanner, IAsyncDisposable
{
    public abstract RegistryDestination Target { get; }

    public RegistrySyncDiagnostics Diagnostics { get; init; } = new();

    protected virtual Task<IReadOnlyList<RegistrySyncAction>> Plan(CancellationToken token) =>
        throw new InvalidOperationException("This session plans no lessons.");

    public virtual OnlineRegistryNavigator CreateNavigator(CancellationToken token) =>
        throw new InvalidOperationException("This session has no registry to navigate.");

    public virtual async Task PlanGroups(
        Func<IReadOnlyList<RegistrySyncAction>, Task<bool>> onGroupPlanned,
        CancellationToken token)
    {
        await onGroupPlanned(await Plan(token));
    }

    public virtual Task PlanIntakeLabCleanup(
        Func<IReadOnlyList<RegistrySyncAction>, Task<bool>> onGroupPlanned,
        CancellationToken token) =>
        throw new InvalidOperationException("This session plans no cleanup.");

    public virtual ValueTask DisposeAsync() => ValueTask.CompletedTask;
}

/// <summary>Runs the registry commands that change lessons and grades against a fake account.</summary>
internal sealed class RegistryFixture(FakeRegistrySession session, IRegistryAccountLock? accountLock = null)
    : CliFixture
{
    public IRegistryGradePlanner? Grades { get; init; }

    public Action<IServiceCollection>? Configure { get; init; }

    public ServiceProvider CreateServices() => CliTestHost.CreateServices(ConfigureServices);

    protected override void ConfigureServices(IServiceCollection services)
    {
        services.AddSingleton(session);
        services.RemoveScopeValue<IRegistryConnection>();
        services.AddInitialized<IRegistryConnection, FakeRegistryConnector>();
        services.AddSingleton<IRegistryLessonPlanner>(session);
        services.AddSingleton(session.Diagnostics);
        services.AddSingleton(accountLock ?? new FakeRegistryLock());
        if (Grades is { } grades)
        {
            services.AddSingleton(grades);
        }

        Configure?.Invoke(services);
    }

    public Task<int> Sync(
        SourceArguments source,
        SettingsArguments settings,
        ResultArguments result,
        ApplyArguments apply,
        CancellationToken cancellationToken = default)
    {
        return RunCommand(
            ["registry", "sync"],
            cancellationToken,
            source,
            settings,
            result,
            apply);
    }

    public Task<int> CleanupIntakeLabs(
        SourceArguments source,
        SettingsArguments settings,
        ResultArguments result,
        ApplyArguments apply,
        CancellationToken cancellationToken = default)
    {
        return RunCommand(
            ["registry", "cleanup-intake-labs"],
            cancellationToken,
            source,
            settings,
            result,
            apply);
    }

    public Task<int> ImportGrades(
        QuizArguments quiz,
        SourceArguments source,
        SettingsArguments settings,
        ResultArguments result,
        ApplyArguments apply,
        CancellationToken cancellationToken = default)
    {
        return RunCommand(
            ["registry", "import-grades"],
            cancellationToken,
            quiz,
            source,
            settings,
            result,
            apply);
    }

    private sealed class FakeRegistryConnector(FakeRegistrySession session, ScopeResources resources)
        : IInitializer<IRegistryConnection>
    {
        public ValueTask<IRegistryConnection> InitializeAsync(CancellationToken cancellationToken)
        {
            resources.AddAsyncDisposable(session);
            return ValueTask.FromResult<IRegistryConnection>(new Connection(session));
        }
    }

    // Scope values must not be disposable, so the session is handed out behind this.
    private sealed class Connection(FakeRegistrySession session) : IRegistryConnection
    {
        public RegistryDestination Target => session.Target;

        public OnlineRegistryNavigator CreateNavigator(CancellationToken token) => session.CreateNavigator(token);
    }
}

internal sealed class FakeRegistryLock : IRegistryAccountLock
{
    public RegistryDestination? Target { get; private set; }

    public Task<IAsyncDisposable> Acquire(RegistryDestination target, CancellationToken token)
    {
        Target = target;
        return Task.FromResult<IAsyncDisposable>(new Lease());
    }

    private sealed class Lease : IAsyncDisposable
    {
        public ValueTask DisposeAsync() => ValueTask.CompletedTask;
    }
}

/// <summary>Runs the history commands against a fake registry, capturing what they log.</summary>
internal sealed class RegistryHistoryFixture(
    IRegistryHistoryProvider? history = null,
    IRegistryHistoryTopicsProvider? topics = null) : CliFixture
{
    public DebugLogCapture Log { get; } = new();

    protected override void ConfigureServices(IServiceCollection services)
    {
        if (history is not null)
        {
            services.AddSingleton(history);
        }

        if (topics is not null)
        {
            services.AddSingleton(topics);
        }

        services.AddLogging(logging => logging.AddProvider(Log)
            .SetMinimumLevel(LogLevel.Debug));
    }

    public Task<int> History(
        SettingsArguments settings,
        RegistryHistoryArguments arguments,
        ResultArguments result,
        CancellationToken cancellationToken = default)
    {
        return RunCommand(
            ["registry", "history"],
            cancellationToken,
            settings,
            arguments,
            result);
    }

    public Task<int> HistoryTopics(
        SettingsArguments settings,
        RegistryHistoryTopicsArguments arguments,
        ResultArguments result,
        CancellationToken cancellationToken = default)
    {
        return RunCommand(
            ["registry", "history-topics"],
            cancellationToken,
            settings,
            arguments,
            result);
    }
}
