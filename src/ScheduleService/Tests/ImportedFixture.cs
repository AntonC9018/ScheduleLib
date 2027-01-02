using FmiScheduleUpdates;
using FmiWebsiteInterop;
using ScheduleLib.Dates;
using ScheduleService.Timetables;
using ScheduleService.Updates;

namespace ScheduleService.Tests;

/// <summary>Both versions of the real timetables of autumn 2026, imported once for all tests.</summary>
internal static class ImportedFixture
{
    private static readonly DateOnly Today = new(
        year: 2026,
        month: 10,
        day: 1);

    private static readonly SourceSelection Selection = SourceSelection.Select(FakeWebsite.ReadPage(), Today);
    private static readonly Lazy<ImportedFmiSchedule> FirstSchedule = new(() => Import(FakeWebsite.FirstVersion, Selection));

    private static readonly Lazy<Timetable> SecondTimetable = new(() =>
    {
        var imported = Import(FakeWebsite.SecondVersion, Selection);
        return Project(imported, Selection);
    });

    private static readonly Lazy<Timetable> FirstTimetable = new(() => Project(First, Selection));

    public static Term Term { get; } = new(2026, Semester.Sem1);
    public static ImportedFmiSchedule First => FirstSchedule.Value;
    public static Timetable FirstProjection => FirstTimetable.Value;
    public static Timetable SecondProjection => SecondTimetable.Value;

    public static Timetable ProjectOnly(Func<FmiScheduleLink, bool> isPublished)
    {
        var selection = Selection with
        {
            Lessons = [.. Selection.Lessons.Where(isPublished)],
        };
        var imported = Import(FakeWebsite.FirstVersion, selection);
        return Project(imported, selection);
    }

    private static Timetable Project(ImportedFmiSchedule imported, SourceSelection selection)
    {
        return TimetableProjection.Create(
            imported,
            selection.Term,
            selection.Periods);
    }

    private static ImportedFmiSchedule Import(string version, SourceSelection selection)
    {
        var downloads = FakeWebsite.Download(version, selection.Lessons);
        var request = new ScheduleUpdate(
            selection.PeriodStart,
            downloads,
            Sources: []);
        return FmiScheduleImporter.Import(
            request,
            strict: false,
            CancellationToken.None);
    }
}
