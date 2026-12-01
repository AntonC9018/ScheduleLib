using ClosedXML.Excel;
using OnlineRegistry.AttendanceExcel;
using ScheduleLib.Builders;
using ScheduleLib.Dates;
using ScheduleLib.Parsing;
using ScheduleLib.Parsing.GroupParser;
using ScheduleLib.Parsing.Lesson;
using Tests.ScheduleCommon;

namespace ScheduleLib.OnlineRegistry.Tests;

public sealed class AttendanceScheduleBinderTests
{
    [Fact]
    public void SameDayRepeatedLabsBindPositionallyAcrossUntimedColumns()
    {
        var fixture = BinderFixture.Create(twoLabsOnTuesday: true);
        var raw = fixture.BuildAttendance(builder =>
        {
            var sheet = builder.List(new StudentsLookupKey(
                new LessonGroups { fixture.Ia2403 },
                GroupPartitionKey.All,
                fixture.Course,
                LessonType.Lab));
            sheet.SetSheetName("IA2403 lab");
            sheet.AddAttendanceDates([
                new AttendanceDate
                {
                    Month = 9,
                    Day = 1,
                },
                new AttendanceDate
                {
                    Month = 9,
                    Day = 1,
                },
            ]);
            AddStudentDays(sheet, "Popescu Ion", [Attendance.NotPresent, Attendance.Present]);
        });

        var diagnostics = new RegistrySyncDiagnostics();
        var bound = fixture.Bind(raw, diagnostics: diagnostics);
        Assert.Empty(diagnostics.Items);

        var firstLab = fixture.Lookup(
            bound,
            [fixture.Ia2403],
            LessonType.Lab,
            new DateTime(
                year: 2026,
                month: 9,
                day: 1,
                hour: 9,
                minute: 45,
                second: 0));
        var secondLab = fixture.Lookup(
            bound,
            [fixture.Ia2403],
            LessonType.Lab,
            new DateTime(
                year: 2026,
                month: 9,
                day: 1,
                hour: 11,
                minute: 30,
                second: 0));

        Assert.Equal(expected: [Attendance.NotPresent], actual: firstLab);
        Assert.Equal(expected: [Attendance.Present], actual: secondLab);
    }

    [Fact]
    public void MixedSingleGroupSheetBindsBothSharedCursAndIndividualLabWithoutHeaders()
    {
        var fixture = BinderFixture.Create();
        using var workbook = new XLWorkbook();
        var sheet = workbook.AddWorksheet("IA2403");
        sheet.Cell(row: 1, column: 1).Value = "Student";
        sheet.Cell(row: 1, column: 2).Value = "01.09";
        sheet.Cell(row: 1, column: 3).Value = "01.09";
        sheet.Cell(row: 2, column: 1).Value = "Popescu Ion";
        sheet.Cell(row: 2, column: 2).Value = "a";
        sheet.Cell(row: 2, column: 3).Value = "";

        var raw = fixture.ReadWorkbook(workbook);
        var diagnostics = new RegistrySyncDiagnostics();
        var bound = fixture.Bind(raw, diagnostics: diagnostics);
        Assert.Empty(diagnostics.Items);

        var cursNames = bound.StudentNames(new StudentsLookupKey(
            new LessonGroups { fixture.Ia2403, fixture.Ia2404 },
            GroupPartitionKey.All,
            fixture.Course,
            LessonType.Curs));
        Assert.Equal(expected: 1, actual: cursNames.Count);

        var curs = fixture.Lookup(
            bound,
            [fixture.Ia2403, fixture.Ia2404],
            LessonType.Curs,
            new DateTime(
                year: 2026,
                month: 9,
                day: 1,
                hour: 8,
                minute: 0,
                second: 0),
            isWildcard: true);
        var lab = fixture.Lookup(
            bound,
            [fixture.Ia2403],
            LessonType.Lab,
            new DateTime(
                year: 2026,
                month: 9,
                day: 1,
                hour: 9,
                minute: 45,
                second: 0));

        Assert.Equal(expected: [Attendance.NotPresent], actual: curs);
        Assert.Equal(expected: [Attendance.Present], actual: lab);
    }

    [Fact]
    public void AnchorAndGapBindingRespectsExplicitTypeAndTimedAnchors()
    {
        var fixture = BinderFixture.Create(labBeforeCursOnTuesday: true);
        var raw = fixture.BuildAttendance(builder =>
        {
            var sheet = builder.List(new StudentsLookupKey(
                new LessonGroups { fixture.Ia2403 },
                GroupPartitionKey.All,
                fixture.Course,
                LessonType.None));
            sheet.SetSheetName("IA2403");
            sheet.AddAttendanceDates([
                new AttendanceDate
                {
                    Month = 9,
                    Day = 1,
                },
                new AttendanceDate
                {
                    Month = 9,
                    Day = 1,
                },
            ]);
            sheet.AddLessonTypes([LessonType.None, LessonType.Curs]);
            AddStudentDays(sheet, "Popescu Ion", [Attendance.NotPresent, Attendance.MotivatedAbsent]);
        });

        var diagnostics = new RegistrySyncDiagnostics();
        var bound = fixture.Bind(raw, diagnostics: diagnostics);
        Assert.Empty(diagnostics.Items);

        var lab = fixture.Lookup(
            bound,
            [fixture.Ia2403],
            LessonType.Lab,
            new DateTime(
                year: 2026,
                month: 9,
                day: 1,
                hour: 9,
                minute: 45,
                second: 0));
        var curs = fixture.Lookup(
            bound,
            [fixture.Ia2403],
            LessonType.Curs,
            new DateTime(
                year: 2026,
                month: 9,
                day: 1,
                hour: 11,
                minute: 30,
                second: 0));

        Assert.Equal(expected: [Attendance.NotPresent], actual: lab);
        Assert.Equal(expected: [Attendance.MotivatedAbsent], actual: curs);
    }

    [Fact]
    public void TimedAnchorPinsSecondOccurrenceAndUntimedBindsFirst()
    {
        var fixture = BinderFixture.Create(twoLabsOnTuesday: true);
        var raw = fixture.BuildAttendance(builder =>
        {
            var sheet = builder.List(new StudentsLookupKey(
                new LessonGroups { fixture.Ia2403 },
                GroupPartitionKey.All,
                fixture.Course,
                LessonType.Lab));
            sheet.SetSheetName("IA2403 lab");
            sheet.AddAttendanceDates([
                new AttendanceDate
                {
                    Month = 9,
                    Day = 1,
                },
                new AttendanceDate
                {
                    Month = 9,
                    Day = 1,
                    Time = new TimeOnly(
                        hour: 11,
                        minute: 30),
                },
            ]);
            AddStudentDays(sheet, "Popescu Ion", [Attendance.NotPresent, Attendance.MotivatedAbsent]);
        });

        var diagnostics = new RegistrySyncDiagnostics();
        var bound = fixture.Bind(raw, diagnostics: diagnostics);
        Assert.Empty(diagnostics.Items);

        var firstLab = fixture.Lookup(
            bound,
            [fixture.Ia2403],
            LessonType.Lab,
            new DateTime(
                year: 2026,
                month: 9,
                day: 1,
                hour: 9,
                minute: 45,
                second: 0));
        var secondLab = fixture.Lookup(
            bound,
            [fixture.Ia2403],
            LessonType.Lab,
            new DateTime(
                year: 2026,
                month: 9,
                day: 1,
                hour: 11,
                minute: 30,
                second: 0));

        Assert.Equal(expected: [Attendance.NotPresent], actual: firstLab);
        Assert.Equal(expected: [Attendance.MotivatedAbsent], actual: secondLab);
    }

    [Fact]
    public void SharedCursSheetTakesPrecedenceAndCoexistsWithIndividualGroupSheetsWithoutRepeatedCourseError()
    {
        var fixture = BinderFixture.Create();
        using var workbook = new XLWorkbook();

        var cursSheet = workbook.AddWorksheet("Synthetic course (curs)");
        cursSheet.Cell(row: 1, column: 1).Value = "Student";
        cursSheet.Cell(row: 1, column: 2).Value = "01.09";
        cursSheet.Cell(row: 2, column: 1).Value = "Popescu Ion";
        cursSheet.Cell(row: 2, column: 2).Value = "a";

        var ia2403Sheet = workbook.AddWorksheet("IA2403");
        ia2403Sheet.Cell(row: 1, column: 1).Value = "Student";
        ia2403Sheet.Cell(row: 1, column: 2).Value = "01.09";
        ia2403Sheet.Cell(row: 2, column: 1).Value = "Popescu Ion";
        ia2403Sheet.Cell(row: 2, column: 2).Value = "am";

        var raw = fixture.ReadWorkbook(workbook);
        var diagnostics = new RegistrySyncDiagnostics();
        var bound = fixture.Bind(raw, diagnostics: diagnostics);
        Assert.Empty(diagnostics.Items);

        var sharedCurs = fixture.Lookup(
            bound,
            [fixture.Ia2403, fixture.Ia2404],
            LessonType.Curs,
            new DateTime(
                year: 2026,
                month: 9,
                day: 1,
                hour: 8,
                minute: 0,
                second: 0),
            isWildcard: true);
        var individualLab = fixture.Lookup(
            bound,
            [fixture.Ia2403],
            LessonType.Lab,
            new DateTime(
                year: 2026,
                month: 9,
                day: 1,
                hour: 9,
                minute: 45,
                second: 0));

        Assert.Equal(expected: [Attendance.NotPresent], actual: sharedCurs);
        Assert.Equal(expected: [Attendance.MotivatedAbsent], actual: individualLab);
    }

    [Fact]
    public void ExcessUntimedColumnsLeaveAllUntimedOnDateUnboundUntilExtraRuleMatches()
    {
        var fixture = BinderFixture.Create();
        var raw = fixture.BuildAttendance(builder =>
        {
            var sheet = builder.List(new StudentsLookupKey(
                new LessonGroups { fixture.Ia2403 },
                GroupPartitionKey.All,
                fixture.Course,
                LessonType.Lab));
            sheet.SetSheetName("IA2403 lab");
            sheet.AddAttendanceDates([
                new AttendanceDate
                {
                    Month = 9,
                    Day = 1,
                },
                new AttendanceDate
                {
                    Month = 9,
                    Day = 1,
                },
            ]);
            AddStudentDays(sheet, "Popescu Ion", [Attendance.NotPresent, Attendance.MotivatedAbsent]);
        });

        var diagnosticsWithoutExtra = new RegistrySyncDiagnostics();
        var boundWithoutExtra = fixture.Bind(raw, diagnostics: diagnosticsWithoutExtra);

        Assert.Contains(
            diagnosticsWithoutExtra.Items,
            item => item.Kind == RegistrySyncDiagnosticKind.UnmatchedAttendanceDate);
        var unboundLab = fixture.Lookup(
            boundWithoutExtra,
            [fixture.Ia2403],
            LessonType.Lab,
            new DateTime(
                year: 2026,
                month: 9,
                day: 1,
                hour: 9,
                minute: 45,
                second: 0));
        Assert.Empty(unboundLab);

        var extraRule = new LessonChangeRule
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
                    day: 1),
                Time = new TimeOnly(
                    hour: 11,
                    minute: 30),
            },
        };

        var diagnosticsWithExtra = new RegistrySyncDiagnostics();
        var boundWithExtra = fixture.Bind(
            raw,
            changes: [extraRule],
            diagnostics: diagnosticsWithExtra);
        Assert.Empty(diagnosticsWithExtra.Items);

        var firstLab = fixture.Lookup(
            boundWithExtra,
            [fixture.Ia2403],
            LessonType.Lab,
            new DateTime(
                year: 2026,
                month: 9,
                day: 1,
                hour: 9,
                minute: 45,
                second: 0));
        var extraLab = fixture.Lookup(
            boundWithExtra,
            [fixture.Ia2403],
            LessonType.Lab,
            new DateTime(
                year: 2026,
                month: 9,
                day: 1,
                hour: 11,
                minute: 30,
                second: 0));

        Assert.Equal(expected: [Attendance.NotPresent], actual: firstLab);
        Assert.Equal(expected: [Attendance.MotivatedAbsent], actual: extraLab);
    }

    [Fact]
    public void UnmatchedDateReportsRankedUnboundSuggestionsAndKeepsValidDatesBound()
    {
        var fixture = BinderFixture.Create();
        var raw = fixture.BuildAttendance(builder =>
        {
            var sheet = builder.List(new StudentsLookupKey(
                new LessonGroups { fixture.Ia2403 },
                GroupPartitionKey.All,
                fixture.Course,
                LessonType.Lab));
            sheet.SetSheetName("IA2403 lab");
            sheet.AddAttendanceDates([
                new AttendanceDate
                {
                    Month = 9,
                    Day = 1,
                },
                new AttendanceDate
                {
                    Month = 9,
                    Day = 11,
                },
            ]);
            AddStudentDays(sheet, "Popescu Ion", [Attendance.NotPresent, Attendance.MotivatedAbsent]);
        });

        var diagnostics = new RegistrySyncDiagnostics();
        var bound = fixture.Bind(raw, diagnostics: diagnostics);

        var warning = Assert.Single(diagnostics.Items);
        Assert.Equal(expected: RegistrySyncDiagnosticKind.UnmatchedAttendanceDate, actual: warning.Kind);
        // 08.09 (3 days away) and 15.09 (4 days away) are unbound; 01.09 is already bound so excluded.
        Assert.Contains(expectedSubstring: "2026-09-08 09:45 (Lab)", actualString: warning.Detail);
        Assert.Contains(expectedSubstring: "2026-09-15 09:45 (Lab)", actualString: warning.Detail);
        Assert.DoesNotContain(expectedSubstring: "2026-09-01", actualString: warning.Detail);
        int idx08 = warning.Detail.IndexOf("2026-09-08", StringComparison.Ordinal);
        int idx15 = warning.Detail.IndexOf("2026-09-15", StringComparison.Ordinal);
        Assert.True(idx08 < idx15);

        var validBound = fixture.Lookup(
            bound,
            [fixture.Ia2403],
            LessonType.Lab,
            new DateTime(
                year: 2026,
                month: 9,
                day: 1,
                hour: 9,
                minute: 45,
                second: 0));
        Assert.Equal(expected: [Attendance.NotPresent], actual: validBound);
    }

    [Fact]
    public void BindBeforeLabMergeComposesCanonicalSubgroupSheetsIndependently()
    {
        var fixture = BinderFixture.Create(splitSubGroupLab: true, twoLabsOnTuesday: true);
        var labMerges = new List<RegistryLabMergeRule>
        {
            new()
            {
                Course = "Synthetic course",
                Group = "IA2403",
                SourceSubGroup = "I",
            },
        };

        var raw = fixture.BuildAttendance(builder =>
        {
            var sub1Partition = new GroupPartitionKey(new SubGroup("I"), Specialization.All);
            var sub1 = builder.List(new StudentsLookupKey(
                new LessonGroups { fixture.Ia2403 },
                sub1Partition,
                fixture.Course,
                LessonType.Lab));
            sub1.SetSheetName("IA2403 (I)");
            sub1.AddAttendanceDates([
                new AttendanceDate
                {
                    Month = 9,
                    Day = 1,
                },
                new AttendanceDate
                {
                    Month = 9,
                    Day = 1,
                    Time = new TimeOnly(
                        hour: 11,
                        minute: 30),
                },
            ]);
            AddStudentDays(sub1, "Popescu Ion", [Attendance.NotPresent, Attendance.Present]);

            var sub2Partition = new GroupPartitionKey(new SubGroup("II"), Specialization.All);
            var sub2 = builder.List(new StudentsLookupKey(
                new LessonGroups { fixture.Ia2403 },
                sub2Partition,
                fixture.Course,
                LessonType.Lab));
            sub2.SetSheetName("IA2403 (II)");
            sub2.AddAttendanceDates([
                new AttendanceDate
                {
                    Month = 9,
                    Day = 1,
                },
                new AttendanceDate
                {
                    Month = 9,
                    Day = 1,
                },
            ]);
            AddStudentDays(sub2, "Rusu Ana", [Attendance.Present, Attendance.MotivatedAbsent]);
        });

        var projectedRaw = AttendanceLabMerges.Project(
            raw,
            fixture.Schedule,
            labMerges);
        var diagnostics = new RegistrySyncDiagnostics();
        var bound = fixture.Bind(
            projectedRaw,
            labMerges: labMerges,
            diagnostics: diagnostics);
        Assert.Empty(diagnostics.Items);

        var firstLab = fixture.Lookup(
            bound,
            [fixture.Ia2403],
            LessonType.Lab,
            new DateTime(
                year: 2026,
                month: 9,
                day: 1,
                hour: 9,
                minute: 45,
                second: 0));
        var secondLab = fixture.Lookup(
            bound,
            [fixture.Ia2403],
            LessonType.Lab,
            new DateTime(
                year: 2026,
                month: 9,
                day: 1,
                hour: 11,
                minute: 30,
                second: 0));

        Assert.Equal(expected: [Attendance.NotPresent, Attendance.Present], actual: firstLab);
        Assert.Equal(expected: [Attendance.Present, Attendance.MotivatedAbsent], actual: secondLab);
    }

    [Fact]
    public void MergedSubgroupSheetBindsPreMergeLabDatesToClosestMergedLabs()
    {
        var fixture = BinderFixture.Create(splitSubGroupLab: true);
        var labMerges = SubgroupOneLabMerge();
        var diagnostics = new RegistrySyncDiagnostics();
        var bound = BindMergedSubgroupSheets(
            fixture,
            labMerges,
            subgroupTwoDays: [3, 10, 15],
            diagnostics);

        var shifted = diagnostics.Items
            .Where(item => item.Kind == RegistrySyncDiagnosticKind.ShiftedMergedLabAttendanceDate)
            .ToArray();
        Assert.Equal(expected: 2, actual: shifted.Length);
        Assert.DoesNotContain(
            diagnostics.Items,
            item => item.Kind == RegistrySyncDiagnosticKind.UnmatchedAttendanceDate);

        Attendance[] LabOn(int day)
        {
            var lessonDateTime = new DateTime(
                year: 2026,
                month: 9,
                day: day,
                hour: 9,
                minute: 45,
                second: 0);
            return fixture.Lookup(
                bound,
                [fixture.Ia2403],
                LessonType.Lab,
                lessonDateTime);
        }

        Assert.Equal(expected: [Attendance.Present, Attendance.NotPresent], actual: LabOn(1));
        Assert.Equal(expected: [Attendance.Present, Attendance.MotivatedAbsent], actual: LabOn(8));
        Assert.Equal(expected: [Attendance.Present, Attendance.Present], actual: LabOn(15));
    }

    [Fact]
    public void MergedSubgroupSheetLeavesPreMergeDatesUnboundWhenTooFewMergedLabsPrecedeTheNextBoundColumn()
    {
        var fixture = BinderFixture.Create(splitSubGroupLab: true);
        var labMerges = SubgroupOneLabMerge();
        var diagnostics = new RegistrySyncDiagnostics();
        _ = BindMergedSubgroupSheets(
            fixture,
            labMerges,
            subgroupTwoDays: [3, 4, 8],
            diagnostics);

        var unmatched = diagnostics.Items
            .Where(item => item.Kind == RegistrySyncDiagnosticKind.UnmatchedAttendanceDate)
            .ToArray();
        Assert.Equal(expected: 2, actual: unmatched.Length);
        Assert.DoesNotContain(
            diagnostics.Items,
            item => item.Kind == RegistrySyncDiagnosticKind.ShiftedMergedLabAttendanceDate);
    }

    private static List<RegistryLabMergeRule> SubgroupOneLabMerge()
    {
        return
        [
            new()
            {
                Course = "Synthetic course",
                Group = "IA2403",
                SourceSubGroup = "I",
            },
        ];
    }

    /// <summary>
    /// Subgroup I attends the merged Tuesday labs; subgroup II's sheet starts with the dates of its own
    /// pre-merge labs. Subgroup II's student is NotPresent, MotivatedAbsent, then Present.
    /// </summary>
    private static StudentAttendanceList BindMergedSubgroupSheets(
        BinderFixture fixture,
        List<RegistryLabMergeRule> labMerges,
        int[] subgroupTwoDays,
        RegistrySyncDiagnostics diagnostics)
    {
        var raw = fixture.BuildAttendance(builder =>
        {
            AddSubgroupSheet(
                builder,
                subGroup: "I",
                student: "Popescu Ion",
                days: [1, 8, 15],
                marks: [Attendance.Present, Attendance.Present, Attendance.Present]);
            AddSubgroupSheet(
                builder,
                subGroup: "II",
                student: "Rusu Ana",
                days: subgroupTwoDays,
                marks: [Attendance.NotPresent, Attendance.MotivatedAbsent, Attendance.Present]);
        });
        var projectedRaw = AttendanceLabMerges.Project(
            raw,
            fixture.Schedule,
            labMerges);
        return fixture.Bind(
            projectedRaw,
            labMerges: labMerges,
            diagnostics: diagnostics);

        void AddSubgroupSheet(
            AllStudentAttendanceListBuilder builder,
            string subGroup,
            string student,
            int[] days,
            Attendance[] marks)
        {
            var partition = new GroupPartitionKey(new SubGroup(subGroup), Specialization.All);
            var key = new StudentsLookupKey(
                new LessonGroups { fixture.Ia2403 },
                partition,
                fixture.Course,
                LessonType.Lab);
            var list = builder.List(key);
            list.SetSheetName($"IA2403 ({subGroup})");
            list.AddAttendanceDates([.. days.Select(day => new AttendanceDate
            {
                Month = 9,
                Day = day,
            })]);
            AddStudentDays(list, student, marks);
        }
    }

    [Fact]
    public void HeaderlessSheetRemainsOrdinalOverEffectiveLessonsAfterSkipAndExtra()
    {
        var fixture = BinderFixture.Create();
        var raw = fixture.BuildAttendance(builder =>
        {
            var sheet = builder.List(new StudentsLookupKey(
                new LessonGroups { fixture.Ia2403 },
                GroupPartitionKey.All,
                fixture.Course,
                LessonType.Lab));
            AddStudentDays(
                sheet,
                "Popescu Ion",
                [Attendance.NotPresent, Attendance.MotivatedAbsent, Attendance.Present]);
        });

        var bound = fixture.Bind(
            raw,
            changes:
            [
                new LessonChangeRule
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
                new LessonChangeRule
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
                            day: 10),
                    },
                },
            ]);

        var groups = new FoundGroups
        {
            Value = [fixture.Ia2403],
            IsWildcard = false,
        };
        var firstDate = new DateTime(
            year: 2026,
            month: 9,
            day: 8,
            hour: 9,
            minute: 45,
            second: 0);
        var firstKey = new AttendanceLookupKey(
            groups,
            GroupPartitionKey.All,
            fixture.Course,
            LessonType.Lab,
            0,
            firstDate);
        var firstEffective = bound.Get(firstKey)
            .AsArray()
            .ToArray();

        var secondDate = new DateTime(
            year: 2026,
            month: 9,
            day: 10,
            hour: 9,
            minute: 45,
            second: 0);
        var secondKey = new AttendanceLookupKey(
            groups,
            GroupPartitionKey.All,
            fixture.Course,
            LessonType.Lab,
            1,
            secondDate);
        var secondEffective = bound.Get(secondKey)
            .AsArray()
            .ToArray();

        Assert.Equal(expected: [Attendance.NotPresent], actual: firstEffective);
        Assert.Equal(expected: [Attendance.MotivatedAbsent], actual: secondEffective);
    }

    [Fact]
    public void FullyTypedMixedSheetCoexistsWithDedicatedLabSheetWithoutDuplicateKeyError()
    {
        var fixture = BinderFixture.Create();
        using var workbook = new XLWorkbook();

        var mixedSheet = workbook.AddWorksheet("IA2403");
        mixedSheet.Cell(row: 1, column: 1).Value = "Student";
        mixedSheet.Cell(row: 1, column: 2).Value = "01.09 curs";
        mixedSheet.Cell(row: 1, column: 3).Value = "01.09 lab";
        mixedSheet.Cell(row: 2, column: 1).Value = "Popescu Ion";
        mixedSheet.Cell(row: 2, column: 2).Value = "a";
        mixedSheet.Cell(row: 2, column: 3).Value = "am";

        var dedicatedLabSheet = workbook.AddWorksheet("IA2403 (lab)");
        dedicatedLabSheet.Cell(row: 1, column: 1).Value = "Student";
        dedicatedLabSheet.Cell(row: 1, column: 2).Value = "01.09";
        dedicatedLabSheet.Cell(row: 2, column: 1).Value = "Popescu Ion";
        dedicatedLabSheet.Cell(row: 2, column: 2).Value = "";

        var raw = fixture.ReadWorkbook(workbook);
        var diagnostics = new RegistrySyncDiagnostics();
        var bound = fixture.Bind(raw, diagnostics: diagnostics);
        Assert.Empty(diagnostics.Items);

        var curs = fixture.Lookup(
            bound,
            [fixture.Ia2403, fixture.Ia2404],
            LessonType.Curs,
            new DateTime(
                year: 2026,
                month: 9,
                day: 1,
                hour: 8,
                minute: 0,
                second: 0),
            isWildcard: true);
        var lab = fixture.Lookup(
            bound,
            [fixture.Ia2403],
            LessonType.Lab,
            new DateTime(
                year: 2026,
                month: 9,
                day: 1,
                hour: 9,
                minute: 45,
                second: 0));

        // Mixed sheet supplies Curs while dedicated Lab sheet takes precedence for Lab.
        Assert.Equal(expected: [Attendance.NotPresent], actual: curs);
        Assert.Equal(expected: [Attendance.Present], actual: lab);
    }

    [Fact]
    public void OverfilledDateOnFullyTypedMixedSheetLeavesAllUntimedUnboundWhileControlBindsBoth()
    {
        var fixture = BinderFixture.Create();

        using var overfilledWorkbook = new XLWorkbook();
        var overfilledSheet = overfilledWorkbook.AddWorksheet("IA2403");
        overfilledSheet.Cell(row: 1, column: 1).Value = "Student";
        overfilledSheet.Cell(row: 1, column: 2).Value = "01.09 curs";
        overfilledSheet.Cell(row: 1, column: 3).Value = "01.09 lab";
        overfilledSheet.Cell(row: 1, column: 4).Value = "01.09 lab";
        overfilledSheet.Cell(row: 2, column: 1).Value = "Popescu Ion";
        overfilledSheet.Cell(row: 2, column: 2).Value = "a";
        overfilledSheet.Cell(row: 2, column: 3).Value = "am";
        overfilledSheet.Cell(row: 2, column: 4).Value = "";

        var overfilledDiagnostics = new RegistrySyncDiagnostics();
        var overfilledBound = fixture.Bind(
            fixture.ReadWorkbook(overfilledWorkbook),
            diagnostics: overfilledDiagnostics);

        var cursDate = new DateTime(
            year: 2026,
            month: 9,
            day: 1,
            hour: 8,
            minute: 0,
            second: 0);
        var labDate = new DateTime(
            year: 2026,
            month: 9,
            day: 1,
            hour: 9,
            minute: 45,
            second: 0);

        Assert.Equal(
            expected: [Attendance.None],
            actual: fixture.Lookup(
                overfilledBound,
                [fixture.Ia2403, fixture.Ia2404],
                LessonType.Curs,
                cursDate,
                isWildcard: true));
        Assert.Empty(fixture.Lookup(
            overfilledBound,
            [fixture.Ia2403],
            LessonType.Curs,
            cursDate));
        Assert.Empty(fixture.Lookup(
            overfilledBound,
            [fixture.Ia2403],
            LessonType.Lab,
            labDate));
        Assert.NotEmpty(overfilledDiagnostics.Items);
        Assert.All(
            overfilledDiagnostics.Items,
            item => Assert.Equal(expected: RegistrySyncDiagnosticKind.UnmatchedAttendanceDate, actual: item.Kind));

        using var controlWorkbook = new XLWorkbook();
        var controlSheet = controlWorkbook.AddWorksheet("IA2403");
        controlSheet.Cell(row: 1, column: 1).Value = "Student";
        controlSheet.Cell(row: 1, column: 2).Value = "01.09 curs";
        controlSheet.Cell(row: 1, column: 3).Value = "01.09 lab";
        controlSheet.Cell(row: 2, column: 1).Value = "Popescu Ion";
        controlSheet.Cell(row: 2, column: 2).Value = "a";
        controlSheet.Cell(row: 2, column: 3).Value = "am";

        var controlDiagnostics = new RegistrySyncDiagnostics();
        var controlBound = fixture.Bind(
            fixture.ReadWorkbook(controlWorkbook),
            diagnostics: controlDiagnostics);
        Assert.Empty(controlDiagnostics.Items);
        Assert.Equal(
            expected: [Attendance.NotPresent],
            actual: fixture.Lookup(
                controlBound,
                [fixture.Ia2403, fixture.Ia2404],
                LessonType.Curs,
                cursDate,
                isWildcard: true));
        Assert.Equal(
            expected: [Attendance.MotivatedAbsent],
            actual: fixture.Lookup(
                controlBound,
                [fixture.Ia2403],
                LessonType.Lab,
                labDate));
    }

    [Fact]
    public void DedicatedSharedCursSheetStaysAheadOfMixedSheetExplicitCursColumn()
    {
        var fixture = BinderFixture.Create();
        using var workbook = new XLWorkbook();

        var sharedCursSheet = workbook.AddWorksheet("Synthetic course (curs)");
        sharedCursSheet.Cell(row: 1, column: 1).Value = "Student";
        sharedCursSheet.Cell(row: 1, column: 2).Value = "01.09";
        sharedCursSheet.Cell(row: 2, column: 1).Value = "Popescu Ion";
        sharedCursSheet.Cell(row: 2, column: 2).Value = "a";

        var mixedSheet = workbook.AddWorksheet("IA2403");
        mixedSheet.Cell(row: 1, column: 1).Value = "Student";
        mixedSheet.Cell(row: 1, column: 2).Value = "01.09 curs";
        mixedSheet.Cell(row: 1, column: 3).Value = "01.09";
        mixedSheet.Cell(row: 2, column: 1).Value = "Popescu Ion";
        mixedSheet.Cell(row: 2, column: 2).Value = "am";
        mixedSheet.Cell(row: 2, column: 3).Value = "na";

        var raw = fixture.ReadWorkbook(workbook);
        var diagnostics = new RegistrySyncDiagnostics();
        var bound = fixture.Bind(raw, diagnostics: diagnostics);
        Assert.Empty(diagnostics.Items);

        var cursDate = new DateTime(
            year: 2026,
            month: 9,
            day: 1,
            hour: 8,
            minute: 0,
            second: 0);
        var labDate = new DateTime(
            year: 2026,
            month: 9,
            day: 1,
            hour: 9,
            minute: 45,
            second: 0);

        // Single-group lookup for IA2403 Curs must still hit the dedicated shared sheet, not the mixed sheet.
        var singleGroupCurs = fixture.Lookup(bound, [fixture.Ia2403], LessonType.Curs, cursDate);
        var sharedCurs = fixture.Lookup(
            bound,
            [fixture.Ia2403, fixture.Ia2404],
            LessonType.Curs,
            cursDate,
            isWildcard: true);
        var lab = fixture.Lookup(bound, [fixture.Ia2403], LessonType.Lab, labDate);

        Assert.Equal(expected: [Attendance.NotPresent], actual: singleGroupCurs);
        Assert.Equal(expected: [Attendance.NotPresent], actual: sharedCurs);
        Assert.Equal(expected: [Attendance.NotApplicable], actual: lab);
    }

    [Fact]
    public void MixedSubgroupSheetWithLabColumnBindsMergedLabAndComposesIntoWholeGroupLookup()
    {
        var fixture = BinderFixture.Create(splitSubGroupLab: true, splitSubGroupSeminar: true);
        var labMerges = new List<RegistryLabMergeRule>
        {
            new()
            {
                Course = "Synthetic course",
                Group = "IA2403",
                SourceSubGroup = "I",
            },
        };

        var raw = fixture.BuildAttendance(builder =>
        {
            var sub1Partition = new GroupPartitionKey(new SubGroup("I"), Specialization.All);
            var sub1 = builder.List(new StudentsLookupKey(
                new LessonGroups { fixture.Ia2403 },
                sub1Partition,
                fixture.Course,
                LessonType.None));
            sub1.SetSheetName("IA2403 (I)");
            sub1.AddAttendanceDates([
                new AttendanceDate
                {
                    Month = 9,
                    Day = 1,
                },
                new AttendanceDate
                {
                    Month = 9,
                    Day = 1,
                },
            ]);
            sub1.AddLessonTypes([LessonType.Lab, LessonType.None]);
            AddStudentDays(sub1, "Popescu Ion", [Attendance.NotPresent, Attendance.MotivatedAbsent]);

            var sub2Partition = new GroupPartitionKey(new SubGroup("II"), Specialization.All);
            var sub2 = builder.List(new StudentsLookupKey(
                new LessonGroups { fixture.Ia2403 },
                sub2Partition,
                fixture.Course,
                LessonType.Lab));
            sub2.SetSheetName("IA2403 (II)");
            sub2.AddAttendanceDates([
                new AttendanceDate
                {
                    Month = 9,
                    Day = 1,
                },
            ]);
            AddStudentDays(sub2, "Rusu Ana", [Attendance.Present]);
        });

        var diagnostics = new RegistrySyncDiagnostics();
        var bound = fixture.Bind(
            raw,
            labMerges: labMerges,
            diagnostics: diagnostics);
        Assert.Empty(diagnostics.Items);

        var mergedLab = fixture.Lookup(
            bound,
            [fixture.Ia2403],
            LessonType.Lab,
            new DateTime(
                year: 2026,
                month: 9,
                day: 1,
                hour: 9,
                minute: 45,
                second: 0));
        var sub1Key = new AttendanceLookupKey(
            new FoundGroups
            {
                Value = [fixture.Ia2403],
                IsWildcard = false,
            },
            new GroupPartitionKey(new SubGroup("I"), Specialization.All),
            fixture.Course,
            LessonType.Seminar,
            0,
            new DateTime(
                year: 2026,
                month: 9,
                day: 1,
                hour: 13,
                minute: 15,
                second: 0));
        var sub1Seminar = bound.Get(sub1Key)
            .AsArray()
            .ToArray();

        Assert.Equal(expected: [Attendance.NotPresent, Attendance.Present], actual: mergedLab);
        Assert.Equal(expected: [Attendance.MotivatedAbsent], actual: sub1Seminar);
    }

    [Fact]
    public void SplitTypedSheetBindsUntimedColumnsInWorksheetOrderAroundTimedAnchor()
    {
        // Tuesday, September 1: Labs 08:00 and 09:45, solo Curs 11:30, Lab 13:15.
        // The sheet records one Lab before the timed Curs anchor and one after it.
        var fixture = BinderFixture.Create(
            labBeforeCursOnTuesday: true,
            extraTuesdayLabSlots: [TimeSlot.First, new TimeSlot(3)]);
        var raw = fixture.BuildAttendance(builder =>
        {
            var sheet = builder.List(new StudentsLookupKey(
                new LessonGroups { fixture.Ia2403 },
                GroupPartitionKey.All,
                fixture.Course,
                LessonType.None));
            sheet.SetSheetName("IA2403");
            sheet.EnableTypedDatedColumnSplit();
            sheet.AddAttendanceDates([
                new AttendanceDate
                {
                    Month = 9,
                    Day = 1,
                },
                new AttendanceDate
                {
                    Month = 9,
                    Day = 1,
                    Time = new TimeOnly(
                        hour: 11,
                        minute: 30),
                },
                new AttendanceDate
                {
                    Month = 9,
                    Day = 1,
                },
            ]);
            sheet.AddLessonTypes([LessonType.Lab, LessonType.Curs, LessonType.Lab]);
            AddStudentDays(
                sheet,
                "Popescu Ion",
                [Attendance.NotPresent, Attendance.Present, Attendance.MotivatedAbsent]);
        });

        var diagnostics = new RegistrySyncDiagnostics();
        var bound = fixture.Bind(raw, diagnostics: diagnostics);
        Assert.Empty(diagnostics.Items);

        DateTime TuesdayAt(int hour, int minute)
        {
            return new DateTime(
                year: 2026,
                month: 9,
                day: 1,
                hour: hour,
                minute: minute,
                second: 0);
        }

        var firstLabTime = TuesdayAt(hour: 8, minute: 0);
        var cursTime = TuesdayAt(hour: 11, minute: 30);
        var secondLabTime = TuesdayAt(hour: 13, minute: 15);
        var firstLab = fixture.Lookup(bound, [fixture.Ia2403], LessonType.Lab, firstLabTime);
        var curs = fixture.Lookup(bound, [fixture.Ia2403], LessonType.Curs, cursTime);
        var secondLab = fixture.Lookup(bound, [fixture.Ia2403], LessonType.Lab, secondLabTime);
        Assert.Equal(expected: [Attendance.NotPresent], actual: firstLab);
        Assert.Equal(expected: [Attendance.Present], actual: curs);
        Assert.Equal(expected: [Attendance.MotivatedAbsent], actual: secondLab);
    }

    [Fact]
    public void MixedSheetKeepsDedicatedTypeSlotsWhenTimedColumnLeavesTooFewForUntimedColumns()
    {
        // Tuesday, September 1: shared Curs 08:00, Lab 09:45, solo Curs 13:15.
        // The mixed sheet pins 08:00 and has two untimed columns. Without the Lab slot
        // only 13:15 remains for them, so excluding Lab would drop the 13:15 Curs mark.
        var fixture = BinderFixture.Create(extraTuesdaySoloCursSlots: [new TimeSlot(3)]);
        var raw = fixture.BuildAttendance(builder =>
        {
            var mixedSheet = builder.List(new StudentsLookupKey(
                new LessonGroups { fixture.Ia2403 },
                GroupPartitionKey.All,
                fixture.Course,
                LessonType.None));
            mixedSheet.SetSheetName("IA2403");
            mixedSheet.AddAttendanceDates([
                new AttendanceDate
                {
                    Month = 9,
                    Day = 1,
                    Time = new TimeOnly(
                        hour: 8,
                        minute: 0),
                },
                new AttendanceDate
                {
                    Month = 9,
                    Day = 1,
                },
                new AttendanceDate
                {
                    Month = 9,
                    Day = 1,
                },
            ]);
            AddStudentDays(
                mixedSheet,
                "Popescu Ion",
                [Attendance.NotPresent, Attendance.Present, Attendance.MotivatedAbsent]);

            var labSheet = builder.List(new StudentsLookupKey(
                new LessonGroups { fixture.Ia2403 },
                GroupPartitionKey.All,
                fixture.Course,
                LessonType.Lab));
            labSheet.SetSheetName("IA2403 (lab)");
            labSheet.AddAttendanceDates([
                new AttendanceDate
                {
                    Month = 9,
                    Day = 1,
                },
            ]);
            AddStudentDays(labSheet, "Popescu Ion", [Attendance.NotApplicable]);
        });

        var bound = fixture.Bind(raw, diagnostics: new RegistrySyncDiagnostics());

        DateTime TuesdayAt(int hour, int minute)
        {
            return new DateTime(
                year: 2026,
                month: 9,
                day: 1,
                hour: hour,
                minute: minute,
                second: 0);
        }

        var soloCursTime = TuesdayAt(hour: 13, minute: 15);
        var labTime = TuesdayAt(hour: 9, minute: 45);
        var soloCurs = fixture.Lookup(bound, [fixture.Ia2403], LessonType.Curs, soloCursTime);
        var lab = fixture.Lookup(bound, [fixture.Ia2403], LessonType.Lab, labTime);
        Assert.Equal(expected: [Attendance.MotivatedAbsent], actual: soloCurs);
        Assert.Equal(expected: [Attendance.NotApplicable], actual: lab);
    }

    [Fact]
    public void SameDateTimeCursAndLabBindIndependentlyWithoutOverwriting()
    {
        var fixture = BinderFixture.Create();
        var raw = fixture.BuildAttendance(builder =>
        {
            var sheet = builder.List(new StudentsLookupKey(
                new LessonGroups { fixture.Ia2403 },
                GroupPartitionKey.All,
                fixture.Course,
                LessonType.None));
            sheet.SetSheetName("IA2403");
            sheet.AddAttendanceDates([
                new AttendanceDate
                {
                    Month = 9,
                    Day = 1,
                    Time = new TimeOnly(
                        hour: 8,
                        minute: 0),
                },
                new AttendanceDate
                {
                    Month = 9,
                    Day = 1,
                    Time = new TimeOnly(
                        hour: 8,
                        minute: 0),
                },
            ]);
            sheet.AddLessonTypes([LessonType.Curs, LessonType.Lab]);
            AddStudentDays(sheet, "Popescu Ion", [Attendance.NotPresent, Attendance.MotivatedAbsent]);
        });

        // Move IA2403's 01.09 Lab onto 08:00 so Curs and Lab share the exact same DateTime.
        var moveLabRule = new LessonChangeRule
        {
            Kind = LessonChangeKind.Reschedule,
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
            To = new()
            {
                Date = new DateOnly(
                    year: 2026,
                    month: 9,
                    day: 1),
                Time = new TimeOnly(
                    hour: 8,
                    minute: 0),
            },
        };

        var diagnostics = new RegistrySyncDiagnostics();
        var bound = fixture.Bind(raw, changes: [moveLabRule], diagnostics: diagnostics);
        Assert.Empty(diagnostics.Items);

        var sharedTime = new DateTime(
            year: 2026,
            month: 9,
            day: 1,
            hour: 8,
            minute: 0,
            second: 0);
        var curs = fixture.Lookup(bound, [fixture.Ia2403], LessonType.Curs, sharedTime);
        var lab = fixture.Lookup(bound, [fixture.Ia2403], LessonType.Lab, sharedTime);
        Assert.Equal(expected: [Attendance.NotPresent], actual: curs);
        Assert.Equal(expected: [Attendance.MotivatedAbsent], actual: lab);
    }

    [Fact]
    public void DuplicateTimedColumnsReserveDisputedSlotAgainstUntimedSteal()
    {
        var fixture = BinderFixture.Create();
        var raw = fixture.BuildAttendance(builder =>
        {
            var sheet = builder.List(new StudentsLookupKey(
                new LessonGroups { fixture.Ia2403 },
                GroupPartitionKey.All,
                fixture.Course,
                LessonType.None));
            sheet.SetSheetName("IA2403");
            sheet.AddAttendanceDates([
                new AttendanceDate
                {
                    Month = 9,
                    Day = 1,
                    Time = new TimeOnly(
                        hour: 8,
                        minute: 0),
                },
                new AttendanceDate
                {
                    Month = 9,
                    Day = 1,
                    Time = new TimeOnly(
                        hour: 8,
                        minute: 0),
                },
                new AttendanceDate
                {
                    Month = 9,
                    Day = 1,
                },
            ]);
            AddStudentDays(
                sheet,
                "Popescu Ion",
                [Attendance.NotPresent, Attendance.NotApplicable, Attendance.MotivatedAbsent]);
        });

        var diagnostics = new RegistrySyncDiagnostics();
        var bound = fixture.Bind(raw, diagnostics: diagnostics);
        Assert.Contains(
            diagnostics.Items,
            item => item.Kind == RegistrySyncDiagnosticKind.UnmatchedAttendanceDate);

        var cursDate = new DateTime(
            year: 2026,
            month: 9,
            day: 1,
            hour: 8,
            minute: 0,
            second: 0);
        var labDate = new DateTime(
            year: 2026,
            month: 9,
            day: 1,
            hour: 9,
            minute: 45,
            second: 0);

        // Disputed 08:00 slot must remain unbound; the untimed column binds to 09:45 Lab, not 08:00 Curs.
        var cursMarks = fixture.Lookup(bound, [fixture.Ia2403], LessonType.Curs, cursDate);
        var labMarks = fixture.Lookup(bound, [fixture.Ia2403], LessonType.Lab, labDate);
        Assert.Empty(cursMarks);
        Assert.Equal(expected: [Attendance.MotivatedAbsent], actual: labMarks);
    }

    [Fact]
    public void MixedDatedSheetWithManualLabMergeRetainsBothCursAndLab()
    {
        var fixture = BinderFixture.Create(splitSubGroupLab: true);
        var labMerges = new List<RegistryLabMergeRule>
        {
            new()
            {
                Course = "Synthetic course",
                Group = "IA2403",
                SourceSubGroup = "I",
            },
        };

        using var workbook = new XLWorkbook();
        var sheet = workbook.AddWorksheet("IA2403");
        sheet.Cell(row: 1, column: 1).Value = "Student";
        sheet.Cell(row: 1, column: 2).Value = "01.09";
        sheet.Cell(row: 1, column: 3).Value = "01.09";
        sheet.Cell(row: 2, column: 1).Value = "Popescu Ion";
        sheet.Cell(row: 2, column: 2).Value = "a";
        sheet.Cell(row: 2, column: 3).Value = "am";

        var raw = fixture.ReadWorkbook(workbook, labMerges);
        var diagnostics = new RegistrySyncDiagnostics();
        var bound = fixture.Bind(raw, labMerges: labMerges, diagnostics: diagnostics);
        Assert.Empty(diagnostics.Items);

        var curs = fixture.Lookup(
            bound,
            [fixture.Ia2403],
            LessonType.Curs,
            new DateTime(
                year: 2026,
                month: 9,
                day: 1,
                hour: 8,
                minute: 0,
                second: 0));
        var lab = fixture.Lookup(
            bound,
            [fixture.Ia2403],
            LessonType.Lab,
            new DateTime(
                year: 2026,
                month: 9,
                day: 1,
                hour: 9,
                minute: 45,
                second: 0));

        Assert.Equal(expected: [Attendance.NotPresent], actual: curs);
        Assert.Equal(expected: [Attendance.MotivatedAbsent], actual: lab);
    }

    [Fact]
    public void MixedSheetWithUntypedCursAndLabAlongsideSharedCursPreservesLabAndPrefersSharedCurs()
    {
        var fixture = BinderFixture.Create();
        using var workbook = new XLWorkbook();

        var sharedCursSheet = workbook.AddWorksheet("Synthetic course (curs)");
        sharedCursSheet.Cell(row: 1, column: 1).Value = "Student";
        sharedCursSheet.Cell(row: 1, column: 2).Value = "01.09";
        sharedCursSheet.Cell(row: 2, column: 1).Value = "Popescu Ion";
        sharedCursSheet.Cell(row: 2, column: 2).Value = "a";

        var mixedSheet = workbook.AddWorksheet("IA2403");
        mixedSheet.Cell(row: 1, column: 1).Value = "Student";
        mixedSheet.Cell(row: 1, column: 2).Value = "01.09";
        mixedSheet.Cell(row: 1, column: 3).Value = "01.09";
        mixedSheet.Cell(row: 2, column: 1).Value = "Popescu Ion";
        mixedSheet.Cell(row: 2, column: 2).Value = "na";
        mixedSheet.Cell(row: 2, column: 3).Value = "am";

        var raw = fixture.ReadWorkbook(workbook);
        var diagnostics = new RegistrySyncDiagnostics();
        var bound = fixture.Bind(raw, diagnostics: diagnostics);
        Assert.Empty(diagnostics.Items);

        var cursDate = new DateTime(
            year: 2026,
            month: 9,
            day: 1,
            hour: 8,
            minute: 0,
            second: 0);
        var labDate = new DateTime(
            year: 2026,
            month: 9,
            day: 1,
            hour: 9,
            minute: 45,
            second: 0);

        var cursLookup = fixture.Lookup(bound, [fixture.Ia2403], LessonType.Curs, cursDate);
        var labLookup = fixture.Lookup(bound, [fixture.Ia2403], LessonType.Lab, labDate);
        Assert.Equal(expected: [Attendance.NotPresent], actual: cursLookup);
        Assert.Equal(expected: [Attendance.MotivatedAbsent], actual: labLookup);
    }

    [Fact]
    public void SharedCursSheetBeatsIndividualCursSheetEvenOnSingleParentAndPrelegereLookup()
    {
        var fixture = BinderFixture.Create();
        var raw = fixture.BuildAttendance(builder =>
        {
            var sharedCurs = builder.List(new StudentsLookupKey(
                new LessonGroups { fixture.Ia2403, fixture.Ia2404 },
                GroupPartitionKey.All,
                fixture.Course,
                LessonType.Curs));
            sharedCurs.AddAttendanceDates([
                new AttendanceDate
                {
                    Month = 9,
                    Day = 1,
                },
            ]);
            AddStudentDays(sharedCurs, "Popescu Ion", [Attendance.NotPresent]);

            var individualCurs = builder.List(new StudentsLookupKey(
                new LessonGroups { fixture.Ia2403 },
                GroupPartitionKey.All,
                fixture.Course,
                LessonType.Curs));
            individualCurs.AddAttendanceDates([
                new AttendanceDate
                {
                    Month = 9,
                    Day = 1,
                },
            ]);
            AddStudentDays(individualCurs, "Popescu Ion", [Attendance.MotivatedAbsent]);
        });

        var bound = fixture.Bind(raw);
        var cursDate = new DateTime(
            year: 2026,
            month: 9,
            day: 1,
            hour: 8,
            minute: 0,
            second: 0);

        var singleParentCurs = fixture.Lookup(bound, [fixture.Ia2403], LessonType.Curs, cursDate);
        var singleParentPrelegere = fixture.Lookup(bound, [fixture.Ia2403], LessonType.Prelegere, cursDate);
        Assert.Equal(expected: [Attendance.NotPresent], actual: singleParentCurs);
        Assert.Equal(expected: [Attendance.NotPresent], actual: singleParentPrelegere);
    }

    [Fact]
    public void MixedDatedSubgroupAndOrdinalSubgroupLabMergeThrowsMixedLabAttendanceSourcesException()
    {
        var fixture = BinderFixture.Create(splitSubGroupLab: true, splitSubGroupSeminar: true);
        var labMerges = new List<RegistryLabMergeRule>
        {
            new()
            {
                Course = "Synthetic course",
                Group = "IA2403",
                SourceSubGroup = "I",
            },
        };

        var raw = fixture.BuildAttendance(builder =>
        {
            var sub1Partition = new GroupPartitionKey(new SubGroup("I"), Specialization.All);
            var sub1 = builder.List(new StudentsLookupKey(
                new LessonGroups { fixture.Ia2403 },
                sub1Partition,
                fixture.Course,
                LessonType.None));
            sub1.SetSheetName("IA2403 (I)");
            sub1.AddAttendanceDates([
                new AttendanceDate
                {
                    Month = 9,
                    Day = 1,
                },
            ]);
            sub1.AddLessonTypes([LessonType.Lab]);
            AddStudentDays(sub1, "Popescu Ion", [Attendance.NotPresent]);

            var sub2Partition = new GroupPartitionKey(new SubGroup("II"), Specialization.All);
            var sub2 = builder.List(new StudentsLookupKey(
                new LessonGroups { fixture.Ia2403 },
                sub2Partition,
                fixture.Course,
                LessonType.Lab));
            AddStudentDays(sub2, "Rusu Ana", [Attendance.Present]);
        });

        var projected = AttendanceLabMerges.Project(raw, fixture.Schedule, labMerges);
        Assert.Throws<MixedLabAttendanceSourcesException>(() => fixture.Bind(projected, labMerges: labMerges));
    }

    [Fact]
    public void SharedCursSheetOnlyOverridesCoveredOccurrencesAndFallsBackToIndividualSheetForSoloLecture()
    {
        var fixture = BinderFixture.Create(soloWednesdayCurs: true);
        var raw = fixture.BuildAttendance(builder =>
        {
            // Shared sheet covers Tuesday's shared lecture (01.09) with students in [Beta, Alpha] order.
            var sharedCurs = builder.List(new StudentsLookupKey(
                new LessonGroups { fixture.Ia2403, fixture.Ia2404 },
                GroupPartitionKey.All,
                fixture.Course,
                LessonType.Curs));
            sharedCurs.SetSheetName("Shared (curs)");
            sharedCurs.AddAttendanceDates([
                new AttendanceDate
                {
                    Month = 9,
                    Day = 1,
                },
            ]);
            AddStudentDays(sharedCurs, "Rusu Beta", [Attendance.Present]);
            AddStudentDays(sharedCurs, "Popescu Ion", [Attendance.NotPresent]);

            // Individual sheet covers Wednesday's solo IA2403 lecture (02.09) with [Popescu Ion] only.
            var individualCurs = builder.List(new StudentsLookupKey(
                new LessonGroups { fixture.Ia2403 },
                GroupPartitionKey.All,
                fixture.Course,
                LessonType.Curs));
            individualCurs.SetSheetName("IA2403 (curs)");
            individualCurs.AddAttendanceDates([
                new AttendanceDate
                {
                    Month = 9,
                    Day = 2,
                },
            ]);
            AddStudentDays(individualCurs, "Popescu Ion", [Attendance.MotivatedAbsent]);
        });

        var diagnostics = new RegistrySyncDiagnostics();
        var bound = fixture.Bind(raw, diagnostics: diagnostics);
        Assert.Empty(diagnostics.Items);

        var sharedDate = new DateTime(
            year: 2026,
            month: 9,
            day: 1,
            hour: 8,
            minute: 0,
            second: 0);
        var soloDate = new DateTime(
            year: 2026,
            month: 9,
            day: 2,
            hour: 8,
            minute: 0,
            second: 0);

        var sharedKey = new AttendanceLookupKey(
            new FoundGroups
            {
                Value = [fixture.Ia2403],
                IsWildcard = false,
            },
            GroupPartitionKey.All,
            fixture.Course,
            LessonType.Curs,
            0,
            sharedDate);
        var soloKey = new AttendanceLookupKey(
            new FoundGroups
            {
                Value = [fixture.Ia2403],
                IsWildcard = false,
            },
            GroupPartitionKey.All,
            fixture.Course,
            LessonType.Curs,
            1,
            soloDate);

        var sharedResult = bound.GetWithNames(sharedKey);
        Assert.Equal(expected: 2, actual: sharedResult.StudentNames.Count);
        var ionSharedIndex = sharedResult.StudentNames.NameToIndex(NameHelper.Parse("Popescu Ion"));
        Assert.False(ionSharedIndex.IsInvalid);
        Assert.Equal(expected: Attendance.NotPresent, actual: sharedResult.Attendance.AsArray()[ionSharedIndex.Value]);

        var soloResult = bound.GetWithNames(soloKey);
        Assert.Equal(expected: 1, actual: soloResult.StudentNames.Count);
        var ionSoloIndex = soloResult.StudentNames.NameToIndex(NameHelper.Parse("Popescu Ion"));
        Assert.False(ionSoloIndex.IsInvalid);
        Assert.Equal(expected: Attendance.MotivatedAbsent, actual: soloResult.Attendance.AsArray()[ionSoloIndex.Value]);
    }

    [Fact]
    public void IgnoreModePrefersExactIndividualCursSheetOverSharedCursSheet()
    {
        var fixture = BinderFixture.Create(soloWednesdayCurs: true);
        var raw = fixture.BuildAttendance(builder =>
        {
            // Headerless (Ignore mode) sheets: shared [IA2403, IA2404] and individual [IA2403].
            var sharedCurs = builder.List(new StudentsLookupKey(
                new LessonGroups { fixture.Ia2403, fixture.Ia2404 },
                GroupPartitionKey.All,
                fixture.Course,
                LessonType.Curs));
            AddStudentDays(sharedCurs, "Popescu Ion", [Attendance.NotPresent]);

            var individualCurs = builder.List(new StudentsLookupKey(
                new LessonGroups { fixture.Ia2403 },
                GroupPartitionKey.All,
                fixture.Course,
                LessonType.Curs));
            AddStudentDays(individualCurs, "Popescu Ion", [Attendance.MotivatedAbsent]);
        });

        var soloDate = new DateTime(
            year: 2026,
            month: 9,
            day: 2,
            hour: 8,
            minute: 0,
            second: 0);
        var individualMarks = fixture.Lookup(raw, [fixture.Ia2403], LessonType.Curs, soloDate);
        Assert.Equal(expected: [Attendance.MotivatedAbsent], actual: individualMarks);
        Assert.Equal(
            expected: 1,
            actual: raw.StudentNames(new StudentsLookupKey(
                    new LessonGroups { fixture.Ia2403 },
                    GroupPartitionKey.All,
                    fixture.Course,
                    LessonType.Curs))
                .Count);
    }

    [Fact]
    public void ParentListsFallbackFindsParentOnlyPresentOnAnotherSharedSheet()
    {
        var fixture = BinderFixture.Create();
        var raw = fixture.BuildAttendance(builder =>
        {
            // IA2403 only appears on a shared sheet [IA2403, IA2405]; IA2404 has its own sheet.
            var sharedAc = builder.List(new StudentsLookupKey(
                new LessonGroups { fixture.Ia2403, fixture.Ia2405 },
                GroupPartitionKey.All,
                fixture.Course,
                LessonType.Curs));
            sharedAc.SetSheetName("IA2403+IA2405 (curs)");
            sharedAc.AddAttendanceDates([
                new AttendanceDate
                {
                    Month = 9,
                    Day = 1,
                },
            ]);
            AddStudentDays(sharedAc, "Popescu Ion", [Attendance.NotPresent]);

            var sheetB = builder.List(new StudentsLookupKey(
                new LessonGroups { fixture.Ia2404 },
                GroupPartitionKey.All,
                fixture.Course,
                LessonType.Curs));
            sheetB.SetSheetName("IA2404 (curs)");
            sheetB.AddAttendanceDates([
                new AttendanceDate
                {
                    Month = 9,
                    Day = 1,
                },
            ]);
            AddStudentDays(sheetB, "Rusu Ana", [Attendance.MotivatedAbsent]);
        });

        var cursDate = new DateTime(
            year: 2026,
            month: 9,
            day: 1,
            hour: 8,
            minute: 0,
            second: 0);
        var composedKey = new AttendanceLookupKey(
            new FoundGroups
            {
                Value = [fixture.Ia2403, fixture.Ia2404],
                IsWildcard = true,
            },
            GroupPartitionKey.All,
            fixture.Course,
            LessonType.Curs,
            0,
            cursDate);

        var composed = raw.GetWithNames(composedKey);
        Assert.Equal(expected: 2, actual: composed.StudentNames.Count);
        var ionIndex = composed.StudentNames.NameToIndex(NameHelper.Parse("Popescu Ion"));
        var anaIndex = composed.StudentNames.NameToIndex(NameHelper.Parse("Rusu Ana"));
        Assert.False(ionIndex.IsInvalid);
        Assert.False(anaIndex.IsInvalid);
        Assert.Equal(expected: Attendance.NotPresent, actual: composed.Attendance.AsArray()[ionIndex.Value]);
        Assert.Equal(expected: Attendance.MotivatedAbsent, actual: composed.Attendance.AsArray()[anaIndex.Value]);
    }

    [Fact]
    public void ParentListsPreferOwnSheetOverOverlappingSharedSheetRows()
    {
        var fixture = BinderFixture.Create();
        var raw = fixture.BuildAttendance(builder =>
        {
            // IA2403 only appears on the shared [IA2403, IA2404] sheet, which also lists IA2404's
            // student; IA2404's own sheet owns that student.
            AddSingleDayCursSheet(
                builder,
                fixture,
                [fixture.Ia2403, fixture.Ia2404],
                [new("Popescu Ion", Attendance.NotPresent), new("Rusu Ana", Attendance.Present)]);
            AddSingleDayCursSheet(
                builder,
                fixture,
                [fixture.Ia2404],
                [new("Rusu Ana", Attendance.MotivatedAbsent)]);
        });

        var composed = raw.GetWithNames(ThreeParentCursLookup(fixture));
        Assert.Equal(expected: 2, actual: composed.StudentNames.Count);
        var ionIndex = composed.StudentNames.NameToIndex(NameHelper.Parse("Popescu Ion"));
        var anaIndex = composed.StudentNames.NameToIndex(NameHelper.Parse("Rusu Ana"));
        Assert.Equal(expected: Attendance.NotPresent, actual: composed.Attendance.AsArray()[ionIndex.Value]);
        Assert.Equal(expected: Attendance.MotivatedAbsent, actual: composed.Attendance.AsArray()[anaIndex.Value]);
    }

    [Fact]
    public void ParentListsReportTwoSharedSheetsCoveringTheSameParent()
    {
        var fixture = BinderFixture.Create();
        var raw = fixture.BuildAttendance(builder =>
        {
            AddSingleDayCursSheet(
                builder,
                fixture,
                [fixture.Ia2403, fixture.Ia2404],
                [new("Popescu Ion", Attendance.NotPresent), new("Rusu Ana", Attendance.Present)]);
            AddSingleDayCursSheet(
                builder,
                fixture,
                [fixture.Ia2404, fixture.Ia2405],
                [new("Rusu Ana", Attendance.MotivatedAbsent), new("Ciobanu Dan", Attendance.Present)]);
        });

        Assert.Throws<OverlappingParentAttendanceSourcesException>(
            () => raw.GetWithNames(ThreeParentCursLookup(fixture)));
    }

    private readonly record struct SheetStudent(string Name, Attendance Mark);

    private static void AddSingleDayCursSheet(
        AllStudentAttendanceListBuilder builder,
        BinderFixture fixture,
        LessonGroups groups,
        SheetStudent[] students)
    {
        var sheet = builder.List(new StudentsLookupKey(
            groups,
            GroupPartitionKey.All,
            fixture.Course,
            LessonType.Curs));
        sheet.AddAttendanceDates([
            new AttendanceDate
            {
                Month = 9,
                Day = 1,
            },
        ]);
        foreach (var student in students)
        {
            AddStudentDays(sheet, student.Name, [student.Mark]);
        }
    }

    private static AttendanceLookupKey ThreeParentCursLookup(BinderFixture fixture)
    {
        var cursDate = new DateTime(
            year: 2026,
            month: 9,
            day: 1,
            hour: 8,
            minute: 0,
            second: 0);
        return new AttendanceLookupKey(
            new FoundGroups
            {
                Value = [fixture.Ia2403, fixture.Ia2404, fixture.Ia2405],
                IsWildcard = true,
            },
            GroupPartitionKey.All,
            fixture.Course,
            LessonType.Curs,
            0,
            cursDate);
    }

    [Fact]
    public void SharedCursSheetBindsBothJointTuesdayAndSoloWednesdayAttendance()
    {
        var fixture = BinderFixture.Create(soloWednesdayCurs: true);
        var raw = fixture.BuildAttendance(builder =>
        {
            var sharedCurs = builder.List(new StudentsLookupKey(
                new LessonGroups { fixture.Ia2403, fixture.Ia2404 },
                GroupPartitionKey.All,
                fixture.Course,
                LessonType.Curs));
            sharedCurs.SetSheetName("Shared (curs)");
            sharedCurs.AddAttendanceDates([
                new AttendanceDate
                {
                    Month = 9,
                    Day = 1,
                },
                new AttendanceDate
                {
                    Month = 9,
                    Day = 2,
                },
            ]);
            AddStudentDays(sharedCurs, "Popescu Ion", [Attendance.NotPresent, Attendance.MotivatedAbsent]);
            AddStudentDays(sharedCurs, "Rusu Beta", [Attendance.Present, Attendance.Present]);
        });

        var diagnostics = new RegistrySyncDiagnostics();
        var bound = fixture.Bind(raw, diagnostics: diagnostics);
        Assert.Empty(diagnostics.Items);

        var sharedDate = new DateTime(
            year: 2026,
            month: 9,
            day: 1,
            hour: 8,
            minute: 0,
            second: 0);
        var soloDate = new DateTime(
            year: 2026,
            month: 9,
            day: 2,
            hour: 8,
            minute: 0,
            second: 0);

        var sharedMarks = fixture.Lookup(bound, [fixture.Ia2403], LessonType.Curs, sharedDate);
        var soloMarks = fixture.Lookup(bound, [fixture.Ia2403], LessonType.Curs, soloDate);
        Assert.Equal(expected: [Attendance.NotPresent, Attendance.Present], actual: sharedMarks);
        Assert.Equal(expected: [Attendance.MotivatedAbsent, Attendance.Present], actual: soloMarks);
    }

    [Fact]
    public void MixedMultiGroupSheetWithSharedCursStillBindsIndividualLabColumns()
    {
        var fixture = BinderFixture.Create();
        var raw = fixture.BuildAttendance(builder =>
        {
            var mixed = builder.List(new StudentsLookupKey(
                new LessonGroups { fixture.Ia2403, fixture.Ia2404 },
                GroupPartitionKey.All,
                fixture.Course,
                LessonType.None));
            mixed.SetSheetName("Shared");
            mixed.AddAttendanceDates([
                new AttendanceDate
                {
                    Month = 9,
                    Day = 1,
                },
                new AttendanceDate
                {
                    Month = 9,
                    Day = 1,
                },
            ]);
            mixed.AddLessonTypes([LessonType.Curs, LessonType.Lab]);
            AddStudentDays(mixed, "Popescu Ion", [Attendance.NotPresent, Attendance.MotivatedAbsent]);
        });

        var diagnostics = new RegistrySyncDiagnostics();
        var bound = fixture.Bind(raw, diagnostics: diagnostics);
        Assert.Empty(diagnostics.Items);

        var cursDate = new DateTime(
            year: 2026,
            month: 9,
            day: 1,
            hour: 8,
            minute: 0,
            second: 0);
        var labDate = new DateTime(
            year: 2026,
            month: 9,
            day: 1,
            hour: 9,
            minute: 45,
            second: 0);

        var cursMarks = fixture.Lookup(bound, [fixture.Ia2403], LessonType.Curs, cursDate);
        var labMarks = fixture.Lookup(bound, [fixture.Ia2403], LessonType.Lab, labDate);
        Assert.Equal(expected: [Attendance.NotPresent], actual: cursMarks);
        Assert.Equal(expected: [Attendance.MotivatedAbsent], actual: labMarks);
    }

    private static void AddStudentDays(
        StudentAttendanceListBuilder sheet,
        string studentName,
        Attendance[] days)
    {
        var student = sheet.Student(NameHelper.Parse(studentName));
        foreach (var day in days)
        {
            student.Day(day);
        }
    }

    private sealed class BinderFixture
    {
        private readonly ScheduleBuilder _builder;
        private readonly ScheduledDateTimeProvider _dateTimeProvider;
        private readonly TeacherId _teacher;
        private readonly LookupFacade _lookup;

        private BinderFixture(
            ScheduleBuilder builder,
            Schedule schedule,
            LookupFacade lookup,
            ScheduledDateTimeProvider dateTimeProvider,
            CourseId course,
            GroupId ia2403,
            GroupId ia2404,
            GroupId ia2405,
            TeacherId teacher)
        {
            _builder = builder;
            Schedule = schedule;
            _lookup = lookup;
            _dateTimeProvider = dateTimeProvider;
            Course = course;
            Ia2403 = ia2403;
            Ia2404 = ia2404;
            Ia2405 = ia2405;
            _teacher = teacher;
        }

        public Schedule Schedule { get; }
        public CourseId Course { get; }
        public GroupId Ia2403 { get; }
        public GroupId Ia2404 { get; }
        public GroupId Ia2405 { get; }

        public static BinderFixture Create(
            bool twoLabsOnTuesday = false,
            bool labBeforeCursOnTuesday = false,
            bool splitSubGroupLab = false,
            bool splitSubGroupSeminar = false,
            bool soloWednesdayCurs = false,
            TimeSlot[]? extraTuesdayLabSlots = null,
            TimeSlot[]? extraTuesdaySoloCursSlots = null)
        {
            var builder = new ScheduleBuilder();
            builder.GroupParseContext = GroupParseContext.Create(new()
            {
                CurrentStudyYear = new(2026),
            });
            var course = builder.Course("Synthetic course");
            var ia2403 = builder.Group("IA2403");
            var ia2404 = builder.Group("IA2404");
            var ia2405 = builder.Group("IA2405");
            var teacher = builder.Teacher("Curmanschii Anton");

            builder.RegularLesson(lesson =>
            {
                lesson.Course(course);
                if (labBeforeCursOnTuesday)
                {
                    lesson.Group(ia2403);
                    lesson.TimeSlot(new TimeSlot(2));
                }
                else
                {
                    lesson.Groups([ia2403, ia2404]);
                    lesson.TimeSlot(TimeSlot.First);
                }

                lesson.Type(LessonType.Curs);
                lesson.DayOfWeek(DayOfWeek.Tuesday);
                lesson.Teacher(teacher);
            });

            if (soloWednesdayCurs)
            {
                builder.RegularLesson(lesson =>
                {
                    lesson.Course(course);
                    lesson.Group(ia2403);
                    lesson.Type(LessonType.Curs);
                    lesson.DayOfWeek(DayOfWeek.Wednesday);
                    lesson.TimeSlot(TimeSlot.First);
                    lesson.Teacher(teacher);
                });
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
            });

            if (twoLabsOnTuesday)
            {
                builder.RegularLesson(lesson =>
                {
                    lesson.Course(course);
                    lesson.Group(ia2403);
                    lesson.Type(LessonType.Lab);
                    lesson.DayOfWeek(DayOfWeek.Tuesday);
                    lesson.TimeSlot(new TimeSlot(2));
                    lesson.Teacher(teacher);
                    if (splitSubGroupLab)
                    {
                        lesson.SubGroup(new SubGroup("I"));
                    }
                });
            }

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

            foreach (var cursSlot in extraTuesdaySoloCursSlots ?? [])
            {
                builder.RegularLesson(lesson =>
                {
                    lesson.Course(course);
                    lesson.Group(ia2403);
                    lesson.Type(LessonType.Curs);
                    lesson.DayOfWeek(DayOfWeek.Tuesday);
                    lesson.TimeSlot(cursSlot);
                    lesson.Teacher(teacher);
                });
            }

            foreach (var labSlot in extraTuesdayLabSlots ?? [])
            {
                builder.RegularLesson(lesson =>
                {
                    lesson.Course(course);
                    lesson.Group(ia2403);
                    lesson.Type(LessonType.Lab);
                    lesson.DayOfWeek(DayOfWeek.Tuesday);
                    lesson.TimeSlot(labSlot);
                    lesson.Teacher(teacher);
                });
            }

            if (splitSubGroupSeminar)
            {
                builder.RegularLesson(lesson =>
                {
                    lesson.Course(course);
                    lesson.Group(ia2403);
                    lesson.Type(LessonType.Seminar);
                    lesson.DayOfWeek(DayOfWeek.Tuesday);
                    lesson.TimeSlot(new TimeSlot(3));
                    lesson.Teacher(teacher);
                    lesson.SubGroup(new SubGroup("I"));
                });
            }

            var schedule = builder.Build();
            var lookup = builder.CreateLookup(schedule);

            var week1Monday = new DateOnly(
                year: 2026,
                month: 8,
                day: 31);
            var weeklyProvider = new ManualWeeklyScheduledDateProvider(
                studyWeeks:
                [
                    new StudyWeek(week1Monday, isOddWeek: true),
                    new StudyWeek(week1Monday.AddDays(7), isOddWeek: false),
                    new StudyWeek(week1Monday.AddDays(14), isOddWeek: true),
                ],
                holidays: []);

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

            return new BinderFixture(
                builder,
                schedule,
                lookup,
                dateTimeProvider,
                course,
                ia2403: ia2403,
                ia2404: ia2404,
                ia2405: ia2405,
                teacher);
        }

        public StudentAttendanceList BuildAttendance(Action<AllStudentAttendanceListBuilder> configure)
        {
            var builder = new AllStudentAttendanceListBuilder();
            configure(builder);
            return builder.Build(Attendance.None);
        }

        public StudentAttendanceList ReadWorkbook(
            XLWorkbook workbook,
            IReadOnlyList<RegistryLabMergeRule>? labMerges = null)
        {
            var builder = new AllStudentAttendanceListBuilder();
            var groupParser = _builder.GroupParseContext!;
            var subGroupRemapper = new SubGroupNameRemapper(_builder.Remappings);
            var parser = new AttendanceListsExcelParser(
                groupParser,
                _lookup,
                LessonTypeParser.Instance,
                subGroupRemapper,
                SpecializationRegistry.Empty);
            var filteredSchedule = Schedule.Filter(new());

            parser.Parse(new(
                new()
                {
                    HeaderFormat = new()
                    {
                        FormatType = HeaderFormatType.Date,
                    },
                    DateMode = AttendanceDateMode.ValidateAndBind,
                    RepeatedCourseBehavior = RepeatedCourseBehavior.Error,
                    LabMerges = labMerges ?? [],
                },
                builder,
                filteredSchedule,
                workbook));
            return builder.Build(Attendance.Present);
        }

        public StudentAttendanceList Bind(
            StudentAttendanceList raw,
            IReadOnlyList<LessonChangeRule>? changes = null,
            IReadOnlyList<RegistryLabMergeRule>? labMerges = null,
            RegistrySyncDiagnostics? diagnostics = null)
        {
            var builtConfig = new BuiltRegistryConfig
            {
                Credentials = null!,
                ExtraLessonInstanceAction = ExtraLessonInstanceAction.LeaveAlone,
                EquationCommandsDerivation = null!,
                CommandProcessingConfig = default,
                LabMerges = labMerges ?? [],
            };
            var timeline = EffectiveLessonTimeline.Build(
                Schedule,
                _dateTimeProvider,
                Semester.Sem1,
                new TeacherLessonFilter(_teacher),
                builtConfig,
                changes ?? []);
            return AttendanceScheduleBinder.Bind(
                raw,
                Schedule,
                timeline,
                labMerges ?? [],
                diagnostics);
        }

        public Attendance[] Lookup(
            StudentAttendanceList attendance,
            GroupId[] groups,
            LessonType lessonType,
            DateTime lessonDateTime,
            bool isWildcard = false)
        {
            return attendance.Get(new AttendanceLookupKey(
                new FoundGroups
                {
                    Value = [.. groups],
                    IsWildcard = isWildcard,
                },
                GroupPartitionKey.All,
                Course,
                lessonType,
                0,
                lessonDateTime))
                .AsArray()
                .ToArray();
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
