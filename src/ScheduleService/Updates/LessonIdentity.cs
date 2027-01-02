using System.Collections.Immutable;
using ScheduleService.Timetables;

namespace ScheduleService.Updates;

/// <summary>
/// Recognizes the lessons of one version of a timetable in the next, so they keep their ids. A
/// lesson that moved to another time, room or teacher is the same lesson. Where a lesson stands
/// in the timetable doesn't matter. A weekly lesson never becomes one with a date.
/// </summary>
public static class LessonIdentity
{
    /// <summary>The later timetable with the ids of the earlier one on the lessons that both have.</summary>
    public static Timetable Keep(Timetable before, Timetable after)
    {
        if (before.Term != after.Term)
        {
            return after;
        }

        var matching = new Matching(before: before.Lessons, after: after.Lessons);
        matching.PairUnchanged();
        matching.Pair(SameStudents);
        matching.Pair(lesson => $"{IsWeekly(lesson)}|{lesson.Course}|{lesson.Type}");
        matching.Pair(lesson => $"{lesson.Course}|{lesson.Date}|{lesson.Day}|{lesson.Start}");

        var newIds = new LessonIds(after.Term, taken: before.Lessons.Select(lesson => lesson.Id));
        return after with
        {
            Lessons = [.. after.Lessons.Select(KeepId)],
        };

        TimetableLesson KeepId(TimetableLesson lesson)
        {
            if (matching.FindEarlier(lesson) is { } earlier)
            {
                return lesson with
                {
                    Id = earlier.Id,
                };
            }
            return newIds.Assign(lesson);
        }
    }

    private static string SameStudents(TimetableLesson lesson)
    {
        var attendance = LessonFields.DescribeAttendance(lesson);
        return $"{IsWeekly(lesson)}|{lesson.Course}|{lesson.Type}|{attendance}";
    }

    private static bool IsWeekly(TimetableLesson lesson) => lesson.Date is null;

    private sealed class Matching(
        ImmutableArray<TimetableLesson> before,
        ImmutableArray<TimetableLesson> after)
    {
        private readonly HashSet<TimetableLesson> _removed = new(before, ReferenceEqualityComparer.Instance);
        private readonly HashSet<TimetableLesson> _added = new(after, ReferenceEqualityComparer.Instance);
        private readonly Dictionary<TimetableLesson, TimetableLesson> _earlier = new(ReferenceEqualityComparer.Instance);

        public TimetableLesson? FindEarlier(TimetableLesson lesson) => _earlier.GetValueOrDefault(lesson);

        public void PairUnchanged()
        {
            var earlier = before.GroupBy(LessonFields.Describe)
                .ToDictionary(
                    keySelector: same => same.Key,
                    elementSelector: same => new Queue<TimetableLesson>(same));

            TimetableLesson? TryTakeEarlier(TimetableLesson lesson)
            {
                if (!earlier.TryGetValue(LessonFields.Describe(lesson), out var same))
                {
                    return null;
                }
                if (!same.TryDequeue(out var unchanged))
                {
                    return null;
                }
                return unchanged;
            }

            foreach (var lesson in after)
            {
                if (TryTakeEarlier(lesson) is { } unchanged)
                {
                    Pair(before: unchanged, after: lesson);
                }
            }
        }

        /// <summary>
        /// Lessons compete only with those that have the same key, which are few. The pairs with the
        /// fewest changes win, and among them the ones that are closest in time.
        /// </summary>
        public void Pair(Func<TimetableLesson, string> key)
        {
            var candidates = _removed.Join(
                    _added,
                    outerKeySelector: key,
                    innerKeySelector: key,
                    CreateCandidate)
                .Where(pair => LessonFields.ShareGroup(before: pair.Before, after: pair.After))
                .OrderBy(pair => pair.Changes)
                .ThenBy(pair => pair.Distance)
                .ThenBy(pair => LessonFields.Describe(pair.Before), StringComparer.Ordinal)
                .ThenBy(pair => LessonFields.Describe(pair.After), StringComparer.Ordinal)
                .ToArray();
            foreach (var candidate in candidates)
            {
                if (!_removed.Contains(candidate.Before) || !_added.Contains(candidate.After))
                {
                    continue;
                }
                Pair(before: candidate.Before, after: candidate.After);
            }
        }

        private void Pair(TimetableLesson before, TimetableLesson after)
        {
            _removed.Remove(before);
            _added.Remove(after);
            _earlier.Add(key: after, value: before);
        }

        private static Candidate CreateCandidate(TimetableLesson before, TimetableLesson after)
        {
            int changes = LessonFields.CountChanges(before: before, after: after);
            var timeBefore = TimeOf(before);
            var timeAfter = TimeOf(after);
            return new(
                Before: before,
                After: after,
                changes,
                Distance: (timeBefore - timeAfter).Duration());
        }

        private static TimeSpan TimeOf(TimetableLesson lesson)
        {
            int days = lesson.Date?.DayNumber ?? lesson.Day.FromMonday();
            return TimeSpan.FromDays(days) + lesson.Start.ToTimeSpan();
        }
    }

    private readonly record struct Candidate(
        TimetableLesson Before,
        TimetableLesson After,
        int Changes,
        TimeSpan Distance);
}
