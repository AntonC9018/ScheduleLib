using Anton.Utilities.DependencyInjection.ScopePlans;
using CommandDotNet;
using DocumentFormat.OpenXml.Packaging;
using DocumentFormat.OpenXml.Spreadsheet;
using ScheduleLib.Application.Core;

namespace ScheduleLib.Cli;

public sealed class FreeRoomsResult : ExportResult
{
    public int LessonCount { get; set; }

    public List<string> Worksheets { get; } = [];

    internal override string Counts => $"{LessonCount} lessons";
}

[Command(
    "free-rooms",
    Description =
        "Generate the existing free-room workbook: one worksheet per parity, each day that has lessons as a header row, and one row per time slot listing the rooms free in that slot. Existing defaults are preserved and always apply: rooms and occupancy come from every weekly period rather than only the latest one, room identifiers without a block suffix are written as '<room>/4', and days without lessons are skipped. No teacher profile is required; a profile does not filter anything.")]
public sealed class ExportFreeRoomsCommand(ScopeForkFactory<ExportFreeRoomsWorkflow> workflows, CliRun run)
{
    [DefaultCommand]
    public Task<int> Run(
        SourceArguments source,
        OutputArguments destination,
        ResultArguments resultArgs,
        CancellationToken cancellationToken = default,
        SettingsArguments? settings = null)
    {
        return run.Export<ExportFreeRoomsWorkflow, FreeRoomsResult>(
            workflows,
            new(
                "export free-rooms",
                destination,
                resultArgs),
            cancellationToken);
    }
}

public sealed class ExportFreeRoomsWorkflow(
    ResolvedSettings settings,
    Schedule schedule,
    GenerateFreeRoomsTaskHandler handler)
    : IExportWorkflow<FreeRoomsResult>
{
    public async Task Run(ExportRun<FreeRoomsResult> export, CancellationToken cancellationToken)
    {
        var result = export.Result;
        result.LessonCount = schedule.EnumerateWeeklyLessons()
            .Count();
        export.Warnings.Add("Free rooms inspect every weekly period, not only the latest one.");
        if (result.LessonCount == 0)
        {
            export.Warnings.Add("The schedule contains no weekly lessons; the workbook has no day rows.");
        }

        await export.Artifacts.Open(settings, cancellationToken);
        await export.Artifacts.Publish(
            "free-rooms.xlsx",
            async (stream, token) =>
            {
                await handler.Run(new()
                {
                    CancellationToken = token,
                    OutputStream = stream,
                });
                token.ThrowIfCancellationRequested();
                result.Worksheets.AddRange(WorksheetNames(stream));
            },
            cancellationToken);
        await export.Artifacts.Complete(cancellationToken);
        cancellationToken.ThrowIfCancellationRequested();
    }

    private static string[] WorksheetNames(Stream stream)
    {
        stream.Position = 0;
        using var workbook = SpreadsheetDocument.Open(stream, false);
        var sheets = workbook.WorkbookPart?.Workbook.Sheets?.ChildElements.OfType<Sheet>()
                .ToArray()
            ?? [];
        if (sheets.Length == 0 || workbook.WorkbookPart?.WorksheetParts.Any() != true)
        {
            throw new InvalidDataException("Generated free-room workbook has no usable worksheet.");
        }

        return sheets.Select(x => x.Name?.Value ?? "")
            .ToArray();
    }
}
