using System.Collections.Immutable;
using System.Text;

namespace ScheduleLib.Builders;

public static partial class ScheduleBuilderHelper
{
    /// <summary>
    /// One-time lessons are not checked. Pairs in the allowlist of
    /// <see cref="ScheduleBuilder.OverlapValidationConfig"/> are tolerated; every other offending
    /// pair ends up in a single error.
    /// </summary>
    private static void ValidateLessonOverlaps(this ScheduleBuilder s)
    {
        if (s.OverlapValidationConfig is not { } config)
        {
            return;
        }
        if (config.StudyYear is { } year && s.GroupParseContext?.CurrentStudyYear != year)
        {
            return;
        }
        var lessons = s.WeeklyLessons.List;
        var errors = CollectOverlapErrors(
            s,
            lessons,
            config);
        if (errors.Count > 0)
        {
            throw OverlappingLessonsException.ForOverlaps(errors);
        }
    }

    private static List<string> CollectOverlapErrors(
        ScheduleBuilder s,
        List<WeeklyLessonBuilderModel> lessons,
        LessonOverlapValidationConfig config)
    {
        var errors = new List<string>();
        for (int i = 0; i < lessons.Count; i++)
        {
            for (int j = i + 1; j < lessons.Count; j++)
            {
                if (DescribeOverlapIfConflicting(
                        s,
                        config,
                        a: lessons[i].Data,
                        b: lessons[j].Data) is { } error)
                {
                    errors.Add(error);
                }
            }
        }
        return errors;
    }

    private static string? DescribeOverlapIfConflicting(
        ScheduleBuilder s,
        LessonOverlapValidationConfig config,
        in WeeklyLessonBuilderModelData a,
        in WeeklyLessonBuilderModelData b)
    {
        if (a.Base.General.Period != b.Base.General.Period)
        {
            return null;
        }
        if (a.Date.DayOfWeek is not { } day || a.Date.DayOfWeek != b.Date.DayOfWeek)
        {
            return null;
        }
        if (a.Date.TimeSlot is not { } slot || !a.Date.TimeSlot.Equals(b.Date.TimeSlot))
        {
            return null;
        }
        if (!ParitiesIntersect(a: a.Date.Parity, b: b.Date.Parity))
        {
            return null;
        }
        if (!ValuesIntersect(a: a.Base.Group.SubGroup.Value, b: b.Base.Group.SubGroup.Value))
        {
            return null;
        }
        if (SharedGroupWithCommonStudents(
                s,
                a: a.Base,
                b: b.Base) is not { } shared)
        {
            return null;
        }
        if (IsAllowlisted(
                config.Allowlist,
                s,
                a: a,
                b: b,
                shared))
        {
            return null;
        }
        return Describe(
            s,
            a: a,
            b: b,
            shared);
    }

    private static bool ParitiesIntersect(Parity? a, Parity? b)
    {
        if (a is not { } pa || b is not { } pb)
        {
            // Without a parity the lesson cannot be proven disjoint.
            return true;
        }

        if (pa == Parity.EveryWeek)
        {
            return true;
        }

        if (pb == Parity.EveryWeek)
        {
            return true;
        }

        if (pa == pb)
        {
            return true;
        }

        return false;
    }

    private static bool ValuesIntersect(string? a, string? b)
    {
        if (a is null)
        {
            return true;
        }

        if (b is null)
        {
            return true;
        }

        if (a == b)
        {
            return true;
        }

        return false;
    }

    private static GroupId? SharedGroupWithCommonStudents(
        ScheduleBuilder s,
        in LessonBuilderModelDataBase a,
        in LessonBuilderModelDataBase b)
    {
        foreach (var group in a.Group.Groups)
        {
            if (!b.Group.Groups.Contains(group))
            {
                continue;
            }
            var blocs = s.Groups.Ref(group.Value).ChoiceBlocs;
            var choiceA = ChoiceOf(blocs, a);
            var choiceB = ChoiceOf(blocs, b);
            if (!ChoicesIntersect(a: choiceA, b: choiceB))
            {
                continue;
            }
            var specializationA = SpecializationOf(choiceA, a);
            var specializationB = SpecializationOf(choiceB, b);
            if (ValuesIntersect(a: specializationA, b: specializationB))
            {
                return group;
            }
        }
        return null;

        static string? SpecializationOf(LessonChoice? choice, in LessonBuilderModelDataBase lesson)
        {
            return lesson.Group.Specialization.GivenChoice(choice)
                .Value;
        }
    }

    private static LessonChoice? ChoiceOf(
        ImmutableArray<ChoiceBloc> blocs,
        in LessonBuilderModelDataBase lesson)
    {
        return blocs.FindChoice(lesson.General.Course!.Value, lesson.Group.Alternative);
    }

    /// <summary>Students choose independently in each bloc, so only options of one bloc exclude each other.</summary>
    private static bool ChoicesIntersect(LessonChoice? a, LessonChoice? b)
    {
        if (a is not { } choiceA || b is not { } choiceB)
        {
            return true;
        }
        if (choiceA.Bloc != choiceB.Bloc)
        {
            return true;
        }
        if (choiceA.Option == choiceB.Option)
        {
            return true;
        }
        return false;
    }

    private static bool IsAllowlisted(
        List<LessonOverlapAllowlistEntry> allowlist,
        ScheduleBuilder s,
        in WeeklyLessonBuilderModelData a,
        in WeeklyLessonBuilderModelData b,
        GroupId shared)
    {
        if (allowlist.Count == 0)
        {
            return false;
        }
        var aName = s.Courses.Ref(a.Base.General.Course!.Value.Id).FullName;
        var bName = s.Courses.Ref(b.Base.General.Course!.Value.Id).FullName;
        var groupName = s.Groups.Ref(shared.Value).Name;
        foreach (var entry in allowlist)
        {
            if (!CoursesMatchEntry(
                    aName: aName,
                    bName: bName,
                    entry))
            {
                continue;
            }
            if (entry.GroupName is { } entryGroup && entryGroup != groupName)
            {
                continue;
            }
            if (entry.Day is { } entryDay && entryDay != a.Date.DayOfWeek)
            {
                continue;
            }
            if (entry.TimeSlot is { } entrySlot && !entrySlot.Equals(a.Date.TimeSlot))
            {
                continue;
            }
            return true;
        }
        return false;
    }

    private static bool CoursesMatchEntry(
        string aName,
        string bName,
        LessonOverlapAllowlistEntry entry)
    {
        if (aName == entry.CourseA && bName == entry.CourseB)
        {
            return true;
        }

        if (aName == entry.CourseB && bName == entry.CourseA)
        {
            return true;
        }

        return false;
    }

    private static string Describe(
        ScheduleBuilder s,
        in WeeklyLessonBuilderModelData a,
        in WeeklyLessonBuilderModelData b,
        GroupId shared)
    {
        var sb = new StringBuilder();
        sb.Append("  shared group '")
            .Append(s.Groups.Ref(shared.Value).Name)
            .Append("':\n    ");
        AppendLesson(
            sb,
            s,
            a);
        sb.Append("\n    ");
        AppendLesson(
            sb,
            s,
            b);
        return sb.ToString();

        static void AppendLesson(
            StringBuilder sb,
            ScheduleBuilder s,
            in WeeklyLessonBuilderModelData lesson)
        {
            var course = s.Courses.Ref(lesson.Base.General.Course!.Value.Id);
            sb.Append('\'')
                .Append(course.FullName)
                .Append('\'')
                .Append(" on ")
                .Append(lesson.Date.DayOfWeek)
                .Append(" slot ")
                .Append(lesson.Date.TimeSlot!.Value.Index)
                .Append(", ");
            var parityDisplay = lesson.Date.Parity is { } parity ? parity.ToString() : "no parity";
            sb.Append(parityDisplay)
                .Append(", subgroup: ")
                .Append(lesson.Base.Group.SubGroup.Value ?? "all")
                .Append(", specialization: ")
                .Append(lesson.Base.Group.Specialization.Value ?? "all")
                .Append(", alternative: ")
                .Append(lesson.Base.Group.Alternative.Value ?? "all");
        }
    }
}
