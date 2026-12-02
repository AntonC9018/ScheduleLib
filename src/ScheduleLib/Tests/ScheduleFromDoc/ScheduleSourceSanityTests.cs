using ScheduleLib;
using ScheduleLib.Dates;

namespace ScheduleFromDoc.Tests;

public sealed class ScheduleSourceSanityTests
{
    [Fact]
    public async Task Schedule2026Semester1MatchesReadableSnapshot()
    {
        await using var helper = new IntegrationTestHelper(2026, Semester.Sem1);

        await helper.InitializeSchedule();

        var schedule = helper.GetScheduleFromSourceOfTruth();
        await helper.ScheduleVerify(schedule, canonicalOrder: true);

        Assert.NotEmpty(schedule.WeeklyLessons);
        var dual = helper.GetScheduleFromSourceOfTruth()
            .EnumerateGroups()
            .Where(group => group.Item.AttendanceMode.IsDual())
            .ToArray();
        Assert.Equal(
            expected: new[]
            {
                "DU-IA2501",
                "DU-IA2601",
            },
            actual: dual.Select(group => group.Item.Name)
                .Order(StringComparer.Ordinal)
                .ToArray());
        Assert.All(dual, group => Assert.Equal(expected: AttendanceMode.DualZi, actual: group.Item.AttendanceMode));

        var period0Id = new PeriodId(0);
        var period0FridaySaturdayLessons = schedule.WeeklyLessons
            .Where(lesson => lesson.Date.Period == period0Id)
            .Where(lesson => lesson.Date.DayOfWeek is DayOfWeek.Friday or DayOfWeek.Saturday)
            .ToArray();

        bool HasPeriod0Audience(string courseFragment, DayOfWeek day, params string[] expectedGroups)
        {
            foreach (var lesson in period0FridaySaturdayLessons)
            {
                if (lesson.Date.DayOfWeek != day)
                {
                    continue;
                }

                var courseName = schedule.Get(lesson.Base.Data.Course).FullName;
                if (!courseName.Contains(courseFragment, StringComparison.OrdinalIgnoreCase))
                {
                    continue;
                }

                var groupNames = lesson.Base.Data.Groups
                    .Select(id => schedule.Get(id).Name)
                    .Order(StringComparer.Ordinal)
                    .ToArray();
                if (groupNames.SequenceEqual(expectedGroups, StringComparer.Ordinal))
                {
                    return true;
                }
            }

            return false;
        }

        Assert.True(
            HasPeriod0Audience(
                courseFragment: "Securitatea aplicațiilor web și mobile",
                day: DayOfWeek.Friday,
                "IA2401",
                "IA2402"),
            userMessage: "Period 0 Friday SAWM must include IA2402 from the double-wide grid column.");
        Assert.True(
            HasPeriod0Audience(
                courseFragment: "Securitatea rețelelor",
                day: DayOfWeek.Saturday,
                "I2401",
                "IA2401",
                "IA2402"),
            userMessage: "Period 0 Saturday Securitatea rețelelor must include IA2402.");
        Assert.True(
            HasPeriod0Audience(
                courseFragment: "Dezvoltarea de aplicații server-side",
                day: DayOfWeek.Saturday,
                "IA2401",
                "IA2402"),
            userMessage: "Period 0 Saturday Server-side must include IA2402.");
    }
}
