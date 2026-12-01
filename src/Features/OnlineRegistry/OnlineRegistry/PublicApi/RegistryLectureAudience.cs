namespace ScheduleLib.OnlineRegistry;

internal static class RegistryLectureAudience
{
    internal static string Format(
        Schedule schedule,
        AnyLessonId id,
        LessonGroups? destinationGroups = null,
        Func<AnyLessonId, bool>? isCoOccurring = null)
    {
        var source = schedule.Get(id);
        var scopes = new List<string>
        {
            RegistryTopicScope.Format(
                schedule,
                source.Lesson.Groups,
                source.Lesson.GroupPartitionKey),
        };
        if (!SharedLessonSession.IsMergeableSubGroup(source.Lesson.SubGroup))
        {
            return scopes[0];
        }

        foreach (var candidate in schedule.EnumerateAllLessons())
        {
            bool IsSameLessonForAnotherAudience()
            {
                if (!schedule.IsLessonActive(candidate.Id))
                {
                    return false;
                }
                if (candidate.Id == id)
                {
                    return false;
                }
                if (!SharedLessonSession.IsMergeableSubGroup(candidate.Lesson.SubGroup))
                {
                    return false;
                }

                bool AllowsDifferentSpecialization()
                {
                    if (destinationGroups is not { } allowed)
                    {
                        return false;
                    }

                    if (candidate.Lesson.Groups.IsEmpty)
                    {
                        return false;
                    }

                    if (candidate.Lesson.Groups.IsSubSetOf(allowed))
                    {
                        return true;
                    }

                    return false;
                }

                if (SharedLessonSession.MatchesPhysicalEvent(
                        first: source.Lesson,
                        second: candidate.Lesson,
                        allowDifferentSpecialization: AllowsDifferentSpecialization()))
                {
                    return true;
                }

                return false;
            }

            if (!IsSameLessonForAnotherAudience())
            {
                continue;
            }

            var sameTime = isCoOccurring is not null
                ? isCoOccurring(candidate.Id)
                : SharedLessonSession.HasSameScheduleTime(first: source, second: candidate);
            if (!sameTime || candidate.Lesson.Groups.IsSetEquals(source.Lesson.Groups))
            {
                continue;
            }

            string scope = RegistryTopicScope.Format(
                schedule,
                candidate.Lesson.Groups,
                candidate.Lesson.GroupPartitionKey);
            scopes.Add(scope);
        }
        return string.Join(
            ", ",
            scopes.Distinct(StringComparer.OrdinalIgnoreCase)
                .Order(StringComparer.Ordinal));
    }
}
