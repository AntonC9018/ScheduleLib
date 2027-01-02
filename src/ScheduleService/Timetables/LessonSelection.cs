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

    /// <summary>The lessons of a day, or of the whole week when <paramref name="day"/> is null.</summary>
    public IReadOnlyList<IndexedLesson> Find(DayOfWeek? day)
    {
        if (Group is { } group)
        {
            return Find(group, day);
        }
        return [.. Slice(Teacher?.Lessons ?? _index.Lessons, day)];
    }

    /// <summary>The teaching dates of the selected group, or else of every group.</summary>
    public ImmutableArray<SemesterDateRange> TeachingDates
    {
        get
        {
            if (Group is { } group)
            {
                return [group.Group.TeachingDates];
            }
            return _index.TeachingDates;
        }
    }

    /// <summary>The teaching dates of the selected group, or else of the groups that attend.</summary>
    public ImmutableArray<SemesterDateRange> TeachingDatesOf(IndexedLesson lesson)
    {
        if (Group is { } group)
        {
            return [group.Group.TeachingDates];
        }
        return lesson.TeachingDates;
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

    private List<IndexedLesson> Find(GroupSelection group, DayOfWeek? day)
    {
        var found = new List<IndexedLesson>();
        foreach (var lesson in Slice(group.Group.Lessons, day))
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
}
