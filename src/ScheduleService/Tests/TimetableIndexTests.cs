using ScheduleLib;
using ScheduleLib.ScheduleDefaults;
using ScheduleService.Timetables;

namespace ScheduleService.Tests;

public sealed class TimetableIndexTests
{
    private readonly TimetableIndex _index = new(ImportedFixture.FirstProjection);

    /// <summary>The same students see the same lessons here and in the library's own filter.</summary>
    [Fact]
    public void EveryCombinationOfOptionsHasTheLessonsThatTheLibraryFinds()
    {
        var schedule = ImportedFixture.First.Schedule;
        int combinationCount = 0;
        foreach (var (groupId, partition) in schedule.GetGroupPartitionInfo(Config.SpecializationRegistry))
        {
            var group = _index.Group(schedule.Get(groupId).Name);
            foreach (var combination in partition.Combinations)
            {
                var expected = schedule.Filter(new()
                    {
                        GroupFilter = combination.ToGroupFilter(groupId),
                    })
                    .Lessons
                    .Select(lesson => schedule.Get(lesson).Weekly!.Value)
                    .Select(lesson => new WeeklyPlace(
                        lesson.Date.DayOfWeek,
                        lesson.Date.TimeSlot.Index + 1,
                        lesson.Date.Parity,
                        schedule.Get(lesson.Lesson.Course).FullName,
                        lesson.Lesson.Type,
                        lesson.Lesson.Room.IsValid
                            ? schedule.Get(lesson.Lesson.Room)
                            : null))
                    .ToHashSet();
                var selection = new LessonSelection(
                    _index,
                    group.Select(OptionsOf(combination)),
                    teacher: null);
                var actual = selection.FindWeekly(day: null)
                    .Select(lesson => WeeklyPlace.Of(lesson.Lesson))
                    .ToHashSet();
                Assert.Equal(expected: expected, actual: actual);
                combinationCount++;
            }
        }
        Assert.True(combinationCount > 50, $"Only {combinationCount} combinations were compared.");
    }

    private sealed record WeeklyPlace(
        DayOfWeek Day,
        int? Slot,
        Parity? Parity,
        string Course,
        LessonType Type,
        string? Room)
    {
        public static WeeklyPlace Of(TimetableLesson lesson)
        {
            return new(
                lesson.Day,
                lesson.Slot,
                lesson.Parity,
                lesson.Course,
                lesson.Type,
                lesson.Room);
        }
    }

    private static string[] OptionsOf(GroupCombination combination)
    {
        var subGroups = combination.SelectedSubGroups()
            .Select(subGroup => subGroup.Value!);
        var choices = combination.Choices.Options.Select(option => option.Value!);
        string[] specialization = combination.Specialization is { Value: { } value }
            ? [value]
            : [];
        return [.. subGroups, .. choices, .. specialization];
    }

    [Fact]
    public void EveryLessonIsFoundByItsGroupTeacherAndDay()
    {
        foreach (var lesson in _index.Timetable.Lessons)
        {
            foreach (var attendance in lesson.Attendance)
            {
                var lessons = _index.Group(attendance.Group)
                    .Lessons.Weekly.On(lesson.Day)
                    .ToArray();
                Assert.Contains(lessons, found => ReferenceEquals(found.Lesson.Lesson, lesson));
            }
            foreach (var teacher in lesson.Teachers)
            {
                var lessons = _index.Teacher(teacher)
                    .Lessons.Weekly.On(lesson.Day)
                    .ToArray();
                Assert.Contains(lessons, found => ReferenceEquals(found.Lesson, lesson));
            }
        }
    }

    [Theory]
    [InlineData("ia2401")]
    [InlineData("IA-2401")]
    [InlineData(" ia 2401 ")]
    public void GroupNamesAreFoundHoweverTheyAreWritten(string name)
    {
        var group = _index.Group(name);

        Assert.Equal(expected: "IA2401", actual: group.Group.Name);
    }

    [Theory]
    [InlineData("L. Prepeliță", "L. Prepeliță")]
    [InlineData("l prepelita", "L. Prepeliță")]
    [InlineData("curmanschii", "A. Curmanschii")]
    public void TeachersAreFoundByFullOrLastName(string name, string expected)
    {
        var teacher = _index.Teacher(name);

        Assert.Equal(expected: expected, actual: teacher.Name);
    }

    [Fact]
    public void TeachersWithTheSameLastNameAreNotGuessed()
    {
        var namesakes = _index.Timetable.Teachers
            .GroupBy(teacher => teacher.Split(' ')[^1])
            .First(group => group.Count() > 1);

        var exception = Assert.Throws<AmbiguousTeacherException>(() => _index.Teacher(namesakes.Key));

        Assert.Equal(expected: namesakes, actual: exception.Candidates);
    }

    [Fact]
    public void NamesThatDifferOnlyInSpellingAreToldApart()
    {
        var timetable = ImportedFixture.FirstProjection;
        var group = timetable.Groups[0] with
        {
            Name = "I2402",
        };
        var namesake = group with
        {
            Name = "I-2402",
        };
        var index = new TimetableIndex(timetable with
        {
            Groups = [group, namesake],
            Teachers = ["A. Râșcanu", "A. Rașcanu"],
            Lessons = [],
        });

        Assert.Equal(expected: "I-2402", actual: index.Group("I-2402").Group.Name);
        Assert.Equal(expected: "A. Rașcanu", actual: index.Teacher("A. Rașcanu").Name);
        var groups = Assert.Throws<AmbiguousGroupException>(() => index.Group("i 2402"));
        Assert.Equal<string>(expected: ["I2402", "I-2402"], actual: groups.Candidates);
        var teachers = Assert.Throws<AmbiguousTeacherException>(() => index.Teacher("a rascanu"));
        Assert.Equal<string>(expected: ["A. Râșcanu", "A. Rașcanu"], actual: teachers.Candidates);
    }

    [Fact]
    public void UnknownNamesAreRejected()
    {
        Assert.Throws<UnknownGroupException>(() => _index.Group("nobody"));
        Assert.Throws<UnknownTeacherException>(() => _index.Teacher("nobody"));
        var group = _index.Group("IA2401");
        Assert.Throws<UnknownOptionException>(() => group.Select(["nothing"]));
    }

    [Fact]
    public void SharedLessonsAreOneLesson()
    {
        var places = _index.Timetable.Lessons.Select(lesson => (
            lesson.Day,
            lesson.Slot,
            lesson.Parity,
            lesson.Course,
            lesson.Type,
            lesson.Room,
            Teachers: string.Join('|', lesson.Teachers)));

        Assert.Distinct(places);
        Assert.Contains(_index.Timetable.Lessons, lesson => lesson.Attendance.Length > 1);
    }
}
