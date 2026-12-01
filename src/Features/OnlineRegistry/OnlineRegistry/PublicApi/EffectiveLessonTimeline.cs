using System.Collections.Immutable;
using ScheduleLib.Builders;
using ScheduleLib.Dates;

namespace ScheduleLib.OnlineRegistry;

internal readonly record struct EffectiveOccurrence(
    AnyLessonId LessonId,
    DateTime DateTime,
    DateTime? OriginalDateTime,
    bool IsExtra);

internal readonly record struct LogicalLessonKey(
    CourseId Course,
    LessonGroups Groups,
    GroupPartitionKey Partition,
    LessonType Type);

internal readonly record struct OccurrenceIdentity(
    AnyLessonId LessonId,
    DateTime OriginalDateTime);

internal sealed class EffectiveLessonTimeline
{
    private readonly Schedule _schedule;
    private readonly BuiltRegistryConfig _config;
    private readonly ImmutableArray<EffectiveOccurrence> _occurrences;
    private readonly ImmutableArray<LessonWithDate> _removedOrOriginalOccurrences;
    private readonly HashSet<AnyLessonId> _missingDateRangeLessons;
    private readonly Dictionary<AnyLessonId, LogicalLessonKey> _logicalKeys;

    private EffectiveLessonTimeline(
        Schedule schedule,
        BuiltRegistryConfig config,
        ImmutableArray<EffectiveOccurrence> occurrences,
        ImmutableArray<LessonWithDate> removedOrOriginalOccurrences,
        HashSet<AnyLessonId> missingDateRangeLessons,
        Dictionary<AnyLessonId, LogicalLessonKey> logicalKeys)
    {
        _schedule = schedule;
        _config = config;
        _occurrences = occurrences;
        _removedOrOriginalOccurrences = removedOrOriginalOccurrences;
        _missingDateRangeLessons = missingDateRangeLessons;
        _logicalKeys = logicalKeys;
    }

    internal ImmutableArray<EffectiveOccurrence> AllOccurrences => _occurrences;

    internal static EffectiveLessonTimeline Build(
        Schedule schedule,
        ScheduledDateTimeProvider dateTimeProvider,
        Semester semester,
        ILessonFilter lessonFilter,
        BuiltRegistryConfig config,
        IReadOnlyList<LessonChangeRule> changes,
        CancellationToken cancellationToken = default)
    {
        var activeLessons = new List<AnyLessonId>();
        var logicalKeys = new Dictionary<AnyLessonId, LogicalLessonKey>();
        var missingDateRangeLessons = new HashSet<AnyLessonId>();
        var occurrences = new List<EffectiveOccurrence>();

        foreach (var lesson in schedule.EnumerateAllLessons())
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (!schedule.IsLessonActive(lesson.Id))
            {
                continue;
            }

            if (!RegistryLessonRouting.IsCurrentLab(config, schedule, lesson.Lesson))
            {
                continue;
            }

            var ids = new List<AnyLessonId> { lesson.Id };
            var filter = new LessonSearchFilter(
                lesson.Lesson.Course,
                new FoundGroups
                {
                    Value = lesson.Lesson.Groups,
                    IsWildcard = lesson.Lesson.Groups.Count > 1,
                },
                lesson.Lesson.GroupPartitionKey);
            var validity = lessonFilter.Filter(new(
                filter,
                schedule,
                ids));
            if (validity.Decision is LessonValidityDecision.Skip or LessonValidityDecision.Error || ids.Count == 0)
            {
                continue;
            }

            var projectedPartition = RegistryLessonRouting.ProjectPartition(config, schedule, lesson.Lesson);
            var logicalKey = new LogicalLessonKey(
                Course: lesson.Lesson.Course,
                Groups: lesson.Lesson.Groups.Ordered(),
                Partition: projectedPartition,
                Type: lesson.Lesson.Type);
            activeLessons.Add(lesson.Id);
            logicalKeys[lesson.Id] = logicalKey;

            try
            {
                foreach (var dated in dateTimeProvider.GetSorted(new()
                         {
                             Lessons = ids,
                             Semester = semester,
                         }))
                {
                    occurrences.Add(new EffectiveOccurrence(
                        LessonId: dated.LessonId,
                        DateTime: dated.DateTime,
                        OriginalDateTime: dated.DateTime,
                        IsExtra: false));
                }
            }
            catch (MissingSemesterDateRangeException)
            {
                missingDateRangeLessons.Add(lesson.Id);
            }
        }

        var removedOrOriginal = new List<LessonWithDate>();
        if (changes.Count > 0)
        {
            ApplyChanges(
                schedule,
                dateTimeProvider,
                semester,
                config,
                activeLessons,
                logicalKeys,
                occurrences,
                removedOrOriginal,
                changes);
        }

        occurrences.Sort((left, right) =>
        {
            int dateCompare = left.DateTime.CompareTo(right.DateTime);
            if (dateCompare != 0)
            {
                return dateCompare;
            }

            int regularityCompare = left.LessonId.Regularity.CompareTo(right.LessonId.Regularity);
            if (regularityCompare != 0)
            {
                return regularityCompare;
            }

            return left.LessonId.Id.CompareTo(right.LessonId.Id);
        });

        return new EffectiveLessonTimeline(
            schedule,
            config,
            occurrences.ToImmutableArray(),
            removedOrOriginal.ToImmutableArray(),
            missingDateRangeLessons,
            logicalKeys);
    }

    internal LessonWithDate[] GetSorted(IEnumerable<AnyLessonId> lessons)
    {
        var lessonSet = ValidateAndCollectLessons(lessons);
        if (lessonSet.Count == 0)
        {
            return [];
        }

        var result = new List<LessonWithDate>();
        foreach (var occurrence in _occurrences)
        {
            if (!lessonSet.Contains(occurrence.LessonId))
            {
                continue;
            }

            result.Add(new LessonWithDate
            {
                LessonId = occurrence.LessonId,
                DateTime = occurrence.DateTime,
            });
        }

        return result.ToArray();
    }

    internal LessonWithDate[] GetOriginalAndEffective(IEnumerable<AnyLessonId> lessons)
    {
        var lessonSet = ValidateAndCollectLessons(lessons);
        if (lessonSet.Count == 0)
        {
            return [];
        }

        var seen = new HashSet<(AnyLessonId LessonId, DateTime DateTime)>();
        var result = new List<LessonWithDate>();

        void AddUnique(AnyLessonId lessonId, DateTime dateTime)
        {
            if (!seen.Add((lessonId, dateTime)))
            {
                return;
            }

            result.Add(new LessonWithDate
            {
                LessonId = lessonId,
                DateTime = dateTime,
            });
        }

        foreach (var occurrence in _occurrences)
        {
            if (!lessonSet.Contains(occurrence.LessonId))
            {
                continue;
            }

            AddUnique(occurrence.LessonId, occurrence.DateTime);
            if (occurrence.OriginalDateTime is { } originalDateTime && originalDateTime != occurrence.DateTime)
            {
                AddUnique(occurrence.LessonId, originalDateTime);
            }
        }

        foreach (var removed in _removedOrOriginalOccurrences)
        {
            if (!lessonSet.Contains(removed.LessonId))
            {
                continue;
            }

            AddUnique(removed.LessonId, removed.DateTime);
        }

        result.Sort((left, right) => left.DateTime.CompareTo(right.DateTime));
        return result.ToArray();
    }

    private HashSet<AnyLessonId> ValidateAndCollectLessons(IEnumerable<AnyLessonId> lessons)
    {
        var lessonSet = new HashSet<AnyLessonId>();
        foreach (var id in lessons)
        {
            if (_missingDateRangeLessons.Contains(id))
            {
                var lesson = _schedule.Get(id).Lesson;
                var groupName = lesson.Groups.ToString(_schedule);
                throw MissingSemesterDateRangeException.ForMissingRange(groupName);
            }

            lessonSet.Add(id);
        }

        return lessonSet;
    }

    internal GroupPartitionKey ProjectedPartition(AnyLessonId lessonId)
    {
        if (_logicalKeys.TryGetValue(lessonId, out var key))
        {
            return key.Partition;
        }

        var lesson = _schedule.Get(lessonId).Lesson;
        return RegistryLessonRouting.ProjectPartition(_config, _schedule, lesson);
    }

    private static void ApplyChanges(
        Schedule schedule,
        ScheduledDateTimeProvider dateTimeProvider,
        Semester semester,
        BuiltRegistryConfig config,
        List<AnyLessonId> activeLessons,
        Dictionary<AnyLessonId, LogicalLessonKey> logicalKeys,
        List<EffectiveOccurrence> occurrences,
        List<LessonWithDate> removedOrOriginal,
        IReadOnlyList<LessonChangeRule> changes)
    {
        var modifiedOriginals = new HashSet<OccurrenceIdentity>();
        var modifiedHistory = new List<EffectiveOccurrence>();

        for (int ruleIndex = 0; ruleIndex < changes.Count; ruleIndex++)
        {
            var rule = changes[ruleIndex];
            if (rule.Match is null || rule.Match.IsEmpty)
            {
                throw new EmptyLessonChangeSelectorException(ruleIndex, rule.Kind);
            }

            switch (rule.Kind)
            {
                case LessonChangeKind.Skip:
                    {
                        if (rule.To is not null)
                        {
                            throw new UnexpectedLessonChangeTargetException(ruleIndex);
                        }

                        ApplySkip(
                            schedule,
                            config,
                            logicalKeys,
                            occurrences: occurrences,
                            modifiedOriginals,
                            modifiedHistory: modifiedHistory,
                            ruleIndex,
                            rule);
                        break;
                    }
                case LessonChangeKind.Reschedule:
                    {
                        if (rule.To is null)
                        {
                            throw new MissingLessonChangeTargetException(ruleIndex, rule.Kind);
                        }

                        if (rule.MatchMultiple && rule.To.Time is { } targetTime)
                        {
                            throw new InvalidBulkLessonChangeTimeException(ruleIndex, rule.Kind, targetTime);
                        }

                        ApplyReschedule(
                            schedule,
                            dateTimeProvider,
                            semester,
                            config,
                            logicalKeys,
                            occurrences: occurrences,
                            modifiedOriginals,
                            modifiedHistory: modifiedHistory,
                            ruleIndex,
                            rule,
                            rule.To);
                        break;
                    }
                case LessonChangeKind.Extra:
                    {
                        if (rule.To is null)
                        {
                            throw new MissingLessonChangeTargetException(ruleIndex, rule.Kind);
                        }

                        if (rule.MatchMultiple && rule.To.Time is { } targetTime)
                        {
                            throw new InvalidBulkLessonChangeTimeException(ruleIndex, rule.Kind, targetTime);
                        }

                        ApplyExtra(
                            schedule,
                            dateTimeProvider,
                            semester,
                            config,
                            activeLessons,
                            logicalKeys,
                            occurrences,
                            ruleIndex,
                            rule,
                            rule.To);
                        break;
                    }
                default:
                    {
                        throw new ArgumentOutOfRangeException(nameof(changes), rule.Kind, "Unsupported lesson change kind.");
                    }
            }
        }

        foreach (var modified in modifiedHistory)
        {
            removedOrOriginal.Add(new LessonWithDate
            {
                LessonId = modified.LessonId,
                DateTime = modified.OriginalDateTime ?? modified.DateTime,
            });
            if (modified.OriginalDateTime is { } orig && orig != modified.DateTime)
            {
                removedOrOriginal.Add(new LessonWithDate
                {
                    LessonId = modified.LessonId,
                    DateTime = modified.DateTime,
                });
            }
        }
    }

    private static void ApplySkip(
        Schedule schedule,
        BuiltRegistryConfig config,
        Dictionary<AnyLessonId, LogicalLessonKey> logicalKeys,
        List<EffectiveOccurrence> occurrences,
        HashSet<OccurrenceIdentity> modifiedOriginals,
        List<EffectiveOccurrence> modifiedHistory,
        int ruleIndex,
        LessonChangeRule rule)
    {
        var matchedIndices = FindMatchingOccurrences(
            schedule,
            logicalKeys,
            occurrences,
            rule.Match);
        if (matchedIndices.Count == 0)
        {
            EnsureNoConflictWithModifiedHistory(
                schedule,
                logicalKeys,
                modifiedHistory,
                ruleIndex,
                rule.Match);
        }

        ValidateMatchCount(
            ruleIndex: ruleIndex,
            rule.Kind,
            rule.MatchMultiple,
            count: matchedIndices.Count);

        foreach (int index in matchedIndices)
        {
            var occ = occurrences[index];
            EnsureNotAlreadyModified(ruleIndex, modifiedOriginals, occ);
            var logicalKey = logicalKeys[occ.LessonId];
            var date = DateOnly.FromDateTime(occ.DateTime);
            EnsureNoAssessmentConflict(
                schedule,
                config,
                logicalKey,
                ruleIndex,
                date,
                reason: "cannot skip a configured assessment date.");
        }

        for (int i = matchedIndices.Count - 1; i >= 0; i--)
        {
            var occ = occurrences[matchedIndices[i]];
            RecordModification(modifiedOriginals, occ);
            modifiedHistory.Add(occ);
            occurrences.RemoveAt(matchedIndices[i]);
        }
    }

    private static void ApplyReschedule(
        Schedule schedule,
        ScheduledDateTimeProvider dateTimeProvider,
        Semester semester,
        BuiltRegistryConfig config,
        Dictionary<AnyLessonId, LogicalLessonKey> logicalKeys,
        List<EffectiveOccurrence> occurrences,
        HashSet<OccurrenceIdentity> modifiedOriginals,
        List<EffectiveOccurrence> modifiedHistory,
        int ruleIndex,
        LessonChangeRule rule,
        LessonChangeTarget target)
    {
        var matchedIndices = FindMatchingOccurrences(
            schedule,
            logicalKeys,
            occurrences,
            rule.Match);
        if (matchedIndices.Count == 0)
        {
            EnsureNoConflictWithModifiedHistory(
                schedule,
                logicalKeys,
                modifiedHistory,
                ruleIndex,
                rule.Match);
        }

        ValidateMatchCount(
            ruleIndex: ruleIndex,
            rule.Kind,
            rule.MatchMultiple,
            count: matchedIndices.Count);

        var matchedIndexSet = matchedIndices.ToHashSet();
        var replacements = new List<EffectiveOccurrence>(matchedIndices.Count);

        foreach (int index in matchedIndices)
        {
            var occ = occurrences[index];
            EnsureNotAlreadyModified(ruleIndex, modifiedOriginals, occ);
            var logicalKey = logicalKeys[occ.LessonId];
            var originalDate = DateOnly.FromDateTime(occ.DateTime);
            EnsureNoAssessmentConflict(
                schedule,
                config,
                logicalKey,
                ruleIndex,
                originalDate,
                reason: "cannot reschedule away from a configured assessment date.");

            ValidateTargetDateInSemesterAndNotHoliday(
                dateTimeProvider,
                semester,
                occ.LessonId,
                ruleIndex,
                target.Date);

            var newTime = target.Time ?? TimeOnly.FromDateTime(occ.DateTime);
            var newDateTime = new DateTime(target.Date, newTime);

            EnsureNoSlotCollision(
                logicalKeys,
                occurrences: occurrences,
                excludedIndices: matchedIndexSet,
                pendingAdditions: replacements,
                logicalKey,
                occ.LessonId,
                ruleIndex,
                newDateTime);

            if (HasSameDateOtherOccurrence(
                    logicalKeys,
                    occurrences: occurrences,
                    excludedIndices: matchedIndexSet,
                    pendingAdditions: replacements,
                    logicalKey,
                    target.Date))
            {
                EnsureNoAssessmentConflict(
                    schedule,
                    config,
                    logicalKey,
                    ruleIndex,
                    target.Date,
                    reason: "cannot create a duplicate same-type lesson on a configured assessment date.");
            }

            replacements.Add(new EffectiveOccurrence(
                LessonId: occ.LessonId,
                DateTime: newDateTime,
                OriginalDateTime: occ.OriginalDateTime ?? occ.DateTime,
                IsExtra: occ.IsExtra));
        }

        for (int i = matchedIndices.Count - 1; i >= 0; i--)
        {
            var occ = occurrences[matchedIndices[i]];
            RecordModification(modifiedOriginals, occ);
            modifiedHistory.Add(occ);
            occurrences.RemoveAt(matchedIndices[i]);
        }

        occurrences.AddRange(replacements);
    }

    private static void EnsureNoConflictWithModifiedHistory(
        Schedule schedule,
        Dictionary<AnyLessonId, LogicalLessonKey> logicalKeys,
        List<EffectiveOccurrence> modifiedHistory,
        int ruleIndex,
        LessonChangeSelector selector)
    {
        if (modifiedHistory.Count == 0)
        {
            return;
        }

        var conflicts = FindMatchingOccurrences(
            schedule,
            logicalKeys,
            modifiedHistory,
            selector);
        if (conflicts.Count == 0)
        {
            return;
        }

        var conflict = modifiedHistory[conflicts[0]];
        throw new ConflictingLessonChangeException(
            ruleIndex,
            conflict.LessonId,
            conflict.OriginalDateTime ?? conflict.DateTime);
    }

    private static void ApplyExtra(
        Schedule schedule,
        ScheduledDateTimeProvider dateTimeProvider,
        Semester semester,
        BuiltRegistryConfig config,
        List<AnyLessonId> activeLessons,
        Dictionary<AnyLessonId, LogicalLessonKey> logicalKeys,
        List<EffectiveOccurrence> occurrences,
        int ruleIndex,
        LessonChangeRule rule,
        LessonChangeTarget target)
    {
        var templatesByLogical = new Dictionary<LogicalLessonKey, AnyLessonId>();
        foreach (var lessonId in activeLessons)
        {
            var logicalKey = logicalKeys[lessonId];
            if (!MatchesLessonMetadata(schedule, logicalKey, rule.Match))
            {
                continue;
            }

            if (rule.Match.Time is { } matchTime)
            {
                var slotStart = dateTimeProvider.GetTimeSlotInterval(lessonId).Start;
                if (slotStart != matchTime)
                {
                    continue;
                }
            }

            if (rule.Match.Date is { } matchDate)
            {
                bool hasMatchDate = occurrences.Any(occ =>
                {
                    if (occ.LessonId != lessonId)
                    {
                        return false;
                    }

                    if (DateOnly.FromDateTime(occ.DateTime) == matchDate)
                    {
                        return true;
                    }

                    return false;
                });
                if (!hasMatchDate)
                {
                    continue;
                }
            }

            if (!templatesByLogical.TryGetValue(logicalKey, out var existing))
            {
                templatesByLogical[logicalKey] = lessonId;
            }
            else if (IsPreferredTemplate(schedule, candidate: lessonId, current: existing))
            {
                templatesByLogical[logicalKey] = lessonId;
            }
        }

        ValidateMatchCount(
            ruleIndex: ruleIndex,
            rule.Kind,
            rule.MatchMultiple,
            count: templatesByLogical.Count);

        var additions = new List<EffectiveOccurrence>(templatesByLogical.Count);
        var emptyExcluded = new HashSet<int>();
        foreach (var (logicalKey, templateId) in templatesByLogical)
        {
            ValidateTargetDateInSemesterAndNotHoliday(
                dateTimeProvider,
                semester,
                templateId,
                ruleIndex,
                target.Date);

            EnsureNoAssessmentConflict(
                schedule,
                config,
                logicalKey,
                ruleIndex,
                target.Date,
                reason: "cannot add an extra lesson on a configured assessment date.");

            var targetTime = target.Time ?? dateTimeProvider.GetTimeSlotInterval(templateId).Start;
            var newDateTime = new DateTime(target.Date, targetTime);

            EnsureNoSlotCollision(
                logicalKeys,
                occurrences: occurrences,
                excludedIndices: emptyExcluded,
                pendingAdditions: additions,
                logicalKey,
                templateId,
                ruleIndex,
                newDateTime);

            additions.Add(new EffectiveOccurrence(
                LessonId: templateId,
                DateTime: newDateTime,
                OriginalDateTime: null,
                IsExtra: true));
        }

        occurrences.AddRange(additions);
    }

    private static bool IsPreferredTemplate(Schedule schedule, AnyLessonId candidate, AnyLessonId current)
    {
        var candidatePeriod = PeriodOrder(schedule, candidate);
        var currentPeriod = PeriodOrder(schedule, current);
        if (candidatePeriod != currentPeriod)
        {
            if (candidatePeriod > currentPeriod)
            {
                return true;
            }

            return false;
        }

        if (candidate.Id > current.Id)
        {
            return true;
        }

        return false;
    }

    private static int PeriodOrder(Schedule schedule, AnyLessonId lessonId)
    {
        var accessor = schedule.Get(lessonId);
        if (accessor.Weekly is { } weekly)
        {
            return weekly.Date.Period.Value;
        }

        return int.MaxValue;
    }

    private static List<int> FindMatchingOccurrences(
        Schedule schedule,
        Dictionary<AnyLessonId, LogicalLessonKey> logicalKeys,
        List<EffectiveOccurrence> occurrences,
        LessonChangeSelector selector)
    {
        var indices = new List<int>();
        for (int index = 0; index < occurrences.Count; index++)
        {
            var occ = occurrences[index];
            var logicalKey = logicalKeys[occ.LessonId];
            if (!MatchesLessonMetadata(schedule, logicalKey, selector))
            {
                continue;
            }

            if (selector.Date is { } matchDate)
            {
                if (DateOnly.FromDateTime(occ.DateTime) != matchDate)
                {
                    continue;
                }
            }

            if (selector.Time is { } matchTime)
            {
                if (TimeOnly.FromDateTime(occ.DateTime) != matchTime)
                {
                    continue;
                }
            }

            indices.Add(index);
        }

        return indices;
    }

    private static bool MatchesLessonMetadata(
        Schedule schedule,
        LogicalLessonKey logicalKey,
        LessonChangeSelector selector)
    {
        if (!string.IsNullOrWhiteSpace(selector.Course))
        {
            var course = schedule.Get(logicalKey.Course);
            var expectedCourse = selector.Course.Trim();
            bool matchesCourse = false;
            foreach (var name in course.Names)
            {
                if (string.Equals(a: name, b: expectedCourse, StringComparison.OrdinalIgnoreCase))
                {
                    matchesCourse = true;
                    break;
                }
            }

            if (!matchesCourse)
            {
                return false;
            }
        }

        if (!string.IsNullOrWhiteSpace(selector.Group))
        {
            var expectedGroup = selector.Group.Trim();
            bool matchesGroup = false;
            foreach (var groupId in logicalKey.Groups)
            {
                var groupName = schedule.Get(groupId).Name;
                if (string.Equals(a: groupName, b: expectedGroup, StringComparison.OrdinalIgnoreCase))
                {
                    matchesGroup = true;
                    break;
                }
            }

            if (!matchesGroup)
            {
                return false;
            }
        }

        if (selector.LessonType is { } expectedType)
        {
            var normalizedExpected = SharedLessonSession.NormalizeRegistryType(expectedType);
            var normalizedActual = SharedLessonSession.NormalizeRegistryType(logicalKey.Type);
            if (logicalKey.Type != expectedType && normalizedActual != normalizedExpected)
            {
                return false;
            }
        }

        if (!string.IsNullOrWhiteSpace(selector.SubGroup))
        {
            var expectedSubGroup = new SubGroup(selector.SubGroup.Trim());
            if (logicalKey.Partition.SubGroup != expectedSubGroup)
            {
                return false;
            }
        }

        if (!string.IsNullOrWhiteSpace(selector.Specialization))
        {
            var expectedSpec = new Specialization(selector.Specialization.Trim());
            if (logicalKey.Partition.Specialization != expectedSpec)
            {
                return false;
            }
        }

        if (!string.IsNullOrWhiteSpace(selector.Alternative))
        {
            var expectedAlt = new Alternative(selector.Alternative.Trim());
            if (logicalKey.Partition.Alternative != expectedAlt)
            {
                return false;
            }
        }

        return true;
    }

    private static void ValidateMatchCount(
        int ruleIndex,
        LessonChangeKind kind,
        bool matchMultiple,
        int count)
    {
        if (count == 0)
        {
            throw new LessonChangeSelectorNoMatchException(ruleIndex, kind);
        }

        if (count > 1 && !matchMultiple)
        {
            throw new LessonChangeSelectorAmbiguousException(
                ruleIndex: ruleIndex,
                kind,
                matchCount: count);
        }
    }

    private static void EnsureNotAlreadyModified(
        int ruleIndex,
        HashSet<OccurrenceIdentity> modifiedOriginals,
        EffectiveOccurrence occurrence)
    {
        if (occurrence.OriginalDateTime is not { } originalDateTime)
        {
            return;
        }

        var identity = new OccurrenceIdentity(occurrence.LessonId, originalDateTime);
        if (modifiedOriginals.Contains(identity))
        {
            throw new ConflictingLessonChangeException(ruleIndex, occurrence.LessonId, originalDateTime);
        }
    }

    private static void RecordModification(
        HashSet<OccurrenceIdentity> modifiedOriginals,
        EffectiveOccurrence occurrence)
    {
        if (occurrence.OriginalDateTime is { } originalDateTime)
        {
            modifiedOriginals.Add(new OccurrenceIdentity(occurrence.LessonId, originalDateTime));
        }
    }

    private static void ValidateTargetDateInSemesterAndNotHoliday(
        ScheduledDateTimeProvider dateTimeProvider,
        Semester semester,
        AnyLessonId lessonId,
        int ruleIndex,
        DateOnly targetDate)
    {
        var semesterRange = dateTimeProvider.GetSemesterInterval(lessonId, semester);
        if (targetDate < semesterRange.Start || targetDate > semesterRange.EndInclusive)
        {
            throw new LessonChangeTargetOutOfSemesterException(
                ruleIndex,
                targetDate: targetDate,
                semesterStart: semesterRange.Start,
                semesterEndInclusive: semesterRange.EndInclusive);
        }

        if (dateTimeProvider.IsHoliday(targetDate))
        {
            throw new LessonChangeTargetOnHolidayException(ruleIndex, targetDate);
        }
    }

    private static void EnsureNoAssessmentConflict(
        Schedule schedule,
        BuiltRegistryConfig config,
        LogicalLessonKey logicalKey,
        int ruleIndex,
        DateOnly date,
        string reason)
    {
        if (config.Assessments.Count == 0)
        {
            return;
        }

        var normalizedType = SharedLessonSession.NormalizeRegistryType(logicalKey.Type);
        foreach (var parent in logicalKey.Groups)
        {
            var singleParent = new LessonGroups { parent };
            var rules = RegistryAssessments.Find(
                config.Assessments,
                schedule,
                logicalKey.Course,
                in singleParent,
                logicalKey.Partition);
            foreach (var assessment in rules)
            {
                if (assessment.LessonType != normalizedType)
                {
                    continue;
                }

                if (assessment.Dates.Contains(date))
                {
                    throw new LessonChangeAssessmentConflictException(
                        ruleIndex,
                        date,
                        normalizedType,
                        reason);
                }
            }
        }
    }

    private static void EnsureNoSlotCollision(
        Dictionary<AnyLessonId, LogicalLessonKey> logicalKeys,
        List<EffectiveOccurrence> occurrences,
        HashSet<int> excludedIndices,
        List<EffectiveOccurrence> pendingAdditions,
        LogicalLessonKey logicalKey,
        AnyLessonId lessonId,
        int ruleIndex,
        DateTime targetDateTime)
    {
        for (int index = 0; index < occurrences.Count; index++)
        {
            if (excludedIndices.Contains(index))
            {
                continue;
            }

            var existing = occurrences[index];
            if (existing.DateTime != targetDateTime)
            {
                continue;
            }

            if (logicalKeys[existing.LessonId] == logicalKey)
            {
                throw new LessonChangeTargetSlotCollisionException(ruleIndex, lessonId, targetDateTime);
            }
        }

        foreach (var pending in pendingAdditions)
        {
            if (pending.DateTime != targetDateTime)
            {
                continue;
            }

            if (logicalKeys[pending.LessonId] == logicalKey)
            {
                throw new LessonChangeTargetSlotCollisionException(ruleIndex, lessonId, targetDateTime);
            }
        }
    }

    private static bool HasSameDateOtherOccurrence(
        Dictionary<AnyLessonId, LogicalLessonKey> logicalKeys,
        List<EffectiveOccurrence> occurrences,
        HashSet<int> excludedIndices,
        List<EffectiveOccurrence> pendingAdditions,
        LogicalLessonKey logicalKey,
        DateOnly targetDate)
    {
        for (int index = 0; index < occurrences.Count; index++)
        {
            if (excludedIndices.Contains(index))
            {
                continue;
            }

            var existing = occurrences[index];
            if (DateOnly.FromDateTime(existing.DateTime) != targetDate)
            {
                continue;
            }

            if (logicalKeys[existing.LessonId] == logicalKey)
            {
                return true;
            }
        }

        foreach (var pending in pendingAdditions)
        {
            if (DateOnly.FromDateTime(pending.DateTime) != targetDate)
            {
                continue;
            }

            if (logicalKeys[pending.LessonId] == logicalKey)
            {
                return true;
            }
        }

        return false;
    }
}
