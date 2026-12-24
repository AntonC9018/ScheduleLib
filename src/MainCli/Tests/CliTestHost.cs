using Anton.Utilities.DependencyInjection.ScopePlans;
using CommandDotNet;
using CommandDotNet.Execution;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using ScheduleLib;
using ScheduleLib.Application.Core;
using ScheduleLib.Cli;
using ScheduleLib.Dates;

internal static class CliTestHost
{
    public static string FixturesDirectory { get; } = Path.Combine(AppContext.BaseDirectory, "fixtures");

    /// <summary>
    /// <paramref name="services"/> replaces root registrations after the CLI's own;
    /// <paramref name="cancellationToken"/> stands in for the console's cancellation once the
    /// command is invoked. CommandDotNet skips a command whose token is already cancelled at that
    /// point; <see cref="CliFixture"/> covers such a token.
    /// </summary>
    public static Task<int> Run(
        string[] args,
        Action<IServiceCollection>? services = null,
        CancellationToken cancellationToken = default,
        Action<AppRunner<Commands>>? runner = null)
    {
        Task<int> UseCancellation(CommandContext context, ExecutionDelegate next)
        {
            context.CancellationToken = cancellationToken;
            return next(context);
        }

        void ConfigureRunner(AppRunner<Commands> appRunner)
        {
            if (cancellationToken.CanBeCanceled)
            {
                appRunner.Configure(builder =>
                    builder.UseMiddleware(UseCancellation, MiddlewareSteps.InvokeCommand - 1));
            }

            runner?.Invoke(appRunner);
        }

        return CliHost.RunCore(args, new CliHostOverrides(services, ConfigureRunner));
    }

    private static readonly ServiceProvider Logging = CreateLogging();

    private static ServiceProvider CreateLogging()
    {
        var services = new ServiceCollection();
        CliLogging.Register(services);
        return services.BuildServiceProvider();
    }

    /// <summary>A logger that writes where the current run routes its logs.</summary>
    public static ILogger CreateLogger(string category)
    {
        return Logging.GetRequiredService<ILoggerFactory>()
            .CreateLogger(category);
    }

    /// <summary>The CLI's root container, for tests that resolve services instead of running a command.</summary>
    public static ServiceProvider CreateServices(Action<IServiceCollection>? configure = null)
    {
        var services = new ServiceCollection();
        // The container does not own the run, and no command writes a result here.
#pragma warning disable CA2000
        CliServices.Configure(services, new CliRun());
#pragma warning restore CA2000
        configure?.Invoke(services);
        var provider = AppConfiguration.BuildServiceProvider(services);
        AppConfiguration.ConfigureLayeredConfig(provider);
        return provider;
    }

    /// <summary>A scope like the one a command opens for the same arguments.</summary>
    public static ValueTask<PlannedScope<THandler>> OpenScope<THandler>(
        this IServiceProvider root,
        SourceArguments source,
        SettingsArguments? settings = null,
        CancellationToken cancellationToken = default)
        where THandler : class
    {
        return root.OpenScopeAsync<THandler>(
            inputs =>
            {
                inputs.Add(ScheduleSourceSelection.From(source));
                inputs.Add(SettingsSelection.From(settings));
            },
            cancellationToken);
    }

    public static void FixtureSchedule(IServiceCollection services)
    {
        services.Configure<ScheduleSourceLoaderOptions>(x =>
        {
            x.EnrichWithFullNames = false;
        });
        services.Configure<StudyYearOptions>(x =>
        {
            var studyYear = new StudyYear(2025);
            x.StudyYear = studyYear;
            x.Semester = Semester.Sem2;
        });
    }

    public static SourceArguments FixtureSource
    {
        get
        {
            return new()
            {
                NoCache = true,
                DataDirectory = FixturesDirectory,
            };
        }
    }

    public static string[] UncachedSource(string? dataDirectory = null) =>
        ["--no-cache", "--data-dir", dataDirectory ?? FixturesDirectory];
}
