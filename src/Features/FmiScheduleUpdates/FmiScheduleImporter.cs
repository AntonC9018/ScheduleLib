using System.Collections.Immutable;
using FmiWebsiteInterop;
using ScheduleLib;
using ScheduleLib.Builders;
using ScheduleLib.Import.Pdf;
using ScheduleLib.Parsing;
using ScheduleLib.Parsing.CourseName;
using ScheduleLib.Parsing.GroupParser;
using ScheduleLib.ScheduleDefaults;

namespace FmiScheduleUpdates;

/// <param name="SourceConflicts">
/// The lesson overlaps of the source, which the schedule keeps as they are. Null when it has none.
/// </param>
public sealed record ImportedFmiSchedule(
    Schedule Schedule,
    LessonTimeConfig TimeConfig,
    IReadOnlyList<PdfScheduleCell> Cells,
    string? SourceConflicts)
{
    /// <summary>The lessons and exams of <see cref="ScheduleUpdate.DatedSources"/>.</summary>
    public ImmutableArray<DatedLesson> DatedLessons { get; init; } = [];

    /// <summary>What <see cref="DatedLessons"/> is missing.</summary>
    public ImmutableArray<UnreadEntry> Unread { get; init; } = [];
}

/// <summary>Builds the schedule that the PDFs of an update describe together.</summary>
public static class FmiScheduleImporter
{
    /// <param name="update">The complete set of PDFs and the day on which they take effect.</param>
    /// <param name="strict">Rejects overlapping lessons instead of reporting them.</param>
    /// <param name="cancellationToken">Checked before each PDF is read.</param>
    public static ImportedFmiSchedule Import(
        ScheduleUpdate update,
        bool strict,
        CancellationToken cancellationToken)
    {
        var start = update.PeriodStart;
        var cells = ReadCells(
            update.Downloads,
            start,
            cancellationToken);
        if (cells.Count == 0)
        {
            throw new FmiScheduleHasNoCellsException();
        }

        var courseNames = update.DatedSources.Any(source => source.Kind == DatedSourceKind.Exams)
            ? ExamCourseNames.Unifier
            : Config.CourseNameUnifier;
        var context = CreateContext(StudyYearOf(start), courseNames);
        var cohorts = new ElectiveCohorts(context, cells);
        context.Schedule.ImplicitSplitConfig = cohorts.SplitConfig;
        context.SetPeriod(new()
        {
            StartDate = start,
        });
        PdfScheduleImporter.Import(
            context,
            cells,
            cohorts.Add);
        AddGroups();
        var dated = new DatedLessonImporter(context);
        foreach (var source in update.DatedSources)
        {
            cancellationToken.ThrowIfCancellationRequested();
            dated.Import(source);
        }

        string? sourceConflicts = null;
        Schedule schedule;
        try
        {
            schedule = context.Schedule.Build();
        }
        catch (OverlappingLessonsException e) when (!strict)
        {
            // A source import must preserve conflicts rather than silently change lesson
            // times or membership. All other model validation still runs on the retry.
            sourceConflicts = e.Message;
            context.Schedule.OverlapValidationConfig = null;
            schedule = context.Schedule.Build();
        }
        return new(
            schedule,
            context.TimeConfig,
            cells,
            sourceConflicts)
        {
            DatedLessons = dated.Lessons,
            Unread = dated.Unread,
        };

        void AddGroups()
        {
            var groups = ReadCells(
                    update.GroupSources,
                    start,
                    cancellationToken)
                .SelectMany(cell => cell.Groups)
                .Distinct();
            foreach (var group in groups)
            {
                _ = context.Schedule.Group(group);
            }
        }
    }

    private static List<PdfScheduleCell> ReadCells(
        IReadOnlyList<FmiScheduleDownload> downloads,
        DateOnly periodStart,
        CancellationToken cancellationToken)
    {
        var parityRepairs = Config.PdfParityRepairsForPeriod(periodStart);
        var cells = new List<PdfScheduleCell>();
        foreach (var source in downloads)
        {
            cancellationToken.ThrowIfCancellationRequested();
            using var pdf = new MemoryStream(source.Content, writable: false);
            string sourceName = $"orar{source.Link.Year}.pdf";
            cells.AddRange(PdfScheduleImporter.Read(
                pdf,
                sourceName,
                parityRepairs));
        }
        return cells;
    }

    private static ScheduleImportContext CreateContext(StudyYear studyYear, CourseNameUnifierConfig courseNames)
    {
        var context = ScheduleImportContext.Create(new()
        {
            DayNameProvider = new(),
            CourseNameUnifierConfig = courseNames,
            ParserFactory = new(new()
            {
                ProcessSpacesCourseName = Config.WhiteSpaceActionCourseName,
            }),
            SpecializationRegistry = Config.SpecializationRegistry,
        });
        context.Schedule.GroupParseContext = GroupParseContext.Create(new()
        {
            CurrentStudyYear = studyYear,
            GroupLabelsThatAreMaster = Config.GroupLabelsThatAreMaster,
        });
        var remappings = Remappings.Create(Config.ConfigureRemappings);
        context.Schedule.UseRemappings(remappings);
        context.Schedule.OverlapValidationConfig = new()
        {
            StudyYear = studyYear,
        };
        return context;
    }

    private static StudyYear StudyYearOf(DateOnly date)
    {
        if (date.Month >= 8)
        {
            return new(date.Year);
        }
        return new(date.Year - 1);
    }
}
