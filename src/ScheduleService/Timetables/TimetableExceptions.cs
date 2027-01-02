namespace ScheduleService.Timetables;

public sealed class OneTimeLessonsNotSupportedException(int count)
    : NotSupportedException($"A weekly timetable can't hold {count} one-time lessons.")
{
    public int Count { get; } = count;
}

public sealed class LessonWithoutGroupsException()
    : InvalidOperationException("The timetable has a lesson that no group attends.");

public sealed class TooManyOptionsException(string group, string choice)
    : NotSupportedException($"{group} has too many options for '{choice}'.")
{
    public string Group { get; } = group;
    public string Choice { get; } = choice;
}
