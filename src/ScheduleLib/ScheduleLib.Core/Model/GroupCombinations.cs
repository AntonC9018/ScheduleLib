using System.Collections.Immutable;
using System.Text;
using Anton.Utilities;

namespace ScheduleLib;

/// <summary>
/// One generated student selection: at most one value per active partition of a group.
/// A null partition is inactive for the group and is omitted from names.
/// </summary>
/// <remarks>
/// The proficiency, language and numeric selections stay <see cref="SubGroup"/> (rather
/// than a dedicated language/number type) because lessons store the whole subgroup
/// partition as one <see cref="SubGroup"/> value (<see cref="LessonData.SubGroup"/>),
/// and <see cref="GroupFilter.SubGroups"/> matches on that same type. The
/// <see cref="Language"/> enum is unrelated: it is the group's teaching language,
/// not a subgroup partition value. There is no number value type; numerics are
/// <see cref="SubGroup"/> values built with <see cref="SubGroup.CreateNumeric(int)"/>.
/// </remarks>
public readonly record struct GroupCombination(
    Specialization? Specialization = null,
    SubGroup? Proficiency = null,
    SubGroup? Language = null,
    SubGroup? Numeric = null,
    ChoiceVector Choices = default)
{
    public IEnumerable<SubGroup> SelectedSubGroups()
    {
        if (Proficiency is { } p)
        {
            yield return p;
        }
        if (Language is { } l)
        {
            yield return l;
        }
        if (Numeric is { } n)
        {
            yield return n;
        }
    }

    /// <summary>
    /// A null selection means the partition is inactive for the group, so no restriction is applied:
    /// this keeps the filter consistent with <see cref="GroupPartitionInfo.IncludesLesson"/>, where an
    /// inactive partition (including a registry-deactivated one) behaves as shared.
    /// Passing an empty array instead would wrongly drop those lessons,
    /// because <c>FilteredSchedule</c> counts raw observed values.
    /// </summary>
    public GroupFilter ToGroupFilter(GroupId groupId)
    {
        var selectedSubGroups = new List<SubGroup>
        {
            SubGroup.All,
        };
        selectedSubGroups.AddRange(SelectedSubGroups());
        return new GroupFilter
        {
            OneOfGroupIds = [groupId],
            SubGroups = [.. selectedSubGroups],
            Specializations = Specialization is { } spec
                ? [spec]
                : null,
            Alternatives = Choices.Options.IsEmpty
                ? null
                : [.. Choices.Options],
        };
    }

    /// <summary>Those of Windows, so the files have the same names on every system.</summary>
    private const string CharsNotAllowedInFileNames = "<>:\"/\\|?*";

    /// <summary>Canonical name order: choices-specialization-proficiency-language-numeric.</summary>
    public void AppendFileNamePart(ListStringBuilder lb)
    {
        foreach (var option in Choices.Options)
        {
            lb.Append(AsFileNamePart(option));
        }
        if (Specialization is { } s)
        {
            lb.Append(s.Value!);
        }
        if (Proficiency is { } p)
        {
            lb.Append(p.Value!);
        }
        if (Language is { } l)
        {
            lb.Append(l.Value!);
        }
        if (Numeric is { } n)
        {
            lb.Append(n.Value!);
        }
        return;

        // Options carry course names, such as "Designul UI/UX".
        static string AsFileNamePart(Alternative option)
        {
            return string.Concat(option.Value!.Select(ToFileNameChar));
        }

        static char ToFileNameChar(char c)
        {
            if (CharsNotAllowedInFileNames.Contains(c))
            {
                return '-';
            }
            return c;
        }
    }
}

public readonly record struct NamedGroupCombination(
    GroupCombination Combination,
    string FileName);

/// <summary>
/// Two student selections of one group would be exported to the same file, so one schedule would
/// replace the other.
/// </summary>
public sealed class DuplicateCombinationFileNameException : InvalidOperationException
{
    internal DuplicateCombinationFileNameException(string fileName)
        : base($"More than one student selection is exported as '{fileName}'.")
    {
        FileName = fileName;
    }

    public string FileName { get; }
}

/// <summary>
/// Matching uses this context, because the same stored lesson may behave differently per group
/// (a singleton specialization behaves as shared).
/// </summary>
public sealed class GroupPartitionInfo
{
    // Two or more registry-permitted observed specializations activate the
    // specialization partition. A null registry permits every observed value;
    // otherwise filtered-out values behave as shared for the group.
    // This stores the permitted subset only, not the raw observed set, so it
    // diverges from FilteredSchedule raw observed counts by design.
    public required ImmutableArray<Specialization> PermittedSpecializations { get; init; }

    public bool SpecializationActive => PermittedSpecializations.Length >= 2;

    public required GroupId Group { get; init; }
    public required OpenChoices OpenChoices { get; init; }
    public required ImmutableArray<GroupCombination> Combinations { get; init; }

    /// <summary>The file names have no extension.</summary>
    public ImmutableArray<NamedGroupCombination> NameCombinations(string groupName)
    {
        ImmutableArray<NamedGroupCombination> named =
        [
            .. Combinations.Select(combination => new NamedGroupCombination(
                combination,
                FileName: FileNameOf(combination))),
        ];
        // Values can contain the separator, and some file systems ignore the case.
        var duplicate = named
            .GroupBy(x => x.FileName, StringComparer.OrdinalIgnoreCase)
            .FirstOrDefault(x => x.Skip(1).Any());
        if (duplicate is not null)
        {
            throw new DuplicateCombinationFileNameException(duplicate.Key);
        }
        return named;

        string FileNameOf(GroupCombination combination)
        {
            var sb = new StringBuilder();
            sb.Append(groupName);
            sb.Append('_');
            combination.AppendFileNamePart(new ListStringBuilder(sb, "-"));
            return sb.ToString();
        }
    }

    public bool IncludesLesson(in GroupCombination combination, in LessonData lesson)
    {
        if (!OpenChoices.Includes(
                Group,
                in lesson,
                combination.Choices.Options))
        {
            return false;
        }
        if (!IncludesSpecialization(in combination, in lesson))
        {
            return false;
        }

        if (IncludesSubGroup(in combination, in lesson))
        {
            return true;
        }

        return false;
    }

    private bool IncludesSpecialization(in GroupCombination combination, in LessonData lesson)
    {
        if (lesson.Specialization == Specialization.All)
        {
            return true;
        }
        if (!SpecializationActive)
        {
            // Inactive: the annotation behaves as shared for this group.
            return true;
        }
        if (OpenChoices.SpecializationOf(Group, in lesson) == Specialization.All)
        {
            return true;
        }

        if (combination.Specialization is { } selected
            && selected == lesson.Specialization)
        {
            return true;
        }

        return false;
    }

    private static bool IncludesSubGroup(in GroupCombination combination, in LessonData lesson)
    {
        if (lesson.SubGroup == SubGroup.All)
        {
            return true;
        }
        foreach (var selected in combination.SelectedSubGroups())
        {
            if (selected == lesson.SubGroup)
            {
                return true;
            }
        }
        return false;
    }
}

public sealed class GroupPartitionInfoByGroup : Dictionary<GroupId, GroupPartitionInfo>
{
    private GroupPartitionInfoByGroup()
    {
    }

    public static GroupPartitionInfoByGroup Build(
        Schedule schedule,
        SpecializationRegistry? registry)
    {
        var ret = new GroupPartitionInfoByGroup();

        var numeric = new Dictionary<GroupId, SortedSet<int>>();
        var languages = new Dictionary<GroupId, HashSet<SubGroup>>();
        var hasBeginners = new HashSet<GroupId>();
        var specializations = new Dictionary<GroupId, HashSet<Specialization>>();
        var openChoices = OpenChoices.Build(schedule);
        var groupModels = new Dictionary<GroupId, Group>();

        foreach (var g in schedule.EnumerateGroups())
        {
            groupModels[g.Id] = g.Item;
            numeric[g.Id] = [];
            languages[g.Id] = [];
            specializations[g.Id] = [];
        }

        foreach (var l in schedule.EnumerateAllLessons())
        {
            ref readonly var lesson = ref l.Lesson;
            var partitionKey = lesson.GroupPartitionKey;
            foreach (var groupId in lesson.Groups)
            {
                if (partitionKey.SubGroup != SubGroup.All)
                {
                    ObserveSubGroup(partitionKey.SubGroup, groupId);
                }
                var specialization = openChoices.SpecializationOf(groupId, in lesson);
                if (specialization != Specialization.All)
                {
                    specializations[groupId].Add(specialization);
                }
            }
        }

        // The subgroup dimension fans out into its numeric, language and
        // proficiency splits instead of one observed set.
        void ObserveSubGroup(SubGroup subGroup, GroupId groupId)
        {
            if (NumberHelper.FromRoman(subGroup.Value) is { } number)
            {
                numeric[groupId].Add(number);
            }
            else if (subGroup.IsLanguageSubGroup())
            {
                languages[groupId].Add(subGroup);
            }
            else if (subGroup == SpecialSubGroups.Beginners)
            {
                hasBeginners.Add(groupId);
            }
        }

        foreach (var (groupId, observedSpecs) in specializations)
        {
            var group = groupModels[groupId];

            ImmutableArray<Specialization> permitted = [.. observedSpecs];
            if (registry is { } r)
            {
                var allowed = r.PermittedFor(group.Category);
                permitted = [.. observedSpecs.Where(allowed.Contains)];
            }
            // A singleton specialization is stored on the lesson but is shared for
            // this group. It must not create a filename dimension or a student
            // combination. Activation follows the registry-permitted subset: if
            // filtering leaves fewer than two permitted values, the partition is
            // inactive and the filtered-out values behave as shared instead of
            // vanishing from every combination.
            var specValues = ActiveValues(permitted, x => x.Value);

            var langs = languages[groupId]
                .OrderBy(x => x.Value, StringComparer.Ordinal)
                .ToArray();
            var nums = numeric[groupId]
                .OrderBy(x => x)
                .Select(SubGroup.CreateNumeric)
                .ToArray();
            SubGroup[] profValues = hasBeginners.Contains(groupId)
                ? [SpecialSubGroups.Beginners, SpecialSubGroups.NonBeginners]
                : [];

            // Cartesian product of the active axes, outermost first. Each open bloc is an
            // axis of its own, because students choose in every bloc independently.
            var combinations = new List<GroupCombination> { default };
            foreach (var open in openChoices.Of(groupId))
            {
                combinations = Expand(
                    combinations,
                    open.Options,
                    (c, v) => c with
                    {
                        Choices = c.Choices.Add(v),
                    });
            }
            combinations = Expand(
                combinations,
                specValues,
                (c, v) => c with
                {
                    Specialization = v,
                });
            combinations = Expand(
                combinations,
                nums,
                (c, v) => c with
                {
                    Numeric = v,
                });
            combinations = Expand(
                combinations,
                profValues,
                (c, v) => c with
                {
                    Proficiency = v,
                });
            combinations = Expand(
                combinations,
                langs,
                (c, v) => c with
                {
                    Language = v,
                });

            // A group with no active partition has no suffixed combinations at all;
            // it only gets its whole-group schedule.
            if (combinations.Count == 1 && combinations[0] == default)
            {
                combinations.Clear();
            }

            ret[groupId] = new()
            {
                PermittedSpecializations = [.. permitted.OrderBy(x => x.Value, StringComparer.Ordinal)],
                Group = groupId,
                OpenChoices = openChoices,
                Combinations = [.. combinations],
            };
        }

        return ret;

        // A partition with fewer than two values behaves as shared for the group
        // and creates no combination axis.
        static T[] ActiveValues<T>(IReadOnlyCollection<T> observed, Func<T, string?> name)
        {
            T[] value;
            if (observed.Count < 2)
            {
                value = [];
            }
            else
            {
                value = observed.OrderBy(name, StringComparer.Ordinal)
                    .ToArray();
            }

            return value;
        }

        static List<GroupCombination> Expand<T>(
            List<GroupCombination> seeds,
            IReadOnlyCollection<T> values,
            Func<GroupCombination, T, GroupCombination> apply)
            where T : struct
        {
            if (values.Count == 0)
            {
                return seeds;
            }
            var next = new List<GroupCombination>(seeds.Count * values.Count);
            foreach (var seed in seeds)
            {
                foreach (var value in values)
                {
                    var list = next;
                    var item = apply(seed, value);
                    list.Add(item);
                }
            }
            return next;
        }
    }
}

public static class GroupPartitionInfoHelper
{
    /// <summary>A null registry permits every observed specialization value.</summary>
    public static GroupPartitionInfoByGroup GetGroupPartitionInfo(
        this Schedule schedule,
        SpecializationRegistry? registry = null)
    {
        return GroupPartitionInfoByGroup.Build(schedule, registry);
    }
}
