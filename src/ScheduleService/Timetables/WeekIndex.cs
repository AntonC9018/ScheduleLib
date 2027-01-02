using System.Collections.Immutable;

namespace ScheduleService.Timetables;

/// <summary>Items in the order of the week, with direct access to each day.</summary>
public sealed class WeekIndex<T>
{
    private readonly ImmutableArray<T> _items;
    private readonly int[] _dayStarts = new int[WeekDays.Count + 1];

    /// <param name="items">In the order of the week.</param>
    /// <param name="dayOf">The day of an item.</param>
    public WeekIndex(ImmutableArray<T> items, Func<T, DayOfWeek> dayOf)
    {
        _items = items;
        foreach (var item in items)
        {
            int day = dayOf(item)
                .FromMonday();
            _dayStarts[day + 1]++;
        }
        for (int day = 0; day < WeekDays.Count; day++)
        {
            _dayStarts[day + 1] += _dayStarts[day];
        }
    }

    public ReadOnlySpan<T> Week => _items.AsSpan();

    public ReadOnlySpan<T> On(DayOfWeek day)
    {
        int index = day.FromMonday();
        int start = _dayStarts[index];
        return Week[start.._dayStarts[index + 1]];
    }
}
