using System.Globalization;
using AngleSharp.Dom;
using AngleSharp.Html.Dom;
using Anton.Utilities;
using AutoConstructor.Attributes;
using QuizModels;
using ScheduleLib.Dates;
using ScheduleLib.OnlineRegistry;
using ScheduleLib.Parsing;
using Anton.Utilities.Parsing;
using ScheduleLib.Parsing.Moodle;

namespace ScheduleLib.Application.Core;

[AutoConstructor]
public sealed partial class CopyGradesFromMoodleForTestTaskHandler
{
    private readonly Schedule _schedule;
    private readonly LookupFacade _lookup;

    public readonly record struct RunParams
    {
        public required MoodleScrapingContext MoodleContext { get; init; }
        public required OnlineRegistryNavigator RegistryNavigator { get; init; }
        public required Semester Semester { get; init; }
        public required string QuizId { get; init; }
        public required CancellationToken CancellationToken { get; init; }
    }

    public async Task Run(RunParams p)
    {
        var quiz = await p.MoodleContext.ScrapeQuizAttempts(p.QuizId, cancellationToken: p.CancellationToken);
        var plan = await Plan(new()
        {
            Quiz = quiz,
            RegistryNavigator = p.RegistryNavigator,
            Semester = p.Semester,
            CancellationToken = p.CancellationToken,
        });
        foreach (var action in plan.Actions)
        {
            await action.Execute(p.CancellationToken);
        }
    }

    public readonly record struct PlanParams
    {
        public required QuizAttemptsPage Quiz { get; init; }
        public required IRegistryGradeNavigator RegistryNavigator { get; init; }
        public required Semester Semester { get; init; }
        public required CancellationToken CancellationToken { get; init; }
    }

    private readonly record struct GradeFormInput(IHtmlInputElement Element, int Grade);

    public async Task<RegistryGradePlan> Plan(PlanParams p)
    {
        var quiz = p.Quiz;
        var registryNav = p.RegistryNavigator;
        var actions = new List<RegistryGradeAction>();
        var notices = new List<RegistryGradeNotice>();
        p.CancellationToken.ThrowIfCancellationRequested();
        foreach (var issue in quiz.ParseIssues)
        {
            notices.Add(RegistryGradeNotice.MoodleAttemptFieldUnparsed(
                userName: issue.UserName,
                fieldName: issue.FieldName,
                rawValue: issue.RawValue));
        }
        Dictionary<Name, float> gradeByName = new(Name_IgnoreDiacritics_AllowNoPatronymic_EqualityComparer.Instance);
        foreach (var q in quiz.Attempts)
        {
            p.CancellationToken.ThrowIfCancellationRequested();
            var parser = new SequenceReader(q.UserName);
            var name = NameHelper.TryParseName(ref parser);
            if (name is null)
            {
                notices.Add(RegistryGradeNotice.MoodleNameUnparsed(q.UserName));
                continue;
            }

            // They go in different order on moodle.
            name = name with
            {
                FirstName = name.LastName,
                LastName = name.FirstName,
            };

            if (q.Grade is not { } grade1)
            {
                notices.Add(RegistryGradeNotice.MoodleGradeMissing(q.UserName));
                continue;
            }

            bool IsUnsupportedMoodleGrade(float grade)
            {
                if (!float.IsFinite(grade))
                {
                    return true;
                }

                var numericGrade = (double) grade;
                if (numericGrade > int.MaxValue)
                {
                    return true;
                }
                if (numericGrade < int.MinValue)
                {
                    return true;
                }
                return false;
            }

            if (IsUnsupportedMoodleGrade(grade1))
            {
                notices.Add(RegistryGradeNotice.MoodleGradeUnsupported(q.UserName));
                continue;
            }
            if (gradeByName.ContainsKey(name))
            {
                notices.Add(RegistryGradeNotice.MoodleAttemptSuperseded(name));
            }

            gradeByName[name] = grade1;
        }

        RegistryGradePlan UnsupportedPath()
        {
            notices.Add(RegistryGradeNotice.MoodlePathUnparsed());
            return new(actions, notices);
        }

        var parsedPath = MoodlePathParser.TryParse(quiz.Path.Select(x => x.Name));
        if (parsedPath is null)
        {
            return UnsupportedPath();
        }
        if (parsedPath.Grade == Grade.Invalid)
        {
            return UnsupportedPath();
        }
        if (parsedPath.TestNumber <= 0)
        {
            return UnsupportedPath();
        }

        var courseId = _lookup.Course(parsedPath.CourseName.AsMemory());
        if (courseId is null)
        {
            notices.Add(RegistryGradeNotice.MoodleCourseUnresolved());
            return new(actions, notices);
        }
        var grade = parsedPath.Grade;
        var qualificationType = parsedPath.QualificationType;

        foreach (var course in await registryNav.GetCourses(p.Semester))
        {
            if (course.CourseId != courseId)
            {
                continue;
            }

            foreach (var group in await registryNav.GetGroups(course))
            {
                if (group.Groups.IsWildcard || group.Groups.Value.Count == 0)
                {
                    notices.Add(RegistryGradeNotice.RegistryGroupUnsupported(group.EvaluationUri));
                    continue;
                }
                var groupInfo = _schedule.Get(group.Groups.Value[0]);
                if (groupInfo.QualificationType != qualificationType)
                {
                    continue;
                }
                if (groupInfo.Grade != grade)
                {
                    continue;
                }

                p.CancellationToken.ThrowIfCancellationRequested();
                var evaluareDoc = await registryNav.GetHtml(group.EvaluationUri);

                IHtmlAnchorElement? TestAnchor()
                {
                    var tables = evaluareDoc.QuerySelectorAll<IHtmlAnchorElement>("table a");
                    var matching = tables.Where(x =>
                    {
                        var parser = new SequenceReader(x.TextContent);
                        parser.SkipWhitespace();
                        if (!parser.ConsumeExactString("Testarea"))
                        {
                            return false;
                        }
                        if (!parser.SkipWhitespace().SkippedAny)
                        {
                            return false;
                        }
                        var bparser = parser.BufferedView();
                        if (!bparser.SkipNumbers().SkippedAny)
                        {
                            return false;
                        }

                        var numberSpan = parser.PeekSpanUntilPosition(bparser.Position);
                        if (!int.TryParse(
                                numberSpan,
                                NumberStyles.None,
                                CultureInfo.InvariantCulture,
                                out var number))
                        {
                            return false;
                        }
                        if (parsedPath.TestNumber == number)
                        {
                            return true;
                        }

                        return false;
                    });
                    var header = matching.FirstOrDefault();
                    return header;
                }

                var testUrl = TestAnchor();
                if (testUrl is null)
                {
                    notices.Add(RegistryGradeNotice.RegistryTestMissing(parsedPath.TestNumber, group.EvaluationUri));
                    continue;
                }
                var test1Doc = await registryNav.GetHtml(new(testUrl.Href));
                var table = test1Doc.QuerySelector<IHtmlTableElement>("table")
                    ?? throw new RegistryGradeTableNotFoundException();
                int nameColumnIndex = FindColumnIndex("Numele");
                int gradeColumnIndex = FindColumnIndex("Nota");

                var changes = new List<RegistryGradeChange>();
                var inputs = new List<GradeFormInput>();
                for (int i = 1; i < table.Rows.Length; i++)
                {
                    p.CancellationToken.ThrowIfCancellationRequested();
                    var row = table.Rows[i];
                    var nameCell = row.Cells[nameColumnIndex];

                    Name name;
                    {
                        var registryName = nameCell.TextContent.Trim();
                        // A two-part name otherwise lets the name parser consume exmatr as a patronymic.
                        if (registryName.EndsWith(" exmatr", StringComparison.Ordinal))
                        {
                            notices.Add(RegistryGradeNotice.RegistryStudentExpelled(registryName));
                            continue;
                        }
                        var nameParser = new SequenceReader(registryName);
                        nameParser.SkipWhitespace();
                        var parsedName = NameHelper.TryParseName(ref nameParser);
                        if (parsedName is null)
                        {
                            notices.Add(RegistryGradeNotice.RegistryNameUnparsed(registryName));
                            continue;
                        }
                        name = parsedName;
                        nameParser.SkipWhitespace();
                        if (nameParser.ConsumeExactString("exmatr"))
                        {
                            var expelledStudent = name.ToString();
                            notices.Add(RegistryGradeNotice.RegistryStudentExpelled(expelledStudent));
                            continue;
                        }
                        if (!nameParser.IsEmpty)
                        {
                            notices.Add(RegistryGradeNotice.RegistryNameTrailingTextUnsupported(registryName));
                            continue;
                        }
                    }

                    if (!gradeByName.Remove(name, out float gradeInDb))
                    {
                        notices.Add(RegistryGradeNotice.RegistryStudentUnmatched(name));
                        continue;
                    }

                    double round = Math.Round(gradeInDb);
                    var gradeRounded = (int) round;

                    {
                        var gradeCell = row.Cells[gradeColumnIndex];
                        var input = gradeCell.QuerySelector<IHtmlInputElement>("""input[type="text"]""")
                            ?? throw new RegistryGradeInputMissingException();
                        changes.Add(new RegistryGradeChange(
                            Student: name.ToString(),
                            gradeInDb,
                            gradeRounded,
                            PreviousGrade: input.Value));
                        inputs.Add(new(input, gradeRounded));
                    }
                }

                if (changes.Count == 0)
                {
                    notices.Add(RegistryGradeNotice.NoGradesToSubmit(testUrl.Href));
                    continue;
                }
                RegistryGradeForm.Validate(test1Doc);
                var destination = testUrl.Href;
                var courseName = _schedule.Get(course.CourseId).FullName;
                var groupNames = string.Join(", ", group.Groups.Value.Select(x => _schedule.Get(x).Name));
                actions.Add(new(
                    destination: destination,
                    course: courseName,
                    groups: groupNames,
                    parsedPath.TestNumber,
                    changes,
                    async token =>
                    {
                        await RegistryActionGuard.Run(async onSubmissionStarted =>
                        {
                            token.ThrowIfCancellationRequested();
                            foreach (var input in inputs)
                            {
                                input.Element.Value =
                                    input.Grade.ToString(System.Globalization.CultureInfo.InvariantCulture);
                            }

                            token.ThrowIfCancellationRequested();
                            await registryNav.SubmitGrades(
                                test1Doc,
                                token,
                                onSubmissionStarted);
                        });
                    }));
                continue;

                int FindColumnIndex(string name)
                {
                    return table.Rows[0].Cells.WithIndex()
                        .Where(x =>
                        {
                            var t = x.Item.TextContent.AsSpan()
                                .Trim();
                            return t.SequenceEqual(name);
                        })
                        .Single().Index;
                }
            }
        }

        if (actions.Count == 0)
        {
            notices.Add(RegistryGradeNotice.NoTestFormsPlanned());
        }

        foreach (var (name, value) in gradeByName)
        {
            notices.Add(RegistryGradeNotice.MoodleStudentUnmatched(name, value));
        }
        return new(actions, notices);
    }
}
