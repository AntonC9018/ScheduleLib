using System.Collections.Immutable;
using ScheduleService.Calendars;
using ScheduleService.Timetables;
using ScheduleService.Updates;

namespace ScheduleService.Api;

/// <summary>Answers the questions about lessons from the timetable in memory.</summary>
public sealed class LessonAnswers(
    CurrentTimetable current,
    AnswerCache answers,
    AcademicCalendar academicCalendar,
    LessonCalendar lessonCalendar,
    FacultyClock clock)
{
    public IResult Week(
        LessonRequest request,
        DayOfWeek? day,
        Parity? parity)
    {
        var published = current.Get();
        var selection = request.Select(published.Index);
        return answers.Json(
            published,
            $"week:{day}:{parity}:{selection.CacheKey}",
            () => new WeekAnswer
            {
                Version = published.Version,
                Lessons = [.. FindLessons()],
            });

        IEnumerable<TimetableLesson> FindLessons()
        {
            var lessons = selection.Find(day)
                .Select(lesson => lesson.Lesson);
            if (parity is { } week)
            {
                return lessons.Where(lesson => lesson.Parity.IsMatch(week));
            }
            return lessons;
        }
    }

    public IResult On(LessonRequest request, DateOnly date)
    {
        var published = current.Get();
        var selection = request.Select(published.Index);
        return answers.Json(
            published,
            $"day:{date:O}:{selection.CacheKey}",
            () =>
            {
                var day = FindDay(selection, date);
                return Describe(published, day);
            });
    }

    public IResult Now(LessonRequest request)
    {
        var published = current.Get();
        var selection = request.Select(published.Index);
        var now = clock.Now;
        return answers.Json(
            published,
            $"now:{now:yyyy-MM-ddTHH:mm}:{selection.CacheKey}",
            () =>
            {
                var date = DateOnly.FromDateTime(now);
                var time = TimeOnly.FromDateTime(now);
                var moment = FindDay(selection, date)
                    .During(time);
                return Describe(published, moment);
            });
    }

    public IResult Calendar(LessonRequest request)
    {
        var published = current.Get();
        var selection = request.Select(published.Index);
        var name = LessonCalendar.NameFor(selection, published.Timetable.Term);
        var fileName = $"{name}.ics";
        var question = $"calendar:{selection.CacheKey}";
        return answers.File(
            published,
            fileName: fileName,
            question: question,
            () => lessonCalendar.Write(
                selection,
                name,
                published.ChangedAt));
    }

    private DaySchedule FindDay(LessonSelection selection, DateOnly date)
    {
        return DaySchedule.Create(
            selection,
            date,
            academicCalendar);
    }

    private static DayAnswer Describe(PublishedTimetable published, DaySchedule day)
    {
        return new()
        {
            Version = published.Version,
            Date = day.Date,
            Day = day.Date.DayOfWeek,
            Status = day.Status,
            WeekParity = day.WeekParity,
            Lessons = [.. day.Lessons.Select(lesson => lesson.Lesson)],
            GroupsWithoutTeachingDates = published.Index.GroupsWithoutTeachingDates,
        };
    }
}
