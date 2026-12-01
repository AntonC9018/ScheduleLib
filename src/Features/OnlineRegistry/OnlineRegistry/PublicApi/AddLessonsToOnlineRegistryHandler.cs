using System.Collections.Immutable;
using System.Diagnostics;
using System.Diagnostics.CodeAnalysis;
using Anton.LayeredData.Retrieval;
using AutoConstructor.Attributes;
using Microsoft.Extensions.Logging;
using ScheduleLib.Builders;
using ScheduleLib.Dates;
using ScheduleLib.Helper;

namespace ScheduleLib.OnlineRegistry;

[AutoConstructor]
public sealed partial class AddLessonsToOnlineRegistryTaskHandler
{
    private readonly record struct MovedLessonTimeKey(DateTime DateTime, LessonType RegistryLessonType);

    private readonly record struct SessionInstanceKey(DateTime DateTime, AnyLessonId LessonId);

    private readonly record struct PhysicalSessionKey(
        DateTime DateTime,
        LessonType RegistryLessonType,
        CourseId Course,
        RoomId Room,
        Alternative Alternative,
        SubGroup MergeSubGroupKey,
        string TeachersKey);

    private readonly record struct MergedSessionMetadata(
        string Scope,
        ImmutableArray<AnyLessonId> MemberLessonIds);

    private readonly record struct AudienceTopicBucketKey(
        LessonGroups Groups,
        GroupPartitionKey Partition);

    private readonly record struct MemberTopicSequenceKey(
        LessonType SourceType,
        LessonGroups Groups,
        GroupPartitionKey Partition);

    private readonly record struct SessionMemberTopicKey(
        SessionInstanceKey Session,
        AnyLessonId MemberId);

    private readonly record struct PreparedAudienceBucket(
        LessonInstance[] Local,
        RemoteLessonInstance[] Remote,
        RegistryAssessments.ReservedAssessments Reservation);

    private static Attendance[]? MergeSessionAttendance(LessonInstance[] lessons)
    {
        Attendance[]? combined = null;
        foreach (var lesson in lessons)
        {
            if (lesson.Attendance is not { } other)
            {
                continue;
            }

            if (combined is null)
            {
                combined = (Attendance[]) other.Clone();
                continue;
            }

            if (other.Length != combined.Length)
            {
                throw new SharedLectureRosterLengthMismatchException(
                    expectedLength: combined.Length,
                    actualLength: other.Length);
            }

            for (int index = 0; index < combined.Length; index++)
            {
                if (combined[index] == Attendance.None)
                {
                    combined[index] = other[index];
                }
                else if (other[index] != Attendance.None && other[index] != combined[index])
                {
                    throw new SharedLectureAttendanceDisagreementException(
                        lesson.DateTime,
                        index);
                }
            }
        }
        return combined;
    }

    // TODO:
    // Figure out what to do with this abstraction,
    // because it depends on config from the registry config.
    // Using a mapper could be ok to extract parts of the config.
    private readonly IRegistryErrorHandler _errorHandler;
    private readonly ILogger _logger;

    private readonly ScheduleLookup _lookup;
    private readonly ScheduledDateTimeProvider _dateTimeProvider;

    private readonly Schedule _schedule;
    private readonly DataProvider<BuiltRegistryConfig> _configProvider;
    private readonly DataProvider<LessonChangesConfig> _lessonChangesConfigProvider;

    public readonly record struct RunParams()
    {
        public required IRegistrySyncNavigator Navigator { get; init; }
        public required StudentAttendanceList Attendance { get; init; }
        public bool HasAttendanceSources { get; init; } = true;
        public required ILessonTopics LessonTopics { get; init; }
        public required Semester Semester { get; init; }
        public RegistrySyncDiagnostics? Diagnostics { get; init; }
        public ILessonFilter LessonFilter { get; init; } = ShouldAlwaysProcessLessonFilter.Instance;
    }

    public async Task Run(RunParams p)
    {
        static bool IsRefusedDeletion(RegistrySyncActionKind actionKind, RegistryActionExecutionException error)
        {
            if (actionKind != RegistrySyncActionKind.Delete)
            {
                return false;
            }

            if (error.InnerException is RegistryDeletionRefusedException)
            {
                return true;
            }

            return false;
        }

        static bool IsFormPreparationFailureBeforeSubmission(RegistryActionExecutionException error)
        {
            if (error.SubmissionStarted)
            {
                return false;
            }

            if (error.InnerException is RegistryFormPreparationException)
            {
                return true;
            }

            return false;
        }

        var plan = await Plan(p);
        foreach (var action in plan)
        {
            try
            {
                await action.Execute(CancellationToken.None);
            }
            catch (RegistryActionExecutionException error) when (IsRefusedDeletion(action.Kind, error))
            {
                _logger.LogWarning(
                    "Registry refused deletion of {Course} ({Groups}) on {Date}; skipped without retrying.",
                    action.Course,
                    action.Groups,
                    action.Date);
                p.Diagnostics?.ReportRegistryDeletionRefused(
                    course: action.Course,
                    @group: action.Groups,
                    date: action.Date);
            }
            catch (RegistryActionExecutionException error) when (IsFormPreparationFailureBeforeSubmission(error))
            {
                _logger.LogError(
                    "Registry {Kind} form preparation failed for {Date}",
                    action.Kind.ToLowercaseValue(),
                    action.Date);
            }
        }
    }

    public async Task<IReadOnlyList<RegistrySyncAction>> Plan(
        RunParams p,
        CancellationToken cancellationToken = default,
        bool explicitApply = false)
    {
        var actions = new List<RegistrySyncAction>();
        await PlanGroups(
            p,
            group =>
            {
                actions.AddRange(group);
                return Task.FromResult(true);
            },
            cancellationToken,
            explicitApply);
        return actions;
    }

    /// <summary>Reconciles one course/group at a time; false stops before scanning another group.</summary>
    public async Task PlanGroups(
        RunParams p,
        Func<IReadOnlyList<RegistrySyncAction>, Task<bool>> onGroupPlanned,
        CancellationToken cancellationToken = default,
        bool explicitApply = false)
    {
        var config = _configProvider.Get();
        if (config is null)
        {
            throw new OnlineRegistryNotConfiguredException();
        }

        var lessonChanges = _lessonChangesConfigProvider.Get()?.Changes ?? [];
        var timeline = EffectiveLessonTimeline.Build(
            _schedule,
            _dateTimeProvider,
            p.Semester,
            p.LessonFilter,
            config,
            lessonChanges,
            cancellationToken);
        var boundAttendance = AttendanceScheduleBinder.Bind(
            p.Attendance,
            _schedule,
            timeline,
            config.LabMerges,
            p.Diagnostics);

        var courseLinks = (await p.Navigator.GetCourses(p.Semester))
            .ToArray();
        var coverage = p.Diagnostics is null
            ? null
            : new RegistryTargetCoverage(
                _schedule,
                ExpectedTargets(),
                p.Diagnostics);
        coverage?.ReportMissingCourses(courseLinks.Select(link => link.CourseId)
            .ToHashSet());
        foreach (var courseAssignments in courseLinks.GroupBy(link => link.CourseId))
        {
            // Discover every assignment for this canonical course before routing or submitting.
            var courseLink = courseAssignments.First();
            var destinations = new List<RegistryLessonDestination>();
            var visited = new HashSet<Uri>();
            foreach (var assignment in courseAssignments)
            {
                foreach (var group in await p.Navigator.GetGroups(assignment))
                {
                    cancellationToken.ThrowIfCancellationRequested();
                    if (!visited.Add(group.Uri))
                    {
                        continue;
                    }

                    var filter = new LessonSearchFilter(
                        courseLink.CourseId,
                        group.Groups,
                        group.GroupPartition);
                    var parameters = new LessonMatchParams(
                        filter,
                        _lookup,
                        _schedule);
                    var candidates = RegistryLessonRouting.Candidates(config, parameters);
                    var validity = p.LessonFilter.Filter(new(
                        filter,
                        _schedule,
                        candidates.Lessons));
                    if (validity.Decision == LessonValidityDecision.Error)
                    {
                        _errorHandler.LessonsDecidedErroneous(new ErroneousLesson(validity.ErrorContext));
                        p.Diagnostics?.ReportRegistryAssignmentMismatch(
                            course: _schedule.Get(courseLink.CourseId).FullName,
                            @group: group.Groups.Value.ToString(_schedule));
                        continue;
                    }
                    if (validity.Decision == LessonValidityDecision.Skip)
                    {
                        continue;
                    }

                    destinations.Add(new(Group: group, Selection: candidates));
                }
            }

            var routed = RegistryLessonRouting.Prioritize(
                _schedule,
                destinations,
                p.Diagnostics,
                out var hasUnresolvedAudience);
            var studentCoverage = new RegistryStudentCoverage(boundAttendance, config.StudentNames);
            var studentCoverageComplete = !hasUnresolvedAudience;
            foreach (var destination in destinations)
            {
                cancellationToken.ThrowIfCancellationRequested();
                var group = destination.Group;
                var selection = destination.Selection;
                var filter = new LessonSearchFilter(
                    courseLink.CourseId,
                    group.Groups,
                    group.GroupPartition);
                var audiences = routed[group.Uri];
                var lessons = selection.Lessons.Where(audiences.ContainsKey)
                    .ToList();
                if (lessons.Count == 0)
                {
                    if (selection.Lessons.Count == 0)
                    {
                        p.Diagnostics?.ReportRegistryPartitionMismatch(
                            course: _schedule.Get(courseLink.CourseId).FullName,
                            @group: group.Groups.Value.ToString(_schedule),
                            partition: group.GroupPartition);
                    }

                    continue;
                }
                var matchedGroupPartition = selection.AttendancePartition;

                var (scanResult, addLessonUri) = await QueryExistingLessonInstancesOfGroup(group.Uri);
                if (scanResult.Students.Length == 0)
                {
                    p.Diagnostics?.ReportEmptyRegistryRoster(
                        course: _schedule.Get(courseLink.CourseId).FullName,
                        @group: group.Groups.Value.ToString(_schedule));
                }

                foreach (var lessonId in lessons)
                {
                    var lesson = _schedule.Get(lessonId).Lesson;
                    foreach (var parent in audiences[lessonId])
                    {
                        coverage?.CoverLesson(
                            lessonId,
                            parent,
                            ProjectPartition(lesson, parent),
                            config.GroupMatchRules);
                    }
                }

                LessonWithDate[] datedLessons;
                try
                {
                    datedLessons = timeline.GetSorted(lessons);
                }
                catch (MissingSemesterDateRangeException)
                {
                    studentCoverageComplete = false;
                    p.Diagnostics?.ReportMissingScheduleDates(
                        course: _schedule.Get(courseLink.CourseId).FullName,
                        @group: group.Groups.Value.ToString(_schedule));
                    continue;
                }
                using var lessonsWithTimes = datedLessons.ToRentedBuffer();

                var remapHelpers =
                    new Dictionary<(LessonType Type, GroupPartitionKey Partition, LessonGroups Audience),
                        StudentNameRemapHelper>();
                var attendanceIndexes =
                    new Dictionary<(LessonType Type, GroupPartitionKey Partition, LessonGroups Audience), int>();
                using var outputBuffer = new RentedBuffer<LessonInstance>(lessonsWithTimes.Len);
                var outputBuilder = outputBuffer.Builder();
                foreach (ref var x in lessonsWithTimes.Span)
                {
                    var lesson = _schedule.Get(x.LessonId).Lesson;
                    var key = (lesson.Type, Partition: AttendancePartition(lesson),
                        Audience: audiences[x.LessonId].Ordered());
                    if (remapHelpers.ContainsKey(key))
                    {
                        continue;
                    }

                    var studentNames = boundAttendance.StudentNames(new StudentsLookupKey(
                        courseId: courseLink.CourseId,
                        groups: key.Audience,
                        groupPartition: key.Partition,
                        lessonType: key.Type));

                    if (p.HasAttendanceSources && studentNames.Count == 0)
                    {
                        p.Diagnostics?.ReportMissingAttendanceSheet(
                            course: _schedule.Get(courseLink.CourseId).FullName,
                            @group: group.Groups.Value.ToString(_schedule),
                            lessonType: key.Type,
                            partition: key.Partition);
                    }

                    remapHelpers[key] = StudentNameRemapHelper.Create(
                        scanResult.Students,
                        studentNames,
                        [],
                        config.StudentNames);
                }

                if (p.HasAttendanceSources)
                {
                    if (remapHelpers.Count != 0)
                    {
                        var membershipKeys = selection.Lessons.Select(id =>
                        {
                            StudentsLookupKey AttendanceKey()
                            {
                                var lesson = _schedule.Get(id).Lesson;
                                var audience = new LessonGroups();
                                foreach (var parent in lesson.Groups.Where(group.Groups.Value.Contains))
                                {
                                    audience.Add(parent);
                                }

                                return new StudentsLookupKey(
                                    audience.Ordered(),
                                    AttendancePartition(lesson),
                                    courseLink.CourseId,
                                    lesson.Type);
                            }

                            return AttendanceKey();
                        });
                        studentCoverage.Observe(
                            scanResult.Students,
                            routedKeys: remapHelpers.Keys.Select(key =>
                                new StudentsLookupKey(
                                    key.Audience,
                                    key.Partition,
                                    courseLink.CourseId,
                                    key.Type)),
                            membershipKeys: membershipKeys);
                    }
                }

                GroupPartitionKey AttendancePartition(LessonData lesson)
                {
                    return RegistryLessonRouting.ProjectPartition(
                        config,
                        _schedule,
                        lesson);
                }

                ProcessAll(ref outputBuilder);

                [SuppressMessage(category: "ReSharper", checkId: "AccessToDisposedClosure")]
                void ProcessAll(ref SpanBuilder<LessonInstance> outputBuilder)
                {
                    var sp = lessonsWithTimes.Span;
                    for (int i = 0; i < sp.Length; i++)
                    {
                        var l = _schedule.Get(sp[i].LessonId);
                        var dbLessonType = l.Lesson.Type;
                        var attendanceKey = (Type: dbLessonType, Partition: AttendancePartition(l.Lesson),
                            Audience: audiences[sp[i].LessonId].Ordered());
                        var attendanceIndex = attendanceIndexes.GetValueOrDefault(attendanceKey);

                        var registryLessonType = dbLessonType;
                        if (dbLessonType == LessonType.Prelegere)
                        {
                            registryLessonType = LessonType.Curs;
                        }

                        var lessonInstance = MapLesson(
                            x: sp[i],
                            dbLessonType: dbLessonType,
                            registryLessonType: registryLessonType,
                            attendanceIndex: attendanceIndex,
                            remapHelper: remapHelpers[attendanceKey]);
                        outputBuilder.Add(lessonInstance);

                        attendanceIndexes[attendanceKey] = attendanceIndex + 1;
                    }
                }

                [SuppressMessage(category: "ReSharper", checkId: "AccessToDisposedClosure")]
                LessonInstance MapLesson(
                    in LessonWithDate x,
                    LessonType dbLessonType,
                    LessonType registryLessonType,
                    int attendanceIndex,
                    StudentNameRemapHelper remapHelper)
                {
                    var lesson = _schedule.Get(x.LessonId);
                    var courseId = lesson.Lesson.Course;

                    var orderedGroups = audiences[x.LessonId].Ordered();
                    var groupPartition = AttendancePartition(lesson.Lesson);
                    var key = new AttendanceLookupKey(
                        groups: new FoundGroups
                        {
                            Value = orderedGroups,
                            IsWildcard = false,
                        },
                        groupPartition: groupPartition,
                        courseId: courseId,
                        lessonType: dbLessonType,
                        dayIndex: attendanceIndex,
                        dateTime: x.DateTime);
                    var attendance = boundAttendance.Get(key with
                    {
                        ActiveGroups = key.Groups.Value,
                    });

                    var attendanceForHtml = remapHelper.RemapToHtml(attendance.AsArray());
                    UpdateAttendanceForRegistry(attendanceForHtml, scanResult.Students);


                    return new LessonInstance
                    {
                        DateTime = x.DateTime,
                        LessonId = x.LessonId,
                        Attendance = attendanceForHtml,
                        Topic = null,
                        RegistryLessonType = registryLessonType,
                    };
                }

                LessonGroups TopicGroups(LessonInstance lesson) => audiences[lesson.LessonId].Ordered();
                var knownScopes = destinations.SelectMany(candidate =>
                    {
                        var lessonScopes = candidate.Selection.Lessons.Select(id =>
                            RegistryTopicScope.Format(
                                _schedule,
                                _schedule.Get(id).Lesson.Groups,
                                RegistryLessonRouting.ProjectPartition(
                                    config,
                                    _schedule,
                                    _schedule.Get(id).Lesson)));
                        return lessonScopes;
                    })
                    .Concat(destinations.SelectMany(candidate =>
                    {
                        var lessonScopes = routed[candidate.Group.Uri].Select(entry =>
                        {
                            var lessonData = _schedule.Get(entry.Key).Lesson;
                            var partition = RegistryLessonRouting.ProjectPartition(
                                config,
                                _schedule,
                                lessonData);
                            return RegistryTopicScope.Format(
                                _schedule,
                                entry.Value,
                                partition);
                        });
                        return lessonScopes;
                    }))
                    .Concat(destinations.SelectMany(candidate =>
                    {
                        var lessonScopes = candidate.Selection.Lessons.Select(id =>
                            RegistryTopicScope.Format(
                                _schedule,
                                _schedule.Get(id).Lesson.Groups,
                                _schedule.Get(id).Lesson.GroupPartitionKey));
                        return lessonScopes;
                    }))
                    .Distinct(StringComparer.OrdinalIgnoreCase)
                    .ToArray();

                bool RequiresScopeLabels()
                {
                    if (group.Groups.IsWildcard)
                    {
                        return true;
                    }

                    if (group.Groups.IsCombined)
                    {
                        return true;
                    }

                    if (!group.Groups.Value.IsSingleGroup)
                    {
                        return true;
                    }

                    bool HasMismatchedLabPartition(AnyLessonId id)
                    {
                        var lesson = _schedule.Get(id).Lesson;
                        if (lesson.Type != LessonType.Lab)
                        {
                            return false;
                        }

                        if (AttendancePartition(lesson) != group.GroupPartition)
                        {
                            return true;
                        }

                        return false;
                    }

                    if (lessons.Any(HasMismatchedLabPartition))
                    {
                        return true;
                    }

                    return false;
                }

                var labelScopes = RequiresScopeLabels();
                var rawLocalInstances = outputBuilder.Complete()
                    .ToArray();

                string MemberScope(LessonInstance local)
                {
                    if (local.RegistryLessonType == LessonType.Curs)
                    {
                        Func<AnyLessonId, bool>? isCoOccurring = lessonChanges.Count > 0
                            ? candidateId => timeline.HasOccurrenceAt(candidateId, local.DateTime)
                            : null;
                        return RegistryLectureAudience.Format(
                            _schedule,
                            local.LessonId,
                            destinationGroups: group.Groups.Value,
                            isCoOccurring: isCoOccurring);
                    }

                    var topicGroups = TopicGroups(local);
                    var lesson = _schedule.Get(local.LessonId).Lesson;
                    var partition = AttendancePartition(lesson);
                    return RegistryTopicScope.Format(
                        _schedule,
                        topicGroups,
                        partition);
                }

                PhysicalSessionKey SessionKeyOf(LessonInstance local)
                {
                    var lesson = _schedule.Get(local.LessonId).Lesson;
                    var mergeSubGroup = SharedLessonSession.IsMergeableSubGroup(lesson.SubGroup)
                        ? SubGroup.All
                        : lesson.SubGroup;
                    var teachersKey = string.Join(',', lesson.Teachers.Select(id => id.Id));
                    return new PhysicalSessionKey(
                        DateTime: local.DateTime,
                        RegistryLessonType: local.RegistryLessonType,
                        Course: lesson.Course,
                        Room: lesson.Room,
                        Alternative: lesson.Alternative,
                        MergeSubGroupKey: mergeSubGroup,
                        TeachersKey: teachersKey);
                }

                // Lessons landing at the same spacetime coordinate in the same registry table
                // (both Curs and Lab) represent one physical session and must be merged.
                var sessionMetadata = new Dictionary<SessionInstanceKey, MergedSessionMetadata>();
                var mergedInstances = new List<LessonInstance>();
                foreach (var session in rawLocalInstances.GroupBy(SessionKeyOf))
                {
                    var orderedMembers = session
                        .OrderBy(MemberScope, StringComparer.Ordinal)
                        .ThenBy(member => member.LessonId.Regularity)
                        .ThenBy(member => member.LessonId.Id)
                        .ToArray();
                    var representative = orderedMembers[0];

                    string mergedScope;
                    if (orderedMembers.Length == 1)
                    {
                        mergedScope = MemberScope(representative);
                    }
                    else
                    {
                        var scopeParts = new List<string>();
                        foreach (var member in orderedMembers)
                        {
                            var memberScope = MemberScope(member);
                            foreach (var token in memberScope.Split(
                                         ", ",
                                         StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
                            {
                                scopeParts.Add(token);
                            }
                        }

                        mergedScope = string.Join(
                            ", ",
                            scopeParts
                                .Distinct(StringComparer.OrdinalIgnoreCase)
                                .Order(StringComparer.Ordinal));
                    }

                    var memberIds = orderedMembers
                        .Select(member => member.LessonId)
                        .Distinct()
                        .ToImmutableArray();
                    sessionMetadata[new SessionInstanceKey(representative.DateTime, representative.LessonId)] =
                        new MergedSessionMetadata(
                            Scope: mergedScope,
                            MemberLessonIds: memberIds);

                    mergedInstances.Add(representative with
                    {
                        Attendance = MergeSessionAttendance(orderedMembers),
                    });
                }

                string Scope(LessonInstance local)
                {
                    if (sessionMetadata.TryGetValue(
                            new SessionInstanceKey(local.DateTime, local.LessonId),
                            out var metadata))
                    {
                        return metadata.Scope;
                    }

                    return MemberScope(local);
                }

                ImmutableArray<AnyLessonId> SessionMembers(LessonInstance local)
                {
                    if (sessionMetadata.TryGetValue(
                            new SessionInstanceKey(local.DateTime, local.LessonId),
                            out var metadata))
                    {
                        return metadata.MemberLessonIds;
                    }

                    return [local.LessonId];
                }

                var localInstances = mergedInstances
                    .OrderBy(local => local.DateTime)
                    .ThenBy(local => local.RegistryLessonType)
                    .ThenBy(Scope, StringComparer.Ordinal)
                    .ToArray();

                knownScopes = knownScopes
                    .Concat(rawLocalInstances.Select(MemberScope))
                    .Concat(localInstances.Select(Scope))
                    .Distinct(StringComparer.OrdinalIgnoreCase)
                    .ToArray();

                string? ResolveScope(RemoteLessonInstance remote, string oldScope)
                {
                    var matchingType = localInstances.Where(local => remote.LessonType == LessonType.Unspecified
                            || local.RegistryLessonType == remote.LessonType)
                        .ToArray();
                    var direct = matchingType.Where(local =>
                    {
                        string a = Scope(local);
                        string b = oldScope;
                        var comparisonType = StringComparison.OrdinalIgnoreCase;
                        bool equals = string.Equals(
                            a,
                            b,
                            comparisonType);
                        return equals;
                    });
                    if (direct.Any())
                    {
                        return Scope(direct.First());
                    }

                    bool MatchesLegacyMemberScope(LessonInstance local)
                    {
                        foreach (var memberId in SessionMembers(local))
                        {
                            var memberLesson = _schedule.Get(memberId).Lesson;
                            var projectedScope = RegistryTopicScope.Format(
                                _schedule,
                                memberLesson.Groups,
                                AttendancePartition(memberLesson));
                            if (string.Equals(projectedScope, oldScope, StringComparison.OrdinalIgnoreCase))
                            {
                                return true;
                            }

                            var rawScope = RegistryTopicScope.Format(
                                _schedule,
                                memberLesson.Groups,
                                memberLesson.GroupPartitionKey);
                            if (string.Equals(rawScope, oldScope, StringComparison.OrdinalIgnoreCase))
                            {
                                return true;
                            }
                        }

                        return false;
                    }

                    var migrated = matchingType.Where(MatchesLegacyMemberScope)
                        .ToArray();
                    var atTime = migrated.Where(local => local.DateTime == remote.DateTime)
                        .ToArray();
                    var matchingLessons = atTime.Length == 0
                        ? migrated
                        : atTime;

                    var scopes = matchingLessons.Select(Scope)
                        .Distinct()
                        .ToArray();
                    if (scopes.Length != 1)
                    {
                        return null;
                    }

                    return scopes[0];
                }

                var movedLessons = selection.Lessons.Except(lessons)
                    .ToList();
                var movedTimesByType = new HashSet<MovedLessonTimeKey>();
                var movedDatesAnyType = new HashSet<DateTime>();
                if (movedLessons.Count != 0)
                {
                    LessonWithDate[] movedOccurrences;
                    try
                    {
                        movedOccurrences = timeline.GetOriginalAndEffective(movedLessons);
                    }
                    catch (MissingSemesterDateRangeException)
                    {
                        studentCoverageComplete = false;
                        p.Diagnostics?.ReportMissingScheduleDates(
                            course: _schedule.Get(courseLink.CourseId).FullName,
                            @group: group.Groups.Value.ToString(_schedule));
                        continue;
                    }

                    foreach (var moved in movedOccurrences)
                    {
                        var movedLesson = _schedule.Get(moved.LessonId).Lesson;
                        var movedType = SharedLessonSession.NormalizeRegistryType(movedLesson.Type);
                        movedTimesByType.Add(new MovedLessonTimeKey(moved.DateTime, movedType));
                        movedDatesAnyType.Add(moved.DateTime);
                    }
                }

                bool HasSuppressedLectureWithoutLocalLecture()
                {
                    bool hasSuppressedLecture = movedLessons.Any(id =>
                        SharedLessonSession.NormalizeRegistryType(_schedule.Get(id).Lesson.Type) == LessonType.Curs);
                    if (!hasSuppressedLecture)
                    {
                        return false;
                    }

                    if (localInstances.All(local => local.RegistryLessonType != LessonType.Curs))
                    {
                        return true;
                    }

                    return false;
                }

                var protectAllRemoteLectures = HasSuppressedLectureWithoutLocalLecture();

                bool IsIncludedInReconciliation(RemoteLessonInstance remote)
                {
                    if (RegistryTopicScope.TrySplit(
                            topic: remote.Topic,
                            knownScopes,
                            baseTopic: out _,
                            scope: out var scope))
                    {
                        if (ResolveScope(remote, scope!) is not null)
                        {
                            return true;
                        }

                        return false;
                    }

                    if (protectAllRemoteLectures && remote.LessonType == LessonType.Curs)
                    {
                        return false;
                    }

                    bool MatchesMovedLesson()
                    {
                        if (remote.LessonType == LessonType.Unspecified)
                        {
                            if (movedDatesAnyType.Contains(remote.DateTime))
                            {
                                return true;
                            }

                            return false;
                        }

                        var key = new MovedLessonTimeKey(remote.DateTime, remote.LessonType);
                        if (movedTimesByType.Contains(key))
                        {
                            return true;
                        }

                        return false;
                    }

                    if (!MatchesMovedLesson())
                    {
                        return true;
                    }

                    bool MatchesLocalLessonTimeAndType(LessonInstance local)
                    {
                        if (local.DateTime != remote.DateTime)
                        {
                            return false;
                        }

                        if (remote.LessonType == LessonType.Unspecified)
                        {
                            // Only release an unspecified row on a moved timestamp when a local lesson
                            // of the same type as the moved lesson stays routed here (not a coincident lab).
                            var localKey = new MovedLessonTimeKey(local.DateTime, local.RegistryLessonType);
                            if (movedTimesByType.Contains(localKey))
                            {
                                return true;
                            }

                            return false;
                        }

                        if (local.RegistryLessonType == remote.LessonType)
                        {
                            return true;
                        }

                        return false;
                    }

                    if (localInstances.Any(MatchesLocalLessonTimeAndType))
                    {
                        return true;
                    }

                    return false;
                }

                // Exclude remote rows demonstrably routed to another destination (labs or lectures),
                // protecting their existing topics and attendance from deletion or cross-type overwrite.
                var remoteInstances = scanResult.Lessons.Where(IsIncludedInReconciliation)
                    .OrderBy(remote => remote.DateTime)
                    .ToArray();
                var unresolvedAssessments = new List<RemoteLessonInstance>();
                var inferredTypes = new Dictionary<Uri, LessonType>();
                var owners = RegistryScopeReconciliation.Assign(
                    _schedule,
                    localInstances,
                    remoteInstances,
                    knownScopes,
                    Scope,
                    config.EquationCommandsDerivation,
                    unresolvedAssessments.Add,
                    ResolveScope,
                    inferredTypes);
                foreach (var assessment in unresolvedAssessments)
                {
                    p.Diagnostics?.ReportAmbiguousRegistryAssessment(
                        course: _schedule.Get(courseLink.CourseId).FullName,
                        @group: group.Groups.Value.ToString(_schedule),
                        date: assessment.DateTime);
                }

                var arrangedLocal = new List<LessonInstance>();
                var equationCommands = new List<LessonEquationCommand>();
                var consumedRemote = new HashSet<Uri>();
                AudienceTopicBucketKey TopicBucketOf(LessonInstance local)
                {
                    var groups = TopicGroups(local);
                    var lesson = _schedule.Get(local.LessonId).Lesson;
                    var partition = AttendancePartition(lesson);
                    return new AudienceTopicBucketKey(Groups: groups, Partition: partition);
                }

                bool MemberParticipatesIn(LessonInstance local, AudienceTopicBucketKey memberKey)
                {
                    foreach (var memberId in SessionMembers(local))
                    {
                        var memberLesson = _schedule.Get(memberId).Lesson;
                        var key = new AudienceTopicBucketKey(
                            Groups: audiences[memberId].Ordered(),
                            Partition: AttendancePartition(memberLesson));
                        if (key == memberKey)
                        {
                            return true;
                        }
                    }

                    return false;
                }

                IReadOnlyList<RegistryAssessmentRule> FindRulesForMember(AudienceTopicBucketKey memberKey)
                {
                    if (memberKey.Groups.IsSingleGroup)
                    {
                        return RegistryAssessments.Find(
                            config.Assessments,
                            _schedule,
                            courseLink.CourseId,
                            memberKey.Groups,
                            memberKey.Partition);
                    }

                    var combined = new List<RegistryAssessmentRule>();
                    foreach (var parent in memberKey.Groups)
                    {
                        var singleParent = new LessonGroups { parent };
                        var parentRules = RegistryAssessments.Find(
                            config.Assessments,
                            _schedule,
                            courseLink.CourseId,
                            in singleParent,
                            memberKey.Partition);
                        combined.AddRange(parentRules);
                    }

                    return combined;
                }

                var allBuckets = localInstances.GroupBy(TopicBucketOf)
                    .ToArray();
                var allBucketKeys = allBuckets
                    .Select(bucket => bucket.Key)
                    .ToHashSet();
                var orphanedMemberValidationOwner = new Dictionary<AudienceTopicBucketKey, AudienceTopicBucketKey>();
                foreach (var bucket in allBuckets)
                {
                    foreach (var lesson in bucket)
                    {
                        foreach (var memberId in SessionMembers(lesson))
                        {
                            var memberLesson = _schedule.Get(memberId).Lesson;
                            var memberGroups = audiences[memberId].Ordered();
                            var memberPartition = AttendancePartition(memberLesson);
                            var memberKey = new AudienceTopicBucketKey(
                                Groups: memberGroups,
                                Partition: memberPartition);
                            if (!allBucketKeys.Contains(memberKey))
                            {
                                orphanedMemberValidationOwner.TryAdd(memberKey, bucket.Key);
                            }
                        }
                    }
                }

                bool OwnsUnscheduledAssessmentValidation(
                    AudienceTopicBucketKey memberKey,
                    AudienceTopicBucketKey bucketKey)
                {
                    if (memberKey == bucketKey)
                    {
                        return true;
                    }

                    if (orphanedMemberValidationOwner.TryGetValue(key: memberKey, value: out var ownerBucket))
                    {
                        if (ownerBucket == bucketKey)
                        {
                            return true;
                        }
                    }

                    return false;
                }

                bool TryResolveBucketAssessmentRules(
                    AudienceTopicBucketKey bucketKey,
                    LessonInstance[] bucketLocal,
                    out RegistryAssessmentRule[] resolvedRules)
                {
                    var memberKeys = new HashSet<AudienceTopicBucketKey> { bucketKey };
                    foreach (var lesson in bucketLocal)
                    {
                        foreach (var memberId in SessionMembers(lesson))
                        {
                            var memberLesson = _schedule.Get(memberId).Lesson;
                            var memberGroups = audiences[memberId].Ordered();
                            var memberPartition = AttendancePartition(memberLesson);
                            var memberKey = new AudienceTopicBucketKey(
                                Groups: memberGroups,
                                Partition: memberPartition);
                            memberKeys.Add(memberKey);
                        }
                    }

                    var candidatesByType = new Dictionary<LessonType, List<RegistryAssessmentRule>>();
                    foreach (var memberKey in memberKeys)
                    {
                        foreach (var rule in FindRulesForMember(memberKey))
                        {
                            bool HasMatchingSessionInBucket()
                            {
                                foreach (var lesson in bucketLocal)
                                {
                                    if (lesson.RegistryLessonType != rule.LessonType)
                                    {
                                        continue;
                                    }

                                    if (MemberParticipatesIn(lesson, memberKey))
                                    {
                                        return true;
                                    }
                                }

                                return false;
                            }

                            if (!HasMatchingSessionInBucket())
                            {
                                continue;
                            }

                            var applicableDates = new List<DateOnly>();
                            foreach (var date in rule.Dates)
                            {
                                bool HasMemberSessionOnDate(LessonInstance[] scopeLessons)
                                {
                                    foreach (var lesson in scopeLessons)
                                    {
                                        if (lesson.RegistryLessonType != rule.LessonType)
                                        {
                                            continue;
                                        }

                                        if (DateOnly.FromDateTime(lesson.DateTime) != date)
                                        {
                                            continue;
                                        }

                                        if (MemberParticipatesIn(lesson, memberKey))
                                        {
                                            return true;
                                        }
                                    }

                                    return false;
                                }

                                if (HasMemberSessionOnDate(bucketLocal))
                                {
                                    applicableDates.Add(date);
                                    continue;
                                }

                                if (!HasMemberSessionOnDate(localInstances)
                                    && OwnsUnscheduledAssessmentValidation(memberKey: memberKey, bucketKey: bucketKey))
                                {
                                    applicableDates.Add(date);
                                }
                            }

                            if (applicableDates.Count == 0)
                            {
                                continue;
                            }

                            if (!candidatesByType.TryGetValue(rule.LessonType, out var list))
                            {
                                list = [];
                                candidatesByType[rule.LessonType] = list;
                            }

                            list.Add(new RegistryAssessmentRule
                            {
                                Course = rule.Course,
                                Group = rule.Group,
                                LessonType = rule.LessonType,
                                SubGroup = rule.SubGroup,
                                Specialization = rule.Specialization,
                                Alternative = rule.Alternative,
                                Dates = applicableDates,
                            });
                        }
                    }

                    var resolved = new List<RegistryAssessmentRule>();
                    foreach (var pair in candidatesByType)
                    {
                        var distinctByDates = new List<RegistryAssessmentRule>();
                        foreach (var candidate in pair.Value)
                        {
                            var sortedDates = candidate.Dates.Order()
                                .ToArray();
                            bool alreadyPresent = distinctByDates.Any(existing =>
                                existing.Dates.Order()
                                    .SequenceEqual(sortedDates));
                            if (!alreadyPresent)
                            {
                                distinctByDates.Add(candidate);
                            }
                        }

                        if (distinctByDates.Count > 1)
                        {
                            var conflictLesson = bucketLocal.First(lesson => lesson.RegistryLessonType == pair.Key);
                            p.Diagnostics?.ReportAmbiguousRegistryAssessment(
                                course: _schedule.Get(courseLink.CourseId).FullName,
                                @group: group.Groups.Value.ToString(_schedule),
                                date: conflictLesson.DateTime);
                            resolvedRules = [];
                            return false;
                        }

                        resolved.Add(distinctByDates[0]);
                    }

                    resolvedRules = resolved.ToArray();
                    return true;
                }

                var preparedBuckets = new List<PreparedAudienceBucket>();
                var reservedSessions = new HashSet<SessionInstanceKey>();
                foreach (var audience in allBuckets)
                {
                    var bucketScopes = audience.Select(Scope)
                        .ToHashSet(StringComparer.OrdinalIgnoreCase);
                    var remote = remoteInstances.Where(existing =>
                        {
                            if (!owners.TryGetValue(existing.ViewUri, out var owner))
                            {
                                return false;
                            }
                            if (!bucketScopes.Contains(owner))
                            {
                                return false;
                            }

                            if (!consumedRemote.Contains(existing.ViewUri))
                            {
                                return true;
                            }

                            return false;
                        })
                        .ToArray();
                    foreach (var existing in remote)
                    {
                        consumedRemote.Add(existing.ViewUri);
                    }

                    bool HasUnresolvedAssessmentConflict()
                    {
                        foreach (var assessment in unresolvedAssessments)
                        {
                            foreach (var lesson in audience)
                            {
                                if (assessment.DateTime.Date != lesson.DateTime.Date)
                                {
                                    continue;
                                }

                                if (assessment.LessonType == LessonType.Unspecified
                                    || assessment.LessonType == lesson.RegistryLessonType)
                                {
                                    return true;
                                }
                            }
                        }

                        return false;
                    }

                    if (HasUnresolvedAssessmentConflict())
                    {
                        continue;
                    }

                    var local = audience.ToArray();
                    if (!TryResolveBucketAssessmentRules(audience.Key, local, out var assessmentRules))
                    {
                        continue;
                    }

                    var reservation = RegistryAssessments.Reserve(local, remote, assessmentRules);
                    foreach (var reservedIndex in reservation.Reserved.Keys)
                    {
                        var reservedLesson = local[reservedIndex];
                        reservedSessions.Add(new SessionInstanceKey(
                            reservedLesson.DateTime,
                            reservedLesson.LessonId));
                    }

                    preparedBuckets.Add(new PreparedAudienceBucket(
                        Local: local,
                        Remote: remote,
                        Reservation: reservation));
                }

                var memberTopicIndexes = new Dictionary<MemberTopicSequenceKey, int>();
                var sessionMemberTopicIndexes = new Dictionary<SessionMemberTopicKey, int>();
                var allPreparedSessions = preparedBuckets
                    .SelectMany(bucket => bucket.Local)
                    .OrderBy(lesson => lesson.DateTime)
                    .ThenBy(lesson => lesson.RegistryLessonType)
                    .ThenBy(Scope, StringComparer.Ordinal)
                    .ToArray();
                foreach (var lesson in allPreparedSessions)
                {
                    var sessionKey = new SessionInstanceKey(lesson.DateTime, lesson.LessonId);
                    if (reservedSessions.Contains(sessionKey))
                    {
                        continue;
                    }

                    var advancedKeys = new HashSet<MemberTopicSequenceKey>();
                    foreach (var memberId in SessionMembers(lesson))
                    {
                        var memberLesson = _schedule.Get(memberId).Lesson;
                        var seqKey = new MemberTopicSequenceKey(
                            SourceType: memberLesson.Type,
                            Groups: audiences[memberId].Ordered(),
                            Partition: AttendancePartition(memberLesson));
                        int nextIndex = memberTopicIndexes.GetValueOrDefault(seqKey);
                        sessionMemberTopicIndexes[new SessionMemberTopicKey(sessionKey, memberId)] = nextIndex;
                        advancedKeys.Add(seqKey);
                    }

                    foreach (var seqKey in advancedKeys)
                    {
                        memberTopicIndexes[seqKey] = memberTopicIndexes.GetValueOrDefault(seqKey) + 1;
                    }
                }

                string? ResolveSessionTopic(LessonInstance lesson, int fallbackTopicIndex)
                {
                    var sessionKey = new SessionInstanceKey(lesson.DateTime, lesson.LessonId);
                    foreach (var memberId in SessionMembers(lesson))
                    {
                        var memberLesson = _schedule.Get(memberId).Lesson;
                        var memberGroups = audiences[memberId].Ordered();
                        var memberPartition = AttendancePartition(memberLesson);
                        int topicIndex = sessionMemberTopicIndexes.TryGetValue(
                            new SessionMemberTopicKey(sessionKey, memberId),
                            out int resolvedIndex)
                            ? resolvedIndex
                            : fallbackTopicIndex;
                        var memberTopic = p.LessonTopics.Get(new AttendanceLookupKey(
                            groups: new FoundGroups
                            {
                                Value = memberGroups,
                                IsWildcard = false,
                            },
                            groupPartition: memberPartition,
                            courseId: courseLink.CourseId,
                            lessonType: memberLesson.Type,
                            dayIndex: topicIndex,
                            dateTime: lesson.DateTime));
                        if (memberTopic is not null)
                        {
                            return memberTopic;
                        }
                    }

                    return null;
                }

                foreach (var bucket in preparedBuckets)
                {
                    var arrangedAudience = RegistryAssessments.AssignRegularTopics(
                        bucket.Local,
                        bucket.Reservation,
                        ResolveSessionTopic,
                        TopicGroups);
                    var labelledLocal = arrangedAudience.Local.Select(lesson =>
                        {
                            if (labelScopes)
                            {
                                return lesson with
                                {
                                    Topic = RegistryTopicScope.Append(
                                        topic: lesson.Topic,
                                        scope: Scope(lesson),
                                        knownScopes),
                                };
                            }

                            return lesson;
                        })
                        .ToArray();
                    arrangedLocal.AddRange(labelledLocal);
                    var list = equationCommands;
                    var collection =
                        RegistryScopeReconciliation.Derive(
                            _schedule,
                            labelledLocal,
                            arrangedAudience.Remote,
                            owners,
                            Scope,
                            config.EquationCommandsDerivation,
                            inferredTypes);
                    list.AddRange(collection);
                }
                // Unowned ordinary extras retain the configured policy; assessments are protected.
                equationCommands.AddRange(remoteInstances.Where(remote => !consumedRemote.Contains(remote.ViewUri)
                        && !RegistryAssessmentTopics.IsAssessment(remote.Topic))
                    .Select(LessonEquationCommand.Delete));
                var missingTopics = arrangedLocal.Count(lesson => string.IsNullOrWhiteSpace(lesson.Topic));
                if (missingTopics != 0)
                {
                    p.Diagnostics?.ReportMissingLessonTopics(
                        course: _schedule.Get(courseLink.CourseId).FullName,
                        @group: group.Groups.Value.ToString(_schedule),
                        count: missingTopics,
                        partition: matchedGroupPartition);
                }

                var actions = new List<RegistrySyncAction>();
                foreach (var command in equationCommands)
                {
                    cancellationToken.ThrowIfCancellationRequested();
                    if (config.CommandProcessingConfig.HasLog(command.Type)
                        || config.CommandProcessingConfig.HasDryRun(command.Type))
                    {
                        DateTime ReportedLessonDate()
                        {
                            if (command.HasAll)
                            {
                                return command.Local.DateTime;
                            }
                            return command.Remote.DateTime;
                        }

                        var commandName = command.Type.ToString();
                        var dateTime = ReportedLessonDate();
                        var dateString = dateTime.ToString("dd.MM.yy");
                        var lessonName = _schedule.Get(courseLink.CourseId).FullName;
                        var groupName = group.Groups.Value.ToString(_schedule);
                        LessonType lessonType;
                        if (command.HasAll)
                        {
                            lessonType = _schedule.Get(command.Local.LessonId).Lesson.Type;
                        }
                        else
                        {
                            lessonType = command.Remote.LessonType;
                        }
                        LogCommandBeforeExecution(
                            CommandName: commandName,
                            DateString: dateString,
                            LessonName: lessonName,
                            GroupName: groupName,
                            lessonType);
                    }
                    var date = command.HasAll ? command.Local.DateTime : command.Remote.DateTime;

                    bool IsProcessingEnabled()
                    {
                        if (!config.CommandProcessingConfig.HasProcess(command.Type))
                        {
                            return false;
                        }

                        if (!config.CommandProcessingConfig.HasDryRun(command.Type))
                        {
                            return true;
                        }

                        return false;
                    }

                    var enabled = explicitApply || IsProcessingEnabled();
                    string? omission = enabled ? null : "Disabled by configured processing flags.";
                    if (command.Type == LessonEquationCommandType.Delete)
                    {
                        var policy = _errorHandler.ExtraLessonInstanceFound(date);
                        if (policy != ExtraLessonInstanceAction.Delete)
                        {
                            enabled = false;
                            omission = policy == ExtraLessonInstanceAction.LeaveAlone
                                ? "Extra lesson left alone by configured policy."
                                : "DeleteWithoutDataLoss is unsupported; extra lesson omitted.";
                        }
                    }
                    var captured = command;

                    string? ReportedLessonTopic()
                    {
                        if (command.HasAll)
                        {
                            return command.Local.Topic;
                        }
                        return command.Remote.Topic;
                    }

                    int? ReportedAttendanceCount()
                    {
                        if (command.HasAll)
                        {
                            return command.Local.Attendance?.Length;
                        }
                        return command.Remote.Attendance.Length;
                    }

                    var actionKind = command.Type switch
                    {
                        LessonEquationCommandType.Create => RegistrySyncActionKind.Create,
                        LessonEquationCommandType.Update => RegistrySyncActionKind.Update,
                        LessonEquationCommandType.Delete => RegistrySyncActionKind.Delete,
                        _ => throw new ArgumentOutOfRangeException(
                            nameof(command.Type),
                            command.Type,
                            null),
                    };

                    var courseName = _schedule.Get(courseLink.CourseId).FullName;
                    var groupNames = group.Groups.Value.ToString(_schedule);
                    var topic = ReportedLessonTopic();
                    var attendanceCount = ReportedAttendanceCount();
                    actions.Add(new(
                        kind: actionKind,
                        destination: group.Uri.ToString(),
                        course: courseName,
                        groups: groupNames,
                        date,
                        topic: topic,
                        attendanceCount,
                        enabled,
                        omission: omission,
                        async token =>
                        {
                            token.ThrowIfCancellationRequested();
                            await RegistryActionGuard.Run(onSubmissionStarted => HandleCommand(
                                    captured,
                                    addLessonUri,
                                    scanResult.Students,
                                    onSubmissionStarted)
                                .AsTask());
                        }));
                }
                if (!await onGroupPlanned(actions))
                {
                    return;
                }
            }

            if (p.HasAttendanceSources && studentCoverageComplete)
            {
                studentCoverage.Report(
                    _schedule,
                    courseLink.CourseId,
                    p.Diagnostics);
            }

            coverage?.ReportMissingGroups(courseLink.CourseId);
        }

        IEnumerable<RegistryExpectedTarget> ExpectedTargets()
        {
            foreach (var lesson in _schedule.EnumerateAllLessons())
            {
                cancellationToken.ThrowIfCancellationRequested();
                var ids = new List<AnyLessonId> { lesson.Id };
                var filter = new LessonSearchFilter(
                    lesson.Lesson.Course,
                    new FoundGroups
                    {
                        Value = lesson.Lesson.Groups,
                        IsWildcard = lesson.Lesson.Groups.Count > 1,
                    },
                    lesson.Lesson.GroupPartitionKey);
                var validity = p.LessonFilter.Filter(new(
                    filter,
                    _schedule,
                    ids));

                if (validity.Decision is LessonValidityDecision.Skip or LessonValidityDecision.Error || ids.Count == 0)
                {
                    continue;
                }

                bool hasDates;
                try
                {
                    hasDates = timeline.GetSorted(ids).Length > 0;
                }
                catch (MissingSemesterDateRangeException)
                {
                    p.Diagnostics?.ReportMissingScheduleDates(
                        course: _schedule.Get(lesson.Lesson.Course).FullName,
                        @group: lesson.Lesson.Groups.ToString(_schedule));
                    continue;
                }
                if (!hasDates)
                {
                    continue;
                }

                foreach (var parent in lesson.Lesson.Groups)
                {
                    yield return new(
                        lesson.Lesson.Course,
                        parent,
                        ProjectPartition(lesson.Lesson, parent));
                }
            }
        }

        GroupPartitionKey ProjectPartition(LessonData lesson, GroupId parent)
        {
            var isNotSingleGroupLab = lesson.Type != LessonType.Lab || !lesson.Groups.IsSingleGroup;

            if (isNotSingleGroupLab)
            {
                return lesson.GroupPartitionKey;
            }

            var merge = RegistryLabMerges.Find(
                config.LabMerges,
                _schedule,
                lesson.Course,
                new LessonGroups { parent },
                GroupPartitionKey.All);
            if (merge is not null)
            {
                return GroupPartitionKey.All;
            }

            return lesson.GroupPartitionKey;
        }

        async ValueTask HandleCommand(
            LessonEquationCommand command,
            Uri addLessonUri,
            HtmlStudent[] expectedStudents,
            Action markSubmission)
        {
            switch (command.Type)
            {
                case LessonEquationCommandType.Create:
                    {
                        await Create(command.Local);
                        break;
                    }
                case LessonEquationCommandType.Update:
                    {
                        await Update(
                            command.Remote.EditUri,
                            command.Local);
                        break;
                    }
                case LessonEquationCommandType.Delete:
                    {
                        await Delete(command.Remote.ViewUri, markSubmission);
                        break;
                    }
                default:
                    {
                        Debug.Fail("Unreachable");
                        break;
                    }
            }


            async Task Update(Uri editUri, LessonInstance lessonInstance)
            {
                await CreateOrUpdate1(
                    editUri,
                    lessonInstance,
                    expectedStudents,
                    markSubmission);
            }

            async Task Create(LessonInstance lessonInstance)
            {
                await CreateOrUpdate1(
                    addLessonUri,
                    lessonInstance,
                    expectedStudents,
                    markSubmission);
            }
        }

        async Task CreateOrUpdate(
            Uri uri,
            LessonInstance lesson,
            Schedule schedule,
            HtmlStudent[] expectedStudents,
            Action markSubmission)
        {
            var doc = await p.Navigator.GetHtml(uri);
            try
            {
                HtmlSearch.UpdateForm(new()
                {
                    Document = doc,
                    Lesson = lesson,
                    Schedule = schedule,
                    ExpectedStudents = expectedStudents,
                });
            }
            catch (InvalidOperationException error)
            {
                throw new RegistryFormPreparationException(error);
            }
            await p.Navigator.SubmitLesson(doc, markSubmission);
        }

        Task CreateOrUpdate1(
            Uri uri,
            LessonInstance lesson,
            HtmlStudent[] expectedStudents,
            Action markSubmission)
        {
            // ReSharper disable once AccessToDisposedClosure
            return CreateOrUpdate(
                uri,
                lesson,
                _schedule,
                expectedStudents,
                markSubmission);
        }

        async Task Delete(Uri detailsUri, Action markSubmission)
        {
            var doc = await p.Navigator.GetHtml(detailsUri);
            await p.Navigator.SubmitDelete(doc, markSubmission);
        }

        async Task<(ScanLessonResult ScanResult, Uri AddLessonLink)> QueryExistingLessonInstancesOfGroup(
            Uri groupUri)
        {
            var doc = await p.Navigator.GetHtml(groupUri);
            var addLessonLink = HtmlSearch.ScanForLessonAddLink(doc);
            var lessons = await HtmlSearch.ScanLessonsDocumentForLessonInstances(new()
            {
                Document = doc,
                ErrorHandler = _errorHandler,
                GetAddLessonDocument = () =>
                {
                    var t = p.Navigator.GetHtml(addLessonLink);
                    return t;
                },
            });
            return (lessons, addLessonLink);
        }
    }

    internal static void UpdateAttendanceForRegistry(Attendance[] attendanceForHtml, HtmlStudent[] students)
    {
        for (int index = 0; index < attendanceForHtml.Length; index++)
        {
            ref var a = ref attendanceForHtml[index];
            if (students[index].IsExpelled)
            {
                a = Attendance.None;
                continue;
            }
            a = a switch
            {
                Attendance.Grade => throw new UnsupportedGradeAttendanceUpdateException(),
                Attendance.NotApplicable => Attendance.Present,
                _ => a,
            };
        }
    }

    [LoggerMessage(LogLevel.Information, "{CommandName}: {DateString} - {LessonName} ({GroupName} {LessonType})")]
    partial void LogCommandBeforeExecution(
        string CommandName,
        string DateString,
        string LessonName,
        string GroupName,
        LessonType LessonType);
}
