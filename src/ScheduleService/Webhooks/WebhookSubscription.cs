using System.Collections.Immutable;
using ScheduleService.Timetables;
using ScheduleService.Updates;

namespace ScheduleService.Webhooks;

/// <param name="Id">Identifies the subscription.</param>
/// <param name="Url">Where the changes are posted.</param>
/// <param name="Secret">Signs each delivery.</param>
/// <param name="Groups">The groups whose changes are wanted. All when both lists are empty.</param>
/// <param name="Teachers">The teachers whose changes are wanted.</param>
/// <param name="CreatedAt">When it was added.</param>
public sealed record WebhookSubscription(
    string Id,
    Uri Url,
    string Secret,
    ImmutableArray<string> Groups,
    ImmutableArray<string> Teachers,
    DateTimeOffset CreatedAt)
{
    private bool IsForEverything => Groups.IsEmpty && Teachers.IsEmpty;

    public bool Wants(TeachingPeriodChange change)
    {
        if (IsForEverything)
        {
            return true;
        }
        if (Groups.Contains(change.Group))
        {
            return true;
        }
        if (change.Teachers.Any(Teachers.Contains))
        {
            return true;
        }
        return false;
    }

    public bool Wants(LessonChange change)
    {
        if (IsForEverything)
        {
            return true;
        }
        if (Concerns(change.Before))
        {
            return true;
        }
        if (Concerns(change.After))
        {
            return true;
        }
        return false;
    }

    private bool Concerns(TimetableLesson? lesson)
    {
        if (lesson is null)
        {
            return false;
        }
        if (lesson.Attendance.Any(attendance => Groups.Contains(attendance.Group)))
        {
            return true;
        }
        if (lesson.Teachers.Any(Teachers.Contains))
        {
            return true;
        }
        return false;
    }
}
