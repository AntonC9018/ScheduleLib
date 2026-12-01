using ScheduleLib.Builders;
using ScheduleLib.Dates;
using ScheduleLib.Parsing.GroupParser;
using Tests.ScheduleCommon;

namespace ScheduleLib.OnlineRegistry.Tests;

public sealed class LessonChangesTimelineTests
{
    [Fact]
    public void SkipRescheduleAndExtraRewriteEffectiveTimelineAndSortChronologically()
    {
        var fixture = TimelineFixture.Create();
        var rules = new List<LessonChangeRule>
        {
            new()
            {
                Id = "skip-week1",
                Kind = LessonChangeKind.Skip,
                Match = new()
                {
                    Course = "Synthetic course",
                    Group = "IA2403",
                    LessonType = LessonType.Lab,
                    Date = new DateOnly(
                        year: 2026,
                        month: 9,
                        day: 1),
                },
            },
            new()
            {
                Id = "reschedule-week2",
                Kind = LessonChangeKind.Reschedule,
                Match = new()
                {
                    Course = "Synthetic course",
                    Group = "IA2403",
                    LessonType = LessonType.Lab,
                    Date = new DateOnly(
                        year: 2026,
                        month: 9,
                        day: 8),
                },
                To = new()
                {
                    Date = new DateOnly(
                        year: 2026,
                        month: 9,
                        day: 10),
                    Time = new TimeOnly(
                        hour: 11,
                        minute: 30),
                },
            },
            new()
            {
                Id = "extra-makeup",
                Kind = LessonChangeKind.Extra,
                Match = new()
                {
                    Course = "Synthetic course",
                    Group = "IA2403",
                    LessonType = LessonType.Lab,
                },
                To = new()
                {
                    Date = new DateOnly(
                        year: 2026,
                        month: 9,
                        day: 3),
                    Time = new TimeOnly(
                        hour: 13,
                        minute: 15),
                },
            },
        };

        var timeline = fixture.BuildTimeline(rules);
        var labDates = timeline.GetSorted([fixture.Ia2403Lab])
            .Select(item => item.DateTime)
            .ToArray();

        DateTime[] expected =
        [
            new(
                year: 2026,
                month: 9,
                day: 3,
                hour: 13,
                minute: 15,
                second: 0),
            new(
                year: 2026,
                month: 9,
                day: 10,
                hour: 11,
                minute: 30,
                second: 0),
            new(
                year: 2026,
                month: 9,
                day: 15,
                hour: 9,
                minute: 45,
                second: 0),
        ];
        Assert.Equal(expected: expected, actual: labDates);
    }

    [Fact]
    public void BulkReschedulePreservesOriginalTimesAcrossMatchedLessons()
    {
        var fixture = TimelineFixture.Create();
        var rules = new List<LessonChangeRule>
        {
            new()
            {
                Kind = LessonChangeKind.Reschedule,
                MatchMultiple = true,
                Match = new()
                {
                    Date = new DateOnly(
                        year: 2026,
                        month: 9,
                        day: 1),
                },
                To = new()
                {
                    Date = new DateOnly(
                        year: 2026,
                        month: 9,
                        day: 4),
                },
            },
        };

        var timeline = fixture.BuildTimeline(rules);
        var movedCurs = timeline.GetSorted([fixture.SharedCurs])
            .Select(item => item.DateTime)
            .First();
        var movedLab = timeline.GetSorted([fixture.Ia2403Lab])
            .Select(item => item.DateTime)
            .First();

        Assert.Equal(
            expected: new DateTime(
                year: 2026,
                month: 9,
                day: 4,
                hour: 8,
                minute: 0,
                second: 0),
            actual: movedCurs);
        Assert.Equal(
            expected: new DateTime(
                year: 2026,
                month: 9,
                day: 4,
                hour: 9,
                minute: 45,
                second: 0),
            actual: movedLab);
    }

    [Fact]
    public void ExtraDeduplicatesMultiPeriodTemplatesForSameLogicalLesson()
    {
        var fixture = TimelineFixture.Create(multiPeriodLab: true);
        var rules = new List<LessonChangeRule>
        {
            new()
            {
                Kind = LessonChangeKind.Extra,
                Match = new()
                {
                    Course = "Synthetic course",
                    Group = "IA2403",
                    LessonType = LessonType.Lab,
                },
                To = new()
                {
                    Date = new DateOnly(
                        year: 2026,
                        month: 9,
                        day: 10),
                },
            },
        };

        var timeline = fixture.BuildTimeline(rules);
        var allLabIds = fixture.Schedule.EnumerateAllLessons()
            .Where(item => item.Lesson.Type == LessonType.Lab)
            .Select(item => item.Id)
            .ToArray();
        var extraDates = timeline.GetSorted(allLabIds)
            .Where(item => DateOnly.FromDateTime(item.DateTime) == new DateOnly(
                year: 2026,
                month: 9,
                day: 10))
            .ToArray();

        var added = Assert.Single(extraDates);
        Assert.Equal(
            expected: new DateTime(
                year: 2026,
                month: 9,
                day: 10,
                hour: 9,
                minute: 45,
                second: 0),
            actual: added.DateTime);
    }

    [Fact]
    public void LabMergeProjectedPartitionAllowsWholeGroupRuleTargeting()
    {
        var fixture = TimelineFixture.Create(splitSubGroupLab: true);
        var config = fixture.ConfigWithLabMerge();
        var rules = new List<LessonChangeRule>
        {
            new()
            {
                Kind = LessonChangeKind.Skip,
                Match = new()
                {
                    Course = "Synthetic course",
                    Group = "IA2403",
                    LessonType = LessonType.Lab,
                    Date = new DateOnly(
                        year: 2026,
                        month: 9,
                        day: 1),
                },
            },
        };

        var timeline = fixture.BuildTimeline(rules, config);
        var dates = timeline.GetSorted([fixture.Ia2403Lab])
            .Select(item => DateOnly.FromDateTime(item.DateTime))
            .ToArray();

        DateOnly[] expected =
        [
            new(
                year: 2026,
                month: 9,
                day: 8),
            new(
                year: 2026,
                month: 9,
                day: 15),
        ];
        Assert.Equal(expected: expected, actual: dates);
    }

    [Fact]
    public void ValidationRejectsEmptySelectorEvenWithMatchMultiple()
    {
        var fixture = TimelineFixture.Create();
        var rules = new List<LessonChangeRule>
        {
            new()
            {
                Kind = LessonChangeKind.Skip,
                MatchMultiple = true,
                Match = new(),
            },
        };

        Assert.Throws<EmptyLessonChangeSelectorException>(() => fixture.BuildTimeline(rules));
    }

    [Fact]
    public void ValidationRejectsMissingOrUnexpectedTargetAndBulkTimeOverride()
    {
        var fixture = TimelineFixture.Create();

        Assert.Throws<UnexpectedLessonChangeTargetException>(() => fixture.BuildTimeline(
        [
            new()
            {
                Kind = LessonChangeKind.Skip,
                Match = new()
                {
                    Date = new DateOnly(
                        year: 2026,
                        month: 9,
                        day: 1),
                },
                To = new()
                {
                    Date = new DateOnly(
                        year: 2026,
                        month: 9,
                        day: 3),
                },
            },
        ]));

        Assert.Throws<MissingLessonChangeTargetException>(() => fixture.BuildTimeline(
        [
            new()
            {
                Kind = LessonChangeKind.Reschedule,
                Match = new()
                {
                    Date = new DateOnly(
                        year: 2026,
                        month: 9,
                        day: 1),
                },
            },
        ]));

        Assert.Throws<MissingLessonChangeTargetException>(() => fixture.BuildTimeline(
        [
            new()
            {
                Kind = LessonChangeKind.Extra,
                Match = new()
                {
                    LessonType = LessonType.Lab,
                },
            },
        ]));

        Assert.Throws<InvalidBulkLessonChangeTimeException>(() => fixture.BuildTimeline(
        [
            new()
            {
                Kind = LessonChangeKind.Reschedule,
                MatchMultiple = true,
                Match = new()
                {
                    Date = new DateOnly(
                        year: 2026,
                        month: 9,
                        day: 1),
                },
                To = new()
                {
                    Date = new DateOnly(
                        year: 2026,
                        month: 9,
                        day: 4),
                    Time = new TimeOnly(
                        hour: 11,
                        minute: 30),
                },
            },
        ]));
    }

    [Fact]
    public void ValidationRejectsNoMatchAndAmbiguousMatchWithoutMatchMultiple()
    {
        var fixture = TimelineFixture.Create();

        Assert.Throws<LessonChangeSelectorNoMatchException>(() => fixture.BuildTimeline(
        [
            new()
            {
                Kind = LessonChangeKind.Skip,
                Match = new()
                {
                    Date = new DateOnly(
                        year: 2026,
                        month: 9,
                        day: 2),
                },
            },
        ]));

        Assert.Throws<LessonChangeSelectorAmbiguousException>(() => fixture.BuildTimeline(
        [
            new()
            {
                Kind = LessonChangeKind.Skip,
                Match = new()
                {
                    Date = new DateOnly(
                        year: 2026,
                        month: 9,
                        day: 1),
                },
            },
        ]));
    }

    [Fact]
    public void ValidationRejectsConflictingChangesAndTargetSlotCollision()
    {
        var fixture = TimelineFixture.Create();

        Assert.Throws<ConflictingLessonChangeException>(() => fixture.BuildTimeline(
        [
            new()
            {
                Kind = LessonChangeKind.Skip,
                Match = new()
                {
                    LessonType = LessonType.Lab,
                    Date = new DateOnly(
                        year: 2026,
                        month: 9,
                        day: 1),
                },
            },
            new()
            {
                Kind = LessonChangeKind.Reschedule,
                Match = new()
                {
                    LessonType = LessonType.Lab,
                    Date = new DateOnly(
                        year: 2026,
                        month: 9,
                        day: 1),
                },
                To = new()
                {
                    Date = new DateOnly(
                        year: 2026,
                        month: 9,
                        day: 3),
                },
            },
        ]));

        Assert.Throws<LessonChangeTargetSlotCollisionException>(() => fixture.BuildTimeline(
        [
            new()
            {
                Kind = LessonChangeKind.Extra,
                Match = new()
                {
                    LessonType = LessonType.Lab,
                },
                To = new()
                {
                    Date = new DateOnly(
                        year: 2026,
                        month: 9,
                        day: 8),
                },
            },
        ]));
    }

    [Fact]
    public void ValidationRejectsOutOfSemesterAndHolidayTargets()
    {
        var fixture = TimelineFixture.Create();

        Assert.Throws<LessonChangeTargetOutOfSemesterException>(() => fixture.BuildTimeline(
        [
            new()
            {
                Kind = LessonChangeKind.Extra,
                Match = new()
                {
                    LessonType = LessonType.Lab,
                },
                To = new()
                {
                    Date = new DateOnly(
                        year: 2026,
                        month: 10,
                        day: 1),
                },
            },
        ]));

        Assert.Throws<LessonChangeTargetOnHolidayException>(() => fixture.BuildTimeline(
        [
            new()
            {
                Kind = LessonChangeKind.Extra,
                Match = new()
                {
                    LessonType = LessonType.Lab,
                },
                To = new()
                {
                    Date = new DateOnly(
                        year: 2026,
                        month: 9,
                        day: 18),
                },
            },
        ]));
    }

    [Fact]
    public void ValidationHandlesAssessmentDateConflictsAndAllowsEmptyAssessmentDates()
    {
        var fixture = TimelineFixture.Create();
        var occupiedDate = new DateOnly(
            year: 2026,
            month: 9,
            day: 1);
        var emptyDate = new DateOnly(
            year: 2026,
            month: 9,
            day: 3);

        var occupiedConfig = fixture.ConfigWithAssessment(occupiedDate);
        var extraConflict = Assert.Throws<LessonChangeAssessmentConflictException>(() => fixture.BuildTimeline(
        [
            new()
            {
                Id = "extra-dup-assessment",
                Kind = LessonChangeKind.Extra,
                Match = new()
                {
                    LessonType = LessonType.Lab,
                },
                To = new()
                {
                    Date = occupiedDate,
                    Time = new TimeOnly(
                        hour: 13,
                        minute: 15),
                },
            },
        ], occupiedConfig));
        Assert.Equal(
            expected: LessonChangeAssessmentConflictReason.DuplicateLessonOnAssessmentDate,
            actual: extraConflict.Reason);
        Assert.Equal(expected: "extra-dup-assessment", actual: extraConflict.RuleId);
        Assert.Contains(
            expectedSubstring: "extra-dup-assessment",
            actualString: extraConflict.Message,
            StringComparison.Ordinal);

        var skipConflict = Assert.Throws<LessonChangeAssessmentConflictException>(() => fixture.BuildTimeline(
        [
            new()
            {
                Id = "skip-assessment",
                Kind = LessonChangeKind.Skip,
                Match = new()
                {
                    LessonType = LessonType.Lab,
                    Date = occupiedDate,
                },
            },
        ], occupiedConfig));
        Assert.Equal(
            expected: LessonChangeAssessmentConflictReason.SkipAssessmentDate,
            actual: skipConflict.Reason);
        Assert.Equal(expected: "skip-assessment", actual: skipConflict.RuleId);

        var rescheduleAwayConflict = Assert.Throws<LessonChangeAssessmentConflictException>(() => fixture.BuildTimeline(
        [
            new()
            {
                Id = "move-away-assessment",
                Kind = LessonChangeKind.Reschedule,
                Match = new()
                {
                    LessonType = LessonType.Lab,
                    Date = occupiedDate,
                },
                To = new()
                {
                    Date = emptyDate,
                },
            },
        ], occupiedConfig));
        Assert.Equal(
            expected: LessonChangeAssessmentConflictReason.RescheduleAwayFromAssessmentDate,
            actual: rescheduleAwayConflict.Reason);
        Assert.Equal(expected: "move-away-assessment", actual: rescheduleAwayConflict.RuleId);

        // Both Extra and Reschedule onto an empty configured assessment date succeed.
        var emptyConfig = fixture.ConfigWithAssessment(emptyDate);
        var extraTimeline = fixture.BuildTimeline(
        [
            new()
            {
                Id = "extra-on-empty-assessment",
                Kind = LessonChangeKind.Extra,
                Match = new()
                {
                    LessonType = LessonType.Lab,
                },
                To = new()
                {
                    Date = emptyDate,
                    Time = new TimeOnly(
                        hour: 11,
                        minute: 30),
                },
            },
        ], emptyConfig);
        var extraLabDates = extraTimeline.GetSorted([fixture.Ia2403Lab]);
        Assert.Contains(
            extraLabDates,
            item => DateOnly.FromDateTime(item.DateTime) == emptyDate);

        var rescheduleTimeline = fixture.BuildTimeline(
        [
            new()
            {
                Id = "reschedule-onto-empty-assessment",
                Kind = LessonChangeKind.Reschedule,
                Match = new()
                {
                    LessonType = LessonType.Lab,
                    Date = occupiedDate,
                },
                To = new()
                {
                    Date = emptyDate,
                },
            },
        ], emptyConfig);
        var rescheduledLabDates = rescheduleTimeline.GetSorted([fixture.Ia2403Lab]);
        Assert.Contains(
            rescheduledLabDates,
            item => DateOnly.FromDateTime(item.DateTime) == emptyDate);
    }

    [Fact]
    public void ExtraDeduplicatesCrossPeriodTemplatesAcrossDifferentRoomsAndSelectsTargetPeriod()
    {
        var fixture = TimelineFixture.Create(multiPeriodLab: true, distinctRoomsPerPeriod: true);
        var period1Date = new DateOnly(
            year: 2026,
            month: 9,
            day: 3);
        var period2BoundaryDate = new DateOnly(
            year: 2026,
            month: 9,
            day: 8);
        var period2Date = new DateOnly(
            year: 2026,
            month: 9,
            day: 10);

        var timeline = fixture.BuildTimeline(
        [
            new()
            {
                Id = "extra-in-period-1",
                Kind = LessonChangeKind.Extra,
                Match = new()
                {
                    Course = "Synthetic course",
                    Group = "IA2403",
                    LessonType = LessonType.Lab,
                },
                To = new()
                {
                    Date = period1Date,
                    Time = new TimeOnly(
                        hour: 13,
                        minute: 15),
                },
            },
            new()
            {
                Id = "extra-on-period-2-start",
                Kind = LessonChangeKind.Extra,
                Match = new()
                {
                    Course = "Synthetic course",
                    Group = "IA2403",
                    LessonType = LessonType.Lab,
                },
                To = new()
                {
                    Date = period2BoundaryDate,
                    Time = new TimeOnly(
                        hour: 15,
                        minute: 0),
                },
            },
            new()
            {
                Id = "extra-in-period-2",
                Kind = LessonChangeKind.Extra,
                Match = new()
                {
                    Course = "Synthetic course",
                    Group = "IA2403",
                    LessonType = LessonType.Lab,
                },
                To = new()
                {
                    Date = period2Date,
                    Time = new TimeOnly(
                        hour: 13,
                        minute: 15),
                },
            },
        ]);

        var extraInP1 = Assert.Single(
            timeline.AllOccurrences,
            occ => occ.IsExtra && DateOnly.FromDateTime(occ.DateTime) == period1Date);
        var extraOnP2Start = Assert.Single(
            timeline.AllOccurrences,
            occ => occ.IsExtra && DateOnly.FromDateTime(occ.DateTime) == period2BoundaryDate);
        var extraInP2 = Assert.Single(
            timeline.AllOccurrences,
            occ => occ.IsExtra && DateOnly.FromDateTime(occ.DateTime) == period2Date);

        var roomInP1 = fixture.Schedule.Get(extraInP1.LessonId).Lesson.Room;
        var roomOnP2Start = fixture.Schedule.Get(extraOnP2Start.LessonId).Lesson.Room;
        var roomInP2 = fixture.Schedule.Get(extraInP2.LessonId).Lesson.Room;
        Assert.Equal(expected: new RoomId("101"), actual: roomInP1);
        Assert.Equal(expected: new RoomId("202"), actual: roomOnP2Start);
        Assert.Equal(expected: new RoomId("202"), actual: roomInP2);
    }

    [Fact]
    public void ExtraTemplateSelectionDoesNotDependOnCandidateOrder()
    {
        var fixture = TimelineFixture.Create(
            multiPeriodLab: true,
            distinctRoomsPerPeriod: true,
            duplicatePeriodTwoLabsFirst: true);
        var extraMatch = new LessonChangeSelector
        {
            Course = "Synthetic course",
            Group = "IA2403",
            LessonType = LessonType.Lab,
        };
        var period1Date = new DateOnly(
            year: 2026,
            month: 9,
            day: 3);
        var period2Date = new DateOnly(
            year: 2026,
            month: 9,
            day: 10);

        var period1Timeline = fixture.BuildTimeline(
        [
            new()
            {
                Kind = LessonChangeKind.Extra,
                Match = extraMatch,
                To = new()
                {
                    Date = period1Date,
                },
            },
        ]);
        var period1Extra = Assert.Single(period1Timeline.AllOccurrences, occ => occ.IsExtra);
        var period1Room = fixture.Schedule.Get(period1Extra.LessonId).Lesson.Room;
        Assert.Equal(expected: new RoomId("101"), actual: period1Room);

        // Both period-2 templates are distinct same-period lessons, so neither is collapsed
        // and a single-match rule targeting period 2 is ambiguous.
        LessonChangeRule[] period2Rules =
        [
            new()
            {
                Kind = LessonChangeKind.Extra,
                Match = extraMatch,
                To = new()
                {
                    Date = period2Date,
                },
            },
        ];
        Assert.Throws<LessonChangeSelectorAmbiguousException>(
            () => fixture.BuildTimeline(period2Rules));
    }

    [Fact]
    public void NoMatchOnFilteredOutLessonReportsExcludedByLessonFilterAndRuleId()
    {
        var fixture = TimelineFixture.Create();
        var error = Assert.Throws<LessonChangeSelectorNoMatchException>(() => fixture.BuildTimeline(
        [
            new()
            {
                Id = "skip-filtered-lab",
                Kind = LessonChangeKind.Skip,
                Match = new()
                {
                    Course = "Synthetic course",
                    Group = "IA2403",
                    LessonType = LessonType.Lab,
                },
            },
        ], skipAllLessonsFilter: true));

        Assert.True(error.ExcludedByLessonFilter);
        Assert.Equal(expected: "skip-filtered-lab", actual: error.RuleId);
        Assert.Contains(
            expectedSubstring: "skip-filtered-lab",
            actualString: error.Message,
            StringComparison.Ordinal);
        Assert.Contains(
            expectedSubstring: "lesson filter",
            actualString: error.Message,
            StringComparison.OrdinalIgnoreCase);
    }

    [Theory]
    [InlineData(1, true)]
    [InlineData(2, false)]
    public void NoMatchReportsFilterExclusionOnlyWhenExcludedOccurrenceMatchesDate(
        int septemberDay,
        bool expectedExcludedByFilter)
    {
        // The Lab meets on Tuesdays: September 1, 2026 is a Tuesday, September 2 a Wednesday.
        var fixture = TimelineFixture.Create();
        var error = Assert.Throws<LessonChangeSelectorNoMatchException>(() => fixture.BuildTimeline(
        [
            new()
            {
                Kind = LessonChangeKind.Skip,
                Match = new()
                {
                    Course = "Synthetic course",
                    Group = "IA2403",
                    LessonType = LessonType.Lab,
                    Date = new DateOnly(
                        year: 2026,
                        month: 9,
                        day: septemberDay),
                },
            },
        ], skipAllLessonsFilter: true));

        Assert.Equal(expected: expectedExcludedByFilter, actual: error.ExcludedByLessonFilter);
    }

    [Fact]
    public void ExtraDoesNotCollapseDistinctSamePeriodLessonsWithSameLogicalKey()
    {
        var fixture = TimelineFixture.Create(twoSamePeriodLabs: true);
        var singleRule = new LessonChangeRule
        {
            Kind = LessonChangeKind.Extra,
            Match = new()
            {
                Course = "Synthetic course",
                Group = "IA2403",
                LessonType = LessonType.Lab,
            },
            To = new()
            {
                Date = new DateOnly(
                    year: 2026,
                    month: 9,
                    day: 10),
            },
        };

        Assert.Throws<LessonChangeSelectorAmbiguousException>(() => fixture.BuildTimeline([singleRule]));

        var bulkRule = new LessonChangeRule
        {
            Kind = LessonChangeKind.Extra,
            MatchMultiple = true,
            Match = singleRule.Match,
            To = singleRule.To,
        };
        var timeline = fixture.BuildTimeline([bulkRule]);
        var allLabIds = fixture.Schedule.EnumerateAllLessons()
            .Where(item => item.Lesson.Type == LessonType.Lab)
            .Select(item => item.Id)
            .ToArray();
        var addedOnSept10 = timeline.GetSorted(allLabIds)
            .Where(item => DateOnly.FromDateTime(item.DateTime) == new DateOnly(
                year: 2026,
                month: 9,
                day: 10))
            .Select(item => TimeOnly.FromDateTime(item.DateTime))
            .ToArray();

        TimeOnly[] expectedTimes =
        [
            new(
                hour: 9,
                minute: 45),
            new(
                hour: 11,
                minute: 30),
        ];
        Assert.Equal(expected: expectedTimes, actual: addedOnSept10);
    }

    [Fact]
    public void SpecificThenBulkOverlappingRuleThrowsConflictingLessonChangeException()
    {
        var fixture = TimelineFixture.Create();
        var rules = new List<LessonChangeRule>
        {
            new()
            {
                Kind = LessonChangeKind.Skip,
                Match = new()
                {
                    LessonType = LessonType.Lab,
                    Date = new DateOnly(
                        year: 2026,
                        month: 9,
                        day: 1),
                },
            },
            new()
            {
                Kind = LessonChangeKind.Skip,
                MatchMultiple = true,
                Match = new()
                {
                    Date = new DateOnly(
                        year: 2026,
                        month: 9,
                        day: 1),
                },
            },
        };

        Assert.Throws<ConflictingLessonChangeException>(() => fixture.BuildTimeline(rules));
    }

    [Fact]
    public void ExtraOccurrenceModifiedTwiceThrowsConflictingLessonChangeException()
    {
        var fixture = TimelineFixture.Create();
        var rules = new List<LessonChangeRule>
        {
            new()
            {
                Kind = LessonChangeKind.Extra,
                Match = new()
                {
                    LessonType = LessonType.Lab,
                },
                To = new()
                {
                    Date = new DateOnly(
                        year: 2026,
                        month: 9,
                        day: 3),
                },
            },
            new()
            {
                Kind = LessonChangeKind.Reschedule,
                Match = new()
                {
                    LessonType = LessonType.Lab,
                    Date = new DateOnly(
                        year: 2026,
                        month: 9,
                        day: 3),
                },
                To = new()
                {
                    Date = new DateOnly(
                        year: 2026,
                        month: 9,
                        day: 4),
                },
            },
            new()
            {
                Kind = LessonChangeKind.Skip,
                Match = new()
                {
                    LessonType = LessonType.Lab,
                    Date = new DateOnly(
                        year: 2026,
                        month: 9,
                        day: 4),
                },
            },
        };

        var extraAndRescheduleOnly = rules.Take(2).ToList();
        var rescheduledTimeline = fixture.BuildTimeline(extraAndRescheduleOnly);
        var rescheduledExtra = Assert.Single(rescheduledTimeline.AllOccurrences, occ => occ.IsExtra);
        var rescheduledDate = new DateOnly(
            year: 2026,
            month: 9,
            day: 4);
        Assert.Equal(
            expected: rescheduledDate,
            actual: DateOnly.FromDateTime(rescheduledExtra.DateTime));

        var exception = Assert.Throws<ConflictingLessonChangeException>(
            () => fixture.BuildTimeline(rules));
        Assert.Equal(expected: 2, actual: exception.RuleIndex);
    }

    [Fact]
    public void UnsupportedLessonChangeKindThrowsTypedConfigurationException()
    {
        var fixture = TimelineFixture.Create();
        Assert.Throws<UnsupportedLessonChangeKindException>(() => fixture.BuildTimeline(
        [
            new()
            {
                Kind = (LessonChangeKind) 99,
                Match = new()
                {
                    LessonType = LessonType.Lab,
                },
            },
        ]));
    }

    private sealed class TimelineFixture
    {
        private readonly ScheduledDateTimeProvider _dateTimeProvider;
        private readonly TeacherId _teacher;
        private readonly GroupId _ia2403;

        private TimelineFixture(
            Schedule schedule,
            ScheduledDateTimeProvider dateTimeProvider,
            TeacherId teacher,
            GroupId ia2403,
            AnyLessonId sharedCurs,
            AnyLessonId ia2403Lab)
        {
            Schedule = schedule;
            _dateTimeProvider = dateTimeProvider;
            _teacher = teacher;
            _ia2403 = ia2403;
            SharedCurs = sharedCurs;
            Ia2403Lab = ia2403Lab;
        }

        public Schedule Schedule { get; }
        public AnyLessonId SharedCurs { get; }
        public AnyLessonId Ia2403Lab { get; }

        public static TimelineFixture Create(
            bool multiPeriodLab = false,
            bool splitSubGroupLab = false,
            bool twoSamePeriodLabs = false,
            bool distinctRoomsPerPeriod = false,
            bool duplicatePeriodTwoLabsFirst = false)
        {
            var builder = new ScheduleBuilder();
            builder.GroupParseContext = GroupParseContext.Create(new()
            {
                CurrentStudyYear = new(2026),
            });
            var course = builder.Course("Synthetic course");
            var ia2403 = builder.Group("IA2403");
            var ia2404 = builder.Group("IA2404");
            var teacher = builder.Teacher("Curmanschii Anton");

            var p1 = PeriodId.Unspecified;
            var p2 = PeriodId.Unspecified;
            if (multiPeriodLab)
            {
                var p1Builder = builder.Period(new DateOnly(
                    year: 2026,
                    month: 9,
                    day: 1));
                p1Builder.Model.EndExclusive = new DateOnly(
                    year: 2026,
                    month: 9,
                    day: 8);
                p1 = p1Builder.Id;

                var p2Builder = builder.Period(new DateOnly(
                    year: 2026,
                    month: 9,
                    day: 8));
                p2Builder.Model.EndExclusive = new DateOnly(
                    year: 2026,
                    month: 9,
                    day: 22);
                p2 = p2Builder.Id;
            }

            builder.RegularLesson(lesson =>
            {
                lesson.Course(course);
                lesson.Groups([ia2403, ia2404]);
                lesson.Type(LessonType.Curs);
                lesson.DayOfWeek(DayOfWeek.Tuesday);
                lesson.TimeSlot(TimeSlot.First);
                lesson.Teacher(teacher);
            });

            void AddPeriodTwoLab(RoomId? room)
            {
                builder.RegularLesson(lesson =>
                {
                    lesson.Course(course);
                    lesson.Group(ia2403);
                    lesson.Type(LessonType.Lab);
                    lesson.DayOfWeek(DayOfWeek.Tuesday);
                    lesson.TimeSlot(new TimeSlot(1));
                    lesson.Teacher(teacher);
                    lesson.Period(p2);
                    if (room is { } roomId)
                    {
                        lesson.Room(roomId);
                    }
                });
            }

            // Visiting both period-2 templates before the period-1 one
            // exercises order-independent Extra template selection.
            if (duplicatePeriodTwoLabsFirst)
            {
                AddPeriodTwoLab(new RoomId("202"));
                AddPeriodTwoLab(new RoomId("203"));
            }

            builder.RegularLesson(lesson =>
            {
                lesson.Course(course);
                lesson.Group(ia2403);
                lesson.Type(LessonType.Lab);
                lesson.DayOfWeek(DayOfWeek.Tuesday);
                lesson.TimeSlot(new TimeSlot(1));
                lesson.Teacher(teacher);
                if (splitSubGroupLab)
                {
                    lesson.SubGroup(new SubGroup("I"));
                }
                if (multiPeriodLab)
                {
                    lesson.Period(p1);
                    if (distinctRoomsPerPeriod)
                    {
                        lesson.Room(new RoomId("101"));
                    }
                }
            });

            if (splitSubGroupLab)
            {
                builder.RegularLesson(lesson =>
                {
                    lesson.Course(course);
                    lesson.Group(ia2403);
                    lesson.Type(LessonType.Lab);
                    lesson.DayOfWeek(DayOfWeek.Thursday);
                    lesson.TimeSlot(new TimeSlot(1));
                    lesson.Teacher(teacher);
                    lesson.SubGroup(new SubGroup("II"));
                });
            }

            if (multiPeriodLab && !duplicatePeriodTwoLabsFirst)
            {
                RoomId? periodTwoRoom = distinctRoomsPerPeriod ? new RoomId("202") : null;
                AddPeriodTwoLab(periodTwoRoom);
            }

            if (twoSamePeriodLabs)
            {
                builder.RegularLesson(lesson =>
                {
                    lesson.Course(course);
                    lesson.Group(ia2403);
                    lesson.Type(LessonType.Lab);
                    lesson.DayOfWeek(DayOfWeek.Tuesday);
                    lesson.TimeSlot(new TimeSlot(2));
                    lesson.Teacher(teacher);
                });
            }

            var schedule = builder.Build();
            var sharedCurs = schedule.EnumerateAllLessons()
                .First(item => item.Lesson.Type == LessonType.Curs)
                .Id;
            var ia2403Lab = schedule.EnumerateAllLessons()
                .First(item => item.Lesson.Type == LessonType.Lab)
                .Id;

            var week1Monday = new DateOnly(
                year: 2026,
                month: 8,
                day: 31);
            var holidayStart = new DateOnly(
                year: 2026,
                month: 9,
                day: 18);
            var holidayEndExclusive = new DateOnly(
                year: 2026,
                month: 9,
                day: 19);
            var weeklyProvider = new ManualWeeklyScheduledDateProvider(
                studyWeeks:
                [
                    new StudyWeek(week1Monday, isOddWeek: true),
                    new StudyWeek(week1Monday.AddDays(7), isOddWeek: false),
                    new StudyWeek(week1Monday.AddDays(14), isOddWeek: true),
                ],
                holidays:
                [
                    new HolidayPeriod(
                        start: holidayStart,
                        endExclusive: holidayEndExclusive),
                ]);

            var intervalBuilder = new CurrentYearSemesterIntervalBuilder();
            intervalBuilder.Range(range =>
            {
                range.Semester(Semester.Sem1);
                range.AttendanceMode(AttendanceMode.Zi);
                range.QualificationType(QualificationType.Licenta);
                range.Grade(new Grade(3));
                range.LessonsStart(new DateOnly(
                    year: 2026,
                    month: 9,
                    day: 1));
                range.LessonsEndInclusive(new DateOnly(
                    year: 2026,
                    month: 9,
                    day: 21));
            });

            var dateHelper = new ScheduleDateProviderHelper(
                schedule,
                LessonTimeConfig.CreateDefault().Base,
                intervalBuilder.Build());
            var dateTimeProvider = new ScheduledDateTimeProvider(weeklyProvider, dateHelper);

            return new TimelineFixture(
                schedule,
                dateTimeProvider,
                teacher,
                ia2403,
                sharedCurs: sharedCurs,
                ia2403Lab: ia2403Lab);
        }

        public BuiltRegistryConfig DefaultConfig()
        {
            return CreateBuiltConfig();
        }

        public BuiltRegistryConfig ConfigWithLabMerge()
        {
            return CreateBuiltConfig(
                labMerges:
                [
                    new RegistryLabMergeRule
                    {
                        Course = "Synthetic course",
                        Group = "IA2403",
                        SourceSubGroup = "I",
                    },
                ]);
        }

        public BuiltRegistryConfig ConfigWithAssessment(DateOnly date)
        {
            return CreateBuiltConfig(
                assessments:
                [
                    new RegistryAssessmentRule
                    {
                        Course = "Synthetic course",
                        Group = "IA2403",
                        LessonType = LessonType.Lab,
                        Dates = [date],
                    },
                ]);
        }

        private static BuiltRegistryConfig CreateBuiltConfig(
            IReadOnlyList<RegistryLabMergeRule>? labMerges = null,
            IReadOnlyList<RegistryAssessmentRule>? assessments = null)
        {
            return new BuiltRegistryConfig
            {
                Credentials = null!,
                ExtraLessonInstanceAction = ExtraLessonInstanceAction.LeaveAlone,
                EquationCommandsDerivation = null!,
                CommandProcessingConfig = default,
                LabMerges = labMerges ?? [],
                Assessments = assessments ?? [],
            };
        }

        public EffectiveLessonTimeline BuildTimeline(
            IReadOnlyList<LessonChangeRule> rules,
            BuiltRegistryConfig? config = null,
            bool skipAllLessonsFilter = false)
        {
            var effectiveConfig = config ?? DefaultConfig();
            ILessonFilter filter = skipAllLessonsFilter
                ? new SkipAllLessonsFilter()
                : new TeacherLessonFilter(_teacher);
            return EffectiveLessonTimeline.Build(
                Schedule,
                _dateTimeProvider,
                Semester.Sem1,
                filter,
                effectiveConfig,
                rules);
        }

        private sealed class SkipAllLessonsFilter : ILessonFilter
        {
            public LessonValidity Filter(LessonFilterContext context)
            {
                context.Lessons.Clear();
                return LessonValidity.Skip;
            }
        }

        private sealed class TeacherLessonFilter(TeacherId teacher) : ILessonFilter
        {
            public LessonValidity Filter(LessonFilterContext context)
            {
                var schedule = context.Schedule;
                context.Lessons.RemoveAll(id =>
                {
                    var lesson = schedule.Get(id).Lesson;
                    return !lesson.Teachers.Contains(teacher);
                });
                return LessonValidity.Process;
            }
        }
    }
}
