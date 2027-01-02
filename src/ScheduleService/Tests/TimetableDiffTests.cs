using System.Collections.Immutable;
using System.Globalization;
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

        var changes = Compare(before: [Algebra], after: [copy]);

        Assert.Empty(changes);
    }

    [Fact]
    public void AMovedLessonIsOneModification()
    {
        var moved = Algebra with
        {
            Day = DayOfWeek.Friday,
            Room = "401/4",
        };

        var changes = Compare(before: [Algebra], after: [moved]);

        var change = Assert.Single(changes);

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

        var changes = Compare(before: [Algebra, second], after: [movedSecond, Algebra]);

        var change = Assert.Single(changes);

        AssertSame(expected: second, actual: change.Before);
        AssertSame(expected: movedSecond, actual: change.After);
    }

    [Fact]
    public void AnotherTimeIsASmallerChangeThanAnotherRoomAndTeacher()
    {
        var inAnotherSlot = Algebra with
        {
            Slot = 3,
            Start = new(hour: 11, minute: 30),
            End = new(hour: 13, minute: 0),
        };
        var byAnother = Algebra with
        {
            Teachers = ["B. Rusu"],
            Room = "401/4",
        };

        var changes = Compare(before: [Algebra], after: [byAnother, inAnotherSlot]);

        var modified = Assert.Single(changes, change => change.Kind == LessonChangeKind.Modified);
        AssertSame(expected: inAnotherSlot, actual: modified.After);
    }

    [Fact]
    public void AWeeklyLessonDoesNotBecomeOneWithADate()
    {
        var dated = Algebra with
        {
            Date = new(year: 2026, month: 10, day: 26),
            Parity = null,
        };

        var changes = Compare(before: [Algebra], after: [dated]);

        Assert.DoesNotContain(changes, change => change.Kind == LessonChangeKind.Modified);
    }

    [Theory]
    [InlineData(8, "11:00")]
    [InlineData(21, "23:59")]
    public void AnExamEndsOnTheDayItStarts(int startHour, string expected)
    {
        var exam = Algebra with
        {
            Start = new(hour: startHour, minute: 0),
            End = null,
        };

        Assert.Equal(expected: TimeOnly.Parse(expected, CultureInfo.InvariantCulture), actual: exam.LikelyEnd);
    }

    private static void AssertSame(TimetableLesson expected, TimetableLesson? actual)
    {
        Assert.NotNull(actual);
        var expectedFields = LessonFields.Describe(expected);
        var actualFields = LessonFields.Describe(actual);
        Assert.Equal(expected: expectedFields, actual: actualFields);
    }

    [Fact]
    public void ANewGroupOfStudentsIsAModification()
    {
        var shared = Algebra with
        {
            Attendance = [new("IA2401", []), new("IA2402", [])],
        };

        var changes = Compare(before: [Algebra], after: [shared]);

        var change = Assert.Single(changes);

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

        var changes = Compare(before: [Algebra], after: [geometry, ofOthers]);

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

        string firstId = IdOf(first, Algebra);
        string lastId = IdOf(third, byAnother);
        Assert.Equal(expected: firstId, actual: lastId);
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

        string firstId = IdOf(first, Algebra);
        string movedId = IdOf(third, moved);
        string newId = IdOf(third, Algebra);
        Assert.Equal(expected: firstId, actual: movedId);
        Assert.NotEqual(expected: firstId, actual: newId);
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

        string idBefore = IdOf(before, Algebra);
        string idAfter = IdOf(after, Algebra);
        Assert.NotEqual(expected: idBefore, actual: idAfter);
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
