using System.Text.Json;
using Anton.Utilities.DependencyInjection.ScopePlans;
using Anton.Utilities.LayeredData;
using CommandDotNet;
using CommandDotNet.Execution;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using ScheduleLib.Application.Core;
using ScheduleLib.Cli;

public sealed class CliHostTeardownTests
{
    private const string FailureMessage = "teardown failure";

    private const string CleanupFailurePrefix = "Cleaning up after the failure failed: ";

    private const string ScopeEndFailurePrefix = "Ending a scope failed";

    [Fact]
    public async Task JsonResultStandsAndTheExitReportsTheFailure()
    {
        var run = await RunWithFailingTeardown("--json");

        Assert.Equal(expected: CliExit.Unexpected, actual: run.Exit);
        using var result = JsonDocument.Parse(run.Output);
        Assert.Equal(
            expected: CliExit.Success,
            actual: result.RootElement.GetProperty("exitCode")
                .GetInt32());
        Assert.Contains(expectedSubstring: FailureMessage, actualString: run.Error);
    }

    [Fact]
    public async Task JsonlFinalStandsAndTheFailureIsAStderrRecord()
    {
        var run = await RunWithFailingTeardown("--jsonl");

        Assert.Equal(expected: CliExit.Unexpected, actual: run.Exit);
        var final = Assert.Single(Finals(run.Output));
        Assert.Equal(
            expected: CliExit.Success,
            actual: final.GetProperty("exitCode")
                .GetInt32());
        var message = TeardownRecordMessage(final, run.Error);
        Assert.Equal(
            expected: $"Ending the CLI's services failed: {FailureMessage}",
            actual: message);
    }

    /// <summary>
    /// Only the command's own context reports to the run: a context of another run, started
    /// here just before the command, does not receive the teardown failure.
    /// </summary>
    [Fact]
    public async Task TeardownFailureGoesToTheCommandsOwnOutput()
    {
        static void AddFailingTeardown(IServiceCollection services)
        {
            CliTestHost.FixtureSchedule(services);
            services.AddSingleton<FailingTeardown>();
        }

        static Task<int> StartAnotherContext(CommandContext context, ExecutionDelegate next)
        {
            var arguments = new ResultArguments
            {
                Jsonl = true,
            };
            using (var otherRun = new CliRun())
            {
                using var other = otherRun.CreateContext("other", arguments, CancellationToken.None);
                _ = other.Start();
            }
            return next(context);
        }

        static void ConfigureRunner(AppRunner<Commands> runner)
        {
            ResolveFailingTeardownBeforeInvocation(runner);
            runner.Configure(builder => builder.UseMiddleware(StartAnotherContext, MiddlewareSteps.InvokeCommand - 1));
        }

        string[] args = ["query", "lessons", "--jsonl", .. CliTestHost.UncachedSource()];
        var run = await RunCapturing(args, AddFailingTeardown, ConfigureRunner);

        Assert.Equal(expected: CliExit.Unexpected, actual: run.Exit);
        var final = Assert.Single(Finals(run.Output));
        Assert.Equal(
            expected: "query lessons",
            actual: final.GetProperty("command")
                .GetString());
        var message = TeardownRecordMessage(final, run.Error);
        Assert.Equal(
            expected: $"Ending the CLI's services failed: {FailureMessage}",
            actual: message);
    }

    [Fact]
    public async Task ServicesLogToTheResultsOutputAsTheyEnd()
    {
        static void AddLoggingDisposers(IServiceCollection services)
        {
            CliTestHost.FixtureSchedule(services);
            services.AddScoped<InvocationLoggingDisposer>();
            services.AddSingleton<RootLoggingDisposer>();
        }

        static Task<int> ResolveLoggingDisposers(CommandContext context, ExecutionDelegate next)
        {
            var scope = context.Services.GetOrThrow<InvocationScope>();
            _ = scope.Services.GetRequiredService<InvocationLoggingDisposer>();
            _ = scope.Services.GetRequiredService<RootLoggingDisposer>();
            return next(context);
        }

        static void ConfigureRunner(AppRunner<Commands> runner) =>
            runner.Configure(builder => builder.UseMiddleware(ResolveLoggingDisposers, MiddlewareSteps.InvokeCommand - 1));

        string[] args = ["query", "lessons", "--jsonl", .. CliTestHost.UncachedSource()];
        var run = await RunCapturing(args, AddLoggingDisposers, ConfigureRunner);

        Assert.Equal(expected: CliExit.Success, actual: run.Exit);
        var final = Assert.Single(Finals(run.Output));
        var records = JsonLines(run.Error);
        AssertContinuesTheResult(final, records);
        var messages = records.Select(x => x.GetProperty("message").GetString())
            .ToArray();
        Assert.Equal(
            expected: [InvocationLoggingDisposer.Message, RootLoggingDisposer.Message],
            actual: messages[^2..]);
    }

    /// <summary>Teacher profiles come from the settings tree, which the host populates.</summary>
    [Theory]
    [InlineData("lessons")]
    [InlineData("free-hours", "--group", "IA2301")]
    public async Task CommandsKnowTheDefaultProfiles(string command, params string[] options)
    {
        string[] args =
        [
            "query", command, "--json", "--profile", TestProfiles.Owner, .. options, .. CliTestHost.UncachedSource(),
        ];
        var run = await RunCapturing(args, CliTestHost.FixtureSchedule);

        Assert.Equal(expected: CliExit.Success, actual: run.Exit);
    }

    [Fact]
    public async Task FailedRootSetupStillEndsTheRootContainer()
    {
        // The root container should dispose it; the using only guards a failing test.
        using var probe = new DisposalProbe();

        void FailTreeSetup(IServiceCollection services)
        {
            CliTestHost.FixtureSchedule(services);
            services.AddSingleton(_ => probe);
            services.AddSingleton<TreeBuilder>(root =>
            {
                _ = root.GetRequiredService<DisposalProbe>();
                throw new InvalidOperationException("tree setup failure");
            });
        }

        var run = await RunCapturing(["query", "lessons", "--json", .. CliTestHost.UncachedSource()], FailTreeSetup);

        Assert.Equal(expected: CliExit.Unexpected, actual: run.Exit);
        Assert.True(probe.Disposed);
        AssertFailedBeforeTheCommand(run);
    }

    [Fact]
    public async Task FailingTeardownAfterFailedRootSetupKeepsTheSetupError()
    {
        static void FailSetupAndTeardown(IServiceCollection services)
        {
            CliTestHost.FixtureSchedule(services);
            services.AddSingleton<FailingTeardown>();
            services.AddSingleton<TreeBuilder>(root =>
            {
                _ = root.GetRequiredService<FailingTeardown>();
                throw new InvalidOperationException("tree setup failure");
            });
        }

        string[] args = ["query", "lessons", "--json", .. CliTestHost.UncachedSource()];
        var run = await RunCapturing(args, FailSetupAndTeardown);

        Assert.Equal(expected: CliExit.Unexpected, actual: run.Exit);
        AssertFailedBeforeTheCommand(run);
        Assert.Contains(expectedSubstring: "tree setup failure", actualString: run.Error);
        Assert.Contains(expectedSubstring: FailureMessage, actualString: run.Error);
    }

    private static void AssertFailedBeforeTheCommand(CapturedRun run)
    {
        using var result = JsonDocument.Parse(run.Output);
        Assert.Equal(
            expected: "cli",
            actual: result.RootElement.GetProperty("command")
                .GetString());
    }

    [Fact]
    public async Task FailingInvocationTeardownKeepsAFailureBeforeTheCommand()
    {
        static Task<int> Fail(CommandContext context, ExecutionDelegate next) =>
            throw new InvalidOperationException("early failure");

        static void ConfigureRunner(AppRunner<Commands> runner)
        {
            ResolveFailingTeardownBeforeInvocation(runner);
            runner.Configure(builder => builder.UseMiddleware(Fail, MiddlewareSteps.InvokeCommand - 1));
        }

        string[] args = ["query", "lessons", "--json", .. CliTestHost.UncachedSource()];
        var run = await RunCapturing(args, AddScopedFailingTeardown, ConfigureRunner);

        Assert.Equal(expected: CliExit.Unexpected, actual: run.Exit);
        AssertFailedBeforeTheCommand(run);
        var lines = run.Error.Split(Environment.NewLine);
        Assert.Equal(expected: "early failure", actual: lines[0]);
        Assert.StartsWith(expectedStartString: CleanupFailurePrefix, actualString: lines[1]);
    }

    /// <summary>CommandDotNet returns this exit without invoking the command when an argument is missing.</summary>
    [Fact]
    public async Task FailingInvocationTeardownKeepsAValidationFailure()
    {
        static Task<int> RejectArguments(CommandContext context, ExecutionDelegate next)
        {
            var scope = context.Services.GetOrThrow<InvocationScope>();
            _ = scope.Services.GetRequiredService<FailingTeardown>();
            return ExitCodes.ValidationErrorAsync;
        }

        static void ConfigureRunner(AppRunner<Commands> runner) =>
            runner.Configure(builder => builder.UseMiddleware(RejectArguments, MiddlewareSteps.ValidateArity));

        string[] args = ["query", "lessons", "--json", .. CliTestHost.UncachedSource()];
        var run = await RunCapturing(args, AddScopedFailingTeardown, ConfigureRunner);

        Assert.Equal(expected: CliExit.InvalidArguments, actual: run.Exit);
        AssertFailedBeforeTheCommand(run);
        Assert.Contains(expectedSubstring: "Ending the command's services failed: ", actualString: run.Error);
    }

    [Fact]
    public async Task ServicesOfAFailedRootSetupLogToTheResultsOutput()
    {
        static void FailSetupWithLoggingDisposer(IServiceCollection services)
        {
            CliTestHost.FixtureSchedule(services);
            services.AddSingleton<RootLoggingDisposer>();
            services.AddSingleton<TreeBuilder>(root =>
            {
                _ = root.GetRequiredService<RootLoggingDisposer>();
                throw new InvalidOperationException("tree setup failure");
            });
        }

        string[] args = ["query", "lessons", "--jsonl", .. CliTestHost.UncachedSource()];
        var run = await RunCapturing(args, FailSetupWithLoggingDisposer);

        Assert.Equal(expected: CliExit.Unexpected, actual: run.Exit);
        var final = Assert.Single(Finals(run.Output));
        Assert.Equal(
            expected: "cli",
            actual: final.GetProperty("command")
                .GetString());
        var records = JsonLines(run.Error);
        AssertContinuesTheResult(final, records);
        var messages = records.Select(x => x.GetProperty("message").GetString())
            .ToArray();
        Assert.Equal(expected: RootLoggingDisposer.Message, actual: messages[^1]);
    }

    [Theory]
    [InlineData("0", CliExit.InvalidArguments)]
    [InlineData("3", CliExit.Success)]
    public async Task ForkLeftOpenInTheInvocationScopeKeepsTheCommandsResult(string beforeSlot, int commandExit)
    {
        static async Task<int> LeaveForkOpen(CommandContext context, ExecutionDelegate next)
        {
            var scope = context.Services.GetOrThrow<InvocationScope>();
            var forks = scope.Services.GetRequiredService<ScopeForkFactory<ForkedHandler>>();
            _ = await forks.OpenAsync(context.CancellationToken);
            return await next(context);
        }

        static void ConfigureRunner(AppRunner<Commands> runner) =>
            runner.Configure(builder => builder.UseMiddleware(LeaveForkOpen, MiddlewareSteps.InvokeCommand - 1));

        string[] args = ["query", "lessons", "--json", "--before-slot", beforeSlot, .. CliTestHost.UncachedSource()];
        var run = await RunCapturing(args, CliTestHost.FixtureSchedule, ConfigureRunner);

        var expectedExit = commandExit == CliExit.Success ? CliExit.Unexpected : commandExit;
        Assert.Equal(expected: expectedExit, actual: run.Exit);
        using var result = JsonDocument.Parse(run.Output);
        Assert.Equal(
            expected: commandExit,
            actual: result.RootElement.GetProperty("exitCode")
                .GetInt32());
        Assert.Contains(expectedSubstring: "Ending the command's services failed: ", actualString: run.Error);
    }

    [Fact]
    public async Task FailingInvocationTeardownKeepsACancellationBeforeTheCommand()
    {
        using var cancellation = new CancellationTokenSource();

        Task<int> CancelWithFailingTeardown(CommandContext context, ExecutionDelegate next)
        {
            var scope = context.Services.GetOrThrow<InvocationScope>();
            _ = scope.Services.GetRequiredService<FailingTeardown>();
            context.CancellationToken = cancellation.Token;
            cancellation.Cancel();
            context.CancellationToken.ThrowIfCancellationRequested();
            return next(context);
        }

        void ConfigureRunner(AppRunner<Commands> runner) =>
            runner.Configure(builder => builder.UseMiddleware(CancelWithFailingTeardown, MiddlewareSteps.InvokeCommand - 1));

        string[] args = ["query", "lessons", "--jsonl", .. CliTestHost.UncachedSource()];
        var run = await RunCapturing(args, AddScopedFailingTeardown, ConfigureRunner);

        Assert.Equal(expected: CliExit.Cancelled, actual: run.Exit);
        var final = Assert.Single(Finals(run.Output));
        Assert.Equal(
            expected: "cancelled",
            actual: final.GetProperty("status").GetString());
        var errors = final.GetProperty("errors")
            .EnumerateArray()
            .Select(x => x.GetString()!)
            .ToArray();
        Assert.Equal(expected: 2, actual: errors.Length);
        Assert.Equal(expected: "Cancelled.", actual: errors[0]);
        Assert.StartsWith(expectedStartString: CleanupFailurePrefix, actualString: errors[1]);
    }

    [Fact]
    public async Task FailingWorkflowTeardownIsTheOnlyFinal()
    {
        string[] args = ["query", "free-hours", "--jsonl", .. CliTestHost.UncachedSource(), "--group", "IA2301"];
        var run = await RunCapturing(args, HoldFailingResource);

        Assert.Equal(expected: CliExit.Unexpected, actual: run.Exit);
        var final = Assert.Single(Finals(run.Output));
        Assert.Equal(
            expected: CliExit.Unexpected,
            actual: final.GetProperty("exitCode")
                .GetInt32());
        var error = Assert.Single(final.GetProperty("errors")
            .EnumerateArray());
        Assert.StartsWith(expectedStartString: ScopeEndFailurePrefix, actualString: error.GetString());
    }

    [Theory]
    [InlineData("lessons", "--room", "NO-SUCH-ROOM")]
    [InlineData("free-hours", "--group", "NO-SUCH-GROUP")]
    public async Task FailingWorkflowTeardownKeepsTheCommandFailure(string command, string option, string unknown)
    {
        string[] args = ["query", command, "--jsonl", .. CliTestHost.UncachedSource(), option, unknown];
        var run = await RunCapturing(args, HoldFailingResource);

        Assert.Equal(expected: CliExit.InvalidArguments, actual: run.Exit);
        var final = Assert.Single(Finals(run.Output));
        Assert.Equal(
            expected: CliExit.InvalidArguments,
            actual: final.GetProperty("exitCode")
                .GetInt32());
        var errors = final.GetProperty("errors")
            .EnumerateArray()
            .Select(x => x.GetString()!)
            .ToArray();
        Assert.Equal(expected: 2, actual: errors.Length);
        Assert.Contains(expectedSubstring: unknown, actualString: errors[0]);
        Assert.StartsWith(
            expectedStartString: $"{CleanupFailurePrefix}{ScopeEndFailurePrefix}",
            actualString: errors[1]);
    }

    [Fact]
    public async Task FailingCleanupWhenOpeningKeepsTheSourceError()
    {
        using var temp = new TestTempDirectory("schedulelib-tests");
        var missing = Path.Combine(temp.Path, "missing");
        string[] args = ["query", "lessons", "--jsonl", .. CliTestHost.UncachedSource(missing)];
        var run = await RunCapturing(args, HoldFailingResource);

        AssertPairedFailure(run, CliExit.InvalidConfiguration, missing);
    }

    [Fact]
    public async Task FailingCleanupWhenOpeningKeepsTheCancellation()
    {
        using var cancellation = new CancellationTokenSource();

        void CancelWhileHoldingFailingResource(IServiceCollection services)
        {
            CliTestHost.FixtureSchedule(services);
            services.AddSingleton(cancellation);
            services.RemoveScopeValue<ScheduleSource>();
            services.AddInitialized<ScheduleSource, CancellingSourceInitializer>();
        }

        string[] args = ["query", "lessons", "--jsonl", .. CliTestHost.UncachedSource()];
        var run = await RunCapturing(args, CancelWhileHoldingFailingResource, cancellationToken: cancellation.Token);

        AssertPairedFailure(run, CliExit.Cancelled, "Cancelled.");
    }

    [Fact]
    public async Task FailingInvocationTeardownKeepsTheCommandsExit()
    {
        string[] args = ["query", "lessons", "--jsonl", "--before-slot", "0", .. CliTestHost.UncachedSource()];
        var run = await RunCapturing(args, AddScopedFailingTeardown, ResolveFailingTeardownBeforeInvocation);

        Assert.Equal(expected: CliExit.InvalidArguments, actual: run.Exit);
        var final = Assert.Single(Finals(run.Output));
        Assert.Equal(
            expected: CliExit.InvalidArguments,
            actual: final.GetProperty("exitCode")
                .GetInt32());
        var message = TeardownRecordMessage(final, run.Error);
        Assert.StartsWith(
            expectedStartString: $"Ending the command's services failed: {ScopeEndFailurePrefix}",
            actualString: message);
    }

    [Fact]
    public async Task StartupUserCancellationEmitsCancelledFinalUnderJsonl()
    {
        using var cancellation = new CancellationTokenSource();

        void CancelDuringStartup(AppRunner<Commands> runner)
        {
            runner.Configure(builder => builder.UseMiddleware(
                (context, _) =>
                {
                    context.CancellationToken = cancellation.Token;
                    cancellation.Cancel();
                    context.CancellationToken.ThrowIfCancellationRequested();
                    throw new InvalidOperationException("Expected cancellation.");
                },
                MiddlewareSteps.ParseInput + 2));
        }

        string[] args = ["query", "lessons", "--jsonl", .. CliTestHost.UncachedSource()];
        var run = await RunCapturing(args, CliTestHost.FixtureSchedule, CancelDuringStartup);

        Assert.Equal(expected: CliExit.Cancelled, actual: run.Exit);
        var final = Assert.Single(Finals(run.Output));
        Assert.Equal(
            expected: CliExit.Cancelled,
            actual: final.GetProperty("exitCode").GetInt32());
        Assert.Equal(
            expected: "cancelled",
            actual: final.GetProperty("status").GetString());
    }

    [Fact]
    public async Task StartupTimeoutOperationCanceledExceptionIsReportedAsUnexpected()
    {
        static void ThrowTimeout(AppRunner<Commands> runner)
        {
            runner.Configure(builder => builder.UseMiddleware(
                (_, _) => throw new TaskCanceledException("Simulated HTTP timeout."),
                MiddlewareSteps.ParseInput + 2));
        }

        string[] args = ["query", "lessons", "--jsonl", .. CliTestHost.UncachedSource()];
        var run = await RunCapturing(args, CliTestHost.FixtureSchedule, ThrowTimeout);

        Assert.Equal(expected: CliExit.Unexpected, actual: run.Exit);
        var final = Assert.Single(Finals(run.Output));
        Assert.Equal(
            expected: CliExit.Unexpected,
            actual: final.GetProperty("exitCode").GetInt32());
        Assert.Equal(
            expected: "failed",
            actual: final.GetProperty("status").GetString());
        Assert.Contains(expectedSubstring: "Simulated HTTP timeout.", actualString: run.Error);
    }

    [Fact]
    public async Task ExceptionAfterCommandFinalDoesNotEmitSecondFinalRecord()
    {
        static void ThrowAfterInvoke(AppRunner<Commands> runner)
        {
            runner.Configure(builder => builder.UseMiddleware(
                async (context, next) =>
                {
                    _ = await next(context);
                    throw new InvalidOperationException("post-final middleware failure");
                },
                MiddlewareSteps.InvokeCommand - 1));
        }

        string[] args = ["query", "lessons", "--jsonl", .. CliTestHost.UncachedSource()];
        var run = await RunCapturing(args, CliTestHost.FixtureSchedule, ThrowAfterInvoke);

        Assert.Equal(expected: CliExit.Unexpected, actual: run.Exit);
        var final = Assert.Single(Finals(run.Output));
        Assert.Equal(
            expected: "query lessons",
            actual: final.GetProperty("command").GetString());
        Assert.Contains(expectedSubstring: "post-final middleware failure", actualString: run.Error);
    }

    private static void AssertPairedFailure(CapturedRun run, int exit, string primaryError)
    {
        Assert.Equal(expected: exit, actual: run.Exit);
        var final = Assert.Single(Finals(run.Output));
        Assert.Equal(
            expected: exit,
            actual: final.GetProperty("exitCode")
                .GetInt32());
        var errors = final.GetProperty("errors")
            .EnumerateArray()
            .Select(x => x.GetString()!)
            .ToArray();
        Assert.Equal(expected: 2, actual: errors.Length);
        Assert.Contains(expectedSubstring: primaryError, actualString: errors[0]);
        Assert.StartsWith(
            expectedStartString: $"{CleanupFailurePrefix}{ScopeEndFailurePrefix}",
            actualString: errors[1]);
    }

    private static void AddScopedFailingTeardown(IServiceCollection services)
    {
        CliTestHost.FixtureSchedule(services);
        services.AddScoped<FailingTeardown>();
    }

    private static void HoldFailingResource(IServiceCollection services)
    {
        CliTestHost.FixtureSchedule(services);
        services.RemoveScopeValue<ScheduleSource>();
        services.AddInitialized<ScheduleSource, ResourceHoldingSourceInitializer>();
    }

    private static Task<CapturedRun> RunWithFailingTeardown(string format)
    {
        static void AddFailingTeardown(IServiceCollection services)
        {
            CliTestHost.FixtureSchedule(services);
            services.AddSingleton<FailingTeardown>();
        }

        // The root container owns a singleton resolved through the invocation scope.
        string[] args = ["query", "lessons", format, .. CliTestHost.UncachedSource()];
        return RunCapturing(args, AddFailingTeardown, ResolveFailingTeardownBeforeInvocation);
    }

    private static void ResolveFailingTeardownBeforeInvocation(AppRunner<Commands> runner)
    {
        static Task<int> ResolveFailingTeardown(CommandContext context, ExecutionDelegate next)
        {
            var scope = context.Services.GetOrThrow<InvocationScope>();
            _ = scope.Services.GetRequiredService<FailingTeardown>();
            return next(context);
        }

        runner.Configure(builder => builder.UseMiddleware(ResolveFailingTeardown, MiddlewareSteps.InvokeCommand - 1));
    }

    private static async Task<CapturedRun> RunCapturing(
        string[] args,
        Action<IServiceCollection> services,
        Action<AppRunner<Commands>>? runner = null,
        CancellationToken cancellationToken = default)
    {
        var originalOut = Console.Out;
        var originalError = Console.Error;
        using var stdout = new StringWriter();
        using var stderr = new StringWriter();
        try
        {
            Console.SetOut(stdout);
            Console.SetError(stderr);
            var exit = await CliTestHost.Run(args, services, cancellationToken, runner);
            return new(Exit: exit, Output: stdout.ToString(), Error: stderr.ToString());
        }
        finally
        {
            Console.SetOut(originalOut);
            Console.SetError(originalError);
        }
    }

    private static JsonElement[] Finals(string output)
    {
        return JsonLines(output)
            .Where(x => x.GetProperty("event").GetString() == "final")
            .ToArray();
    }

    private static string TeardownRecordMessage(JsonElement final, string error)
    {
        static string Text(JsonElement record, string property)
        {
            var value = record.GetProperty(property);
            return value.GetString()!;
        }

        static bool ReportsTeardown(JsonElement record)
        {
            var message = Text(record, "message");
            return message.StartsWith("Ending ", StringComparison.Ordinal);
        }

        var records = JsonLines(error);
        AssertContinuesTheResult(final, records);
        Assert.Single(records, ReportsTeardown);
        var teardown = records[^1];
        Assert.True(ReportsTeardown(teardown));
        Assert.Equal(expected: "Error", actual: Text(teardown, "level"));
        return Text(teardown, "message");
    }

    private static void AssertContinuesTheResult(JsonElement final, JsonElement[] records)
    {
        var command = final.GetProperty("command")
            .GetString();
        var runId = final.GetProperty("runId")
            .GetString();
        for (var i = 0; i < records.Length; i++)
        {
            var record = records[i];
            var recordCommand = record.GetProperty("command")
                .GetString();
            var recordRunId = record.GetProperty("runId")
                .GetString();
            Assert.Equal(expected: command, actual: recordCommand);
            Assert.Equal(expected: runId, actual: recordRunId);
            Assert.Equal(
                expected: i,
                actual: record.GetProperty("seq")
                    .GetInt32());
        }
    }

    private static JsonElement[] JsonLines(string text)
    {
        return text.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Select(line => JsonDocument.Parse(line).RootElement.Clone())
            .ToArray();
    }

    private readonly record struct CapturedRun(int Exit, string Output, string Error);

    private sealed class ForkedHandler;

    private sealed class DisposalProbe : IDisposable
    {
        public bool Disposed { get; private set; }

        public void Dispose() => Disposed = true;
    }

    /// <summary>Asynchronous only: the CLI ends its containers and scope resources asynchronously.</summary>
    private sealed class FailingTeardown : IAsyncDisposable
    {
        public ValueTask DisposeAsync() => throw new InvalidOperationException(FailureMessage);
    }

    private sealed class ResourceHoldingSourceInitializer(ScopeResources resources, ScheduleSourceSelection selection)
        : IInitializer<ScheduleSource>
    {
        public ValueTask<ScheduleSource> InitializeAsync(CancellationToken cancellationToken)
        {
#pragma warning disable CA2000 // ScopeResources closes the resource when the scope ends.
            resources.AddAsyncDisposable(new FailingTeardown());
#pragma warning restore CA2000
            var source = selection.Resolve();
            return ValueTask.FromResult(source);
        }
    }

    private sealed class CancellingSourceInitializer(ScopeResources resources, CancellationTokenSource cancellation)
        : IInitializer<ScheduleSource>
    {
        public ValueTask<ScheduleSource> InitializeAsync(CancellationToken cancellationToken)
        {
#pragma warning disable CA2000 // ScopeResources closes the resource when the scope ends.
            resources.AddAsyncDisposable(new FailingTeardown());
#pragma warning restore CA2000
            cancellation.Cancel();
            cancellationToken.ThrowIfCancellationRequested();
            throw new InvalidOperationException("The command's cancellation should reach the initializer.");
        }
    }

    private sealed class InvocationLoggingDisposer(ILogger<InvocationLoggingDisposer> logger) : IAsyncDisposable
    {
        public const string Message = "Invocation service ended.";

        public ValueTask DisposeAsync()
        {
            logger.LogWarning(Message);
            return ValueTask.CompletedTask;
        }
    }

    private sealed class RootLoggingDisposer(ILogger<RootLoggingDisposer> logger) : IAsyncDisposable
    {
        public const string Message = "Root service ended.";

        public ValueTask DisposeAsync()
        {
            logger.LogWarning(Message);
            return ValueTask.CompletedTask;
        }
    }
}
