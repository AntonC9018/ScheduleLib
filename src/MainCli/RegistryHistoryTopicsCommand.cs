using System.Globalization;
using Anton.Utilities.DependencyInjection.ScopePlans;
using CommandDotNet;
using Microsoft.Extensions.Logging;
using ScheduleLib.OnlineRegistry;

namespace ScheduleLib.Cli;

public sealed class RegistryHistoryTopicsArguments : IArgumentModel
{
    [Option(
        "local-directory",
        Description =
            "Required private output directory named .registry-history. Existing topics are preserved; only counts appear on stdout.")]
    public string? LocalDirectory { get; set; }
}

internal readonly record struct RegistryHistoryTopicsCounts(
    int Courses,
    int Candidates,
    int Unresolved,
    int Files);

[Command(
    "history-topics",
    Description =
        "Read current and matching historical topics into private download candidates. Paced read-only requests; group mapping remains manual.")]
public sealed class RegistryHistoryTopicsCommand(
    ScopeForkFactory<IRegistryHistoryTopicsProvider> providers,
    CliRun run,
    ILogger<RegistryHistoryTopicsCommand> logger)
{
    private static readonly RegistryHistoryMessages Messages = new()
    {
        Operation = "Registry history topic discovery",
        InvalidDirectory = "Private history output requires a regular directory named .registry-history.",
        Stopped = "Registry history topics stopped",
        Failed = "Registry history topic discovery failed or stopped.",
    };

    [DefaultCommand]
    public async Task<int> Run(
        SettingsArguments settings,
        RegistryHistoryTopicsArguments history,
        ResultArguments resultArgs,
        CancellationToken cancellationToken = default)
    {
        using var context = run.CreateContext(
            "registry history-topics",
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
        var counts = new RegistryHistoryTopicsCounts();
        var failure = await historyRun.Execute(
            settings,
            history.LocalDirectory,
            Download);
        return historyRun.Finish(
            failure,
            counts,
            saved:
            $"Saved private download candidates: {counts.Courses} current courses, {counts.Candidates} historical matches, {counts.Unresolved} unresolved courses, {counts.Files} CSV files.");

        async Task Download(RegistryHistoryDirectory directory, CancellationToken token)
        {
            var analysis = await providers.RunAsync(
                _ => { },
                provider => provider.DiscoverTopics(token),
                token);
            var saved = await directory.Save(analysis, token);
            StreamCounts(analysis, context.Output);
            counts = new(
                Courses: analysis.Current.Count,
                Candidates: analysis.Selection.Candidates.Count,
                Unresolved: analysis.Selection.Unresolved.Count,
                Files: saved.CsvFiles.Count);
        }
    }

    // Offered year values are coordinator-visible; course/group names, URIs and topic contents remain
    // in private files and never reach stdout.
    private static void StreamCounts(RegistryHistoryTopicsAnalysis analysis, CliOutput output)
    {
        for (var index = 0; index < analysis.OfferedYears.Count; index++)
        {
            var year = analysis.OfferedYears[index];
            output.WriteHuman($"Offered year {year}.");
            Emit(
                "year",
                index,
                new { year });
        }

        for (var index = 0; index < analysis.Selection.Candidates.Count; index++)
        {
            var historical = analysis.Selection.Candidates[index].Historical;
            var groups = historical.Groups.Count;
            var lessons = historical.Groups.Sum(x => x.Lessons.Count);
            output.WriteHuman($"Candidate {index}: {groups} groups, {lessons} lessons in {historical.Year}.");
            Emit(
                "candidate",
                index,
                new
                {
                    historicalYear = historical.Year,
                    groups,
                    lessons,
                });
        }

        for (var index = 0; index < analysis.Selection.Unresolved.Count; index++)
        {
            var reason = analysis.Selection.Unresolved[index].Reason;
            output.WriteHuman($"Unresolved {index}: {reason}.");
            Emit(
                "unresolved",
                index,
                new { reason = reason.ToString() });
        }

        void Emit(
            string kind,
            int index,
            object item)
        {
            output.EmitItem(
                id: $"{kind}-{index.ToString(CultureInfo.InvariantCulture)}",
                status: ActionState.Completed,
                item);
        }
    }
}
