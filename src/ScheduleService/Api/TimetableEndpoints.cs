using System.Collections.Immutable;
using ScheduleService.Calendars;
using ScheduleService.Timetables;
using ScheduleService.Updates;

namespace ScheduleService.Api;

/// <summary>The public questions about the timetable.</summary>
public static class TimetableEndpoints
{
    public static void MapTimetable(this IEndpointRouteBuilder api)
    {
        api.MapGet("/status", GetStatus)
            .WithSummary("Which timetable is served and how fresh it is")
            .Produces<StatusAnswer>();
        api.MapGet("/groups", GetGroups)
            .WithSummary("All groups with what their students can choose")
            .Produces<ImmutableArray<TimetableGroup>>();
        api.MapGet("/groups/{name}", GetGroup)
            .WithSummary("One group with what its students can choose")
            .Produces<TimetableGroup>()
            .ProducesProblem(StatusCodes.Status404NotFound);
        api.MapGet("/teachers", GetTeachers)
            .WithSummary("The names of all teachers")
            .Produces<ImmutableArray<string>>();

        api.MapGet("/lessons", GetLessons)
            .WithSummary("The timetable of a group, a teacher or everyone: weekly lessons, then those with dates")
            .Produces<LessonsAnswer>()
            .ProducesRequestProblems();
        api.MapGet("/exams", GetExams)
            .WithSummary("The exams of a group, a teacher or everyone")
            .Produces<LessonsAnswer>()
            .ProducesRequestProblems();
        api.MapGet("/lessons/now", GetNow)
            .WithSummary("The lessons and exams that are taking place now")
            .Produces<DayAnswer>()
            .ProducesRequestProblems();
        api.MapGet("/lessons/today", GetToday)
            .WithSummary("The lessons and exams of today")
            .Produces<DayAnswer>()
            .ProducesRequestProblems();
        api.MapGet("/lessons/tomorrow", GetTomorrow)
            .WithSummary("The lessons and exams of tomorrow")
            .Produces<DayAnswer>()
            .ProducesRequestProblems();
        api.MapGet("/lessons/on/{day}", GetDay)
            .WithSummary("The lessons and exams of a date such as 2026-09-15, or of the next tuesday, today included")
            .Produces<DayAnswer>()
            .ProducesRequestProblems();
        api.MapGet("/lessons/dates", GetDates)
            .WithSummary("Every date of the semester that has lessons or exams")
            .Produces<DatesAnswer>()
            .ProducesRequestProblems();
        // Calendar applications can ask for the headers alone before they subscribe.
        api.MapMethods(
                "/calendar.ics",
                [HttpMethods.Get, HttpMethods.Head],
                GetCalendar)
            .WithSummary("The whole semester of a group or a teacher, for calendar applications to subscribe to")
            .Produces<string>(contentType: "text/calendar")
            .ProducesRequestProblems();
    }

    private static void ProducesRequestProblems(this RouteHandlerBuilder endpoint)
    {
        endpoint.ProducesProblem(StatusCodes.Status400BadRequest)
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status503ServiceUnavailable);
    }

    private static StatusAnswer GetStatus(CurrentTimetable current, RefreshStatus refresh)
    {
        var published = current.Get();
        var timetable = published.Timetable;
        var checks = refresh.Current;
        return new()
        {
            Version = published.Version,
            ChangedAt = published.ChangedAt,
            LastCheckedAt = checks.LastCheckedAt,
            LastSucceededAt = checks.LastSucceededAt,
            Term = timetable.Term,
            TeachingPeriods = published.Index.TeachingPeriods,
            ExamPeriods = published.Index.ExamPeriods,
            GroupCount = timetable.Groups.Length,
            TeacherCount = timetable.Teachers.Length,
            LessonCount = timetable.Lessons.Length,
            GroupsWithoutTeachingDates = published.Index.GroupsWithoutTeachingDates,
            Problems = checks.Problems,
        };
    }

    private static IResult GetGroups(CurrentTimetable current, AnswerCache answers)
    {
        var published = current.Get();
        return answers.Json(
            published,
            question: "groups",
            () => published.Timetable.Groups);
    }

    private static IResult GetGroup(
        string name,
        CurrentTimetable current,
        AnswerCache answers)
    {
        var published = current.Get();
        var group = published.Index
            .Group(name)
            .Group;
        return answers.Json(
            published,
            question: $"group:{group.Name}",
            () => group);
    }

    private static IResult GetTeachers(CurrentTimetable current, AnswerCache answers)
    {
        var published = current.Get();
        return answers.Json(
            published,
            question: "teachers",
            () => published.Timetable.Teachers);
    }

    private static IResult GetLessons(
        [AsParameters] LessonRequest request,
        string? day,
        string? parity,
        LessonAnswers answers)
    {
        var dayOfWeek = RequestParameters.ParseDay(day);
        var week = RequestParameters.ParseParity(parity);
        return answers.Lessons(
            request,
            dayOfWeek,
            week);
    }

    private static IResult GetExams([AsParameters] LessonRequest request, LessonAnswers answers)
    {
        return answers.Exams(request);
    }

    private static IResult GetNow([AsParameters] LessonRequest request, LessonAnswers answers)
    {
        return answers.Now(request);
    }

    private static IResult GetToday(
        [AsParameters] LessonRequest request,
        FacultyClock clock,
        LessonAnswers answers)
    {
        return answers.On(request, clock.Today);
    }

    private static IResult GetTomorrow(
        [AsParameters] LessonRequest request,
        FacultyClock clock,
        LessonAnswers answers)
    {
        return answers.On(request, clock.Today.AddDays(1));
    }

    private static IResult GetDay(
        string day,
        [AsParameters] LessonRequest request,
        FacultyClock clock,
        LessonAnswers answers)
    {
        return answers.On(request, RequestParameters.ParseDate(day, clock));
    }

    private static IResult GetDates([AsParameters] LessonRequest request, LessonAnswers answers)
    {
        return answers.Dates(request);
    }

    private static IResult GetCalendar([AsParameters] LessonRequest request, LessonAnswers answers)
    {
        return answers.Calendar(request);
    }
}
