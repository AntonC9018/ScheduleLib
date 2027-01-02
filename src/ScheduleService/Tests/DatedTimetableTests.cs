using ScheduleLib;
using ScheduleLib.Dates;
using ScheduleService.Api;
using ScheduleService.Timetables;

namespace ScheduleService.Tests;

/// <summary>The published timetables of part-time groups and of the exams.</summary>
public sealed class DatedTimetableTests : IDisposable
{
    private readonly TestTempDirectory _data = new("schedule-service");

    public void Dispose()
    {
        _data.Dispose();
    }

    [Fact]
    public async Task PartTimeGroupsHaveTheLessonsOfTheirSheets()
    {
        await using var service = await StartAsync();

        var status = await service.GetAsync<StatusAnswer>("/api/v1/status");
        var group = await service.GetAsync<TimetableGroup>("/api/v1/groups/iafr2602");
        var day = await service.GetAsync<DayAnswer>("/api/v1/lessons/on/2026-10-26?group=IAFR2602");

        Assert.Empty(status.Problems);
        Assert.Null(day.WeekParity);
        var subgroups = Assert.Single(group.Choices);
        Assert.Equal(expected: "I, II", actual: string.Join(", ", subgroups.Options));
        var first = day.Lessons[0];
        Assert.Equal(expected: "HTML si CSS. de progr.", actual: first.Course);
        Assert.Equal(expected: new(hour: 15, minute: 0), actual: first.Start);
        Assert.Equal(expected: "J. Isac", actual: Assert.Single(first.Teachers));
        Assert.Equal(expected: "122/4", actual: first.Room);
        Assert.Equal(
            expected: ["IAFR2601", "IAFR2602", "IȘEFR2601"],
            actual: first.Attendance.Select(attendance => attendance.Group));
    }

    [Fact]
    public async Task AStudentSeesTheExamsOfTheirOptions()
    {
        await using var service = await StartAsync();

        var all = await service.GetAsync<LessonsAnswer>("/api/v1/exams?group=DJ2603");
        var beginner = await service.GetAsync<LessonsAnswer>(
            "/api/v1/exams?group=DJ2603&option=ro&option=începători");
        var advanced = await service.GetAsync<LessonsAnswer>(
            "/api/v1/exams?group=DJ2603&option=ro&option=nuîncepători");

        Assert.All(all.Lessons, exam => Assert.Equal(expected: LessonType.Exam, actual: exam.Type));
        Assert.Equal(
            expected:
            [
                "12-15 11:00 Limba straina",
                "12-18 11:00 Designul narativ pentru jocuri",
                "12-21 08:00 Grafică și animație 2D",
                "12-24 11:00 Visual scripting p/u dezvoltarea jocurilor",
                "12-27 08:00 Proiectarea jocurilor video",
                "12-30 08:00 Fundamentele programării",
            ],
            actual: Describe(advanced));
        Assert.Equal(
            expected: ["12-15 08:00 Limba straina", .. Describe(advanced).Skip(1)],
            actual: Describe(beginner));
        Assert.Contains(all.Lessons, exam => !advanced.Lessons.Contains(exam, SameId.Instance));

        static IEnumerable<string> Describe(LessonsAnswer exams)
        {
            return exams.Lessons.Select(exam => $"{exam.Date:MM-dd} {exam.Start:HH:mm} {exam.Course}");
        }
    }

    [Fact]
    public async Task EveryExamIsInACourseThatItsGroupHas()
    {
        await using var service = await StartAsync();

        var week = await service.GetAsync<LessonsAnswer>("/api/v1/lessons");
        var exams = await service.GetAsync<LessonsAnswer>("/api/v1/exams");

        var courses = week.Lessons.SelectMany(CoursesOfGroups)
            .ToHashSet();
        var unknown = exams.Lessons.Where(exam => exam.Date >= new DateOnly(year: 2026, month: 12, day: 15))
            .SelectMany(CoursesOfGroups)
            .Where(course => !course.Group.Contains("FR", StringComparison.Ordinal))
            .Where(course => !courses.Contains(course));
        Assert.Empty(unknown);

        static IEnumerable<(string Group, string Course)> CoursesOfGroups(TimetableLesson lesson)
        {
            return lesson.Attendance.Select(attendance => (attendance.Group, lesson.Course));
        }
    }

    [Fact]
    public async Task ExamsStayWhenTheNextSemesterOfAYearIsPublished()
    {
        var website = CreateWebsite();
        website.TeachingDates[2] = "18.01.2027 – 30.04.2027";
        await using var service = new RunningService(_data.Path, website);
        _ = service.Client;
        await service.WaitForCheckAsync();

        var status = await service.GetAsync<StatusAnswer>("/api/v1/status");
        var week = await service.GetAsync<LessonsAnswer>("/api/v1/lessons?group=I2401");
        var exams = await service.GetAsync<LessonsAnswer>("/api/v1/exams?group=I2401");
        var examsOfStudent = await service.GetAsync<LessonsAnswer>(
            "/api/v1/exams?group=I2401&option=Dezvoltarea aplicațiilor mobile");

        Assert.Empty(status.Problems);
        Assert.Empty(week.Lessons);
        Assert.NotEmpty(exams.Lessons);
        Assert.Equal(
            expected: exams.Lessons.Select(exam => exam.Id),
            actual: examsOfStudent.Lessons.Select(exam => exam.Id));
    }

    [Fact]
    public async Task FilesThatCannotBeReadDoNotTakeTheWeeklyLessons()
    {
        var website = CreateWebsite();
        website.DatedContent = "<html>Sign in</html>"u8.ToArray();
        await using var service = new RunningService(_data.Path, website);
        _ = service.Client;
        await service.WaitForCheckAsync();

        var status = await service.GetAsync<StatusAnswer>("/api/v1/status");

        Assert.Equal(expected: 4, actual: status.Problems.Length);
        Assert.Equal(expected: ImportedFixture.FirstProjection.Lessons.Length, actual: status.LessonCount);
    }

    [Fact]
    public async Task TheLastCopyOfAFileIsUsedWhenItCannotBeDownloaded()
    {
        int lessonCount;
        await using (var service = await StartAsync())
        {
            var status = await service.GetAsync<StatusAnswer>("/api/v1/status");
            lessonCount = status.LessonCount;
        }

        var unusedCopy = Path.Combine(
            _data.Path,
            path2: "sources",
            path3: "of an older file");
        await File.WriteAllTextAsync(path: unusedCopy, contents: "");

        var website = CreateWebsite();
        website.DatedContent = "<html>Sign in</html>"u8.ToArray();
        await using var restarted = new RunningService(_data.Path, website);
        _ = restarted.Client;
        await restarted.WaitForCheckAsync();

        var later = await restarted.GetAsync<StatusAnswer>("/api/v1/status");
        Assert.All(later.Problems, problem => Assert.EndsWith(expectedEndString: "the last copy is used.", actualString: problem));
        Assert.Equal(expected: 4, actual: later.Problems.Length);
        Assert.Equal(expected: lessonCount, actual: later.LessonCount);
        Assert.False(File.Exists(unusedCopy));
    }

    [Theory]
    [InlineData("group=IA2401&option=Dezvoltarea aplicațiilor mobile&option=Securitatea rețelelor")]
    [InlineData("group=IAFR2602&option=II")]
    [InlineData("teacher=L. Prepelita")]
    public async Task TheDatesHaveTheLessonsOfEachDay(string selection)
    {
        await using var service = await StartAsync();
        var expected = new List<string>();
        var end = new DateOnly(year: 2027, month: 2, day: 1);
        for (var date = new DateOnly(year: 2026, month: 9, day: 1); date < end; date = date.AddDays(1))
        {
            var day = await service.GetAsync<DayAnswer>($"/api/v1/lessons/on/{date:yyyy-MM-dd}?{selection}");
            if (!day.Lessons.IsEmpty)
            {
                var ids = day.Lessons.Select(lesson => lesson.Id);
                expected.Add(Describe(date, day.WeekParity, ids));
            }
        }

        var answer = await service.GetAsync<DatesAnswer>($"/api/v1/lessons/dates?{selection}");

        Assert.NotEmpty(expected);
        Assert.Equal(
            expected: expected,
            actual: answer.Dates.Select(day => Describe(day.Date, day.WeekParity, day.LessonIds)));
        Assert.All(answer.Dates, day => Assert.Equal(expected: day.Date.DayOfWeek, actual: day.Day));
        Assert.Equal(
            expected: answer.Dates.SelectMany(day => day.LessonIds)
                .Distinct(),
            actual: answer.Lessons.Select(lesson => lesson.Id));

        static string Describe(
            DateOnly date,
            Parity? weekParity,
            IEnumerable<string> lessonIds)
        {
            return $"{date:O} {weekParity} {string.Join(' ', lessonIds)}";
        }
    }

    private sealed class SameId : IEqualityComparer<TimetableLesson>
    {
        public static readonly SameId Instance = new();

        public bool Equals(TimetableLesson? x, TimetableLesson? y) => x?.Id == y?.Id;
        public int GetHashCode(TimetableLesson lesson) => lesson.Id.GetHashCode(StringComparison.Ordinal);
    }

    private static FakeWebsite CreateWebsite()
    {
        return new()
        {
            HasDatedTimetables = true,
        };
    }

    private async Task<RunningService> StartAsync()
    {
        var service = new RunningService(_data.Path, CreateWebsite());
        _ = service.Client;
        await service.WaitForCheckAsync();
        return service;
    }
}
