using System.Collections.Frozen;
using System.Collections.Immutable;

namespace ScheduleService.Timetables;

/// <summary>Lessons with direct access to each day of the week and to each date.</summary>
public sealed class LessonSchedule<T>
{
    /// <param name="items">In the order of the timetable.</param>
    /// <param name="lessonOf">The lesson of an item.</param>
    public LessonSchedule(IEnumerable<T> items, Func<T, TimetableLesson> lessonOf)
    {
        var byKind = items.ToLookup(
            keySelector: item => lessonOf(item).Date is null,
            elementSelector: item => item);
        ImmutableArray<T> weekly = [.. byKind[true]];
        ImmutableArray<T> dated = [.. byKind[false]];
        Weekly = new(weekly, item => lessonOf(item).Day);
        Dated = new(dated, item => lessonOf(item).Date!.Value);
    }

    public WeekIndex<T> Weekly { get; }
    public DateIndex<T> Dated { get; }
}

/// <summary>Items with direct access to each date.</summary>
public sealed class DateIndex<T>
{
    private readonly ImmutableArray<T> _items;
    private readonly FrozenDictionary<DateOnly, ImmutableArray<T>> _byDate;

    public DateIndex(ImmutableArray<T> items, Func<T, DateOnly> dateOf)
    {
        _items = items;
        _byDate = items.GroupBy(dateOf)
            .ToFrozenDictionary(
                keySelector: sameDate => sameDate.Key,
                elementSelector: sameDate => sameDate.ToImmutableArray());
    }

    public ReadOnlySpan<T> All => _items.AsSpan();

    public ReadOnlySpan<T> On(DateOnly date)
    {
        if (_byDate.TryGetValue(date, out var items))
        {
            return items.AsSpan();
        }
        return [];
    }
}
