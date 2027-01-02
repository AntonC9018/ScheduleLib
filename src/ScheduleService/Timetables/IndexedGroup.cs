using System.Collections.Immutable;
using ScheduleLib.Dates;

namespace ScheduleService.Timetables;

/// <summary>
/// The lessons of a group. The options of each choice are bits, so checking a selection doesn't
/// compare names.
/// </summary>
public sealed class IndexedGroup
{
    private const int MaxOptions = 64;
    private readonly Dictionary<SelectedOption, OptionBit> _bits = new();
    private readonly ILookup<string, OptionBit> _bitsByKey;

    public IndexedGroup(TimetableGroup group, IEnumerable<IndexedLesson> lessons)
    {
        Group = group;
        for (int choiceIndex = 0; choiceIndex < group.Choices.Length; choiceIndex++)
        {
            var choice = group.Choices[choiceIndex];
            if (choice.Options.Length > MaxOptions)
            {
                throw new TooManyOptionsException(group: group.Name, choice: choice.Name);
            }
            for (int optionIndex = 0; optionIndex < choice.Options.Length; optionIndex++)
            {
                var option = new SelectedOption(Choice: choice.Name, Option: choice.Options[optionIndex]);
                var bit = new OptionBit(choiceIndex, MaskOf(optionIndex));
                _bits.Add(option, bit);
            }
        }
        _bitsByKey = _bits.ToLookup(
            keySelector: pair => LookupKey.Of(pair.Key.Option),
            elementSelector: pair => pair.Value);

        var indexed = lessons.Select(Index)
            .ToArray();
        Lessons = new(indexed, lesson => lesson.Lesson.Lesson);
        HasTeaching = indexed.Any(lesson => !lesson.Lesson.Lesson.IsExam);
    }

    public TimetableGroup Group { get; }
    public LessonSchedule<GroupLesson> Lessons { get; }

    /// <summary>
    /// False between the semesters, when only the exams of the group are published. The timetable
    /// doesn't say then which options its students have.
    /// </summary>
    public bool HasTeaching { get; }

    /// <summary>Whether the group has weekly lessons that can't be put on dates.</summary>
    public bool LacksTeachingDates => Group.TeachingPeriods.IsEmpty && !Lessons.Weekly.Week.IsEmpty;

    public ImmutableArray<SemesterDateRange> TeachingPeriods
    {
        get
        {
            if (LacksTeachingDates)
            {
                throw new TeachingDatesUnknownException(Group.Name);
            }
            return Group.TeachingPeriods;
        }
    }

    /// <param name="options">
    /// Options of any choices. An option that several choices have counts for each of them, and
    /// several options of one choice include the lessons of all of them. While the group has no
    /// teaching, the options that it doesn't have are left out, so that the address which a student
    /// saved in the semester works for its exams too.
    /// </param>
    public GroupSelection Select(IReadOnlyCollection<string> options)
    {
        var selected = new ulong[Group.Choices.Length];
        foreach (var option in options)
        {
            var key = LookupKey.Of(option);
            if (HasTeaching && !_bitsByKey.Contains(key))
            {
                throw new UnknownOptionException(option, Group);
            }
            foreach (var match in _bitsByKey[key])
            {
                selected[match.Choice] |= match.Bit;
            }
        }
        return new(this, [.. selected]);
    }

    private GroupLesson Index(IndexedLesson lesson)
    {
        var attendance = lesson.Lesson.Attendance
            .Where(attendance => attendance.Group == Group.Name)
            .Select(FindBits);
        return new(lesson, [.. attendance]);
    }

    private ImmutableArray<OptionBit> FindBits(LessonAttendance attendance)
    {
        return [.. attendance.Options.Select(option => _bits[option])];
    }

    internal static ulong MaskOf(int optionIndex) => 1ul << optionIndex;
}

public readonly record struct OptionBit(int Choice, ulong Bit);

/// <param name="Lesson">The lesson that students of the group attend.</param>
/// <param name="Attendance">For each part of the group that attends, the options that it requires.</param>
public sealed record GroupLesson(IndexedLesson Lesson, ImmutableArray<ImmutableArray<OptionBit>> Attendance);

/// <summary>
/// The options that a student of the group has. A choice without a selected option isn't restricted.
/// </summary>
public sealed class GroupSelection
{
    private readonly ImmutableArray<ulong> _selected;

    public GroupSelection(IndexedGroup group, ImmutableArray<ulong> selected)
    {
        Group = group;
        _selected = selected;
    }

    public IndexedGroup Group { get; }

    public IEnumerable<string> SelectedOptions
    {
        get
        {
            return Group.Group.Choices.SelectMany(FindSelected);

            IEnumerable<string> FindSelected(GroupChoice choice, int choiceIndex)
            {
                var selected = _selected[choiceIndex];
                return choice.Options.Where((_, optionIndex) => (selected & IndexedGroup.MaskOf(optionIndex)) != 0);
            }
        }
    }

    public bool Includes(GroupLesson lesson)
    {
        foreach (var required in lesson.Attendance)
        {
            if (HasAll(required))
            {
                return true;
            }
        }
        return false;
    }

    private bool HasAll(ImmutableArray<OptionBit> required)
    {
        foreach (var option in required)
        {
            var selected = _selected[option.Choice];
            if (selected == 0)
            {
                continue;
            }
            if ((selected & option.Bit) == 0)
            {
                return false;
            }
        }
        return true;
    }
}
