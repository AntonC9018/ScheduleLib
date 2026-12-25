using Anton.Utilities.DependencyInjection.ScopePlans;
using Anton.Utilities.ScopedConfigs;
using ClosedXML.Excel;
using CommandDotNet;
using ScheduleLib.Application.Config;
using ScheduleLib.Application.Core;

namespace ScheduleLib.Cli;

[Command(
    "lab-deadlines",
    Description =
        "Generate the selected teacher's laboratory deadlines using coded academic dates and resolved teacher settings, across all periods. Requires --profile. Existing shared/mixed-partition laboratory combinations are unsupported.")]
public sealed class ExportLabDeadlinesCommand(ScopeForkFactory<ExportLabDeadlinesWorkflow> workflows, CliRun run)
{
    [DefaultCommand]
    public Task<int> Run(
        SourceArguments source,
        OutputArguments destination,
        ResultArguments resultArgs,
        SettingsArguments settings,
        CancellationToken cancellationToken = default)
    {
        return run.Export<ExportLabDeadlinesWorkflow, TeacherExportResult>(
            workflows,
            TeacherExportRequest.Create(
                "export lab-deadlines",
                destination,
                resultArgs),
            cancellationToken);
    }
}

/// <summary>Checks the teacher's settings, and loads the schedule only when they allow the export.</summary>
public sealed class ExportLabDeadlinesWorkflow(
    ResolvedSettings settings,
    DataProvider<BuiltDeadlinesExcelConfig> deadlinesConfig,
    ScopeForkFactory<LabDeadlinesWorkbook> workbooks)
    : IExportWorkflow<TeacherExportResult>
{
    // Task rows start at row 2; reserve the first worksheet row for lesson dates.
    private const int MaxTaskRows = XLHelper.MaxRowNumber - 1;

    public Task Run(ExportRun<TeacherExportResult> export, CancellationToken cancellationToken)
    {
        export.Result.Teacher = settings.Profile;
        CheckSettings();
        return workbooks.RunAsync(
            _ => { },
            workbook => workbook.Export(export, cancellationToken),
            cancellationToken);
    }

    private void CheckSettings()
    {
        if (settings.Profile is not { } teacher)
        {
            throw new TeacherProfileRequiredException();
        }

        if (deadlinesConfig.Get() is not { } config)
        {
            throw new LabDeadlinesSettingsMissingException(teacher);
        }

        if (config.MaxTaskRows is < 1 or > MaxTaskRows)
        {
            throw new LabDeadlinesTaskRowsOutOfRangeException(
                teacher,
                taskRows: config.MaxTaskRows,
                maximum: MaxTaskRows);
        }
    }
}

public sealed class LabDeadlinesWorkbook(
    ResolvedSettings settings,
    TeacherLayerConfig teacherConfig,
    Schedule schedule,
    LookupFacade lookup,
    GenerateDeadlinesExcelTaskHandler handler)
{
    public async Task Export(ExportRun<TeacherExportResult> export, CancellationToken cancellationToken)
    {
        var labs = SelectLabs();
        export.Warnings.Add(
            "Laboratory deadlines inspect every period using coded academic date ranges. The existing handler cannot combine shared/all-group labs with other partition/course combinations in a group.");
        if (labs.Groups.Any(group => MixesSharedLabs(labs, group)))
        {
            throw new MixedLabPartitionsUnsupportedException();
        }

        await export.Artifacts.Open(settings, cancellationToken);
        await export.Artifacts.Publish(
            "deadlines.xlsx",
            async (stream, token) =>
            {
                await handler.Run(new()
                {
                    CancellationToken = token,
                    OutputStream = stream,
                });
                TeacherWorkbook.Verify(stream, token);
            },
            cancellationToken);
        export.Result.WorkbookCount++;
        await export.Artifacts.Complete(cancellationToken);
        cancellationToken.ThrowIfCancellationRequested();
    }

    private FilteredSchedule SelectLabs()
    {
        var profile = settings.Profile;
        if (TeacherProfileScheduleLookup.Find(lookup, teacherConfig.RequireTeacherName()) is not { } teacherId)
        {
            throw new ProfileAbsentFromScheduleException(profile);
        }

        var labs = schedule.Filter(
            FilterHelper.Builder()
                .WithTeacher(teacherId)
                .WithLessonType(LessonType.Lab));
        if (!labs.EnumerateLessons().Any())
        {
            throw new NoLabLessonsException(profile);
        }

        return labs;
    }

    private static bool MixesSharedLabs(FilteredSchedule labs, GroupId group)
    {
        var partitions = labs.EnumerateLessons()
            .Where(x => x.Lesson.Group == group)
            .Select(x => new LabPartition(x.Lesson.GroupPartitionKey, x.Lesson.Course))
            .Distinct()
            .ToArray();
        return partitions.Length > 1 && partitions.Any(x => x.Partition == GroupPartitionKey.All);
    }

    private readonly record struct LabPartition(GroupPartitionKey Partition, CourseId Course);
}

public sealed class LabDeadlinesSettingsMissingException(string teacher)
    : CommandFailureException(
        CliExit.InvalidConfiguration,
        "Laboratory deadlines settings are missing for the selected teacher.")
{
    public string Teacher { get; } = teacher;
}

public sealed class LabDeadlinesTaskRowsOutOfRangeException(string teacher, int taskRows, int maximum)
    : CommandFailureException(
        CliExit.InvalidConfiguration,
        $"Laboratory deadlines maxTaskRows for selected teacher '{teacher}' must be between 1 and {maximum}; resolved value is {taskRows}.")
{
    public string Teacher { get; } = teacher;

    public int TaskRows { get; } = taskRows;

    public int Maximum { get; } = maximum;
}

public sealed class NoLabLessonsException(string? teacher)
    : CommandFailureException(
        CliExit.InvalidConfiguration,
        $"Selected teacher '{teacher}' has no laboratory lessons to export.")
{
    public string? Teacher { get; } = teacher;
}

public sealed class MixedLabPartitionsUnsupportedException()
    : CommandFailureException(
        CliExit.Unsupported,
        "The existing deadlines handler does not support shared/all-group labs mixed with other partition/course combinations in a group.");
