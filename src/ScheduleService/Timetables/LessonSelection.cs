using System.Collections.Immutable;
using ScheduleLib.Dates;

namespace ScheduleService.Timetables;

/// <summary>
/// The lessons that a request is about: those of a group, those of a teacher, those that both share,
/// or all.
/// </summary>
public sealed class LessonSelection
{
    private readonly TimetableIndex _index;

    public LessonSelection(
        TimetableIndex index,
        GroupSelection? group,
        IndexedTeacher? teacher)
    {
        _index = index;
        Group = group;
        Teacher = teacher;
    }

    public GroupSelection? Group { get; }
    public IndexedTeacher? Teacher { get; }

    /// <summary>The weekly lessons of a day, or of the whole week when <paramref name="day"/> is null.</summary>
    public IReadOnlyList<IndexedLesson> FindWeekly(DayOfWeek? day)
    {
        if (Group is { } group)
        {
            var groupLessons = Slice(group.Group.Lessons.Weekly, day);
            return Filter(group, groupLessons);
        }
        return [.. Slice(Lessons.Weekly, day)];
    }

    /// <summary>The lessons and exams of a date, or all that have one when <paramref name="date"/> is null.</summary>
    public IReadOnlyList<IndexedLesson> FindDated(DateOnly? date)
    {
        if (Group is { } group)
        {
            var groupLessons = Slice(group.Group.Lessons.Dated, date);
            return Filter(group, groupLessons);
        }
        return [.. Slice(Lessons.Dated, date)];
    }

    /// <summary>The teaching periods of the selected group, or else of every group.</summary>
    public ImmutableArray<SemesterDateRange> TeachingPeriods => Group?.Group.TeachingPeriods ?? _index.TeachingPeriods;

    /// <summary>The exam periods of the selected group, or else of every group.</summary>
    public ImmutableArray<SemesterDateRange> ExamPeriods => Group?.Group.Group.ExamPeriods ?? _index.ExamPeriods;

    /// <summary>The teaching periods of the selected group, or else of the groups that attend.</summary>
    public ImmutableArray<SemesterDateRange> TeachingPeriodsOf(IndexedLesson lesson)
    {
        return Group?.Group.TeachingPeriods ?? lesson.TeachingPeriods;
    }

    /// <summary>Groups of the selected lessons that are on no date, because the semester's aren't known.</summary>
    public ImmutableArray<string> GroupsWithoutTeachingDates
    {
        get
        {
            var groups = FindWeekly(day: null)
                .Where(lesson => lesson.TeachingPeriods.IsEmpty)
                .SelectMany(lesson => lesson.Lesson.Attendance)
                .Select(attendance => attendance.Group)
                .Distinct()
                .Order(StringComparer.Ordinal);
            return [.. groups];
        }
    }

    /// <summary>Separates the cached answers of different selections.</summary>
    public string CacheKey
    {
        get
        {
            var options = string.Join('|', Group?.SelectedOptions ?? []);
            return $"{Group?.Group.Group.Name}:{options}:{Teacher?.Name}";
        }
    }

    private LessonSchedule<IndexedLesson> Lessons => Teacher?.Lessons ?? _index.Lessons;

    private List<IndexedLesson> Filter(GroupSelection group, ReadOnlySpan<GroupLesson> lessons)
    {
        var found = new List<IndexedLesson>();
        foreach (var lesson in lessons)
        {
            if (!group.Includes(lesson))
            {
                continue;
            }
            if (Teacher is { } teacher
                && !lesson.Lesson.Lesson.Teachers.Contains(teacher.Name))
            {
                continue;
            }
            found.Add(lesson.Lesson);
        }
        return found;
    }

    private static ReadOnlySpan<T> Slice<T>(WeekIndex<T> lessons, DayOfWeek? day)
    {
        if (day is { } requested)
        {
            return lessons.On(requested);
        }
        return lessons.Week;
    }

    private static ReadOnlySpan<T> Slice<T>(DateIndex<T> lessons, DateOnly? date)
    {
        if (date is { } requested)
        {
            return lessons.On(requested);
        }
        return lessons.All;
    }
}
