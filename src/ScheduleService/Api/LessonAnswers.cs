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
    public IResult Lessons(
        LessonRequest request,
        DayOfWeek? day,
        Parity? parity)
    {
        var published = current.Get();
        var selection = request.Select(published.Index);
        return answers.Json(
            published,
            $"week:{day}:{parity}:{selection.CacheKey}",
            () => new LessonsAnswer
            {
                Version = published.Version,
                Lessons = [.. FindWeekly(), .. FindDated()],
            });

        IEnumerable<TimetableLesson> FindWeekly()
        {
            var lessons = selection.FindWeekly(day)
                .Select(lesson => lesson.Lesson);
            if (parity is { } week)
            {
                return lessons.Where(lesson => lesson.Parity!.Value.IsMatch(week));
            }
            return lessons;
        }

        IEnumerable<TimetableLesson> FindDated()
        {
            // These don't depend on the kind of week.
            if (parity is not null)
            {
                return [];
            }
            return selection.FindDated(date: null)
                .Select(lesson => lesson.Lesson)
                .Where(lesson => !lesson.IsExam)
                .Where(lesson => day is null || lesson.Day == day);
        }
    }

    public IResult Exams(LessonRequest request)
    {
        var published = current.Get();
        var selection = request.Select(published.Index);
        return answers.Json(
            published,
            $"exams:{selection.CacheKey}",
            () =>
            {
                var exams = selection.FindDated(date: null)
                    .Select(lesson => lesson.Lesson)
                    .Where(lesson => lesson.IsExam);
                return new LessonsAnswer
                {
                    Version = published.Version,
                    Lessons = [.. exams],
                };
            });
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
                return Describe(published, selection, day);
            });
    }

    public IResult Dates(LessonRequest request)
    {
        var published = current.Get();
        var selection = request.Select(published.Index);
        return answers.Json(
            published,
            $"dates:{selection.CacheKey}",
            () =>
            {
                var days = DaySchedule.CreateAll(selection, academicCalendar)
                    .ToArray();
                var lessons = days.SelectMany(day => day.Lessons)
                    .Select(lesson => lesson.Lesson)
                    .DistinctBy(lesson => lesson.Id);
                return new DatesAnswer
                {
                    Version = published.Version,
                    Lessons = [.. lessons],
                    Dates = [.. days.Select(DescribeDate)],
                    GroupsWithoutTeachingDates = selection.GroupsWithoutTeachingDates,
                };
            });

        static DateWithLessons DescribeDate(DaySchedule day)
        {
            return new()
            {
                Date = day.Date,
                Day = day.Date.DayOfWeek,
                WeekParity = day.WeekParity,
                LessonIds = [.. day.Lessons.Select(lesson => lesson.Lesson.Id)],
            };
        }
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
                return Describe(published, selection, moment);
            });
    }

    public IResult Calendar(LessonRequest request)
    {
        var published = current.Get();
        var selection = request.Select(published.Index);
        var name = LessonCalendar.NameFor(selection, published.Timetable.Term);
        var fileName = $"{name}.ics";
        var question = $"calendar:{selection.CacheKey}";
        return answers.Calendar(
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

    private static DayAnswer Describe(
        PublishedTimetable published,
        LessonSelection selection,
        DaySchedule day)
    {
        return new()
        {
            Version = published.Version,
            Date = day.Date,
            Day = day.Date.DayOfWeek,
            Status = day.Status,
            WeekParity = day.WeekParity,
            Lessons = [.. day.Lessons.Select(lesson => lesson.Lesson)],
            GroupsWithoutTeachingDates = selection.GroupsWithoutTeachingDates,
        };
    }
}
