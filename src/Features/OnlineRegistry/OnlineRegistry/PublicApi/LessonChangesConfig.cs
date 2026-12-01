using System.Globalization;
using Anton.LayeredData;
using Anton.LayeredData.Retrieval;
using Microsoft.Extensions.DependencyInjection;

namespace ScheduleLib.OnlineRegistry;

public enum LessonChangeKind
{
    Skip,
    Reschedule,
    Extra,
}

public sealed class LessonChangeSelector
{
    public string? Course { get; set; }
    public string? Group { get; set; }
    public LessonType? LessonType { get; set; }
    public string? SubGroup { get; set; }
    public string? Specialization { get; set; }
    public string? Alternative { get; set; }
    public DateOnly? Date { get; set; }
    public TimeOnly? Time { get; set; }

    public bool IsEmpty
    {
        get
        {
            if (!string.IsNullOrWhiteSpace(Course))
            {
                return false;
            }
            if (!string.IsNullOrWhiteSpace(Group))
            {
                return false;
            }
            if (LessonType is not null)
            {
                return false;
            }
            if (!string.IsNullOrWhiteSpace(SubGroup))
            {
                return false;
            }
            if (!string.IsNullOrWhiteSpace(Specialization))
            {
                return false;
            }
            if (!string.IsNullOrWhiteSpace(Alternative))
            {
                return false;
            }
            if (Date is not null)
            {
                return false;
            }
            if (Time is not null)
            {
                return false;
            }
            return true;
        }
    }
}

public sealed class LessonChangeTarget
{
    public required DateOnly Date { get; set; }
    public TimeOnly? Time { get; set; }
}

public sealed class LessonChangeRule
{
    public string? Id { get; set; }
    public required LessonChangeKind Kind { get; set; }
    public required LessonChangeSelector Match { get; set; }
    public LessonChangeTarget? To { get; set; }
    public bool MatchMultiple { get; set; }
}

internal readonly record struct LessonChangeRuleKey(
    string? ExplicitId,
    LessonChangeKind Kind,
    string? Course,
    string? Group,
    LessonType? LessonType,
    string? SubGroup,
    string? Specialization,
    string? Alternative,
    DateOnly? MatchDate,
    TimeOnly? MatchTime,
    DateOnly? ToDate,
    TimeOnly? ToTime,
    bool MatchMultiple)
{
    public static LessonChangeRuleKey FromRule(LessonChangeRule rule)
    {
        if (!string.IsNullOrWhiteSpace(rule.Id))
        {
            return new LessonChangeRuleKey(
                ExplicitId: rule.Id.Trim(),
                Kind: default,
                Course: null,
                Group: null,
                LessonType: null,
                SubGroup: null,
                Specialization: null,
                Alternative: null,
                MatchDate: null,
                MatchTime: null,
                ToDate: null,
                ToTime: null,
                MatchMultiple: false);
        }

        return new LessonChangeRuleKey(
            ExplicitId: null,
            Kind: rule.Kind,
            Course: rule.Match?.Course,
            Group: rule.Match?.Group,
            LessonType: rule.Match?.LessonType,
            SubGroup: rule.Match?.SubGroup,
            Specialization: rule.Match?.Specialization,
            Alternative: rule.Match?.Alternative,
            MatchDate: rule.Match?.Date,
            MatchTime: rule.Match?.Time,
            ToDate: rule.To?.Date,
            ToTime: rule.To?.Time,
            MatchMultiple: rule.MatchMultiple);
    }
}

/// <summary>Per-teacher manual schedule adjustments (skip, reschedule, extra).</summary>
public sealed class LessonChangesConfig : INodeData<LessonChangesConfig>
{
    public static NodeDataKey<LessonChangesConfig> Key { get; } =
        NodeDataKey.Registry.Register<LessonChangesConfig>();

    public List<LessonChangeRule> Changes { get; set; } = [];

    public static void Register(IServiceCollection services)
    {
        services.RegisterBasicOperationsAndMergers<LessonChangesConfig>();
        services.AddKeyEqualityComparer((LessonChangeRule rule) => LessonChangeRuleKey.FromRule(rule));
        services.AddConfigProvider(Key);
    }
}

public abstract class LessonChangeConfigurationException(int ruleIndex, string message)
    : Exception(message)
{
    public int RuleIndex { get; } = ruleIndex;
}

public sealed class EmptyLessonChangeSelectorException(int ruleIndex, LessonChangeKind kind)
    : LessonChangeConfigurationException(
        ruleIndex,
        $"Lesson change rule #{ruleIndex + 1} ({kind}) has an empty match selector; specify at least one filter field.")
{
    public LessonChangeKind Kind { get; } = kind;
}

public sealed class MissingLessonChangeTargetException(int ruleIndex, LessonChangeKind kind)
    : LessonChangeConfigurationException(
        ruleIndex,
        $"Lesson change rule #{ruleIndex + 1} ({kind}) requires a target 'to' date.")
{
    public LessonChangeKind Kind { get; } = kind;
}

public sealed class UnexpectedLessonChangeTargetException(int ruleIndex)
    : LessonChangeConfigurationException(
        ruleIndex,
        $"Lesson change rule #{ruleIndex + 1} (Skip) must not specify a 'to' target.")
{
}

public sealed class InvalidBulkLessonChangeTimeException(
    int ruleIndex,
    LessonChangeKind kind,
    TimeOnly targetTime)
    : LessonChangeConfigurationException(
        ruleIndex,
        $"Lesson change rule #{ruleIndex + 1} ({kind}) cannot set 'to.time' ({targetTime.ToString("HH:mm", CultureInfo.InvariantCulture)}) with 'matchMultiple: true'. Reschedule or add each lesson individually to change times.")
{
    public LessonChangeKind Kind { get; } = kind;
    public TimeOnly TargetTime { get; } = targetTime;
}

public sealed class LessonChangeSelectorNoMatchException(int ruleIndex, LessonChangeKind kind)
    : LessonChangeConfigurationException(
        ruleIndex,
        $"Lesson change rule #{ruleIndex + 1} ({kind}) matched 0 lessons in the selected teacher's schedule.")
{
    public LessonChangeKind Kind { get; } = kind;
}

public sealed class LessonChangeSelectorAmbiguousException(
    int ruleIndex,
    LessonChangeKind kind,
    int matchCount)
    : LessonChangeConfigurationException(
        ruleIndex,
        $"Lesson change rule #{ruleIndex + 1} ({kind}) matched {matchCount} lessons; refine the selector or set 'matchMultiple: true'.")
{
    public LessonChangeKind Kind { get; } = kind;
    public int MatchCount { get; } = matchCount;
}

public sealed class ConflictingLessonChangeException(
    int ruleIndex,
    AnyLessonId lessonId,
    DateTime originalDateTime)
    : LessonChangeConfigurationException(
        ruleIndex,
        $"Lesson change rule #{ruleIndex + 1} conflicts with an earlier change on lesson {lessonId.Id} at {originalDateTime.ToString("yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture)}.")
{
    public AnyLessonId LessonId { get; } = lessonId;
    public DateTime OriginalDateTime { get; } = originalDateTime;
}

public sealed class LessonChangeTargetSlotCollisionException(
    int ruleIndex,
    AnyLessonId lessonId,
    DateTime targetDateTime)
    : LessonChangeConfigurationException(
        ruleIndex,
        $"Lesson change rule #{ruleIndex + 1} target {targetDateTime.ToString("yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture)} collides with an existing active occurrence of lesson {lessonId.Id}.")
{
    public AnyLessonId LessonId { get; } = lessonId;
    public DateTime TargetDateTime { get; } = targetDateTime;
}

public sealed class LessonChangeTargetOutOfSemesterException(
    int ruleIndex,
    DateOnly targetDate,
    DateOnly semesterStart,
    DateOnly semesterEndInclusive)
    : LessonChangeConfigurationException(
        ruleIndex,
        $"Lesson change rule #{ruleIndex + 1} target date {targetDate.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture)} is outside the semester range [{semesterStart.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture)}, {semesterEndInclusive.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture)}].")
{
    public DateOnly TargetDate { get; } = targetDate;
    public DateOnly SemesterStart { get; } = semesterStart;
    public DateOnly SemesterEndInclusive { get; } = semesterEndInclusive;
}

public sealed class LessonChangeTargetOnHolidayException(int ruleIndex, DateOnly targetDate)
    : LessonChangeConfigurationException(
        ruleIndex,
        $"Lesson change rule #{ruleIndex + 1} target date {targetDate.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture)} falls on a configured holiday.")
{
    public DateOnly TargetDate { get; } = targetDate;
}

public sealed class LessonChangeAssessmentConflictException(
    int ruleIndex,
    DateOnly date,
    LessonType lessonType,
    string reason)
    : LessonChangeConfigurationException(
        ruleIndex,
        $"Lesson change rule #{ruleIndex + 1} conflicts with a configured {lessonType} assessment on {date.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture)}: {reason}")
{
    public DateOnly Date { get; } = date;
    public LessonType LessonType { get; } = lessonType;
    public string Reason { get; } = reason;
}

public sealed class UnsupportedLessonChangeKindException(int ruleIndex, LessonChangeKind kind)
    : LessonChangeConfigurationException(
        ruleIndex,
        $"Lesson change rule #{ruleIndex + 1} has unsupported kind '{kind}'.")
{
    public LessonChangeKind Kind { get; } = kind;
}
