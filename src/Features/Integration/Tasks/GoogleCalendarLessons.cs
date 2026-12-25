using System.Diagnostics.CodeAnalysis;
using System.Runtime.InteropServices;
using Anton.Utilities.Building;
using Anton.Utilities.ScopedConfigs;
using AutoConstructor.Attributes;
using Google;
using Google.Apis.Calendar.v3;
using Google.Apis.Calendar.v3.Data;
using Microsoft.Extensions.Options;
using ScheduleLib.Application.Config;
using ScheduleLib.Dates;
using ScheduleLib.Generation;
using Event = Google.Apis.Calendar.v3.Data.Event;

namespace ScheduleLib.Application.Core;

[AutoConstructor]
public sealed partial class UpdateLessonsInGoogleCalendarTaskHandler
{
    private readonly ScheduledTimeEventsProvider _eventsProvider;
    private readonly DataProvider<BuiltGoogleCalendarConfig> _configProvider;
    private readonly IOptions<StudyYearOptions> _studyYearOptions;
    private readonly ScopeFilteredScheduleProvider _filteredScheduleProvider;
    private readonly LessonTextDisplayHandler.Services _lessonDisplayServices;
    private readonly LessonTimeConfig _timeConfig;
    private readonly GoogleApiHelper _helper;

    private static readonly string[] Scopes =
    [
        CalendarService.Scope.Calendar,
    ];

    public IReadOnlyList<Event> BuildDesiredEvents(CancellationToken cancellationToken)
    {
        var lessonDisplay = new LessonTextDisplayHandler(
            _lessonDisplayServices,
            new()
            {
                PrintsTeacherName = false,
                PrintsGroupNames = true,
                PrintsSubGroup = true,
            });

        var filteredSchedule = _filteredScheduleProvider.Get();
        var lessons = filteredSchedule.Lessons;
        var timeEvents = _eventsProvider
            .Get(new()
            {
                Semester = _studyYearOptions.Value.Semester,
                Lessons = lessons,
            })
            .OrderBy(x => x.Event.First);

        const string locationId = "Chișinău, Moldova";
        const string timeZoneId = "Europe/Chisinau";
        var colorConverter = new LessonToColorConverter();
        var result = new List<Event>();
        foreach (var timeEvent in timeEvents)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var schedule = filteredSchedule.Source;
            var lesson = schedule.Get(timeEvent.LessonId);
            var course = schedule.Get(lesson.Lesson.Course);

            DateTimeOffset DateTimeFirst(TimeOnly time)
            {
                var zone = TimeZoneInfo.FindSystemTimeZoneById(timeZoneId);
                var date = timeEvent.Event.First;
                var dateTime = new DateTime(date, time);
                var offset = zone.GetUtcOffset(dateTime);
                return new DateTimeOffset(dateTime, offset);
            }

            var notRichText = new NotRichText();
            lessonDisplay.Handle(new()
            {
                Lesson = lesson,
                StringBuilder = new(),
                ColumnWidth = 1,
                LessonTimeConfig = _timeConfig,
                Schedule = filteredSchedule.Source,
                TextDescriptor = notRichText,
            });

            string[] GetRecurrence()
            {
                var e = timeEvent.Event;
                if (!e.IsRepeated)
                {
                    return [];
                }
                return [$"RRULE:FREQ=DAILY;INTERVAL={e.DayInterval};COUNT={e.Count}"];
            }

            var color = colorConverter.GetColorId(lesson);

            var ev = new Event
            {
                Summary = course.FullName,
                Start = new()
                {
                    TimeZone = timeZoneId,
                    DateTimeDateTimeOffset = DateTimeFirst(timeEvent.TimeInterval.Start),
                },
                End = new()
                {
                    TimeZone = timeZoneId,
                    DateTimeDateTimeOffset = DateTimeFirst(timeEvent.TimeInterval.End),
                },
                Description = notRichText.GetString(),
                Location = locationId,
                Recurrence = GetRecurrence(),
                ColorId = color.AsString(),
            };
            result.Add(ev);
        }
        return result;
    }

    public async Task Update(CancellationToken cancellationToken)
    {
        var config = _configProvider.Get();
        if (config is null)
        {
            throw new GoogleCalendarConfigMissingException();
        }
        if (config.CalendarName == "primary")
        {
            throw new PrimaryGoogleCalendarSyncNotSupportedException();
        }

        var credential = await _helper.CredentialResolver.Resolve(
            config.Credentials.Build(),
            Scopes,
            cancellationToken);
        using var service = new CalendarService(_helper.CreateServiceInitializer(credential));

        var desired = BuildDesiredEvents(cancellationToken);
        var calendarId = await service.MakeSureCleanCalendarWithSummary(
            new Calendar
            {
                Summary = config.CalendarName,
                Location = "Chișinău, Moldova",
                TimeZone = "Europe/Chisinau",
            },
            cancellationToken);
        using var runner = _helper.RunnerProvider.Create(cancellationToken);
        foreach (var ev in desired)
        {
            runner.Add([SuppressMessage(category: "ReSharper", checkId: "AccessToDisposedClosure")] async (token) =>
            {
                await GoogleApiRetryHelper.ExecuteWithRetryAsync(
                    async () =>
                    {
                        await service.Events.Insert(ev, calendarId)
                            .ExecuteAsync(token);
                    },
                    token);
            });
        }
        await runner.WhenDone();
        return;
    }
}

file sealed class LessonToColorConverter()
{
    private GoogleCalendarColorId _nextColor;

    private Dictionary<(LessonGroups Groups, GroupPartitionKey Partition, CourseId Course), GoogleCalendarColorId>
        lessonToColorMap = new();

    public GoogleCalendarColorId GetColorId(AnyLessonAccessor lesson)
    {
        ref readonly var l = ref lesson.Lesson;
        var course = l.Course;
        var groups = l.Groups;
        var partitionKey = l.GroupPartitionKey;
        var key = (groups, partitionKey, course);

        lock (this)
        {
            ref var v = ref CollectionsMarshal.GetValueRefOrAddDefault(
                lessonToColorMap,
                key,
                out bool exists);
            if (!exists)
            {
                v = _nextColor;
                _nextColor++;
                if (_nextColor == GoogleCalendarColorId.Count)
                {
                    _nextColor = default;
                }
            }
            return v;
        }
    }
}

public enum GoogleCalendarColorId
{
    Blue,
    Green,
    Purple,
    Red,
    Yellow,
    Orange,
    Turquoise,
    Gray,
    BoldBlue,
    BoldGreen,
    Tomato,
    Count,
}

public static class GoogleCalendarColorHelper
{
    public static string AsString(this GoogleCalendarColorId colorId)
    {
        return ((int) colorId + 1).ToString();
    }
}

internal static class GoogleCalendarServiceExtensions
{
    public static async Task<bool> CheckCalendarExists(
        this CalendarService service,
        string calendarName,
        CancellationToken cancellationToken)
    {
        return await GoogleApiRetryHelper.ExecuteWithRetryAsync(
            async () =>
            {
                try
                {
                    var response = await service.CalendarList.Get(calendarName)
                        .ExecuteAsync(cancellationToken);
                    _ = response;
                    return true;
                }
                catch (GoogleApiException ex) when (ex.HttpStatusCode == System.Net.HttpStatusCode.NotFound)
                {
                    return false;
                }
            },
            cancellationToken);
    }

    public static async Task<string> MakeSureCleanCalendarWithSummary(
        this CalendarService service,
        Calendar calendar,
        CancellationToken cancellationToken)
    {
        var calendars = await GoogleApiRetryHelper.ExecuteWithRetryAsync(
            async () =>
            {
                var calendars = await service.CalendarList.List()
                    .ExecuteAsync(cancellationToken);
                return calendars;
            },
            cancellationToken);
        if (calendars.Items.FirstOrDefault(x => x.Summary == calendar.Summary) is { } c)
        {
            await GoogleApiRetryHelper.ExecuteWithRetryAsync(
                async () =>
                {
                    await service.Calendars.Delete(c.Id)
                        .ExecuteAsync(cancellationToken);
                },
                cancellationToken);
        }
        return await GoogleApiRetryHelper.ExecuteWithRetryAsync(
            async () =>
            {
                var result = await service.Calendars.Insert(calendar)
                    .ExecuteAsync(cancellationToken);
                return result.Id;
            },
            cancellationToken);
    }
}
