using System.Collections.Immutable;
using System.Text.RegularExpressions;
using ScheduleLib;
using ScheduleLib.Builders;
using ScheduleLib.Parsing;

namespace FmiScheduleUpdates;

/// <summary>
/// Reads the timetables with dates next to the weekly ones, so the same course, teacher or group is the
/// same in both. What isn't understood is reported, and the rest is kept.
/// </summary>
internal sealed partial class DatedLessonImporter
{
    private readonly ScheduleImportContext _context;
    private readonly ExamGroups _examGroups;
    private readonly ImmutableArray<DatedLesson>.Builder _lessons = ImmutableArray.CreateBuilder<DatedLesson>();
    private readonly ImmutableArray<UnreadEntry>.Builder _unread = ImmutableArray.CreateBuilder<UnreadEntry>();

    /// <param name="context">Has the weekly lessons already.</param>
    public DatedLessonImporter(ScheduleImportContext context)
    {
        _context = context;
        _examGroups = new(context.Schedule);
    }

    public ImmutableArray<DatedLesson> Lessons => _lessons.ToImmutable();
    public ImmutableArray<UnreadEntry> Unread => _unread.ToImmutable();

    public void Import(DatedSource source)
    {
        var unread = new UnreadEntries(source.Name);
        foreach (var cell in ReadCells(source, unread))
        {
            try
            {
                _lessons.AddRange(Import(cell, source.Kind));
            }
            catch (Exception e) when (e is FormatException or ScheduleBuildException or ArgumentException)
            {
                unread.Add(
                    place: $"{cell.Date:yyyy-MM-dd}, {string.Join(", ", cell.Groups)} ({cell.Place})",
                    text: cell.Text,
                    reason: e);
            }
        }
        _unread.AddRange(unread.All);
    }

    private ImmutableArray<DatedCell> ReadCells(DatedSource source, UnreadEntries unread)
    {
        var days = new DayLabel(_context.DayNameParser);
        try
        {
            return source.Kind switch
            {
                DatedSourceKind.PartTimeLessons => PartTimeSheetReader.Read(
                    source.Content,
                    days,
                    unread),
                DatedSourceKind.Exams => ExamTableReader.Read(
                    source.Content,
                    days,
                    unread),
                _ => throw new UnsupportedDatedSourceKindException(source.Kind),
            };
        }
        // The libraries that open the files fail in many ways on a broken one.
        catch (Exception e) when (e is not UnsupportedDatedSourceKindException)
        {
            unread.Add(
                place: "the whole file",
                text: "",
                reason: e);
            return [];
        }
    }

    private IEnumerable<DatedLesson> Import(DatedCell cell, DatedSourceKind kind)
    {
        var defaultType = kind == DatedSourceKind.Exams
            ? LessonType.Exam
            : LessonType.Unspecified;
        var entries = TimetableEntry.ParseAll(cell.Text, defaultType);
        if (entries.IsEmpty)
        {
            throw new TextWithoutEntriesException();
        }

        if (kind == DatedSourceKind.Exams)
        {
            return ImportExams(cell, entries);
        }

        DatedAttendance[] groups = [.. cell.Groups.Select(FindGroup)];
        return CreateLessons(
            cell,
            entries,
            groups);

        DatedAttendance FindGroup(string name)
        {
            var group = _context.Schedule.Group(name);
            return new(
                group.Id,
                SubGroup: SubGroup.All,
                Language: SubGroup.All);
        }
    }

    private IEnumerable<DatedLesson> ImportExams(DatedCell cell, ImmutableArray<TimetableEntry> entries)
    {
        DatedAttendance[] groups = [.. cell.Groups.SelectMany(_examGroups.Find)];
        ImmutableArray<TimetableEntry> named = [.. entries.Select(NameCourse)];
        var exams = CreateLessons(
            cell,
            named,
            groups);

        static bool IsForBeginners(DatedLesson exam)
        {
            return exam.Attendance.Any(part => part.SubGroup == SpecialSubGroups.Beginners);
        }

        // The language exam of beginners stands next to that of the others, who aren't named.
        var forBeginners = exams
            .Where(IsForBeginners)
            .Select(exam => exam.Course)
            .ToHashSet();
        return exams.Select(NameOthers);

        DatedLesson NameOthers(DatedLesson exam)
        {
            if (!forBeginners.Contains(exam.Course))
            {
                return exam;
            }
            return exam with
            {
                Attendance = [.. exam.Attendance.Select(NameNonBeginners)],
            };
        }

        static DatedAttendance NameNonBeginners(DatedAttendance part)
        {
            if (part.SubGroup != SubGroup.All)
            {
                return part;
            }
            return part with
            {
                SubGroup = SpecialSubGroups.NonBeginners,
            };
        }
    }

    private static TimetableEntry NameCourse(TimetableEntry exam)
    {
        var course = HumanitiesPrefix.Replace(input: exam.Course, replacement: "");
        if (!BeginnersNote.IsMatch(course))
        {
            return exam with
            {
                Course = course,
            };
        }
        return exam with
        {
            Course = BeginnersNote.Replace(input: course, replacement: ""),
            SubGroup = SpecialSubGroups.Beginners,
        };
    }

    private ImmutableArray<DatedLesson> CreateLessons(
        DatedCell cell,
        ImmutableArray<TimetableEntry> entries,
        DatedAttendance[] groups)
    {
        return [.. entries.SelectMany(Create)];

        IEnumerable<DatedLesson> Create(TimetableEntry entry)
        {
            var time = TimeOf(cell, entry);
            var course = _context.GetOrAddCourse(entry.Course.AsMemory());
            ImmutableArray<TeacherId> teachers =
            [
                .. entry.Teachers.Select(teacher => _context.Schedule.Teacher(teacher).Id)
                    .Distinct(),
            ];
            ImmutableArray<RoomId> rooms = [.. entry.Rooms.Select(_context.GetOrAddRoom)];
            ImmutableArray<DatedAttendance> attendance =
            [
                .. groups.Select(group => NarrowTo(entry.SubGroup, group)),
            ];
            return entry.Types.Select(type => new DatedLesson
            {
                Date = cell.Date,
                Slot = time.Slot,
                Start = time.Start,
                End = time.End,
                Type = type,
                Course = course,
                Teachers = teachers,
                Rooms = rooms,
                Attendance = attendance,
            });
        }

        static DatedAttendance NarrowTo(SubGroup subGroup, DatedAttendance group)
        {
            if (subGroup == SubGroup.All)
            {
                return group;
            }
            return group with
            {
                SubGroup = subGroup,
            };
        }
    }

    private readonly record struct LessonTime(
        int? Slot,
        TimeOnly Start,
        TimeOnly? End);

    private static LessonTime TimeOf(DatedCell cell, TimetableEntry entry)
    {
        if (entry.Start is not { } start)
        {
            if (cell.Time is not { } slot)
            {
                throw new EntryWithoutTimeException(entry.Course);
            }
            return new(
                cell.Slot,
                Start: slot.Start,
                End: slot.End);
        }

        // A lesson that starts at another time than its slot lasts as long as the slot.
        var end = entry.End;
        if (end is null && cell.Time is { } replaced)
        {
            end = start.Add(replaced.End - replaced.Start);
        }
        return new(
            Slot: null,
            Start: start,
            End: end);
    }

    [GeneratedRegex(@"^Disciplin[aă]\s+umanistic[aă]\s*:\s*", RegexOptions.IgnoreCase)]
    private static partial Regex HumanitiesPrefix { get; }

    [GeneratedRegex(@"\s*\(\s*[iî]ncepători\s*\)", RegexOptions.IgnoreCase)]
    private static partial Regex BeginnersNote { get; }
}
