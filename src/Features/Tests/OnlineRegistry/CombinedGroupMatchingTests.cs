using System.Collections.Immutable;
using AngleSharp.Html.Parser;
using OnlineRegistry.OnlineRegistry.Impl;
using ScheduleLib.Builders;
using ScheduleLib.Dates;
using ScheduleLib.OnlineRegistry;
using ScheduleLib.Parsing.GroupParser;
using ScheduleLib.ScheduleDefaults;
using ScheduleLib.Scraping.Common;
using ScheduleLib.Scraping.Common.Config;
using Tests.ScheduleCommon;

namespace ScheduleLib.Tests.OnlineRegistry;

public sealed class CombinedGroupMatchingTests
{
    [Fact]
    public void OrdinarySpecializationWildcardRejectsSeparateParentLabs()
    {
        var fixture = new Fixture();
        fixture.Add("IA2403(ru)");
        fixture.Add("IA2404(ru)");
        fixture.Add("IA2405(ru)", specialization: Specialization.GA2D);
        var schedule = fixture.Build();
        var parsed = Parse("IA24(SAWM)ru");
        var groups = new FoundGroups
        {
            IsWildcard = true,
            Value = [new GroupId(0), new GroupId(1)],
        };
        var courseId = fixture.Course;
        var groups2 = groups;
        var groupPartition = Resolver.Resolve(parsed);
        var filter = new LessonSearchFilter(
            courseId,
            groups2,
            groupPartition);
        var lookup = schedule.CreateScheduleLookup();
        var schedule2 = schedule;
        LessonMatchParams p = new(
            filter,
            lookup,
            schedule2);
        var matchLessonsInSchedule = MatchLessonHelper.MatchLessonsInSchedule(p);
        var lessons = matchLessonsInSchedule.ToArray();
        Assert.Empty(lessons);
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(false, true)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public void IntakeLabRejectionDoesNotDependOnResolvedParentCount(bool combined, bool sharedLab)
    {
        var fixture = new Fixture();
        fixture.Add("IA2403(ru)");
        fixture.Add("IA2404(ru)");
        if (sharedLab)
        {
            fixture.Builder.WeeklyLessons.Ref(0).Data.Base.Group.Groups
                .Add(new GroupId(1));
        }

        var schedule = fixture.Build();
        var groups = new FoundGroups
        {
            IsWildcard = true,
            IsCombined = combined,
            Value = [new GroupId(0)],
        };
        var courseId = fixture.Course;
        var groups2 = groups;
        GroupPartitionKey groupPartition = new(SubGroup.All, Specialization.DezvoltareaAplicatiilor);
        var filter = new LessonSearchFilter(
            courseId,
            groups2,
            groupPartition);
        var lookup = schedule.CreateScheduleLookup();
        var schedule2 = schedule;
        var parameters = new LessonMatchParams(
            filter,
            lookup,
            schedule2);
        var collection = MatchLessonHelper.MatchLessonsInSchedule(parameters);
        System.Collections.IEnumerable collection2 = collection;
        Assert.Empty(collection2);

        bool condition = (combined && sharedLab);


        int expected2;
        if (condition)
        {
            expected2 = 0;
        }
        else
        {
            expected2 = 1;
        }

        var findUnsafeIntakeLabs = MatchLessonHelper.FindUnsafeIntakeLabs(parameters);
        int actual2 = findUnsafeIntakeLabs.Count;
        Assert.Equal(expected: expected2, actual: actual2);
    }

    [Fact]
    public void RejectingIntakeLabsDoesNotActivateAnUnrelatedElectiveFallback()
    {
        var fixture = new Fixture();
        fixture.Add("IA2403(ru)");
        fixture.Add("IA2403(ru)", specialization: Specialization.All);
        fixture.Builder.WeeklyLessons.Ref(1).Data.Base.Group.SubGroup = SpecialSubGroups.Optional;
        fixture.Builder.WeeklyLessons.Ref(1).Data.Base.General.Type = LessonType.Curs;
        var schedule = fixture.Build();

        var combinedGroups = new FoundGroups
        {
            IsWildcard = true,
            Value = [new GroupId(0)],
        };
        var combinedPartition = new GroupPartitionKey(SubGroup.All, Specialization.DezvoltareaAplicatiilor);
        var filter = new LessonSearchFilter(
            fixture.Course,
            combinedGroups,
            combinedPartition);
        var parameters = new LessonMatchParams(
            filter,
            schedule.CreateScheduleLookup(),
            schedule);
        var collection = MatchLessonHelper.MatchLessonsInSchedule(parameters);
        System.Collections.IEnumerable collection2 = collection;
        Assert.Empty(collection2);
        var collection3 = MatchLessonHelper.FindUnsafeIntakeLabs(parameters);
        IEnumerable<AnyLessonId> collection4 = collection3;
        Assert.Single(collection4);
    }

    [Fact]
    public void ConfirmedCombinedLabelPreservesIntakeWildcardAndMissingLanguage()
    {
        var group = Parse("I_IA24(SAWM)");
        Assert.Equal(expected: "I_IA", actual: group.FacultyName.ToString());
        Assert.Equal(expected: 3, actual: group.Grade.Value);
        Assert.Null(group.GroupNumber);
        Assert.Null(group.Language);
        Assert.True(group.IsWildcard);
        var expected2 = new GroupPartitionKey(SubGroup.All, Specialization.DezvoltareaAplicatiilor);
        var actual2 = Resolver.Resolve(group);
        Assert.Equal(expected: expected2, actual: actual2);
    }

    [Fact]
    public void CombinedWildcardUsesBothFacultiesOnlyForItsCourseAndPartition()
    {
        var fixture = new Fixture();
        fixture.Add("I2401(ru)");
        fixture.Add("IA2402(ru)");
        fixture.Add("IA2403", otherCourse: true);
        fixture.Add("IA2404", specialization: Specialization.GA2D);
        fixture.Add("IA2501(ru)");
        fixture.Add("DJ2401(ru)");
        fixture.Add("IAFR2405");
        fixture.Add("I2406");
        fixture.Builder.Groups.Ref(7).QualificationType = QualificationType.Master;
        var result = Match(fixture, "I_IA24(SAWM)ru");
        Assert.Equal(
            expected: new[]
            {
                new GroupId(0),
                new GroupId(1),
            },
            actual: result.ToArray());
    }

    [Fact]
    public void CombinedLabelCannotResolveWithoutCourseAndPartitionEvidence()
    {
        var fixture = new Fixture();
        fixture.Add("I2401(ru)");
        fixture.Add("IA2402(ru)");

        Assert.Empty(GroupsNavigator.FindGroupMatch(fixture.Build(), Parse("I_IA24(SAWM)")));
    }

    [Fact]
    public void CombinedMissingLanguageCanResolveRomanianParents()
    {
        var fixture = new Fixture();
        fixture.Add("I2401");
        fixture.Add("IA2402");
        var romanianParents = Match(fixture, "I_IA24(SAWM)");
        Assert.Equal(
            expected: new[]
            {
                new GroupId(0),
                new GroupId(1),
            },
            actual: romanianParents.ToArray());
    }

    [Fact]
    public void CombinedNumberedLabelKeepsItsGroupNumberConstraint()
    {
        var fixture = new Fixture();
        fixture.Add("I2401(ru)", specialization: Specialization.All);
        fixture.Add("IA2402(ru)", specialization: Specialization.All);
        var numberedMatch = Match(fixture, "I_IA2402ru");
        Assert.Equal(
            expected: new[]
            {
                new GroupId(1),
            },
            actual: numberedMatch.ToArray());
    }

    [Fact]
    public void CombinedMissingLanguageDefaultsToRomanianParents()
    {
        var fixture = new Fixture();
        fixture.Add("I2401(ru)");
        fixture.Add("IA2402");
        var result = Match(fixture, "I_IA24(SAWM)");
        Assert.Equal(
            expected: new[]
            {
                new GroupId(1),
            },
            actual: result.ToArray());
    }

    [Fact]
    public void OrdinaryWildcardDefaultsMissingLanguageToRomanian()
    {
        var fixture = new Fixture();
        fixture.Add("IA2401", specialization: Specialization.DJ);
        fixture.Add("IA2402", specialization: Specialization.DJ);
        fixture.Add("IA2403(ru)", specialization: Specialization.DJ);
        fixture.Add("IA2404(ru)", specialization: Specialization.DJ);

        var romanian = Match(fixture, "IA24(RVA)");
        Assert.Equal(
            expected: new[]
            {
                new GroupId(0),
                new GroupId(1),
            },
            actual: romanian.ToArray());

        var russian = Match(fixture, "IA24(RVA)ru");
        Assert.Equal(
            expected: new[]
            {
                new GroupId(2),
                new GroupId(3),
            },
            actual: russian.ToArray());
    }

    [Fact]
    public void NumberedMissingLanguageStillMatchesRussianParent()
    {
        var fixture = new Fixture();
        fixture.Add("DJ2501", specialization: Specialization.All);
        fixture.Add("DJ2502(ru)", specialization: Specialization.All);

        var matched = Match(fixture, "DJ2502(I)");
        Assert.Equal(
            expected: new[]
            {
                new GroupId(1),
            },
            actual: matched.ToArray());
    }

    [Fact]
    public void CombinedSpecializationAdmitsUnsplitWholeGroupAndExcludesSplitOrElectiveWholeGroups()
    {
        var fixture = new Fixture();
        // I2401: compulsory whole-group SAWM, no specialization split and no co-scheduled alternative.
        fixture.Add("I2401", specialization: Specialization.All);
        // IA2401: DA specialization SAWM.
        fixture.Add("IA2401", specialization: Specialization.DezvoltareaAplicatiilor);
        // IA2402: has both a DA lesson and an unrelated whole-group lesson -> split group, whole-group excluded.
        fixture.Add("IA2402", specialization: Specialization.DezvoltareaAplicatiilor);
        var ia2402 = new GroupId(2);
        fixture.Builder.RegularLesson(lesson =>
        {
            lesson.Group(ia2402);
            lesson.Course(fixture.Course);
            lesson.DayOfWeek(DayOfWeek.Tuesday);
            lesson.TimeSlot(TimeSlot.First);
            lesson.Type(LessonType.Lab);
            lesson.Specialization(Specialization.All);
        });
        // I2403: whole-group SAWM co-scheduled with an alternative course in the same slot -> excluded.
        fixture.Add("I2403", specialization: Specialization.All);
        var i2403 = new GroupId(3);
        var i2403Slot = fixture.Builder.WeeklyLessons.Ref(4).Data.Date.TimeSlot!.Value;
        fixture.Builder.RegularLesson(lesson =>
        {
            lesson.Group(i2403);
            lesson.Course(fixture.OtherCourse);
            lesson.DayOfWeek(DayOfWeek.Monday);
            lesson.TimeSlot(i2403Slot);
            lesson.Type(LessonType.Lab);
            lesson.Specialization(Specialization.All);
        });
        // I2402(ru): Russian whole-group SAWM -> excluded by Romanian default.
        fixture.Add("I2402(ru)", specialization: Specialization.All);

        var schedule = fixture.Build();
        var group = Parse("I_IA24(SAWM)");
        var partition = Resolver.Resolve(group);
        var parents = GroupsNavigator.FindGroupMatch(
            schedule,
            fixture.Course,
            partition,
            group);
        Assert.Equal(
            expected: new[]
            {
                new GroupId(0),
                new GroupId(1),
                new GroupId(2),
            },
            actual: parents.ToArray());

        var selection = RegistryLessonRouting.Candidates(
            new BuiltRegistryConfig
            {
                Credentials = new ValueCredentialsSource
                {
                    Value = new Credentials
                    {
                        Login = "synthetic",
                        Password = "synthetic",
                    },
                },
                ExtraLessonInstanceAction = ExtraLessonInstanceAction.LeaveAlone,
                EquationCommandsDerivation = new AnyDayDerivation(),
                CommandProcessingConfig = CommandProcessingConfig.DryRun,
            },
            new LessonMatchParams(
                new LessonSearchFilter(
                    fixture.Course,
                    new FoundGroups
                    {
                        IsWildcard = true,
                        IsCombined = true,
                        Value = parents,
                    },
                    partition),
                schedule.CreateScheduleLookup(),
                schedule));

        // I2401 whole-group (lesson 0), IA2401 DA (lesson 1), IA2402 DA (lesson 2).
        // Excludes IA2402 whole-group (lesson 3) and I2403 co-scheduled elective (lesson 4).
        var i2401Lesson = new WeeklyLessonId(0).AsAny();
        var ia2401Lesson = new WeeklyLessonId(1).AsAny();
        var ia2402DaLesson = new WeeklyLessonId(2).AsAny();
        var ia2402WholeLesson = new WeeklyLessonId(3).AsAny();
        var i2403ElectiveLesson = new WeeklyLessonId(4).AsAny();
        Assert.Equal(expected: 3, actual: selection.Lessons.Count);
        Assert.Contains(i2401Lesson, selection.Lessons);
        Assert.Contains(ia2401Lesson, selection.Lessons);
        Assert.Contains(ia2402DaLesson, selection.Lessons);
        Assert.DoesNotContain(ia2402WholeLesson, selection.Lessons);
        Assert.DoesNotContain(i2403ElectiveLesson, selection.Lessons);
    }

    [Fact]
    public void CombinedSpecializationExcludesWeeklyAndOneTimeCoScheduledAlternativeSymmetrically()
    {
        var fixture = new Fixture();
        var otherCourse = fixture.Builder.Course("Other Elective");
        var i2401 = fixture.Builder.Group("I2401");
        var i2402 = fixture.Builder.Group("I2402");
        var ia2401 = fixture.Builder.Group("IA2401");
        var tuesdayDate = new DateOnly(
            year: 2026,
            month: 9,
            day: 1);

        // Weekly target course for I2401 overlapped by a one-time alternative course on Tuesday slot 2.
        fixture.Builder.RegularLesson(lesson =>
        {
            lesson.Group(i2401);
            lesson.Course(fixture.Course);
            lesson.DayOfWeek(DayOfWeek.Tuesday);
            lesson.TimeSlot(new TimeSlot(2));
            lesson.Type(LessonType.Lab);
            lesson.Specialization(Specialization.All);
        });
        var oneTimeAlt = fixture.Builder.OneTimeLesson();
        oneTimeAlt.Group(i2401);
        oneTimeAlt.Course(otherCourse);
        oneTimeAlt.Date(tuesdayDate);
        oneTimeAlt.TimeSlot(new TimeSlot(2));
        oneTimeAlt.Type(LessonType.Lab);
        oneTimeAlt.Specialization(Specialization.All);

        // Symmetric order: one-time target course for I2402 overlapped by a weekly alternative course.
        var oneTimeTarget = fixture.Builder.OneTimeLesson();
        oneTimeTarget.Group(i2402);
        oneTimeTarget.Course(fixture.Course);
        oneTimeTarget.Date(tuesdayDate);
        oneTimeTarget.TimeSlot(new TimeSlot(3));
        oneTimeTarget.Type(LessonType.Lab);
        oneTimeTarget.Specialization(Specialization.All);
        fixture.Builder.RegularLesson(lesson =>
        {
            lesson.Group(i2402);
            lesson.Course(otherCourse);
            lesson.DayOfWeek(DayOfWeek.Tuesday);
            lesson.TimeSlot(new TimeSlot(3));
            lesson.Type(LessonType.Lab);
            lesson.Specialization(Specialization.All);
        });

        // Control: IA2401 DA matches normally.
        fixture.Builder.RegularLesson(lesson =>
        {
            lesson.Group(ia2401);
            lesson.Course(fixture.Course);
            lesson.DayOfWeek(DayOfWeek.Friday);
            lesson.TimeSlot(new TimeSlot(4));
            lesson.Type(LessonType.Curs);
            lesson.Specialization(Specialization.DezvoltareaAplicatiilor);
        });

        var schedule = fixture.Build();
        var group = Parse("I_IA24(SAWM)");
        var partition = Resolver.Resolve(group);
        var parents = GroupsNavigator.FindGroupMatch(
            schedule,
            fixture.Course,
            partition,
            group);

        var matchedParent = Assert.Single(parents);
        Assert.Equal(expected: ia2401.Id, actual: matchedParent);
    }

    [Fact]
    public void LectureAudienceScopesCrossSpecializationToDestinationParentsOnly()
    {
        var fixture = new Fixture();
        var teacher = fixture.Builder.Teacher("Pleșca Natalia");
        var roomRo = fixture.Builder.Room("214/4");
        var roomRu = fixture.Builder.Room("113/4");
        var i2401 = fixture.Builder.Group("I2401");
        var ia2401 = fixture.Builder.Group("IA2401");
        var ia2402 = fixture.Builder.Group("IA2402");
        var i2402Ru = fixture.Builder.Group("I2402(ru)");
        var ia2403Ru = fixture.Builder.Group("IA2403(ru)");
        var ia2404Ru = fixture.Builder.Group("IA2404(ru)");

        fixture.Builder.RegularLesson(lesson =>
        {
            lesson.Group(i2401);
            lesson.Course(fixture.Course);
            lesson.Teacher(teacher);
            lesson.Room(roomRo);
            lesson.DayOfWeek(DayOfWeek.Friday);
            lesson.TimeSlot(new TimeSlot(4));
            lesson.Type(LessonType.Curs);
            lesson.Specialization(Specialization.All);
        });
        fixture.Builder.RegularLesson(lesson =>
        {
            lesson.Groups([ia2401, ia2402]);
            lesson.Course(fixture.Course);
            lesson.Teacher(teacher);
            lesson.Room(roomRo);
            lesson.DayOfWeek(DayOfWeek.Friday);
            lesson.TimeSlot(new TimeSlot(4));
            lesson.Type(LessonType.Curs);
            lesson.Specialization(Specialization.DezvoltareaAplicatiilor);
        });
        fixture.Builder.RegularLesson(lesson =>
        {
            lesson.Group(i2402Ru);
            lesson.Course(fixture.Course);
            lesson.Teacher(teacher);
            lesson.Room(roomRu);
            lesson.DayOfWeek(DayOfWeek.Thursday);
            lesson.TimeSlot(new TimeSlot(4));
            lesson.Type(LessonType.Curs);
            lesson.Specialization(Specialization.All);
        });
        fixture.Builder.RegularLesson(lesson =>
        {
            lesson.Groups([ia2403Ru, ia2404Ru]);
            lesson.Course(fixture.Course);
            lesson.Teacher(teacher);
            lesson.Room(roomRu);
            lesson.DayOfWeek(DayOfWeek.Thursday);
            lesson.TimeSlot(new TimeSlot(4));
            lesson.Type(LessonType.Curs);
            lesson.Specialization(Specialization.DezvoltareaAplicatiilor);
        });
        var schedule = fixture.Build();

        var roLessonId = new WeeklyLessonId(0).AsAny();
        var roScope = RegistryLectureAudience.Format(
            schedule,
            roLessonId,
            destinationGroups: [i2401, ia2401, ia2402]);
        Assert.Equal(
            expected: "I2401 (ro), IA2401 (ro), IA2402 (ro) /spec:DezvoltareaAplicatiilor",
            actual: roScope);

        var ruLessonId = new WeeklyLessonId(3).AsAny();
        var ruScope = RegistryLectureAudience.Format(
            schedule,
            ruLessonId,
            destinationGroups: [ia2403Ru, ia2404Ru]);
        Assert.Equal(
            expected: "IA2403 (ru), IA2404 (ru) /spec:DezvoltareaAplicatiilor",
            actual: ruScope);
    }

    [Fact]
    public void CombinedExplicitLanguageSelectsItsParents()
    {
        var fixture = new Fixture();
        fixture.Add("I2401(ru)");
        fixture.Add("IA2402");
        var languageAwareMatch = Match(fixture, "I_IA24(SAWM)ru");
        Assert.Equal(
            expected: new[]
            {
                new GroupId(0),
            },
            actual: languageAwareMatch.ToArray());
    }

    [Fact]
    public void CombinedMissingLanguageSkipsWhenOnlyUnrelatedLessonsExist()
    {
        var fixture = new Fixture();
        fixture.Add("I2401(ru)", otherCourse: true);
        fixture.Add("IA2402", specialization: Specialization.GA2D);
        var collection = Match(fixture, "I_IA24(SAWM)");
        System.Collections.IEnumerable collection2 = collection;
        Assert.Empty(collection2);
    }

    [Fact]
    public void OrdinaryWildcardRetainsLegacyParentMatching()
    {
        var fixture = new Fixture();
        fixture.Add("IA2401(ru)", specialization: Specialization.GA2D);
        fixture.Add(
            "IA2402(ru)",
            specialization: Specialization.GA2D,
            otherCourse: true);
        fixture.Add("IA2403(ru)");
        var legacyParents = Match(fixture, "IA24(GA2D)ru");
        Assert.Equal(
            expected: new[]
            {
                new GroupId(0),
                new GroupId(1),
                new GroupId(2),
            },
            actual: legacyParents.ToArray());
    }

    [Fact]
    public void OrdinaryWildcardRetainsOptionalPartitionFallback()
    {
        var fixture = new Fixture();
        fixture.Add("IA2401(ru)", specialization: Specialization.All);
        fixture.Builder.WeeklyLessons.Ref(0).Data.Base.Group.SubGroup = SpecialSubGroups.Optional;
        fixture.Builder.WeeklyLessons.Ref(0).Data.Base.General.Type = LessonType.Curs;
        var schedule = fixture.Build();
        var group = Parse("IA24(GA2D)ru");

        var parents = GroupsNavigator.FindGroupMatch(
            schedule,
            fixture.Course,
            Resolver.Resolve(group),
            group);
        Assert.Equal(
            expected: new[]
            {
                new GroupId(0),
            },
            actual: parents.ToArray());
        var groups = new FoundGroups
        {
            IsWildcard = true,
            Value = parents,
        };
        var courseId = fixture.Course;
        var groups2 = groups;
        var groupPartition = Resolver.Resolve(group);
        var filter = new LessonSearchFilter(
            courseId,
            groups2,
            groupPartition);
        var lookup = schedule.CreateScheduleLookup();
        var schedule2 = schedule;
        LessonMatchParams p = new(
            filter,
            lookup,
            schedule2);
        var matchLessonsInSchedule = MatchLessonHelper.MatchLessonsInSchedule(p);
        var result = matchLessonsInSchedule.ToArray();
        var lesson = Assert.Single(result);

        var optionalPartition = new GroupPartitionKey(SpecialSubGroups.Optional, Specialization.All);
        Assert.Equal(
            expected: optionalPartition,
            actual: schedule.Get(lesson).Lesson.GroupPartitionKey);
    }

    [Fact]
    public void UnknownTrailingSuffixIsSkippedWithoutAbortingOtherGroups()
    {
        var document = new HtmlParser().ParseDocument("""
                                                      <form name="lesson"><div class="row"></div><div class="row"><div class="col">
                                                      <div class="row"><a href="https://registry.test/unknown">IA2401unknown</a><a href="https://registry.test/evaluation">Grades</a></div>
                                                      <div class="row"><a href="https://registry.test/group">IA2401ru</a><a href="https://registry.test/evaluation">Grades</a></div>
                                                      </div></div></form>
                                                      """);
        int failures = 0;
        int searches = 0;
        var result = HtmlSearch.ScanGroupsDocumentForLinks(new()
        {
            Document = document,
            GroupParseContext = GroupParseContext.Create(new()
            {
                CurrentStudyYear = new(2026),
            }),
            GroupPartitionResolver = Resolver,
            SearchGroupId = (ref group) =>
            {
                searches++;
                return [new GroupId(0)];
            },
            ParseErrorHandler = _ =>
            {
                failures++;
            },
        })
            .ToArray();
        Assert.Single(result);
        Assert.Equal(expected: 1, actual: failures);
        Assert.Equal(expected: 1, actual: searches);
    }

    [Theory]
    [InlineData("I_DJ24(SAWM)")]
    [InlineData("IA_I24(SAWM)")]
    [InlineData("I__IA24(SAWM)")]
    [InlineData("IA__2401")]
    [InlineData("IA_I2401")]
    [InlineData("I_IA_24(SAWM)")]
    public void UnconfirmedCombinedGrammarIsRejected(string value)
    {
        Assert.Throws<GroupParsingException>(() => Parse(value));
    }

    [Theory]
    [InlineData("DJ2204r(II)",
        "DJ",
        4,
        "II",
        Language.Ru,
        false)]
    [InlineData("I2202rse",
        "I",
        2,
        "",
        Language.Ru,
        true)]
    [InlineData("I2302se(II)",
        "I",
        2,
        "II",
        null,
        true)]
    [InlineData("I2302SEr",
        "I",
        2,
        "",
        Language.Ru,
        true)]
    public void HistoricalMarkersPreserveLanguageAndNumericSubgroup(
        string value,
        string faculty,
        int number,
        string subgroup,
        Language? language,
        bool isAdditionalCourses)
    {
        var group = Parse(value);
        Assert.Equal(expected: faculty, actual: group.FacultyName.ToString());
        Assert.Equal(expected: number, actual: group.GroupNumber);
        Assert.Equal(expected: subgroup, actual: group.SubGroupName.ToString());
        Assert.Equal(expected: language, actual: group.Language);
        Assert.Equal(expected: isAdditionalCourses, actual: group.IsAdditionalCourses);
    }

    [Theory]
    [InlineData("I2302rr")]
    [InlineData("I2302rSEru")]
    public void HistoricalMarkersStillRejectDuplicateLanguage(string value)
    {
        Assert.Throws<GroupParsingException>(() => Parse(value));
    }

    [Theory]
    [InlineData("IA2202r(S)")]
    [InlineData("IA2101(D)")]
    [InlineData("IA2201(D)")]
    public void UnknownHistoricalPartitionIsSkippedBeforeSearchingParents(string label)
    {
        var htmlParser = new HtmlParser();
        string source = $"""
                         <form name="lesson"><div class="row"></div><div class="row"><div class="col">
                         <div class="row"><a href="https://registry.test/group">{label}</a><a href="https://registry.test/evaluation">Grades</a></div>
                         </div></div></form>
                         """;
        var document = htmlParser.ParseDocument(source);
        int searches = 0;
        var result = HtmlSearch.ScanGroupsDocumentForLinks(new()
        {
            Document = document,
            GroupParseContext = GroupParseContext.Create(new()
            {
                CurrentStudyYear = new(2026),
            }),
            GroupPartitionResolver = Resolver,
            SearchGroupId = (ref group) =>
            {
                searches++;
                return [new GroupId(0)];
            },
            ParseErrorHandler = _ => Assert.Fail("Known legacy markers should parse."),
        })
            .ToArray();
        Assert.Empty(result);
        Assert.Equal(expected: 0, actual: searches);
    }

    [Fact]
    public void CombinedResolvedParentsRejectSeparateLabs()
    {
        var fixture = new Fixture();
        fixture.Add("I2401(ru)");
        fixture.Add("IA2402(ru)");
        fixture.Add("DJ2401(ru)");
        var schedule = fixture.Build();
        var group = Parse("I_IA24(SAWM)ru");

        var parents = GroupsNavigator.FindGroupMatch(
            schedule,
            fixture.Course,
            Resolver.Resolve(group),
            group);
        Assert.Equal(expected: 2, actual: parents.Count);
        var groups = new FoundGroups
        {
            IsWildcard = true,
            IsCombined = true,
            Value = parents,
        };
        var courseId = fixture.Course;
        var groups2 = groups;
        var groupPartition = Resolver.Resolve(group);
        var filter = new LessonSearchFilter(
            courseId,
            groups2,
            groupPartition);
        var lookup = schedule.CreateScheduleLookup();
        var schedule2 = schedule;
        LessonMatchParams p = new(
            filter,
            lookup,
            schedule2);
        var matchLessonsInSchedule = MatchLessonHelper.MatchLessonsInSchedule(p);
        var result = matchLessonsInSchedule.ToArray();
        Assert.Empty(result);
    }

    [Fact]
    public void CombinedLessonContainingAnOutsideParentIsExcluded()
    {
        var fixture = new Fixture();
        fixture.Add("I2401(ru)");
        fixture.Add("DJ2401(ru)");

        fixture.Builder.WeeklyLessons.Ref(0).Data.Base.Group.Groups
            .Add(new GroupId(1));
        var schedule = fixture.Build();
        var groups = new FoundGroups
        {
            IsWildcard = true,
            IsCombined = true,
            Value = [new GroupId(0)],
        };
        var courseId = fixture.Course;
        var groups2 = groups;
        GroupPartitionKey groupPartition = new(SubGroup.All, Specialization.DezvoltareaAplicatiilor);
        var filter = new LessonSearchFilter(
            courseId,
            groups2,
            groupPartition);
        var lookup = schedule.CreateScheduleLookup();
        var schedule2 = schedule;
        LessonMatchParams p = new(
            filter,
            lookup,
            schedule2);
        var matchLessonsInSchedule = MatchLessonHelper.MatchLessonsInSchedule(p);
        var result = matchLessonsInSchedule.ToArray();
        Assert.Empty(result);
    }

    [Fact]
    public void CombinedLinkCarriesItsMatchingKindAndRemappedPartition()
    {
        var document = new HtmlParser().ParseDocument("""
                                                      <form name="lesson"><div class="row"></div><div class="row"><div class="col">
                                                      <div class="row"><a href="https://registry.test/group">I_IA24(SAWM)</a><a href="https://registry.test/evaluation">Grades</a></div>
                                                      </div></div></form>
                                                      """);
        var result = HtmlSearch.ScanGroupsDocumentForLinks(new()
        {
            Document = document,
            GroupParseContext = GroupParseContext.Create(new()
            {
                CurrentStudyYear = new(2026),
            }),
            GroupPartitionResolver = Resolver,
            SearchGroupId = (ref group) =>
            {
                group = Parse(group.UnparsedName);
                return [new GroupId(0), new GroupId(1)];
            },
            ParseErrorHandler = _ => Assert.Fail("Confirmed combined label should parse."),
        })
            .ToArray();
        var link = Assert.Single(result);
        Assert.True(link.Groups.IsCombined);
        Assert.True(link.Groups.IsWildcard);
        var expected2 = new GroupPartitionKey(SubGroup.All, Specialization.DezvoltareaAplicatiilor);
        var actual2 = link.GroupPartition;
        Assert.Equal(expected: expected2, actual: actual2);
    }

    [Theory]
    [InlineData("IA2401", Language.Ro)]
    [InlineData("IA2401ru", Language.Ru)]
    public void WholeGroupRegistryIncludesParentLanguageLabsButExcludesEnglishSubgroup(string label, Language language)
    {
        var fixture = new Fixture();
        var fixture2 = fixture;
        string name;
        if (language == Language.Ru)
        {
            name = "IA2401(ru)";
        }
        else
        {
            name = "IA2401";
        }

        Specialization? specialization2 = Specialization.All;
        fixture2.Add(name, specialization: specialization2);
        fixture.Builder.WeeklyLessons.Ref(0).Data.Base.Group.SubGroup = SpecialSubGroups.FromLanguage(language);
        fixture.Builder.RegularLesson(lesson =>
        {
            var lessonBuilder = lesson;
            var group = new GroupId(0);
            lessonBuilder.Group(group);
            lesson.Course(fixture.Course);
            lesson.DayOfWeek(DayOfWeek.Tuesday);
            lesson.TimeSlot(TimeSlot.First);
            lesson.Type(LessonType.Lab);
            lesson.SubGroup(SpecialSubGroups.Eng);
        });
        var schedule = fixture.Build();
        var parsed = Parse(label);
        var parents = GroupsNavigator.FindGroupMatch(schedule, parsed);

        var parentGroups = new FoundGroups
        {
            Value = parents,
            IsWildcard = false,
        };
        var parsedPartition = Resolver.Resolve(parsed);
        var filter = new LessonSearchFilter(
            fixture.Course,
            parentGroups,
            parsedPartition);
        var parameters = new LessonMatchParams(
            filter,
            schedule.CreateScheduleLookup(),
            schedule);
        var lessons = MatchLessonHelper.MatchLessonsInSchedule(parameters)
            .ToArray();
        var lesson = Assert.Single(lessons);

        var expectedSubGroup = SpecialSubGroups.FromLanguage(language);
        Assert.Equal(expected: expectedSubGroup, actual: schedule.Get(lesson).Lesson.SubGroup);
    }

    [Theory]
    [InlineData("IA2401(en)", true)]
    [InlineData("IA2401(ru)", false)]
    [InlineData("IA2401", false)]
    public void EnglishRegistryMarkerMatchesWholeGroupOnlyForEnglishLanguageParents(string name, bool wholeGroup)
    {
        var fixture = new Fixture();
        fixture.Add(name, specialization: Specialization.All);
        var english = new GroupPartitionKey(SpecialSubGroups.Eng, Specialization.All);
        var partition = GroupsNavigator.NormalizePartition(
            fixture.Build(),
            new LessonGroups { new GroupId(0) },
            english);
        GroupPartitionKey expected2;
        if (wholeGroup)
        {
            expected2 = GroupPartitionKey.All;
        }
        else
        {
            expected2 = english;
        }

        var actual2 = partition;
        Assert.Equal(expected: expected2, actual: actual2);
    }

    private static readonly RegistryGroupMatchRule EnglishRule = new()
    {
        Faculty = "DJ",
        SubGroup = SpecialSubGroups.Eng.Value!,
        Language = Language.En,
        MatchByLanguage = true,
        AllowParentGroup = true,
    };

    [Theory]
    [InlineData("DJ2501(en)")]
    [InlineData("DJ2501(en)ru")]
    public void ConfiguredLanguageRuleSelectsUniqueEnglishParentAcrossNumbers(string registryName)
    {
        var fixture = new Fixture();
        fixture.Add("DJ2501", specialization: Specialization.All);
        fixture.Add("DJ2502(ru)", specialization: Specialization.All);
        fixture.Add("DJ2503(en)", specialization: Specialization.All);
        fixture.Add("DJ2404(en)", specialization: Specialization.All);
        fixture.Add("IA2504(en)", specialization: Specialization.All);
        var group = Parse(registryName);
        var schedule = fixture.Build();

        var strict = GroupsNavigator.FindGroupMatch(
            schedule,
            fixture.Course,
            Resolver.Resolve(group),
            group);
        if (registryName.EndsWith("ru", StringComparison.Ordinal))
        {
            Assert.Empty(strict);
        }
        else
        {
            Assert.Equal(
                expected: new[]
                {
                    new GroupId(0),
                },
                actual: strict.ToArray());
        }

        var matched = GroupsNavigator.FindGroupMatch(
            schedule,
            fixture.Course,
            Resolver.Resolve(group),
            group,
            [EnglishRule]);
        Assert.Equal(
            expected: new[]
            {
                new GroupId(2),
            },
            actual: matched.ToArray());

        var expected2 = GroupPartitionKey.All;
        var actual2 = GroupsNavigator.NormalizePartition(
            schedule,
            matched,
            Resolver.Resolve(group));
        Assert.Equal(expected: expected2, actual: actual2);
    }

    [Theory]
    [InlineData("DJ2504(en)")]
    [InlineData("DJ2504(ru)")]
    [InlineData("DJ2504")]
    public void AmbiguousIntakeRequiresStrictMatching(string extraParent)
    {
        var fixture = new Fixture();
        fixture.Add("DJ2501", specialization: Specialization.All);
        fixture.Add("DJ2502(ru)", specialization: Specialization.All);
        fixture.Add("DJ2503(en)", specialization: Specialization.All);
        fixture.Add(extraParent, specialization: Specialization.All);
        var group = Parse("DJ2501(en)");

        Assert.Equal(
            expected: new[]
            {
                new GroupId(0),
            },
            actual: GroupsNavigator.FindGroupMatch(
                    fixture.Build(),
                    fixture.Course,
                    Resolver.Resolve(group),
                    group,
                    [EnglishRule])
                .ToArray());
    }

    [Fact]
    public void LanguageFallbackRequiresCourseEvidenceAndParentPermission()
    {
        var fixture = new Fixture();
        fixture.Add("DJ2501", specialization: Specialization.All);
        fixture.Add(
            "DJ2503(en)",
            specialization: Specialization.All,
            otherCourse: true);
        var group = Parse("DJ2502(en)");

        Assert.Empty(GroupsNavigator.FindGroupMatch(
            fixture.Build(),
            fixture.Course,
            Resolver.Resolve(group),
            group,
            [EnglishRule]));

        var other = new Fixture();
        other.Add("DJ2503(en)", specialization: Specialization.All);
        var rule = new RegistryGroupMatchRule
        {
            Faculty = "DJ",
            SubGroup = SpecialSubGroups.Eng.Value!,
            Language = Language.En,
            MatchByLanguage = true,
        };

        Assert.Empty(GroupsNavigator.FindGroupMatch(
            other.Build(),
            other.Course,
            Resolver.Resolve(group),
            group,
            [rule]));
        var explicitSubgroup = new Fixture();
        explicitSubgroup.Add("DJ2503(ru)", specialization: Specialization.All);
        explicitSubgroup.Add("DJ2503(ru)", specialization: Specialization.All);
        explicitSubgroup.Builder.WeeklyLessons.Ref(0).Data.Base.Group.SubGroup = SpecialSubGroups.Eng;
        explicitSubgroup.Builder.WeeklyLessons.Ref(1).Data.Base.Group.SubGroup =
            SpecialSubGroups.FromLanguage(Language.Ru);

        Assert.Equal(
            expected: new[]
            {
                new GroupId(0),
            },
            actual: GroupsNavigator.FindGroupMatch(
                    explicitSubgroup.Build(),
                    explicitSubgroup.Course,
                    Resolver.Resolve(group),
                    group,
                    [rule])
                .ToArray());
    }

    [Fact]
    public void MultipleEnglishAudiencesRequireStrictMatchingEvenWithDistinctParentLanguages()
    {
        var fixture = new Fixture();
        fixture.Add("DJ2501", specialization: Specialization.All);
        fixture.Builder.WeeklyLessons.Ref(0).Data.Base.Group.SubGroup = SpecialSubGroups.Eng;
        fixture.Add("DJ2501", specialization: Specialization.All);
        fixture.Builder.WeeklyLessons.Ref(1).Data.Base.Group.SubGroup = SpecialSubGroups.FromLanguage(Language.Ro);
        fixture.Add("DJ2503(en)", specialization: Specialization.All);
        var group = Parse("DJ2502(en)");

        Assert.Empty(GroupsNavigator.FindGroupMatch(
            fixture.Build(),
            fixture.Course,
            Resolver.Resolve(group),
            group,
            [EnglishRule]));
    }

    [Fact]
    public void MultipleRegistryEnglishLinksDisableLanguageFallback()
    {
        var target = Parse("DJ2501(en)");
        Assert.True(GroupsNavigator.HasUniqueRegistryAudience(
            [target, Parse("DJ2502ru")],
            target,
            EnglishRule,
            Resolver));
        Assert.False(GroupsNavigator.HasUniqueRegistryAudience(
            [target, Parse("DJ2503(en)")],
            target,
            EnglishRule,
            Resolver));
        Assert.True(GroupsNavigator.HasUniqueRegistryAudience(
            [target, Parse("DJ2403(en)")],
            target,
            EnglishRule,
            Resolver));
    }

    [Fact]
    public void AdditionalCoursesVariantDoesNotDisableLanguageRuleMatching()
    {
        var ordinary = Parse("DJ2501(en)");
        var additionalSamePartition = Parse("DJ2503SE(en)");
        Assert.True(ordinary.IsAdditionalCourses == false);
        Assert.True(additionalSamePartition.IsAdditionalCourses);

        // Same Eng partition but different variant still counts as unique within each variant.
        bool HasUniqueExpectedAudience()
        {
            return GroupsNavigator.HasUniqueRegistryAudience(
                [ordinary, additionalSamePartition],
                ordinary,
                EnglishRule,
                Resolver);
        }

        Assert.True(HasUniqueExpectedAudience());
        bool condition = GroupsNavigator.HasUniqueRegistryAudience(
            [ordinary, additionalSamePartition],
            additionalSamePartition,
            EnglishRule,
            Resolver);
        Assert.True(condition);
        // Same-variant duplicates still disable the language fallback.
        var additionalDuplicate = Parse("DJ2504SE(en)");
        bool condition2 = GroupsNavigator.HasUniqueRegistryAudience(
            [additionalSamePartition, additionalDuplicate],
            additionalSamePartition,
            EnglishRule,
            Resolver);
        Assert.False(condition2);
    }

    [Fact]
    public void GroupLinkCarriesAdditionalCoursesMarkerThroughHtmlNavigation()
    {
        var document = new HtmlParser().ParseDocument("""
                                                      <form name="lesson"><div class="row"></div><div class="row"><div class="col">
                                                      <div class="row"><a href="https://registry.test/ordinary">DJ2501(en)</a><a href="https://registry.test/evaluation">Grades</a></div>
                                                      <div class="row"><a href="https://registry.test/additional">DJ2501SE(en)</a><a href="https://registry.test/evaluation">Grades</a></div>
                                                      </div></div></form>
                                                      """);
        var result = HtmlSearch.ScanGroupsDocumentForLinks(new()
        {
            Document = document,
            GroupParseContext = GroupParseContext.Create(new()
            {
                CurrentStudyYear = new(2026),
            }),
            GroupPartitionResolver = Resolver,
            SearchGroupId = (ref group) => [new GroupId(0)],
            ParseErrorHandler = _ => Assert.Fail("SE markers should parse."),
        })
            .ToArray();
        Assert.Equal(expected: 2, actual: result.Length);
        var ordinary = Assert.Single(result, link => link.Uri.ToString() == "https://registry.test/ordinary");
        var additional = Assert.Single(result, link => link.Uri.ToString() == "https://registry.test/additional");
        Assert.False(ordinary.IsAdditionalCourses);
        Assert.True(additional.IsAdditionalCourses);
        // SE never changes the scheduled partition.
        Assert.Equal(expected: ordinary.GroupPartition, actual: additional.GroupPartition);
    }

    [Fact]
    public void ConfiguredRulesSupportOtherLanguagesWithoutHardcodedFacultyMatching()
    {
        var fixture = new Fixture();
        fixture.Add("IA2501(ru)", specialization: Specialization.All);
        fixture.Add("IA2502", specialization: Specialization.All);
        var rule = new RegistryGroupMatchRule
        {
            Faculty = "IA",
            SubGroup = SpecialSubGroups.FromLanguage(Language.Ro).Value!,
            Language = Language.Ro,
            MatchByLanguage = true,
            AllowParentGroup = true,
        };
        var group = Parse("IA2501");
        var subGroup = SpecialSubGroups.FromLanguage(Language.Ro);
        var specialization2 = Specialization.All;
        var partition = new GroupPartitionKey(subGroup, specialization2);
        var schedule = fixture.Build();
        var parents = GroupsNavigator.FindGroupMatch(
            schedule,
            fixture.Course,
            partition,
            group,
            [rule]);
        Assert.Equal(
            expected: new[]
            {
                new GroupId(1),
            },
            actual: parents.ToArray());
        var expected2 = GroupPartitionKey.All;
        var actual2 = GroupsNavigator.NormalizePartition(
            schedule,
            parents,
            partition,
            [rule]);
        Assert.Equal(expected: expected2, actual: actual2);
    }

    [Fact]
    public void WeeklyOddLessonAndEvenWeekOneTimeAlternativeDoNotOverlap()
    {
        var evenWeekMonday = new DateOnly(year: 2026, month: 8, day: 31);
        var oddWeekMonday = new DateOnly(year: 2026, month: 9, day: 7);
        var evenWeek = new StudyWeek(evenWeekMonday, isOddWeek: false);
        var oddWeek = new StudyWeek(oddWeekMonday, isOddWeek: true);
        ImmutableArray<StudyWeek> studyWeeks = [evenWeek, oddWeek];
        var dateProvider = new ManualWeeklyScheduledDateProvider(studyWeeks, holidays: []);

        var builder = new ScheduleBuilder();
        var course = builder.Course("Course A");
        var otherCourse = builder.Course("Course B");
        var group1 = builder.Group("I2401");
        var group2 = builder.Group("I2402");
        var room = new RoomId("101");
        var evenTuesday = new DateOnly(year: 2026, month: 9, day: 1);
        var oddTuesday = new DateOnly(year: 2026, month: 9, day: 8);

        // Weekly odd-week target + even-week one-time alternative (no overlap).
        builder.RegularLesson(lesson =>
        {
            lesson.Course(course);
            lesson.Group(group1);
            lesson.Type(LessonType.Lab);
            lesson.DayOfWeek(DayOfWeek.Tuesday);
            lesson.TimeSlot(TimeSlot.First);
            lesson.Parity(Parity.OddWeek);
            lesson.Room(room);
        });
        var evenOneTimeAlt = builder.OneTimeLesson();
        evenOneTimeAlt.Course(otherCourse);
        evenOneTimeAlt.Group(group1);
        evenOneTimeAlt.Type(LessonType.Lab);
        evenOneTimeAlt.Date(evenTuesday);
        evenOneTimeAlt.TimeSlot(TimeSlot.First);
        evenOneTimeAlt.Room(room);

        // Symmetric order: even-week one-time target + weekly odd-week alternative (no overlap).
        var evenOneTimeTarget = builder.OneTimeLesson();
        evenOneTimeTarget.Course(course);
        evenOneTimeTarget.Group(group2);
        evenOneTimeTarget.Type(LessonType.Lab);
        evenOneTimeTarget.Date(evenTuesday);
        evenOneTimeTarget.TimeSlot(new TimeSlot(1));
        evenOneTimeTarget.Room(room);
        builder.RegularLesson(lesson =>
        {
            lesson.Course(otherCourse);
            lesson.Group(group2);
            lesson.Type(LessonType.Lab);
            lesson.DayOfWeek(DayOfWeek.Tuesday);
            lesson.TimeSlot(new TimeSlot(1));
            lesson.Parity(Parity.OddWeek);
            lesson.Room(room);
        });

        var parsedCombined = Parse("I_IA24(SAWM)");
        var saPartition = Resolver.Resolve(parsedCombined);
        var evenOnlySchedule = builder.Build();
        var evenWeekMatch = GroupsNavigator.FindGroupMatch(
            evenOnlySchedule,
            course,
            saPartition,
            parsedCombined,
            weeklyDateProvider: dateProvider);
        Assert.Contains(group1, evenWeekMatch);
        Assert.Contains(group2, evenWeekMatch);

        // Adding an odd-week one-time alternative DOES overlap group1's odd-week lesson.
        var oddOneTimeAlt = builder.OneTimeLesson();
        oddOneTimeAlt.Course(otherCourse);
        oddOneTimeAlt.Group(group1);
        oddOneTimeAlt.Type(LessonType.Lab);
        oddOneTimeAlt.Date(oddTuesday);
        oddOneTimeAlt.TimeSlot(TimeSlot.First);
        oddOneTimeAlt.Room(room);
        var oddOverlapSchedule = builder.Build();
        var oddWeekMatch = GroupsNavigator.FindGroupMatch(
            oddOverlapSchedule,
            course,
            saPartition,
            parsedCombined,
            weeklyDateProvider: dateProvider);
        Assert.DoesNotContain(group1, oddWeekMatch);
        Assert.Contains(group2, oddWeekMatch);
    }

    private static readonly GroupPartitionResolver Resolver = new(null);

    private static GroupForSearch Parse(string value)
    {
        var parsed = RegistryScraping.ParseGroupFromOnlineRegistry(
            GroupParseContext.Create(new()
            {
                CurrentStudyYear = new(2026),
            }),
            value);
        var remappings = new Remappings();
        Config.ConfigureRemappings(remappings);
        if (!parsed.SubGroupName.IsEmpty)
        {
            parsed.SubGroupName = remappings.SubGroupNameRemappings.Remap(parsed.SubGroupName).Value!
                .AsMemory();
        }
        return parsed;
    }

    private static LessonGroups Match(Fixture fixture, string value)
    {
        var group = Parse(value);

        return GroupsNavigator.FindGroupMatch(
            fixture.Build(),
            fixture.Course,
            Resolver.Resolve(group),
            group);
    }

    private sealed class Fixture
    {
        public readonly ScheduleBuilder Builder = new();
        public readonly CourseId Course;
        public readonly CourseId OtherCourse;
        private int _slot;

        public Fixture()
        {
            Builder.GroupParseContext = GroupParseContext.Create(new()
            {
                CurrentStudyYear = new(2026),
            });
            Builder.EnableLookupModule();
            Course = Builder.Course("Synthetic elective");
            OtherCourse = Builder.Course("Unrelated synthetic course");
        }

        public Schedule Build()
        {
            Builder.RefreshLookup();
            return Builder.Build();
        }

        public void Add(
            string name,
            Specialization? specialization = null,
            bool otherCourse = false)
        {
            var group = Builder.Group(name);
            Builder.RegularLesson(lesson =>
            {
                lesson.Group(group);
                var lessonBuilder2 = lesson;
                CourseId course;
                if (otherCourse)
                {
                    course = OtherCourse;
                }
                else
                {
                    course = Course;
                }

                lessonBuilder2.Course(course);
                lesson.DayOfWeek(DayOfWeek.Monday);
                var lessonBuilder = lesson;
                int index = _slot++;
                var timeSlot = new TimeSlot(index);
                lessonBuilder.TimeSlot(timeSlot);
                lesson.Type(LessonType.Lab);
                lesson.Specialization(specialization ?? Specialization.DezvoltareaAplicatiilor);
            });
        }
    }
}
