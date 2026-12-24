using ScheduleLib.Application.Core;

namespace ScheduleLib.Cli;

public sealed class ScheduleExportResult : ExportResult
{
    public int LessonCount { get; set; }

    public int TeacherCount { get; set; }

    internal override string Counts => $"{LessonCount} lessons, {TeacherCount} teachers";
}

/// <summary>What every export of the latest period reports about the lessons it selects.</summary>
public sealed class LatestPeriodExport(Schedule schedule, LatestPeriodFilteredScheduleProvider latestPeriod)
{
    public const string NoTeachersWarning = "The latest period contains no teachers.";

    public FilteredSchedule Select(ExportRun<ScheduleExportResult> export)
    {
        var latest = latestPeriod.Get();
        var lessonCount = latest.EnumerateWeeklyLessons()
            .Count();
        var teacherCount = latest.Teachers.Count();
        export.Result.LessonCount = lessonCount;
        export.Result.TeacherCount = teacherCount;

        var omitted = schedule.EnumerateWeeklyLessons().Count() - lessonCount;
        if (omitted > 0)
        {
            export.Warnings.Add($"Latest-period selection omits {omitted} weekly lessons from other periods.");
        }

        if (teacherCount == 0)
        {
            export.Warnings.Add(NoTeachersWarning);
        }

        return latest;
    }
}
