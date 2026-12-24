using Anton.Utilities.DependencyInjection.ScopePlans;
using CommandDotNet;
using DocumentFormat.OpenXml.Packaging;
using ScheduleLib.Application.Core;
using ScheduleLib.Application.Core.Helper;

namespace ScheduleLib.Cli;

[Command(
    "teachers-excel",
    Description =
        "Generate the all-teacher workbook for the latest period. No teacher profile is required; a profile does not filter teachers.")]
public sealed class ExportTeachersExcelCommand(ScopeForkFactory<ExportTeachersExcelWorkflow> workflows, CliRun run)
{
    [DefaultCommand]
    public Task<int> Run(
        SourceArguments source,
        OutputArguments destination,
        ResultArguments resultArgs,
        CancellationToken cancellationToken = default,
        SettingsArguments? settings = null)
    {
        return run.Export<ExportTeachersExcelWorkflow, ScheduleExportResult>(
            workflows,
            new(
                "export teachers-excel",
                destination,
                resultArgs),
            cancellationToken);
    }
}

public sealed class ExportTeachersExcelWorkflow(
    ResolvedSettings settings,
    LatestPeriodExport latestPeriod,
    RegularSeminarDateProvider seminarDate,
    GenerateAllTeachersExcelTaskHandler handler)
    : IExportWorkflow<ScheduleExportResult>
{
    public async Task Run(ExportRun<ScheduleExportResult> export, CancellationToken cancellationToken)
    {
        var schedule = latestPeriod.Select(export);
        WarnAboutLayout(schedule, export.Warnings);

        await export.Artifacts.Open(settings, cancellationToken);
        await export.Artifacts.Publish(
            "all-teachers.xlsx",
            async (stream, token) =>
            {
                await handler.Run(new()
                {
                    Schedule = schedule,
                    CancellationToken = token,
                    OutputDirectory = stream,
                });
                token.ThrowIfCancellationRequested();
                Verify(stream);
            },
            cancellationToken);
        await export.Artifacts.Complete(cancellationToken);
    }

    private void WarnAboutLayout(FilteredSchedule schedule, List<string> warnings)
    {
        var lessons = schedule.EnumerateWeeklyLessons()
            .ToArray();
        var teacherless = lessons.Count(x => !x.Lesson.Teachers.Any());
        if (teacherless > 0)
        {
            warnings.Add($"The teacher workbook omits {teacherless} weekly lessons with no teacher.");
        }

        var sundays = lessons.Count(x => x.Date.DayOfWeek == DayOfWeek.Sunday);
        if (sundays > 0)
        {
            warnings.Add($"The existing Monday-Saturday layout omits {sundays} Sunday lessons.");
        }

        var seminar = seminarDate.Get();
        var seminarLessons = lessons.Count(x =>
            x.Date.DayOfWeek == seminar.Day && x.Date.TimeSlot == seminar.TimeSlot);
        if (seminarLessons > 0)
        {
            warnings.Add(
                $"The existing seminar display replaces {seminarLessons} lessons at the configured seminar slot.");
        }
    }

    private static void Verify(Stream stream)
    {
        stream.Position = 0;
        using var workbook = SpreadsheetDocument.Open(stream, false);
        if (workbook.WorkbookPart?.Workbook.Sheets?.ChildElements.Count != 1
            || !workbook.WorkbookPart.WorksheetParts.Any())
        {
            throw new InvalidDataException("Generated teacher workbook has no usable worksheet.");
        }
    }
}
