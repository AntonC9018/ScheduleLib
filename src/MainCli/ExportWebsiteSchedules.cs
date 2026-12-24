using Anton.Utilities.DependencyInjection.ScopePlans;
using CommandDotNet;
using FmiWebsiteInterop.Schedule;
using FmiWebsiteInterop.Teachers;
using ScheduleLib.Application.Core;
using ScheduleLib.Parsing;

namespace ScheduleLib.Cli;

public sealed class WebsiteSchedulesResult : WebsiteExportResult
{
    public SortedSet<string> MissingSlugs { get; } = new(StringComparer.Ordinal);

    public SortedSet<string> OmittedEmpty { get; } = new(StringComparer.Ordinal);
}

[Command(
    "website-schedules",
    Description =
        "Generate per-teacher website schedule JSON files and a ZIP locally for the latest period. Teacher enrichment and slug mapping keep their existing behavior. Nothing is published to the website.")]
public sealed class ExportWebsiteSchedulesCommand(
    ScopeForkFactory<ExportWebsiteSchedulesWorkflow> workflows,
    CliRun run)
{
    [DefaultCommand]
    public Task<int> Run(
        SourceArguments source,
        OutputArguments destination,
        ResultArguments resultArgs,
        CancellationToken cancellationToken = default,
        SettingsArguments? settings = null)
    {
        return run.Export<ExportWebsiteSchedulesWorkflow, WebsiteSchedulesResult>(
            workflows,
            WebsiteExportRequest.Create(
                "export website-schedules",
                destination,
                resultArgs),
            cancellationToken);
    }
}

public sealed class ExportWebsiteSchedulesWorkflow(
    ResolvedSettings settings,
    Schedule schedule,
    LatestPeriodFilteredScheduleProvider latestPeriod,
    ISlugProvider slugs)
    : IExportWorkflow<WebsiteSchedulesResult>
{
    public async Task Run(ExportRun<WebsiteSchedulesResult> export, CancellationToken cancellationToken)
    {
        var slugByTeacher = await slugs.SlugMap(cancellationToken);
        WebsiteArtifacts.ValidateNames(slugByTeacher.Values.Select(ArtifactName));
        var teacherless = latestPeriod.Get()
            .EnumerateWeeklyLessons()
            .Count(x => !x.Lesson.Teachers.Any());
        if (teacherless > 0)
        {
            export.Warnings.Add($"The website schedule export omits {teacherless} weekly lessons with no teacher.");
        }

        var artifacts = new WebsiteArtifacts<WebsiteSchedulesResult>(export);
        await AddTeachers(
            artifacts,
            slugByTeacher,
            export,
            cancellationToken);

        await export.Artifacts.Open(settings, cancellationToken);
        await artifacts.Publish(
            zipName: "orar.zip",
            noFilesWarning: "No website schedule files were generated.",
            cancellationToken);
        await export.Artifacts.Complete(cancellationToken);
    }

    private async Task AddTeachers(
        WebsiteArtifacts<WebsiteSchedulesResult> artifacts,
        TeacherSlugMap slugByTeacher,
        ExportRun<WebsiteSchedulesResult> export,
        CancellationToken cancellationToken)
    {
        var displays = new WebsiteJsonScheduleHelper.Services
        {
            ParityDisplay = new(),
            LessonTypeDisplay = new(),
        };
        var grouping = schedule.TeacherGrouping(FilterHelper.Builder()
            .WithLatestPeriod(schedule));
        foreach (var (teacher, teacherSchedule) in grouping.Filter(schedule))
        {
            cancellationToken.ThrowIfCancellationRequested();
            var name = new Name(teacher.Item.PersonName.AsNameFields());
            if (!slugByTeacher.TryGetValue(name, out var slug))
            {
                export.Result.MissingSlugs.Add(name.ToString());
                export.Warnings.Add($"No slug for '{name}'.");
                continue;
            }

            var model = WebsiteJsonScheduleHelper.CreateSerializationModel(teacherSchedule, displays);
            if (model.ScheduleDaysDto.IsEmpty)
            {
                export.Result.OmittedEmpty.Add(name.ToString());
                export.Warnings.Add($"Teacher '{name}' has no website schedule entries and is omitted.");
                continue;
            }

            using var buffer = new MemoryStream();
            await WebsiteJsonScheduleHelper.Serialize(
                model,
                buffer,
                cancellationToken);
            artifacts.Add(ArtifactName(slug), buffer.ToArray());
        }
    }

    private static string ArtifactName(string slug) => $"{slug}.json";
}
