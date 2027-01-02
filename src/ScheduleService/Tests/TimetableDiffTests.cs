using System.Collections.Immutable;
using ScheduleLib;
using ScheduleService.Timetables;
using ScheduleService.Updates;

namespace ScheduleService.Tests;

public sealed class TimetableDiffTests
{
    private static readonly TimetableLesson Algebra = new()
    {
        Day = DayOfWeek.Monday,
        Slot = 1,
        Start = new(hour: 8, minute: 0),
        End = new(hour: 9, minute: 30),
        Parity = Parity.EveryWeek,
        Course = "Algebra",
        Type = LessonType.Curs,
        Teachers = ["A. Popa"],
        Room = "237/4",
        Attendance = [new("IA2401", [])],
    };

    private static ImmutableArray<LessonChange> Compare(TimetableLesson[] before, TimetableLesson[] after)
    {
        return TimetableDiff.Compare(Create(before), Create(after));

        static Timetable Create(TimetableLesson[] lessons)
        {
            return new()
            {
                Term = ImportedFixture.Term,
                Groups = [],
                Teachers = [],
                Lessons = [.. lessons],
            };
        }
    }

    [Fact]
    public void EqualTimetablesHaveNoChanges()
    {
        var copy = Algebra with
        {
            Teachers = [.. Algebra.Teachers],
            Attendance = [.. Algebra.Attendance],
        };

        Assert.Empty(Compare([Algebra], [copy]));
    }

    [Fact]
    public void AMovedLessonIsOneModification()
    {
        var moved = Algebra with
        {
            Day = DayOfWeek.Friday,
            Room = "401/4",
        };

        var change = Assert.Single(Compare([Algebra], [moved]));

        Assert.Equal(expected: LessonChangeKind.Modified, actual: change.Kind);
        Assert.Same(Algebra, change.Before);
        Assert.Same(moved, change.After);
        Assert.Equal<string>(expected: ["day", "room"], actual: change.ChangedFields);
    }

    [Fact]
    public void TheClosestLessonsArePaired()
    {
        var second = Algebra with
        {
            Day = DayOfWeek.Wednesday,
        };
        var movedSecond = second with
        {
            Slot = 3,
        };

        var change = Assert.Single(Compare([Algebra, second], [movedSecond, Algebra]));

        Assert.Same(second, change.Before);
        Assert.Same(movedSecond, change.After);
    }

    [Fact]
    public void ANewGroupOfStudentsIsAModification()
    {
        var shared = Algebra with
        {
            Attendance = [new("IA2401", []), new("IA2402", [])],
        };

        var change = Assert.Single(Compare([Algebra], [shared]));

        Assert.Equal<string>(expected: ["attendance"], actual: change.ChangedFields);
    }

    [Fact]
    public void LessonsOfOtherCoursesOrGroupsAreNotPaired()
    {
        var geometry = Algebra with
        {
            Course = "Geometrie",
        };
        var ofOthers = Algebra with
        {
            Attendance = [new("M2501", [])],
        };

        var changes = Compare([Algebra], [geometry, ofOthers]);

        Assert.Equal(
            expected: [LessonChangeKind.Added, LessonChangeKind.Removed, LessonChangeKind.Added],
            actual: changes.Select(change => change.Kind));
    }

    [Fact]
    public void ApplyingTheChangesGivesTheNewTimetable()
    {
        var before = ImportedFixture.FirstProjection;
        var after = ImportedFixture.SecondProjection;

        var changes = TimetableDiff.Compare(before, after);

        Assert.NotEmpty(changes);
        Assert.Contains(changes, change => change.Kind == LessonChangeKind.Modified);
        var removed = changes.Select(change => change.Before)
            .OfType<TimetableLesson>()
            .ToHashSet(ReferenceEqualityComparer.Instance);
        var result = before.Lessons.Where(lesson => !removed.Contains(lesson))
            .Concat(changes.Select(change => change.After)
                .OfType<TimetableLesson>())
            .Select(LessonFields.Describe)
            .Order(StringComparer.Ordinal);
        var expected = after.Lessons.Select(LessonFields.Describe)
            .Order(StringComparer.Ordinal);
        Assert.Equal(expected: expected, actual: result);
    }
}
