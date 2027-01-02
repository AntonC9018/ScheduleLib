using FmiScheduleUpdates;
using ScheduleLib.Dates;
using ScheduleService.Timetables;
using ScheduleService.Updates;

namespace ScheduleService.Tests;

/// <summary>Both versions of the real timetables of autumn 2026, imported once for all tests.</summary>
internal static class ImportedFixture
{
    public static Term Term { get; } = new(2026, Semester.Sem1);

    private static readonly Lazy<ImportedFmiSchedule> FirstSchedule = new(() => Import(FakeWebsite.FirstVersion));

    private static readonly Lazy<Timetable> SecondTimetable = new(() =>
    {
        var imported = Import(FakeWebsite.SecondVersion);
        return TimetableProjection.Create(imported, Term);
    });

    private static readonly Lazy<Timetable> FirstTimetable = new(() => TimetableProjection.Create(First, Term));

    public static ImportedFmiSchedule First => FirstSchedule.Value;
    public static Timetable FirstProjection => FirstTimetable.Value;
    public static Timetable SecondProjection => SecondTimetable.Value;

    private static ImportedFmiSchedule Import(string version)
    {
        var selection = SourceSelection.Select(
            FakeWebsite.Download(version),
            today: new(
                year: 2026,
                month: 10,
                day: 1));
        return FmiScheduleImporter.Import(
            new(
                selection.PeriodStart,
                selection.Downloads,
                selection.Sources),
            strict: false,
            CancellationToken.None);
    }
}
