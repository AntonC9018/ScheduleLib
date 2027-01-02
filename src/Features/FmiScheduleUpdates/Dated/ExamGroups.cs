using System.Collections.Immutable;
using ScheduleLib;
using ScheduleLib.Builders;

namespace FmiScheduleUpdates;

/// <summary>
/// Finds the groups of the exam timetable among those that have weekly lessons. Any other group is a
/// header that was read wrong.
/// </summary>
internal sealed class ExamGroups
{
    private readonly ScheduleBuilder _schedule;
    private readonly ImmutableDictionary<string, KnownGroup> _groups;

    private readonly record struct KnownGroup(GroupId Id, GroupBuilderModel Model);

    /// <param name="schedule">Has the weekly lessons already.</param>
    public ExamGroups(ScheduleBuilder schedule)
    {
        _schedule = schedule;
        _groups = schedule.Groups.List
            .Select((model, index) => new KnownGroup(new(index), model))
            .ToImmutableDictionary(
                keySelector: group => group.Model.Name,
                elementSelector: group => group);
    }

    public IEnumerable<DatedAttendance> Find(string header)
    {
        var examGroup = ExamGroupHeader.Parse(header);
        var name = _schedule.ParseGroup(examGroup.Name).Name;
        if (!_groups.TryGetValue(key: name, value: out var group))
        {
            throw new UnknownExamGroupException(examGroup.Name);
        }

        var attendance = new DatedAttendance(
            group.Id,
            SubGroup: SubGroup.All,
            Language: SubGroup.All);
        if (examGroup.SharedLanguage is not { } language)
        {
            return [attendance];
        }
        return
        [
            attendance,
            .. FindEnglishGroups(group.Model)
                .Select(id => new DatedAttendance(
                    id,
                    SubGroup: SubGroup.All,
                    Language: LanguageOf(language))),
        ];
    }

    private IEnumerable<GroupId> FindEnglishGroups(GroupBuilderModel group)
    {
        return _groups.Values
            .Where(other => other.Model.Category == group.Category)
            .Where(other => other.Model.Specialty == group.Specialty)
            .Where(other => other.Model.Language == Language.En)
            .Select(other => other.Id);
    }

    private static SubGroup LanguageOf(string language)
    {
        return language switch
        {
            "ro" => SpecialSubGroups.Ro,
            "ru" => SpecialSubGroups.Ru,
            _ => throw new UnexpectedExamLanguageException(language),
        };
    }
}
