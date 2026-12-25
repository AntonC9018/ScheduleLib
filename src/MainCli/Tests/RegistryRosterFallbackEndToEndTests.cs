using System.Globalization;
using AngleSharp.Dom;
using AngleSharp.Html.Dom;
using AngleSharp.Html.Parser;
using Anton.Utilities.DependencyInjection.ScopePlans;
using Anton.Utilities.Layers;
using Microsoft.Extensions.DependencyInjection;
using ScheduleLib;
using ScheduleLib.Application.Config;
using ScheduleLib.Application.Core;
using ScheduleLib.Builders;
using ScheduleLib.Dates;
using ScheduleLib.OnlineRegistry;
using ScheduleLib.Parsing;
using ScheduleLib.Parsing.GroupParser;
using Tests.ScheduleCommon;

namespace MainCli.Tests;

public sealed class RegistryRosterFallbackEndToEndTests
{
    private sealed record RemoteRow(
        int Id,
        string Date,
        string ShortDate,
        string Mode,
        string Topic,
        string[] Marks);

    private sealed record SubmittedForm(
        string Mode,
        string Topic,
        string Date,
        string[] Marks);

    private readonly record struct DatedColumn(DateOnly Date, Attendance[] Marks);

    private sealed class NumberedTopics : ILessonTopics
    {
        public string? Get(in AttendanceLookupKey key)
        {
            var prefix = key.LessonType switch
            {
                LessonType.Curs => "Lecture",
                LessonType.Seminar => "Seminar",
                _ => "Lab",
            };
            return $"{prefix} {key.DayIndex + 1}";
        }
    }

    private sealed class EmptyTopics : ILessonTopics
    {
        public string? Get(in AttendanceLookupKey key) => null;
    }

    private sealed class TestNavigator(CourseId course, GroupLink[] groups) : IRegistrySyncNavigator
    {
        public Dictionary<Uri, string[]> Rosters { get; } = [];
        public Dictionary<Uri, List<RemoteRow>> LessonsByUri { get; } = [];
        public List<SubmittedForm> Submissions { get; } = [];
        public List<Uri> ReadUris { get; } = [];

        public Task<IEnumerable<CourseLink>> GetCourses(Semester semester)
        {
            var courseUri = new Uri("https://registry.test/course");
            return Task.FromResult<IEnumerable<CourseLink>>([new(course, courseUri)]);
        }

        public Task<IEnumerable<GroupLink>> GetGroups(CourseLink link)
            => Task.FromResult<IEnumerable<GroupLink>>(groups);

        public async Task<IDocument> GetHtml(Uri uri)
        {
            ReadUris.Add(uri);
            if (uri.AbsolutePath == "/add")
            {
                var rawList = Uri.UnescapeDataString(uri.Query[6..]);
                var listUri = new Uri(rawList);
                var roster = Rosters[listUri];
                var rows = BuildFormRows(roster: roster, marks: null);
                var html =
                    $"<form><input id='LessonDate'><select id='LessonMode'><option value='laborator'>Lab</option><option value='curs'>Curs</option><option value='seminar'>Seminar</option></select><textarea id='LessonTopic'></textarea><table><tr><th>NN</th><th>Name</th><th>Spec</th><th>frecvența/nota</th></tr>{rows}</table></form>";
                return await new HtmlParser().ParseDocumentAsync(html);
            }

            if (uri.AbsolutePath == "/edit")
            {
                var queryParts = uri.Query.TrimStart('?').Split('&');
                var rawList = Uri.UnescapeDataString(queryParts[0][5..]);
                var listUri = new Uri(rawList);
                var lessonId = int.Parse(queryParts[1][3..], CultureInfo.InvariantCulture);
                var roster = Rosters[listUri];
                var remote = LessonsByUri[listUri].Single(item => item.Id == lessonId);
                var rows = BuildFormRows(roster: roster, marks: remote.Marks);
                var html =
                    $"<form><input id='LessonDate' value='{remote.Date}'><select id='LessonMode'><option value='laborator'>Lab</option><option value='curs'>Curs</option><option value='seminar'>Seminar</option></select><textarea id='LessonTopic'>{remote.Topic}</textarea><table><tr><th>NN</th><th>Name</th><th>Spec</th><th>frecvența/nota</th></tr>{rows}</table></form>";
                return await new HtmlParser().ParseDocumentAsync(html);
            }

            if (uri.AbsolutePath.StartsWith("/details/", StringComparison.Ordinal))
            {
                var idText = uri.Segments[^1];
                return await new HtmlParser().ParseDocumentAsync($"<input name='id' value='{idText}'>");
            }

            var escaped = Uri.EscapeDataString(uri.ToString());
            var listLessons = LessonsByUri.GetValueOrDefault(uri) ?? [];
            if (listLessons.Count == 0)
            {
                var emptyHtml =
                    $"<div><a href='https://registry.test/add?list={escaped}'>Adaugare</a></div><table><tr><th>lesson</th></tr></table>";
                return await new HtmlParser().ParseDocumentAsync(emptyHtml);
            }

            var rosterNames = Rosters[uri];
            var lessonRows = string.Join(
                "",
                listLessons.Select(item =>
                    $"<tr><td><a href='https://registry.test/details/{item.Id}'>{item.Date}</a> {item.Mode}</td><td>1 {item.Topic}</td><td><a href='https://registry.test/edit?list={escaped}&id={item.Id}'>edit</a></td></tr>"));
            var headers = string.Join("", listLessons.Select(item => $"<th>{item.ShortDate}, {item.Mode}</th>"));
            var studentRows = string.Join(
                "",
                rosterNames.Select((name, studentIdx) =>
                {
                    var cells = string.Join(
                        "",
                        listLessons.Select(item =>
                        {
                            var mark = studentIdx < item.Marks.Length ? item.Marks[studentIdx] : "";
                            return $"<td>{mark}</td>";
                        }));
                    return $"<tr><td>{studentIdx + 1}</td><td>{name}</td><td>spec</td>{cells}</tr>";
                }));
            var fullHtml =
                $"<div><a href='https://registry.test/add?list={escaped}'>Adaugare</a></div><table><tr><th>lesson</th></tr>{lessonRows}</table><table><tr><th>NN</th><th>Name</th><th>Spec</th>{headers}</tr>{studentRows}</table>";
            return await new HtmlParser().ParseDocumentAsync(fullHtml);
        }

        public Task SubmitLesson(IDocument document)
        {
            var mode = document.QuerySelector<IHtmlSelectElement>("#LessonMode")!.Value ?? "";
            var topic = document.QuerySelector<IHtmlTextAreaElement>("#LessonTopic")!.Value;
            var date = document.QuerySelector<IHtmlInputElement>("#LessonDate")!.Value;
            var marks = document.QuerySelectorAll<IHtmlInputElement>("input[name^=student-]")
                .Select(input => input.Value)
                .ToArray();
            Submissions.Add(new SubmittedForm(
                Mode: mode,
                Topic: topic,
                Date: date,
                Marks: marks));
            return Task.CompletedTask;
        }

        public Task SubmitDelete(IDocument document) => Task.CompletedTask;

        private static string BuildFormRows(string[] roster, string[]? marks)
        {
            return string.Join(
                "",
                roster.Select((name, index) =>
                {
                    var mark = marks is not null && index < marks.Length ? marks[index] : "";
                    return $"<tr><td>{index + 1}</td><td>{name}</td><td>spec</td><td><input name='student-{index}' value='{mark}'></td></tr>";
                }));
        }
    }

    private sealed class Harness : IAsyncDisposable
    {
        public ServiceProvider Provider { get; }
        public PlannedScope<LoadedSchedule> Scope { get; }
        public CourseId Course { get; }
        public GroupId Dj2502 { get; }
        public GroupId Dj2503 { get; }
        public GroupId Dj2504 { get; }

        private Harness(
            ServiceProvider provider,
            PlannedScope<LoadedSchedule> scope,
            CourseId course,
            GroupId dj2502,
            GroupId dj2503,
            GroupId dj2504)
        {
            Provider = provider;
            Scope = scope;
            Course = course;
            Dj2502 = dj2502;
            Dj2503 = dj2503;
            Dj2504 = dj2504;
        }

        public static async Task<Harness> Create(
            bool includeHostCurs = true,
            bool sharedCursWithDj2503 = true,
            bool parallelMovedLab = false,
            bool includeTwoDj2503Labs = false,
            bool includeSeminars = false,
            bool includeJointLab = false,
            bool includeExtraSharedTuesdayCurs = false,
            bool coScheduleAlternativeCourseWithDj2503Lab = false)
        {
            var builder = new ScheduleBuilder();
            builder.GroupParseContext = GroupParseContext.Create(new()
            {
                CurrentStudyYear = new(2026),
            });
            var course = builder.Course("Progr. C++");
            var dj2502 = builder.Group("DJ2502(ru)");
            var dj2503 = builder.Group("DJ2503(en)");
            var dj2504 = builder.Group("DJ2504(ro)");
            var teacher = builder.Teacher("Anton Curmanschii");

            if (includeHostCurs)
            {
                builder.RegularLesson(lesson =>
                {
                    lesson.Course(course);
                    if (sharedCursWithDj2503)
                    {
                        lesson.Groups([dj2502, dj2503]);
                    }
                    else
                    {
                        lesson.Group(dj2502);
                    }

                    lesson.Type(LessonType.Curs);
                    lesson.DayOfWeek(DayOfWeek.Thursday);
                    lesson.TimeSlot(new TimeSlot(3));
                    lesson.Teacher(teacher);
                });
            }

            if (includeExtraSharedTuesdayCurs)
            {
                builder.RegularLesson(lesson =>
                {
                    lesson.Course(course);
                    lesson.Groups([dj2502, dj2503]);
                    lesson.Type(LessonType.Curs);
                    lesson.DayOfWeek(DayOfWeek.Tuesday);
                    lesson.TimeSlot(TimeSlot.First);
                    lesson.Teacher(teacher);
                });
            }

            var sub1Day = parallelMovedLab ? DayOfWeek.Tuesday : DayOfWeek.Monday;
            var sub1Slot = parallelMovedLab ? new TimeSlot(2) : TimeSlot.First;
            builder.RegularLesson(lesson =>
            {
                lesson.Course(course);
                lesson.Group(dj2502);
                lesson.SubGroup(new SubGroup("I"));
                lesson.Type(LessonType.Lab);
                lesson.DayOfWeek(sub1Day);
                lesson.TimeSlot(sub1Slot);
                lesson.Teacher(teacher);
            });

            builder.RegularLesson(lesson =>
            {
                lesson.Course(course);
                lesson.Group(dj2503);
                lesson.Type(LessonType.Lab);
                lesson.DayOfWeek(DayOfWeek.Tuesday);
                lesson.TimeSlot(new TimeSlot(2));
                lesson.Teacher(teacher);
            });

            if (coScheduleAlternativeCourseWithDj2503Lab)
            {
                // DJ2503 splits between this course and an alternative one at the weekly 11:30 lab.
                var alternativeCourse = builder.Course("Progr. Java");
                builder.RegularLesson(lesson =>
                {
                    lesson.Course(alternativeCourse);
                    lesson.Group(dj2503);
                    lesson.Type(LessonType.Lab);
                    lesson.DayOfWeek(DayOfWeek.Tuesday);
                    lesson.TimeSlot(new TimeSlot(2));
                });
            }

            if (includeTwoDj2503Labs)
            {
                builder.RegularLesson(lesson =>
                {
                    lesson.Course(course);
                    lesson.Group(dj2503);
                    lesson.Type(LessonType.Lab);
                    lesson.DayOfWeek(DayOfWeek.Tuesday);
                    lesson.TimeSlot(new TimeSlot(1));
                    lesson.Parity(Parity.OddWeek);
                    lesson.Teacher(teacher);
                });
            }

            if (includeJointLab)
            {
                builder.RegularLesson(lesson =>
                {
                    lesson.Course(course);
                    lesson.Groups([dj2502, dj2503]);
                    lesson.Type(LessonType.Lab);
                    lesson.DayOfWeek(DayOfWeek.Wednesday);
                    lesson.TimeSlot(TimeSlot.First);
                    lesson.Teacher(teacher);
                });
            }

            if (includeSeminars)
            {
                builder.RegularLesson(lesson =>
                {
                    lesson.Course(course);
                    lesson.Group(dj2502);
                    lesson.Type(LessonType.Seminar);
                    lesson.DayOfWeek(DayOfWeek.Wednesday);
                    lesson.TimeSlot(TimeSlot.First);
                    lesson.Teacher(teacher);
                });
                builder.RegularLesson(lesson =>
                {
                    lesson.Course(course);
                    lesson.Group(dj2503);
                    lesson.Type(LessonType.Seminar);
                    lesson.DayOfWeek(DayOfWeek.Wednesday);
                    lesson.TimeSlot(new TimeSlot(1));
                    lesson.Teacher(teacher);
                });
            }

            var schedule = builder.Build();
            var services = new ServiceCollection();
            AppConfiguration.ConfigureServices(services);
            FixedSchedule.Register(services, schedule);
            var provider = AppConfiguration.BuildServiceProvider(services);
            AppConfiguration.ConfigureLayeredConfig(provider);
            var unusedSource = new ScheduleSource(DataDirectory: AppContext.BaseDirectory);
            var owner = new TeacherLayerConfig
            {
                TeacherName = NameHelper.Parse(TestProfiles.Owner),
            };
            var scope = await provider.OpenScopeAsync<LoadedSchedule>(
                inputs => inputs.Add(unusedSource)
                    .Add(owner),
                CancellationToken.None);
            return new Harness(
                provider: provider,
                scope: scope,
                course: course,
                dj2502: dj2502,
                dj2503: dj2503,
                dj2504: dj2504);
        }

        public void EnableDeletePolicy()
        {
            var tree = Provider.GetRequiredService<TreeBuilder>();
            var defaults = tree.Defaults;
            var registryBuilder = defaults.Builder<RegistryConfig>();
            registryBuilder.ConfigureValue(config =>
            {
                config.ExtraLessonInstanceAction = ExtraLessonInstanceAction.Delete;
            });
        }

        public Task<IReadOnlyList<RegistrySyncAction>> Plan(
            TestNavigator navigator,
            StudentAttendanceList attendance,
            RegistrySyncDiagnostics diagnostics,
            bool hasAttendanceSources = true,
            ILessonTopics? lessonTopics = null)
        {
            var handler = Scope.Services.GetRequiredService<AddLessonsToOnlineRegistryTaskHandler>();
            var filter = Scope.Services.GetRequiredService<CurrentTeacherLessonFilterProvider>()
                .Get();
            return handler.Plan(
                new()
                {
                    Navigator = navigator,
                    Attendance = attendance,
                    HasAttendanceSources = hasAttendanceSources,
                    LessonTopics = lessonTopics ?? new NumberedTopics(),
                    Semester = Semester.Sem1,
                    Diagnostics = diagnostics,
                    LessonFilter = filter,
                },
                explicitApply: true);
        }

        public async ValueTask DisposeAsync()
        {
            await Scope.DisposeAsync();
            await Provider.DisposeAsync();
        }
    }

    private static GroupLink SingleLink(GroupId group, string uri, SubGroup? subGroup = null)
    {
        var foundGroups = new FoundGroups
        {
            Value = [group],
            IsWildcard = false,
        };
        var partition = new GroupPartitionKey(subGroup ?? SubGroup.All, Specialization.All);
        var listUri = new Uri(uri);
        var evalUri = new Uri($"{uri}/eval");
        return new GroupLink(
            foundGroups,
            partition,
            uri: listUri,
            evaluationUri: evalUri);
    }

    private static StudentAttendanceList BuildSheetAttendance(
        CourseId course,
        LessonGroups groups,
        LessonType lessonType,
        string[] studentNames,
        DatedColumn[]? datedColumns = null,
        Attendance[][]? undatedColumns = null)
    {
        var builder = new AllStudentAttendanceListBuilder();
        AddSheet(
            builder,
            course,
            groups,
            lessonType,
            studentNames,
            datedColumns,
            undatedColumns);
        return builder.Build();
    }

    private static void AddSheet(
        AllStudentAttendanceListBuilder builder,
        CourseId course,
        LessonGroups groups,
        LessonType lessonType,
        string[] studentNames,
        DatedColumn[]? datedColumns = null,
        Attendance[][]? undatedColumns = null)
    {
        var sheet = builder.List(new StudentsLookupKey(
            courseId: course,
            groups: groups,
            groupPartition: GroupPartitionKey.All,
            lessonType: lessonType));
        if (datedColumns is not null)
        {
            var dates = datedColumns
                .Select(col => new AttendanceDate
                {
                    Year = col.Date.Year,
                    Month = col.Date.Month,
                    Day = col.Date.Day,
                })
                .ToArray();
            sheet.AddAttendanceDates(dates);
            for (int studentIndex = 0; studentIndex < studentNames.Length; studentIndex++)
            {
                var studentName = NameHelper.Parse(studentNames[studentIndex]);
                var student = sheet.Student(studentName);
                foreach (var column in datedColumns)
                {
                    student.Day(column.Marks[studentIndex]);
                }
            }
        }
        else if (undatedColumns is not null)
        {
            for (int studentIndex = 0; studentIndex < studentNames.Length; studentIndex++)
            {
                var studentName = NameHelper.Parse(studentNames[studentIndex]);
                var student = sheet.Student(studentName);
                foreach (var column in undatedColumns)
                {
                    student.Day(column[studentIndex]);
                }
            }
        }
    }

    private static RemoteRow Row(
        int id,
        string date,
        string shortDate,
        string mode,
        string topic,
        string[] marks)
    {
        return new RemoteRow(
            Id: id,
            Date: date,
            ShortDate: shortDate,
            Mode: mode,
            Topic: topic,
            Marks: marks);
    }

    [Fact]
    public async Task CrossListFallbackCreatesScopedEnglishLabsLeavesOthersBlankAndSecondSyncIsIdempotent()
    {
        await using var h = await Harness.Create(includeHostCurs: true, sharedCursWithDj2503: false);
        var hostLink = SingleLink(h.Dj2502, "https://registry.test/dj2502");
        var primaryEnLink = SingleLink(h.Dj2503, "https://registry.test/dj2501-en");
        var sub1Link = SingleLink(h.Dj2502, "https://registry.test/dj2502-s1", new SubGroup("I"));
        var navigator = new TestNavigator(h.Course, [hostLink, primaryEnLink, sub1Link]);
        navigator.Rosters[hostLink.Uri] = ["Russian One", "Straggler One"];
        navigator.Rosters[primaryEnLink.Uri] = ["English One"];
        navigator.Rosters[sub1Link.Uri] = ["Russian One"];
        navigator.LessonsByUri[hostLink.Uri] =
        [
            Row(
                id: 1,
                date: "03.09.2026 13:15",
                shortDate: "03.09.26 13:15",
                mode: "curs",
                topic: "Lecture 1",
                marks: ["", ""]),
        ];

        var attendance = BuildSheetAttendance(
            h.Course,
            [h.Dj2503],
            LessonType.Lab,
            ["English One", "Straggler One"],
            datedColumns: [new DatedColumn(new DateOnly(year: 2026, month: 9, day: 1), [Attendance.Present, Attendance.NotPresent])]);

        var diagnostics = new RegistrySyncDiagnostics();
        var actions = await h.Plan(navigator, attendance, diagnostics);

        var hostActions = actions.Where(action => action.Destination == hostLink.Uri.ToString())
            .ToArray();
        var sept1LabDate = new DateTime(year: 2026, month: 9, day: 1, hour: 11, minute: 30, second: 0);
        var firstFallbackCreate = Assert.Single(
            hostActions,
            action => action.Kind == RegistrySyncActionKind.Create && action.Date == sept1LabDate);
        Assert.Equal(expected: "Lab 1 (DJ2503 (en))", actual: firstFallbackCreate.Topic);

        await firstFallbackCreate.Execute(CancellationToken.None);
        var submitted = Assert.Single(navigator.Submissions);
        Assert.Equal(expected: ["", "a"], actual: submitted.Marks);

        var sept3CursDate = new DateTime(year: 2026, month: 9, day: 3, hour: 13, minute: 15, second: 0);
        var sept3CursUpdate = Assert.Single(hostActions, action => action.Date == sept3CursDate);
        Assert.Equal(expected: RegistrySyncActionKind.Update, actual: sept3CursUpdate.Kind);
        Assert.Equal(expected: "Lecture 1 (DJ2502 (ru))", actual: sept3CursUpdate.Topic);

        Assert.DoesNotContain(
            diagnostics.Items,
            item => item.Kind == RegistrySyncDiagnosticKind.AttendanceStudentsNotInRegistry
                && item.Group == "DJ2503");

        navigator.LessonsByUri[hostLink.Uri] =
        [
            Row(
                id: 1,
                date: "03.09.2026 13:15",
                shortDate: "03.09.26 13:15",
                mode: "curs",
                topic: "Lecture 1 (DJ2502 (ru))",
                marks: ["", ""]),
            Row(
                id: 2,
                date: "01.09.2026 11:30",
                shortDate: "01.09.26 11:30",
                mode: "laborator",
                topic: "Lab 1 (DJ2503 (en))",
                marks: ["", "a"]),
        ];
        var secondActions = await h.Plan(navigator, attendance, new RegistrySyncDiagnostics());
        var secondHostActions = secondActions.Where(action => action.Destination == hostLink.Uri.ToString())
            .ToArray();
        Assert.DoesNotContain(secondHostActions, action => action.Date == sept1LabDate);
        Assert.DoesNotContain(secondHostActions, action => action.Date == sept3CursDate);
    }

    [Fact]
    public async Task CrossListFallbackUsesSubgroupListHoldingEveryUncoveredStudent()
    {
        await using var h = await Harness.Create(includeHostCurs: true, sharedCursWithDj2503: false);
        var hostLink = SingleLink(h.Dj2502, "https://registry.test/dj2502");
        var primaryEnLink = SingleLink(h.Dj2503, "https://registry.test/dj2501-en");
        var sub1Link = SingleLink(h.Dj2502, "https://registry.test/dj2502-s1", new SubGroup("I"));
        var sub2Link = SingleLink(h.Dj2502, "https://registry.test/dj2502-s2", new SubGroup("II"));
        var navigator = new TestNavigator(h.Course, [hostLink, primaryEnLink, sub1Link, sub2Link]);
        navigator.Rosters[hostLink.Uri] = ["Russian One", "Straggler One", "Russian Two"];
        navigator.Rosters[primaryEnLink.Uri] = ["English One"];
        navigator.Rosters[sub1Link.Uri] = ["Russian One"];
        navigator.Rosters[sub2Link.Uri] = ["Straggler One", "Russian Two"];

        var sept1 = new DateOnly(year: 2026, month: 9, day: 1);
        var attendance = BuildSheetAttendance(
            h.Course,
            [h.Dj2503],
            LessonType.Lab,
            ["English One", "Straggler One"],
            datedColumns: [new DatedColumn(sept1, [Attendance.Present, Attendance.NotPresent])]);

        var actions = await h.Plan(navigator, attendance, new RegistrySyncDiagnostics());

        var sept1LabDate = new DateTime(year: 2026, month: 9, day: 1, hour: 11, minute: 30, second: 0);
        Assert.DoesNotContain(
            actions,
            action => action.Destination == hostLink.Uri.ToString() && action.Date == sept1LabDate);
        var fallbackCreate = Assert.Single(
            actions,
            action => action.Destination == sub2Link.Uri.ToString()
                && action.Kind == RegistrySyncActionKind.Create
                && action.Date == sept1LabDate);
        Assert.Equal(expected: "Lab 1 (DJ2503 (en))", actual: fallbackCreate.Topic);

        await fallbackCreate.Execute(CancellationToken.None);
        var submitted = Assert.Single(navigator.Submissions);
        Assert.Equal(expected: ["a", ""], actual: submitted.Marks);
    }

    [Fact]
    public async Task ParallelTimestampMovedLabAndSameDateUnscopedAssessmentStayProtectedFromFallback()
    {
        await using var h = await Harness.Create(includeHostCurs: true, parallelMovedLab: true);
        var hostLink = SingleLink(h.Dj2502, "https://registry.test/dj2502");
        var primaryEnLink = SingleLink(h.Dj2503, "https://registry.test/dj2501-en");
        var sub1Link = SingleLink(h.Dj2502, "https://registry.test/dj2502-s1", new SubGroup("I"));
        var navigator = new TestNavigator(h.Course, [hostLink, primaryEnLink, sub1Link]);
        navigator.Rosters[hostLink.Uri] = ["Russian One", "Straggler One"];
        navigator.Rosters[primaryEnLink.Uri] = ["English One"];
        navigator.Rosters[sub1Link.Uri] = ["Russian One"];
        navigator.LessonsByUri[hostLink.Uri] =
        [
            Row(
                id: 1,
                date: "01.09.2026 11:30",
                shortDate: "01.09.26 11:30",
                mode: "laborator",
                topic: "Legacy Russian Lab",
                marks: ["a", ""]),
            Row(
                id: 2,
                date: "08.09.2026 09:45",
                shortDate: "08.09.26 09:45",
                mode: "laborator",
                topic: "Atestare 1",
                marks: ["", ""]),
        ];

        var attendance = BuildSheetAttendance(
            h.Course,
            [h.Dj2503],
            LessonType.Lab,
            ["English One", "Straggler One"],
            datedColumns: [new DatedColumn(new DateOnly(year: 2026, month: 9, day: 1), [Attendance.Present, Attendance.NotPresent])]);

        var actions = await h.Plan(navigator, attendance, new RegistrySyncDiagnostics());
        var hostActions = actions.Where(action => action.Destination == hostLink.Uri.ToString())
            .ToArray();

        Assert.DoesNotContain(hostActions, action => action.Kind == RegistrySyncActionKind.Delete);
        var sept1LabDate = new DateTime(year: 2026, month: 9, day: 1, hour: 11, minute: 30, second: 0);
        var sept1Action = Assert.Single(hostActions, action => action.Date == sept1LabDate);
        Assert.Equal(expected: RegistrySyncActionKind.Create, actual: sept1Action.Kind);
        Assert.Equal(expected: "Lab 1 (DJ2503 (en))", actual: sept1Action.Topic);

        var sept8LabDate = new DateTime(year: 2026, month: 9, day: 8, hour: 11, minute: 30, second: 0);
        var sept8Action = Assert.Single(hostActions, action => action.Date == sept8LabDate);
        Assert.Equal(expected: RegistrySyncActionKind.Create, actual: sept8Action.Kind);
        Assert.Equal(expected: "Lab 2 (DJ2503 (en))", actual: sept8Action.Topic);
    }

    [Fact]
    public async Task HostWithNoOwnLessonsCreatesFallbackLabsWithoutDeletingLegacyRows()
    {
        await using var h = await Harness.Create(includeHostCurs: false);
        h.EnableDeletePolicy();
        var hostLink = SingleLink(h.Dj2502, "https://registry.test/dj2502");
        var primaryEnLink = SingleLink(h.Dj2503, "https://registry.test/dj2501-en");
        var sub1Link = SingleLink(h.Dj2502, "https://registry.test/dj2502-s1", new SubGroup("I"));
        var navigator = new TestNavigator(h.Course, [hostLink, primaryEnLink, sub1Link]);
        navigator.Rosters[hostLink.Uri] = ["Russian One", "Straggler One"];
        navigator.Rosters[primaryEnLink.Uri] = ["English One"];
        navigator.Rosters[sub1Link.Uri] = ["Russian One"];
        navigator.LessonsByUri[hostLink.Uri] =
        [
            Row(
                id: 1,
                date: "02.09.2026 08:00",
                shortDate: "02.09.26 08:00",
                mode: "laborator",
                topic: "Unrelated Legacy Row",
                marks: ["a", ""]),
        ];

        var attendance = BuildSheetAttendance(
            h.Course,
            [h.Dj2503],
            LessonType.Lab,
            ["English One", "Straggler One"],
            datedColumns: [new DatedColumn(new DateOnly(year: 2026, month: 9, day: 1), [Attendance.Present, Attendance.NotPresent])]);

        var actions = await h.Plan(navigator, attendance, new RegistrySyncDiagnostics());
        var hostActions = actions.Where(action => action.Destination == hostLink.Uri.ToString())
            .ToArray();

        Assert.NotEmpty(hostActions);
        Assert.All(hostActions, action => Assert.Equal(expected: RegistrySyncActionKind.Create, actual: action.Kind));
        Assert.Contains(hostActions, action => action.Topic == "Lab 1 (DJ2503 (en))");
    }

    [Fact]
    public async Task SharedSupersetSeminarSheetDoesNotTriggerSpuriousFallback()
    {
        await using var h = await Harness.Create(includeHostCurs: false, includeSeminars: true);
        var hostLink = SingleLink(h.Dj2502, "https://registry.test/dj2502");
        var primaryEnLink = SingleLink(h.Dj2503, "https://registry.test/dj2501-en");
        var sub1Link = SingleLink(h.Dj2502, "https://registry.test/dj2502-s1", new SubGroup("I"));
        var navigator = new TestNavigator(h.Course, [hostLink, primaryEnLink, sub1Link]);
        navigator.Rosters[hostLink.Uri] = ["Russian One"];
        navigator.Rosters[primaryEnLink.Uri] = ["English One"];
        navigator.Rosters[sub1Link.Uri] = ["Russian One"];

        var sharedSeminarAttendance = BuildSheetAttendance(
            h.Course,
            [h.Dj2502, h.Dj2503],
            LessonType.Seminar,
            ["Russian One", "English One"],
            datedColumns:
            [
                new DatedColumn(
                    new DateOnly(year: 2026, month: 9, day: 2),
                    [Attendance.MotivatedAbsent, Attendance.Present]),
                new DatedColumn(
                    new DateOnly(year: 2026, month: 9, day: 2),
                    [Attendance.Present, Attendance.NotPresent]),
            ]);

        var actions = await h.Plan(navigator, sharedSeminarAttendance, new RegistrySyncDiagnostics());
        var hostActions = actions.Where(action => action.Destination == hostLink.Uri.ToString())
            .ToArray();

        Assert.DoesNotContain(
            hostActions,
            action => action.Topic is not null && action.Topic.Contains("DJ2503", StringComparison.Ordinal));
        var sept2OwnSeminarDate = new DateTime(year: 2026, month: 9, day: 2, hour: 8, minute: 0, second: 0);
        var ownSeminar = Assert.Single(hostActions, action => action.Date == sept2OwnSeminarDate);
        await ownSeminar.Execute(CancellationToken.None);
        Assert.Equal(expected: ["am"], actual: navigator.Submissions[0].Marks);
    }

    [Fact]
    public async Task OwnLabAndFallbackMaskIsolateCoveredHostStudent()
    {
        await using var h = await Harness.Create(includeHostCurs: false, includeJointLab: true);
        var hostLink = SingleLink(h.Dj2502, "https://registry.test/dj2502");
        var primaryEnLink = SingleLink(h.Dj2503, "https://registry.test/dj2501-en");
        var sub1Link = SingleLink(h.Dj2502, "https://registry.test/dj2502-s1", new SubGroup("I"));
        var navigator = new TestNavigator(h.Course, [hostLink, primaryEnLink, sub1Link]);
        navigator.Rosters[hostLink.Uri] = ["Russian One", "English One", "Straggler One"];
        navigator.Rosters[primaryEnLink.Uri] = ["English One"];
        navigator.Rosters[sub1Link.Uri] = ["Russian One"];

        var attendanceBuilder = new AllStudentAttendanceListBuilder();
        AddSheet(
            attendanceBuilder,
            h.Course,
            [h.Dj2502],
            LessonType.Lab,
            ["Russian One"],
            datedColumns:
            [
                new DatedColumn(
                    new DateOnly(year: 2026, month: 9, day: 2),
                    [Attendance.MotivatedAbsent]),
            ]);
        AddSheet(
            attendanceBuilder,
            h.Course,
            [h.Dj2503],
            LessonType.Lab,
            ["English One", "Straggler One"],
            datedColumns:
            [
                new DatedColumn(
                    new DateOnly(year: 2026, month: 9, day: 1),
                    [Attendance.MotivatedAbsent, Attendance.NotPresent]),
                new DatedColumn(
                    new DateOnly(year: 2026, month: 9, day: 2),
                    [Attendance.MotivatedAbsent, Attendance.MotivatedAbsent]),
            ]);
        var attendance = attendanceBuilder.Build();

        var actions = await h.Plan(navigator, attendance, new RegistrySyncDiagnostics());
        var hostActions = actions.Where(action => action.Destination == hostLink.Uri.ToString())
            .ToArray();

        var sept2JointLabDate = new DateTime(year: 2026, month: 9, day: 2, hour: 8, minute: 0, second: 0);
        var ownJointLab = Assert.Single(hostActions, action => action.Date == sept2JointLabDate);
        await ownJointLab.Execute(CancellationToken.None);
        Assert.Equal(expected: ["am", "", ""], actual: navigator.Submissions[0].Marks);

        var sept1FallbackLabDate = new DateTime(year: 2026, month: 9, day: 1, hour: 11, minute: 30, second: 0);
        var fallbackLab = Assert.Single(
            hostActions,
            action => action.Date == sept1FallbackLabDate && action.Topic == "Lab 1 (DJ2503 (en))");
        await fallbackLab.Execute(CancellationToken.None);
        Assert.Equal(expected: ["", "", "a"], actual: navigator.Submissions[1].Marks);
    }

    [Fact]
    public async Task NonMaskAmbiguousStudentOnHostDoesNotThrowInFallback()
    {
        await using var h = await Harness.Create(includeHostCurs: false);
        var hostLink = SingleLink(h.Dj2502, "https://registry.test/dj2502");
        var primaryEnLink = SingleLink(h.Dj2503, "https://registry.test/dj2501-en");
        var sub1Link = SingleLink(h.Dj2502, "https://registry.test/dj2502-s1", new SubGroup("I"));
        var navigator = new TestNavigator(h.Course, [hostLink, primaryEnLink, sub1Link]);
        navigator.Rosters[hostLink.Uri] =
        [
            "Russian One",
            "Straggler One",
            "Duplicate Other Ion",
            "Duplicate Other Petru",
        ];
        navigator.Rosters[primaryEnLink.Uri] = ["English One", "Duplicate Other"];
        navigator.Rosters[sub1Link.Uri] = ["Russian One"];

        var attendance = BuildSheetAttendance(
            h.Course,
            [h.Dj2503],
            LessonType.Lab,
            ["English One", "Straggler One", "Duplicate Other"],
            datedColumns:
            [
                new DatedColumn(
                    new DateOnly(year: 2026, month: 9, day: 1),
                    [Attendance.Present, Attendance.NotPresent, Attendance.NotPresent]),
            ]);

        var actions = await h.Plan(navigator, attendance, new RegistrySyncDiagnostics());
        var hostActions = actions.Where(action => action.Destination == hostLink.Uri.ToString())
            .ToArray();

        var sept1FallbackLabDate = new DateTime(year: 2026, month: 9, day: 1, hour: 11, minute: 30, second: 0);
        var fallbackLab = Assert.Single(
            hostActions,
            action => action.Date == sept1FallbackLabDate && action.Topic == "Lab 1 (DJ2503 (en))");
        await fallbackLab.Execute(CancellationToken.None);
        Assert.Equal(expected: ["", "a", "", ""], actual: navigator.Submissions[0].Marks);
    }

    [Fact]
    public async Task PositionalUndatedAttendanceBindsConsistentlyAcrossMultiLessonFallbackKey()
    {
        await using var h = await Harness.Create(includeHostCurs: true, includeTwoDj2503Labs: true);
        var hostLink = SingleLink(h.Dj2502, "https://registry.test/dj2502");
        var primaryEnLink = SingleLink(h.Dj2503, "https://registry.test/dj2501-en");
        var sub1Link = SingleLink(h.Dj2502, "https://registry.test/dj2502-s1", new SubGroup("I"));
        var navigator = new TestNavigator(h.Course, [hostLink, primaryEnLink, sub1Link]);
        navigator.Rosters[hostLink.Uri] = ["Russian One", "Straggler One"];
        navigator.Rosters[primaryEnLink.Uri] = ["English One"];
        navigator.Rosters[sub1Link.Uri] = ["Russian One"];

        var undatedAttendance = BuildSheetAttendance(
            h.Course,
            [h.Dj2503],
            LessonType.Lab,
            ["English One", "Straggler One"],
            undatedColumns:
            [
                [Attendance.Present, Attendance.Present],
                [Attendance.Present, Attendance.NotPresent],
                [Attendance.Present, Attendance.MotivatedAbsent],
            ]);

        var actions = await h.Plan(navigator, undatedAttendance, new RegistrySyncDiagnostics());
        // 2026-09-01 is EvenWeek (1 slot: 11:30 -> Lab 1); 2026-09-08 is OddWeek (2 slots: 09:45 -> Lab 2, 11:30 -> Lab 3).
        var sept8DateOnly = new DateTime(year: 2026, month: 9, day: 8);
        var hostLabCreates = actions
            .Where(action => action.Destination == hostLink.Uri.ToString() && action.Date.Date == sept8DateOnly)
            .OrderBy(action => action.Date)
            .ToArray();
        Assert.Equal(expected: 2, actual: hostLabCreates.Length);
        Assert.Equal(expected: "Lab 2 (DJ2503 (en))", actual: hostLabCreates[0].Topic);
        Assert.Equal(expected: "Lab 3 (DJ2503 (en))", actual: hostLabCreates[1].Topic);

        await hostLabCreates[0].Execute(CancellationToken.None);
        await hostLabCreates[1].Execute(CancellationToken.None);
        Assert.Equal(expected: ["", "a"], actual: navigator.Submissions[0].Marks);
        Assert.Equal(expected: ["", "am"], actual: navigator.Submissions[1].Marks);
    }

    [Fact]
    public async Task UndatedFallbackIndexesColumnsOverLessonsCoveredByTheirPrimaryRoster()
    {
        await using var h = await Harness.Create(
            includeHostCurs: false,
            includeTwoDj2503Labs: true,
            coScheduleAlternativeCourseWithDj2503Lab: true);
        var hostLink = SingleLink(h.Dj2502, "https://registry.test/dj2502");
        var primaryEnLink = SingleLink(h.Dj2503, "https://registry.test/dj2501-en");
        var sub1Link = SingleLink(h.Dj2502, "https://registry.test/dj2502-s1", new SubGroup("I"));
        // The specialization list excludes the 11:30 lab, which is co-scheduled with the alternative course.
        var specializationGroups = new FoundGroups
        {
            Value = [h.Dj2503],
            IsWildcard = true,
            IsCombined = true,
        };
        var specializationPartition = new GroupPartitionKey(SubGroup.All, Specialization.DezvoltareaAplicatiilor);
        var specializationUri = new Uri("https://registry.test/dj25-da-se");
        var specializationEvalUri = new Uri("https://registry.test/dj25-da-se/eval");
        var specializationLink = new GroupLink(
            specializationGroups,
            specializationPartition,
            uri: specializationUri,
            evaluationUri: specializationEvalUri,
            isAdditionalCourses: true);
        var navigator = new TestNavigator(h.Course, [hostLink, primaryEnLink, specializationLink, sub1Link]);
        navigator.Rosters[hostLink.Uri] = ["Russian One", "Straggler One"];
        navigator.Rosters[primaryEnLink.Uri] = ["English One"];
        navigator.Rosters[specializationLink.Uri] = ["Straggler One"];
        navigator.Rosters[sub1Link.Uri] = ["Russian One"];

        var undatedAttendance = BuildSheetAttendance(
            h.Course,
            [h.Dj2503],
            LessonType.Lab,
            ["English One", "Straggler One"],
            undatedColumns:
            [
                [Attendance.Present, Attendance.Present],
                [Attendance.Present, Attendance.NotPresent],
                [Attendance.Present, Attendance.MotivatedAbsent],
            ]);

        var actions = await h.Plan(navigator, undatedAttendance, new RegistrySyncDiagnostics());
        // Columns: 2026-09-01 11:30, 2026-09-08 09:45 (covered by the specialization list), 2026-09-08 11:30.
        var sept8DateOnly = new DateTime(year: 2026, month: 9, day: 8);
        var hostSept8Actions = actions
            .Where(action => action.Destination == hostLink.Uri.ToString() && action.Date.Date == sept8DateOnly)
            .ToArray();
        var sept8FallbackLabDate = new DateTime(year: 2026, month: 9, day: 8, hour: 11, minute: 30, second: 0);
        var fallbackLab = Assert.Single(hostSept8Actions);
        Assert.Equal(expected: sept8FallbackLabDate, actual: fallbackLab.Date);

        await fallbackLab.Execute(CancellationToken.None);
        Assert.Equal(expected: ["", "am"], actual: navigator.Submissions[0].Marks);
    }

    [Fact]
    public async Task RetiredFallbackRowsArePreservedAndKeepHostCursScopeLabelsStable()
    {
        await using var h = await Harness.Create(includeHostCurs: true, sharedCursWithDj2503: false);
        h.EnableDeletePolicy();
        var hostLink = SingleLink(h.Dj2502, "https://registry.test/dj2502");
        var primaryEnLink = SingleLink(h.Dj2503, "https://registry.test/dj2501-en");
        var sub1Link = SingleLink(h.Dj2502, "https://registry.test/dj2502-s1", new SubGroup("I"));
        var navigator = new TestNavigator(h.Course, [hostLink, primaryEnLink, sub1Link]);
        navigator.Rosters[hostLink.Uri] = ["Russian One"];
        navigator.Rosters[primaryEnLink.Uri] = ["English One", "Straggler One"];
        navigator.Rosters[sub1Link.Uri] = ["Russian One"];
        navigator.LessonsByUri[hostLink.Uri] =
        [
            Row(
                id: 1,
                date: "03.09.2026 13:15",
                shortDate: "03.09.26 13:15",
                mode: "curs",
                topic: "Lecture 1 (DJ2502 (ru))",
                marks: [""]),
            Row(
                id: 2,
                date: "01.09.2026 11:30",
                shortDate: "01.09.26 11:30",
                mode: "laborator",
                topic: "Lab 1 (DJ2503 (en))",
                marks: [""]),
        ];

        var attendance = BuildSheetAttendance(
            h.Course,
            [h.Dj2503],
            LessonType.Lab,
            ["English One", "Straggler One"],
            datedColumns: [new DatedColumn(new DateOnly(year: 2026, month: 9, day: 1), [Attendance.Present, Attendance.NotPresent])]);

        var actions = await h.Plan(navigator, attendance, new RegistrySyncDiagnostics());
        var hostActions = actions.Where(action => action.Destination == hostLink.Uri.ToString())
            .ToArray();

        Assert.DoesNotContain(hostActions, action => action.Kind == RegistrySyncActionKind.Delete);
        var sept3CursDate = new DateTime(year: 2026, month: 9, day: 3, hour: 13, minute: 15, second: 0);
        Assert.DoesNotContain(hostActions, action => action.Date == sept3CursDate);
    }

    [Fact]
    public async Task IntakeLabCleanupPreservesForeignScopedFallbackRowsOnCombinedList()
    {
        await using var h = await Harness.Create(includeHostCurs: false);
        var wildUri = new Uri("https://registry.test/dj2502-wild");
        var wildEvalUri = new Uri("https://registry.test/dj2502-wild/eval");
        var combinedLink = new GroupLink(
            new FoundGroups
            {
                Value = [h.Dj2502],
                IsWildcard = true,
            },
            GroupPartitionKey.All,
            uri: wildUri,
            evaluationUri: wildEvalUri);
        var sub1Link = SingleLink(h.Dj2502, "https://registry.test/dj2502-s1", new SubGroup("I"));
        var primaryEnLink = SingleLink(h.Dj2503, "https://registry.test/dj2501-en");
        var navigator = new TestNavigator(h.Course, [combinedLink, sub1Link, primaryEnLink]);
        navigator.Rosters[combinedLink.Uri] = ["Russian One"];
        navigator.LessonsByUri[combinedLink.Uri] =
        [
            Row(
                id: 1,
                date: "07.09.2026 08:00",
                shortDate: "07.09.26 08:00",
                mode: "laborator",
                topic: "Obsolete Own Lab (optional)",
                marks: ["a"]),
            Row(
                id: 2,
                date: "01.09.2026 11:30",
                shortDate: "01.09.26 11:30",
                mode: "laborator",
                topic: "Lab 1 (DJ2503 (en))",
                marks: ["a"]),
            Row(
                id: 3,
                date: "08.09.2026 11:30",
                shortDate: "08.09.26 11:30",
                mode: "laborator",
                topic: "Lab 1 (DJ2599 (en))",
                marks: ["a"]),
        ];

        var handler = h.Scope.Services.GetRequiredService<AddLessonsToOnlineRegistryTaskHandler>();
        var filter = h.Scope.Services.GetRequiredService<CurrentTeacherLessonFilterProvider>()
            .Get();
        var diagnostics = new RegistrySyncDiagnostics();
        var planned = new List<RegistrySyncAction>();
        await handler.PlanIntakeLabCleanup(
            navigator,
            Semester.Sem1,
            filter,
            diagnostics,
            batch =>
            {
                planned.AddRange(batch);
                return Task.FromResult(true);
            });

        var deletion = Assert.Single(planned);
        Assert.Equal(expected: "Obsolete Own Lab (optional)", actual: deletion.Topic);
    }

    [Fact]
    public async Task UnmatchedEarlierHostDoesNotBlockLaterUniqueHostFallback()
    {
        await using var h = await Harness.Create(includeHostCurs: false);
        var primaryEnLink = SingleLink(h.Dj2503, "https://registry.test/dj2501-en");
        var unrelatedHostLink = SingleLink(h.Dj2504, "https://registry.test/dj2504");
        var matchingHostLink = SingleLink(h.Dj2502, "https://registry.test/dj2502");
        var sub1Link = SingleLink(h.Dj2502, "https://registry.test/dj2502-s1", new SubGroup("I"));
        var navigator = new TestNavigator(h.Course, [primaryEnLink, unrelatedHostLink, matchingHostLink, sub1Link]);
        navigator.Rosters[primaryEnLink.Uri] = ["English One"];
        navigator.Rosters[unrelatedHostLink.Uri] = ["Romanian One"];
        navigator.Rosters[matchingHostLink.Uri] = ["Russian One", "Straggler One"];
        navigator.Rosters[sub1Link.Uri] = ["Russian One"];

        var attendance = BuildSheetAttendance(
            h.Course,
            [h.Dj2503],
            LessonType.Lab,
            ["English One", "Straggler One"],
            datedColumns: [new DatedColumn(new DateOnly(year: 2026, month: 9, day: 1), [Attendance.Present, Attendance.NotPresent])]);

        var actions = await h.Plan(navigator, attendance, new RegistrySyncDiagnostics());
        var matchingHostActions = actions.Where(action => action.Destination == matchingHostLink.Uri.ToString())
            .ToArray();

        Assert.NotEmpty(matchingHostActions);
        Assert.Contains(matchingHostActions, action => action.Topic == "Lab 1 (DJ2503 (en))");
    }

    [Fact]
    public async Task MissingTopicOnFallbackLabEmitsScopedPlaceholderAndStaysIdempotent()
    {
        await using var h = await Harness.Create(includeHostCurs: false);
        var hostLink = SingleLink(h.Dj2502, "https://registry.test/dj2502");
        var primaryEnLink = SingleLink(h.Dj2503, "https://registry.test/dj2501-en");
        var sub1Link = SingleLink(h.Dj2502, "https://registry.test/dj2502-s1", new SubGroup("I"));
        var navigator = new TestNavigator(h.Course, [hostLink, primaryEnLink, sub1Link]);
        navigator.Rosters[hostLink.Uri] = ["Russian One", "Straggler One"];
        navigator.Rosters[primaryEnLink.Uri] = ["English One"];
        navigator.Rosters[sub1Link.Uri] = ["Russian One"];

        var attendance = BuildSheetAttendance(
            h.Course,
            [h.Dj2503],
            LessonType.Lab,
            ["English One", "Straggler One"],
            datedColumns: [new DatedColumn(new DateOnly(year: 2026, month: 9, day: 1), [Attendance.Present, Attendance.NotPresent])]);

        var diagnostics = new RegistrySyncDiagnostics();
        var firstActions = await h.Plan(
            navigator,
            attendance,
            diagnostics,
            lessonTopics: new EmptyTopics());
        var firstFallback = Assert.Single(
            firstActions,
            action => action.Destination == hostLink.Uri.ToString()
                && action.Date == new DateTime(year: 2026, month: 9, day: 1, hour: 11, minute: 30, second: 0));
        Assert.Equal(expected: "(DJ2503 (en))", actual: firstFallback.Topic);
        Assert.Contains(diagnostics.Items, item => item.Kind == RegistrySyncDiagnosticKind.MissingLessonTopics);

        navigator.LessonsByUri[hostLink.Uri] =
        [
            Row(
                id: 10,
                date: "01.09.2026 11:30",
                shortDate: "01.09.26 11:30",
                mode: "laborator",
                topic: "(DJ2503 (en))",
                marks: ["", "a"]),
        ];

        var secondActions = await h.Plan(
            navigator,
            attendance,
            new RegistrySyncDiagnostics(),
            lessonTopics: new EmptyTopics());
        Assert.DoesNotContain(
            secondActions,
            action => action.Destination == hostLink.Uri.ToString()
                && action.Date == new DateTime(year: 2026, month: 9, day: 1, hour: 11, minute: 30, second: 0));
    }

    [Fact]
    public async Task MergedForeignFallbackScopeExcludedFromOwnDeleteReconciliation()
    {
        await using var h = await Harness.Create(includeHostCurs: true, sharedCursWithDj2503: false);
        h.EnableDeletePolicy();
        var hostLink = SingleLink(h.Dj2502, "https://registry.test/dj2502");
        var primaryEnLink = SingleLink(h.Dj2503, "https://registry.test/dj2501-en");
        var sub1Link = SingleLink(h.Dj2502, "https://registry.test/dj2502-s1", new SubGroup("I"));
        var navigator = new TestNavigator(h.Course, [hostLink, primaryEnLink, sub1Link]);
        navigator.Rosters[hostLink.Uri] = ["Russian One"];
        navigator.Rosters[primaryEnLink.Uri] = ["English One"];
        navigator.Rosters[sub1Link.Uri] = ["Russian One"];
        navigator.LessonsByUri[hostLink.Uri] =
        [
            Row(
                id: 1,
                date: "03.09.2026 13:15",
                shortDate: "03.09.26 13:15",
                mode: "curs",
                topic: "Lecture 1 (DJ2502 (ru))",
                marks: [""]),
            Row(
                id: 2,
                date: "01.09.2026 11:30",
                shortDate: "01.09.26 11:30",
                mode: "laborator",
                topic: "Lab 1 (DJ2503 (en), DJ2504 (ro))",
                marks: [""]),
        ];

        var attendance = BuildSheetAttendance(
            h.Course,
            [h.Dj2503],
            LessonType.Lab,
            ["English One"],
            datedColumns: [new DatedColumn(new DateOnly(year: 2026, month: 9, day: 1), [Attendance.Present])]);

        var actions = await h.Plan(navigator, attendance, new RegistrySyncDiagnostics());
        var hostActions = actions.Where(action => action.Destination == hostLink.Uri.ToString())
            .ToArray();

        Assert.DoesNotContain(hostActions, action => action.Kind == RegistrySyncActionKind.Delete);
        var sept3CursDate = new DateTime(year: 2026, month: 9, day: 3, hour: 13, minute: 15, second: 0);
        Assert.DoesNotContain(hostActions, action => action.Date == sept3CursDate);
    }

    [Fact]
    public async Task ScopedSuppressedSharedLectureRemainsProtectedWhenHostKeepsSoloLecture()
    {
        await using var h = await Harness.Create(
            includeHostCurs: true,
            sharedCursWithDj2503: false,
            includeExtraSharedTuesdayCurs: true);
        h.EnableDeletePolicy();
        var hostLink = SingleLink(h.Dj2502, "https://registry.test/dj2502");
        var sharedCursUri = new Uri("https://registry.test/shared-curs");
        var sharedCursEvalUri = new Uri("https://registry.test/shared-curs/eval");
        var sharedCursLink = new GroupLink(
            new FoundGroups
            {
                Value = [h.Dj2502, h.Dj2503],
                IsWildcard = true,
            },
            GroupPartitionKey.All,
            uri: sharedCursUri,
            evaluationUri: sharedCursEvalUri);
        var primaryEnLink = SingleLink(h.Dj2503, "https://registry.test/dj2501-en");
        var sub1Link = SingleLink(h.Dj2502, "https://registry.test/dj2502-s1", new SubGroup("I"));
        var navigator = new TestNavigator(h.Course, [sharedCursLink, hostLink, primaryEnLink, sub1Link]);
        navigator.Rosters[sharedCursLink.Uri] = ["Russian One", "English One"];
        navigator.Rosters[hostLink.Uri] = ["Russian One"];
        navigator.Rosters[primaryEnLink.Uri] = ["English One"];
        navigator.Rosters[sub1Link.Uri] = ["Russian One"];
        navigator.LessonsByUri[hostLink.Uri] =
        [
            Row(
                id: 1,
                date: "01.09.2026 08:00",
                shortDate: "01.09.26 08:00",
                mode: "curs",
                topic: "Legacy Shared Lecture (DJ2502 (ru))",
                marks: ["a"]),
            Row(
                id: 2,
                date: "03.09.2026 13:15",
                shortDate: "03.09.26 13:15",
                mode: "curs",
                topic: "Lecture 1 (DJ2502 (ru))",
                marks: [""]),
        ];

        var attendance = BuildSheetAttendance(
            h.Course,
            [h.Dj2503],
            LessonType.Lab,
            ["English One"],
            datedColumns: [new DatedColumn(new DateOnly(year: 2026, month: 9, day: 1), [Attendance.Present])]);

        var actions = await h.Plan(navigator, attendance, new RegistrySyncDiagnostics());
        var hostActions = actions.Where(action => action.Destination == hostLink.Uri.ToString())
            .ToArray();

        var suppressedTuesdayDate = new DateTime(year: 2026, month: 9, day: 1, hour: 8, minute: 0, second: 0);
        Assert.DoesNotContain(hostActions, action => action.Date == suppressedTuesdayDate);
        Assert.DoesNotContain(hostActions, action => action.Kind == RegistrySyncActionKind.Delete);
    }
}
