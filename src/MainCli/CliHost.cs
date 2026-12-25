using System.Runtime.CompilerServices;
using System.Text;
using System.Text.Json;
using Anton.Utilities.DependencyInjection.CommandDotNet;
using Anton.Utilities.DependencyInjection.ScopePlans;
using CommandDotNet;
using CommandDotNet.Execution;
using Microsoft.Extensions.DependencyInjection;

[assembly: InternalsVisibleTo("MainCli.Tests")]

namespace ScheduleLib.Cli;

public static class CliHost
{
    public static Task<int> Run(string[] args) => RunCore(args, null);

    internal static async Task<int> RunCore(string[] args, CliHostOverrides? overrides)
    {
        // Disposed last, after the root container, so services log to the result's output as they end.
        using var run = new CliRun();
        var services = new ServiceCollection();
        CliServices.Configure(services, run);
        overrides?.Services?.Invoke(services);
        var invoked = false;
        int? exitBeforeTeardown = null;
        var startupRequest = StartupRequest.None;
        string? parseDetail = null;
        CommandContext? commandContext = null;
        using var startupCancellation = new CancellationTokenSource();
        ConsoleCancelEventHandler cancelHandler = (_, e) =>
        {
            e.Cancel = true;
            startupCancellation.Cancel();
        };
        var runner = new AppRunner<Commands>(new AppSettings
        {
            Help =
            {
                PrintHelpOption = true,
                UsageAppName = "schedulelib",
            },
            DisableDirectives = true,
        });
        await using var rootServices = runner.UseServices(services, AppConfiguration.BuildServiceProvider);
        // These run inside the invocation scope that UseServices opens: steps in the same place keep
        // their order.
        runner.Configure(builder =>
        {
            builder.UseMiddleware(
                async (context, next) =>
                {
                    var exit = await next(context);
                    exitBeforeTeardown = exit;
                    return exit;
                },
                MiddlewareSteps.ResolveCommandClasses - 1);
            builder.UseMiddleware(CliServices.PopulateSettingsTree, MiddlewareSteps.ResolveCommandClasses - 1);
        });
        CapturingConsole? capture = null;
        runner.Configure(builder =>
        {
            var appConfigBuilder = builder;
            appConfigBuilder.UseMiddleware(
                (context, next) =>
                {
                    commandContext = context;
                    var parseResult = context.ParseResult;
                    startupRequest = StartupRequest.FromParsedInput(parseResult);

                    // Capture parser diagnostics for JSONL or a format conflict. Help
                    // remains human-readable; conflicts produce one dedicated error.
                    if (startupRequest.CapturesDiagnostics)
                    {
                        capture = new();
                        context.Console = capture;
                    }

                    return next(context);
                },
                MiddlewareSteps.ParseInput + 1);
        });
        runner.Configure(builder =>
        {
            builder.UseMiddleware(
                (context, next) =>
                {
                    invoked = true;
                    return next(context);
                },
                MiddlewareSteps.InvokeCommand - 1);
        });
        runner.Configure(builder =>
        {
            builder.UseMiddleware(
                async (context, next) =>
                {
                    var exit = await next(context);
                    if (!invoked)
                    {
                        if (context.ParseResult?.ParseError is { } parseError)
                        {
                            parseDetail = parseError.ToString();
                        }
                    }

                    if (startupRequest.ShouldSuppressFailureHelp(invoked, exit))
                    {
                        context.ShowHelpOnExit = false;
                    }

                    return exit;
                },
                MiddlewareSteps.Help.PrintHelpOnExit + 1);
        });
        var commandExit = await RunCommand();
        return await CliTeardown.EndAfterResult(
            rootServices,
            description: "the CLI's services",
            commandExit,
            run.ResultOutput(startupRequest));

        async Task<int> RunCommand()
        {
            Console.CancelKeyPress += cancelHandler;
            try
            {
                overrides?.Runner?.Invoke(runner);
                var invocationArguments = args.Length == 0 ? ["--help"] : args;
                int result;
                Exception? teardownFailure = null;
                try
                {
                    result = await runner.RunAsync(invocationArguments);
                }
                catch (Exception e) when (exitBeforeTeardown is { } exit
                                          && e is ScopeCleanupException or ForkLeftOpenException)
                {
                    result = exit;
                    teardownFailure = e;
                }
                var reportedExit = ReportResult(result);
                if (teardownFailure is null)
                {
                    return reportedExit;
                }
                return CliTeardown.ReportAfterResult(
                    teardownFailure,
                    description: "the command's services",
                    reportedExit,
                    run.ResultOutput(startupRequest));
            }
            catch (Exception e) when (IsUserCancellation(e))
            {
                if (startupRequest.RejectsFormatConflict)
                {
                    Console.Error.WriteLine(CliOutput.ConflictingResultFormatsMessage);
                    return CliExit.InvalidArguments;
                }
                string[] cleanupErrors = [.. CliTeardown.CleanupMessages(e)];
                string[] errors = ["Cancelled.", .. cleanupErrors];
                WriteStartupResult(
                    CliExit.Cancelled,
                    errors,
                    cleanupErrors,
                    RunStatus.Cancelled);
                if (!startupRequest.UsesJsonlOutput)
                {
                    WriteErrorLines(errors);
                }
                return CliExit.Cancelled;
            }
            catch (Exception e)
            {
                if (startupRequest.RejectsFormatConflict)
                {
                    Console.Error.WriteLine(CliOutput.ConflictingResultFormatsMessage);
                    return CliExit.InvalidArguments;
                }
                var failure = CleanupAfterFailureException.FailureOf(e);
                string[] errors = [failure.Message, .. CliTeardown.CleanupMessages(e)];
                WriteStartupResult(
                    CliExit.Unexpected,
                    ["Unexpected CLI startup failure. See stderr for details."],
                    errors);
                if (!startupRequest.UsesJsonlOutput)
                {
                    WriteErrorLines(errors);
                }
                return CliExit.Unexpected;
            }
            finally
            {
                Console.CancelKeyPress -= cancelHandler;
            }

            int ReportResult(int result)
            {
                if (result == CliExit.Success)
                {
                    return result;
                }

                if (invoked)
                {
                    return result;
                }

                if (startupRequest.RejectsFormatConflict)
                {
                    Console.Error.WriteLine(CliOutput.ConflictingResultFormatsMessage);
                    return CliExit.InvalidArguments;
                }
                var inputFailure = IsStartupInputFailure(result, parseDetail);
                var exit = inputFailure ? CliExit.InvalidArguments : CliExit.Unexpected;
                // Preserve actionable parser diagnostics on stderr without dumping argv
                // or credentials: CommandDotNet's captured human error plus ParseError.
                var details = new List<string>();
                if (capture is not null)
                {
                    foreach (var line in capture.GetError()
                                 .Split('\n'))
                    {
                        var trimmed = line.Trim();
                        if (trimmed.Length > 0)
                        {
                            details.Add(trimmed);
                        }
                    }
                    foreach (var line in capture.GetOut()
                                 .Split('\n'))
                    {
                        var trimmed = line.Trim();
                        if (trimmed.Length > 0)
                        {
                            details.Add(trimmed);
                        }
                    }
                }
                if (parseDetail is { Length: > 0 } parsed)
                {
                    if (!details.Contains(parsed))
                    {
                        details.Add(parsed);
                    }
                }

                var summary = inputFailure
                    ? "Invalid command or arguments. See stderr for details."
                    : "Unexpected CLI startup failure. See stderr for details.";
                if (details.Count == 0)
                {
                    details.Add(summary);
                }

                WriteStartupResult(
                    exit,
                    [summary],
                    details);
                return exit;
            }

            void WriteErrorLines(string[] lines)
            {
                foreach (var line in lines)
                {
                    Console.Error.WriteLine(line);
                }
            }

            bool IsUserCancellation(Exception error)
            {
                if (CleanupAfterFailureException.FailureOf(error) is not OperationCanceledException ex)
                {
                    return false;
                }
                if (startupCancellation.IsCancellationRequested)
                {
                    return true;
                }
                if (commandContext is { CancellationToken.IsCancellationRequested: true })
                {
                    return true;
                }
                if (ex.CancellationToken.CanBeCanceled
                    && commandContext is not null
                    && ex.CancellationToken == commandContext.CancellationToken)
                {
                    return true;
                }
                return false;
            }
        }

        void WriteStartupResult(
            int exit,
            string[] errors,
            IReadOnlyList<string> details,
            RunStatus status = RunStatus.Failed)
        {
            if (startupRequest.HelpRequested)
            {
                return;
            }

            if (startupRequest.UsesJsonlOutput)
            {
                var output = new CliOutput(
                    "cli",
                    Guid.NewGuid()
                        .ToString("N"),
                    false,
                    true);
                if (run.TryAdopt(output))
                {
                    output.EmitStart();
                }
                else
                {
                    output = run.ResultOutput(startupRequest);
                }
                foreach (var detail in details)
                {
                    output.WriteError(detail);
                }

                if (output.FinalEmitted)
                {
                    if (details.Count == 0)
                    {
                        foreach (var error in errors)
                        {
                            output.WriteError(error);
                        }
                    }
                    return;
                }

                output.EmitFinal(
                    status,
                    exit,
                    [],
                    errors,
                    null);
                return;
            }

            if (startupRequest.Json)
            {
                var value = new CommandResult<object?>(
                    1,
                    "cli",
                    Guid.NewGuid().ToString("N"),
                    status,
                    exit,
                    [],
                    [],
                    [],
                    errors,
                    null);
                Console.WriteLine(
                    JsonSerializer.Serialize(
                        value,
                        new JsonSerializerOptions
                        {
                            PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
                        }));
            }
        }
    }

    private static bool IsStartupInputFailure(int exit, string? parseDetail)
    {
        if (exit == ExitCodes.ValidationError)
        {
            return true;
        }

        if (parseDetail is not null)
        {
            return true;
        }

        return false;
    }

    private sealed class CapturingConsole : CommandDotNet.Rendering.SystemConsole
    {
        private readonly StringBuilder _out = new();
        private readonly StringBuilder _error = new();
        private readonly object _gate = new();

        private sealed class CaptureWriter(StringBuilder builder, object gate) : TextWriter
        {
            public override Encoding Encoding => Encoding.UTF8;

            public override void WriteLine(string? value)
            {
                lock (gate)
                {
                    builder.AppendLine(value);
                }
            }

            public override void Write(char value)
            {
                lock (gate)
                {
                    builder.Append(value);
                }
            }

            public override void Write(string? value)
            {
                if (value is null)
                {
                    return;
                }

                lock (gate)
                {
                    builder.Append(value);
                }
            }
        }

        public override TextWriter Out => new CaptureWriter(_out, _gate);
        public override TextWriter Error => new CaptureWriter(_error, _gate);
        public override bool IsOutputRedirected => true;
        public override bool IsErrorRedirected => true;

        public string GetOut()
        {
            lock (_gate)
            {
                return _out.ToString();
            }
        }

        public string GetError()
        {
            lock (_gate)
            {
                return _error.ToString();
            }
        }
    }
}

internal sealed record CliHostOverrides(
    Action<IServiceCollection>? Services = null,
    Action<AppRunner<Commands>>? Runner = null);

public sealed partial class Commands
{
    [Subcommand] public ExportCommands? Export { get; set; }

    [Subcommand] public QueryCommands Query { get; set; } = new();
}

public sealed class SourceArguments : IArgumentModel
{
    [Option(
        "data-dir",
        Description =
            "Schedule data root; defaults to packaged code-configured resources. Academic year and semester remain configured in C#.")]
    public string? DataDirectory { get; set; }

    [Option("no-cache", Description = "Bypass schedule cache reads and writes.")]
    public bool NoCache { get; set; }

    [Option("cache-dir", Description = "Shared schedule cache directory; defaults to the ScheduleLib user cache.")]
    public string? CacheDirectory { get; set; }
}

public sealed class ResultArguments : IArgumentModel
{
    [Option("json", Description = "Emit one versioned JSON result on stdout; diagnostics use stderr.")]
    public bool Json { get; set; }

    [Option(
        "jsonl",
        Description =
            "Stream newline-delimited JSON records on stdout (start, items as available, final summary); stderr is JSONL. Mutually exclusive with --json.")]
    public bool Jsonl { get; set; }
}
