using System.Globalization;
using System.Text.Json;
using Anton.Utilities.DependencyInjection.ScopePlans;
using CommandDotNet;
using Microsoft.Extensions.Logging;
using ScheduleLib.OnlineRegistry;

namespace ScheduleLib.Cli;

public sealed class RegistryHistoryArguments : IArgumentModel
{
    [Option(
        "year",
        Description =
            "Exact academic-year selector value, e.g. 2024/25, or current for the registry-selected year only. Omit to discover all offered years.")]
    public string? Year { get; set; }

    [Option(
        "local-directory",
        Description =
            "Required private output directory named .registry-history (ignored by Git). Only counts appear on stdout.")]
    public string? LocalDirectory { get; set; }
}

internal readonly record struct RegistryHistoryCounts(int Years, int Courses, int Groups);

[Command(
    "history",
    Description =
        "Read-only raw course/group discovery for offered academic years. Login plus paced GETs only; private summaries require explicit local storage.")]
public sealed class RegistryHistoryCommand(
    ScopeForkFactory<IRegistryHistoryProvider> providers,
    CliRun run,
    ILogger<RegistryHistoryCommand> logger)
{
    private static readonly RegistryHistoryMessages Messages = new()
    {
        Operation = "Registry history discovery",
        InvalidDirectory = "Private local storage requires a regular directory named .registry-history.",
        Stopped = "Registry history stopped",
        Failed = "Registry history discovery failed or stopped. No remote changes were submitted.",
    };

    [DefaultCommand]
    public async Task<int> Run(
        SettingsArguments settings,
        RegistryHistoryArguments history,
        ResultArguments resultArgs,
        CancellationToken cancellationToken = default)
    {
        using var context = run.CreateContext(
            "registry history",
            resultArgs,
            cancellationToken);
        if (!context.Start())
        {
            return CliExit.InvalidArguments;
        }

        var historyRun = new RegistryHistoryRun(
            context,
            logger,
            Messages);
        var counts = new RegistryHistoryCounts();
        var failure = await historyRun.Execute(
            settings,
            history.LocalDirectory,
            Download);
        return historyRun.Finish(
            failure,
            counts,
            saved: $"Saved local summary: {counts.Years} years, {counts.Courses} courses, {counts.Groups} groups.");

        async Task Download(RegistryHistoryDirectory directory, CancellationToken token)
        {
            var summary = await providers.RunAsync(
                _ => { },
                provider => provider.Discover(history.Year, token),
                token);
            await Save(
                summary,
                directory,
                $"summary-{context.RunId}.json",
                token);
            StreamCounts(summary, context.Output);
            counts = new(
                Years: summary.Count,
                Courses: summary.Sum(x => x.Courses.Count),
                Groups: summary.Sum(CountGroups));
        }
    }

    private static async Task Save(
        IReadOnlyList<RegistryHistoryYearSummary> summary,
        RegistryHistoryDirectory directory,
        string fileName,
        CancellationToken token)
    {
        directory.EnsureCreated();
        // Unique files preserve existing authoritative topics and previous downloads.
        await using var stream = directory.NewFile(fileName);
        await JsonSerializer.SerializeAsync(
            stream,
            summary,
            cancellationToken: token);
    }

    // Year values are coordinator-visible; raw course/group names stay in the private file and never
    // reach stdout.
    private static void StreamCounts(IReadOnlyList<RegistryHistoryYearSummary> summary, CliOutput output)
    {
        for (var index = 0; index < summary.Count; index++)
        {
            var year = summary[index];
            var courses = year.Courses.Count;
            var groups = CountGroups(year);
            output.WriteHuman($"Year {year.Year}: {courses} courses, {groups} groups.");
            output.EmitItem(
                id: index.ToString(CultureInfo.InvariantCulture),
                status: ActionState.Completed,
                new
                {
                    year = year.Year,
                    courses,
                    groups,
                });
        }
    }

    private static int CountGroups(RegistryHistoryYearSummary year) => year.Courses.Sum(x => x.Groups.Count);
}
