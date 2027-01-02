using System.Collections.Immutable;
using ScheduleLib;
using ScheduleService.Timetables;
using ScheduleService.Updates;

namespace ScheduleService.Tests;

public sealed class TimetableDiffTests
{
    private static readonly TimetableLesson Algebra = new()
    {
        Id = "",
        Date = null,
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
        var earlier = Create(before);
        var later = LessonIdentity.Keep(before: earlier, after: Create(after));
        return TimetableDiff.Compare(before: earlier, after: later);
    }

    private static Timetable Create(params TimetableLesson[] lessons)
    {
        return new()
        {
            Term = ImportedFixture.Term,
            Groups = [],
            Teachers = [],
            Lessons = LessonIds.AssignAll(ImportedFixture.Term, lessons),
        };
    }

    private static string IdOf(Timetable timetable, TimetableLesson described)
    {
        return timetable.Lessons
            .Single(lesson => LessonFields.Describe(lesson) == LessonFields.Describe(described))
            .Id;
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
        AssertSame(expected: Algebra, actual: change.Before);
        AssertSame(expected: moved, actual: change.After);
        Assert.Equal(expected: change.Before!.Id, actual: change.After!.Id);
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

        AssertSame(expected: second, actual: change.Before);
        AssertSame(expected: movedSecond, actual: change.After);
    }

    private static void AssertSame(TimetableLesson expected, TimetableLesson? actual)
    {
        Assert.NotNull(actual);
        Assert.Equal(expected: LessonFields.Describe(expected), actual: LessonFields.Describe(actual));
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
    public void AMovedLessonKeepsItsIdOverManyVersions()
    {
        var first = Create(Algebra);
        var atNoon = Algebra with
        {
            Slot = 3,
            Start = new(hour: 11, minute: 30),
            End = new(hour: 13, minute: 0),
        };
        var byAnother = atNoon with
        {
            Teachers = ["B. Rusu"],
        };

        var second = LessonIdentity.Keep(before: first, after: Create(atNoon));
        var third = LessonIdentity.Keep(before: second, after: Create(byAnother));

        Assert.Equal(expected: IdOf(first, Algebra), actual: IdOf(third, byAnother));
    }

    [Fact]
    public void ANewLessonDoesNotTakeTheIdOfAMovedOne()
    {
        var first = Create(Algebra);
        var moved = Algebra with
        {
            Day = DayOfWeek.Friday,
        };
        var second = LessonIdentity.Keep(before: first, after: Create(moved));

        // The new lesson stands where the moved one was, so it reads the same as that did.
        var third = LessonIdentity.Keep(before: second, after: Create(Algebra, moved));

        Assert.Equal(expected: IdOf(first, Algebra), actual: IdOf(third, moved));
        Assert.NotEqual(expected: IdOf(first, Algebra), actual: IdOf(third, Algebra));
    }

    [Fact]
    public void OtherLessonsAreNotTouchedByAnInsertion()
    {
        var before = ImportedFixture.FirstProjection;
        var reordered = before with
        {
            Lessons = LessonIds.AssignAll(before.Term, [Algebra, .. before.Lessons.Reverse()]),
        };

        var after = LessonIdentity.Keep(before: before, after: reordered);

        var change = Assert.Single(TimetableDiff.Compare(before: before, after: after));
        Assert.Equal(expected: LessonChangeKind.Added, actual: change.Kind);
        AssertSame(expected: Algebra, actual: change.After);
    }

    [Fact]
    public void AnotherSemesterStartsWithItsOwnIds()
    {
        var before = Create(Algebra);
        var nextTerm = new Term(2026, ScheduleLib.Dates.Semester.Sem2);
        var next = before with
        {
            Term = nextTerm,
            Lessons = LessonIds.AssignAll(nextTerm, [Algebra]),
        };

        var after = LessonIdentity.Keep(before: before, after: next);

        Assert.NotEqual(expected: IdOf(before, Algebra), actual: IdOf(after, Algebra));
    }

    [Fact]
    public void IdsAreUniqueInTheRealTimetables()
    {
        var before = ImportedFixture.FirstProjection;
        var after = LessonIdentity.Keep(before: before, after: ImportedFixture.SecondProjection);

        Assert.Distinct(before.Lessons.Select(lesson => lesson.Id));
        Assert.Distinct(after.Lessons.Select(lesson => lesson.Id));
    }

    [Fact]
    public void ApplyingTheChangesGivesTheNewTimetable()
    {
        var before = ImportedFixture.FirstProjection;
        var after = LessonIdentity.Keep(before: before, after: ImportedFixture.SecondProjection);

        var changes = TimetableDiff.Compare(before: before, after: after);

        Assert.NotEmpty(changes);
        Assert.Contains(changes, change => change.Kind == LessonChangeKind.Modified);
        var removed = changes.Select(change => change.Before)
            .OfType<TimetableLesson>()
            .Select(lesson => lesson.Id)
            .ToHashSet();
        var result = before.Lessons.Where(lesson => !removed.Contains(lesson.Id))
            .Concat(changes.Select(change => change.After)
                .OfType<TimetableLesson>())
            .Select(DescribeWithId)
            .Order(StringComparer.Ordinal);
        var expected = after.Lessons.Select(DescribeWithId)
            .Order(StringComparer.Ordinal);
        Assert.Equal(expected: expected, actual: result);

        static string DescribeWithId(TimetableLesson lesson)
        {
            return $"{lesson.Id}\n{LessonFields.Describe(lesson)}";
        }
    }
}
