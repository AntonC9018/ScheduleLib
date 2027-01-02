using System.Text;
using Anton.Utilities;
using AutoConstructor.Attributes;
using ScheduleLib.Generation;

namespace ScheduleLib.Application.Core;

public sealed record FreeHoursInterval(TimeSlot Start, TimeSlot EndInclusive);

public sealed record FreeHoursDay(DayOfWeek Day, FreeHoursInterval[] Intervals);

/// <summary>Which lessons of a group are treated as occupying their time slot. The two
/// modes are the two branches the desktop task has always computed; they differ only in
/// how lessons addressed to a subgroup, a specialization or an alternative are counted,
/// and both are always reported.</summary>
public enum FreeHoursOccupancyMode
{
    /// <summary>Every lesson the group attends occupies its slot, whatever its partition:
    /// whole-group lessons and lessons addressed to a subgroup, a specialization or an
    /// alternative. A slot is free only when the group has no lesson in it at all.</summary>
    EveryLessonOccupies,

    /// <summary>Lessons that target the whole group - subgroup and specialization are unset, and the
    /// lesson isn't of an optional subject that only some students take - occupy their slot,
    /// plus lessons that carry the legacy <c>opțional</c> subgroup marker without a
    /// specialization, regardless of alternative. Other partitioned lessons do not occupy
    /// anything, so their slots are reported free.</summary>
    WholeGroupAndUnspecializedOptionalLessonsOccupy,
}

public sealed record FreeHoursSection(
    string Group,
    Parity Parity,
    FreeHoursOccupancyMode Mode,
    FreeHoursDay[] Days);

[AutoConstructor]
public sealed partial class PrintFreeHoursOfGroupTaskHandler
{
    private readonly Schedule _schedule;
    private readonly DayNameProvider _dayNameProvider;
    private readonly LessonTimeConfig _timeConfig;

    public struct RunParams
    {
        public required string[] Groups;
        public required StringBuilder StringBuilder;
    }

    public void Run(RunParams p)
    {
        foreach (var section in Sections(p.Groups))
        {
            Write(section, p.StringBuilder);
        }
    }

    public FreeHoursSection[] Sections(string[] groups, CancellationToken cancellationToken = default)
    {
        return Sections(
            groups,
            _schedule.EnumerateWeeklyLessons()
                .Select(x => x),
            cancellationToken);
    }

    internal FreeHoursSection[] Sections(
        string[] groups,
        IEnumerable<WeeklyLessonAccessor> lessons,
        CancellationToken cancellationToken)
    {
        var sections = new List<FreeHoursSection>();
        var openChoices = OpenChoices.Build(_schedule);
        foreach (var parity in new[]
                 {
                     Parity.EvenWeek,
                     Parity.OddWeek,
                 })
        {
            foreach (var group in groups)
            {
                foreach (var mode in new[]
                         {
                             FreeHoursOccupancyMode.WholeGroupAndUnspecializedOptionalLessonsOccupy,
                             FreeHoursOccupancyMode.EveryLessonOccupies,
                         })
                {
                    cancellationToken.ThrowIfCancellationRequested();
                    sections.Add(Section(
                        group,
                        parity,
                        mode,
                        openChoices,
                        lessons,
                        cancellationToken));
                }
            }
        }
        cancellationToken.ThrowIfCancellationRequested();
        return sections.ToArray();
    }

    private FreeHoursSection Section(
        string group,
        Parity parity,
        FreeHoursOccupancyMode mode,
        OpenChoices openChoices,
        IEnumerable<WeeklyLessonAccessor> lessonSource,
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var groupId = _schedule.Groups
            .WithIndex()
            .Where(x => x.Item.Name == group)
            .Select(x => new GroupId(x.Index))
            .Single();

        bool TargetsWholeGroup(WeeklyLessonAccessor x)
        {
            if (openChoices.SpecializationOf(groupId, x.Lesson) != Specialization.All)
            {
                return false;
            }
            if (x.Lesson.SubGroup == SpecialSubGroups.Optional)
            {
                return true;
            }
            if (x.Lesson.SubGroup != SubGroup.All)
            {
                return false;
            }
            if (openChoices.IsOptional(groupId, x.Lesson))
            {
                return false;
            }
            return true;
        }

        var lessons = lessonSource
            .Where(x => x.Lesson.Groups.Contains(groupId) && x.Date.Parity.IsMatch(parity))
            .Where(x =>
            {
                cancellationToken.ThrowIfCancellationRequested();
                if (mode == FreeHoursOccupancyMode.EveryLessonOccupies)
                {
                    return true;
                }
                if (TargetsWholeGroup(x))
                {
                    return true;
                }
                return false;
            });

        var allTimes = _timeConfig.TimeSlots
            .SelectMany(time =>
            {
                var days = new[]
                {
                    DayOfWeek.Monday,
                    DayOfWeek.Tuesday,
                    DayOfWeek.Wednesday,
                    DayOfWeek.Thursday,
                    DayOfWeek.Friday,
                };
                return days.Select(day => (Day: day, Time: time));
            });

        var usedTimes = lessons.Select(x => (Day: x.Date.DayOfWeek, Time: x.Date.TimeSlot));
        var unusedTimes = allTimes.Except(usedTimes);

        FreeHoursDay CreateFreeHoursDay(
            IGrouping<DayOfWeek, (DayOfWeek Day, TimeSlot Time)> dayTimes)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var day = dayTimes.Key;
            var mergeConsecutive = MergeConsecutive(dayTimes.Select(x => x.Time));
            var intervals = mergeConsecutive.ToArray();
            return new FreeHoursDay(day, intervals);
        }

        var days = unusedTimes
            .OrderBy(x => (x.Day, x.Time))
            .GroupBy(x => x.Day)
            .Select(CreateFreeHoursDay)
            .ToArray();
        cancellationToken.ThrowIfCancellationRequested();
        return new(
            group,
            parity,
            mode,
            days);
    }

    private static IEnumerable<FreeHoursInterval> MergeConsecutive(IEnumerable<TimeSlot> x)
    {
        using var e = x.GetEnumerator();
        if (!e.MoveNext())
        {
            yield break;
        }
        var start = e.Current;
        var prev = start;
        while (true)
        {
            if (!e.MoveNext())
            {
                yield return new(Start: start, EndInclusive: prev);
                yield break;
            }
            var c = e.Current;
            if (c.Index - prev.Index > 1)
            {
                yield return new(Start: start, EndInclusive: prev);
                start = c;
            }
            prev = c;
        }
    }

    private void Write(FreeHoursSection section, StringBuilder sb)
    {
        var displayHandler = new TimeSlotDisplayHandler();
        var parityDisplay = new ParityDisplayHandler();
        var isOptional = section.Mode == FreeHoursOccupancyMode.WholeGroupAndUnspecializedOptionalLessonsOccupy;
        sb.AppendLine(
            $"paritatea: {parityDisplay.Get(section.Parity)}, grupa: {section.Group}, optional?: {isOptional}");
        foreach (var day in section.Days)
        {
            var dayName = _dayNameProvider.GetDayName(day.Day);
            sb.Append(dayName);
            sb.Append(":");

            var listBuilder = new ListStringBuilder(sb, ",");
            foreach (var interval in day.Intervals)
            {
                var start = interval.Start;
                var end = interval.EndInclusive;
                var startTime = _timeConfig.GetTimeSlotInterval(start).Start;
                var endTime = _timeConfig.GetTimeSlotInterval(end).End;
                var duration = endTime - startTime;
                var intervalToDisplay = new TimeSlotInterval(startTime, duration);
                var intervalStr = displayHandler.IntervalDisplay(intervalToDisplay);
                listBuilder.Append(intervalStr);
            }
            sb.AppendLine();
        }
        sb.AppendLine();
    }
}
