using ScheduleLib.Application.Core;
using ScheduleLib.OnlineRegistry;

namespace ScheduleLib.Cli;

/// <summary>Plans lesson changes group by group; planning stops when a group's callback returns false.</summary>
public interface IRegistryLessonPlanner
{
    Task PlanGroups(Func<IReadOnlyList<RegistrySyncAction>, Task<bool>> onGroupPlanned, CancellationToken token);

    Task PlanIntakeLabCleanup(
        Func<IReadOnlyList<RegistrySyncAction>, Task<bool>> onGroupPlanned,
        CancellationToken token);
}

public sealed class RegistryLessonPlanner(
    AddLessonsToOnlineRegistryForCurrentTeacherTaskHandler lessons,
    IRegistryConnection connection) : IRegistryLessonPlanner
{
    public Task PlanGroups(
        Func<IReadOnlyList<RegistrySyncAction>, Task<bool>> onGroupPlanned,
        CancellationToken token)
    {
        return lessons.PlanGroups(
            connection.CreateNavigator(token),
            onGroupPlanned,
            token);
    }

    public Task PlanIntakeLabCleanup(
        Func<IReadOnlyList<RegistrySyncAction>, Task<bool>> onGroupPlanned,
        CancellationToken token)
    {
        return lessons.PlanIntakeLabCleanup(
            connection.CreateNavigator(token),
            onGroupPlanned,
            token);
    }
}
