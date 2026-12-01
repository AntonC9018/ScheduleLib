using ScheduleLib.Parsing;

namespace ScheduleLib.OnlineRegistry;

internal readonly record struct RegistryRosterFallbackKey(
    CourseId CourseId,
    LessonType LessonType,
    GroupPartitionKey Partition,
    LessonGroups Audience);

/// <param name="Lessons">The lessons whose attendance this fallback writes to the host.</param>
/// <param name="AttendanceStreamLessons">
/// Every lesson sharing the key's attendance sheet, including lessons covered by their primary roster.
/// Undated sheets index their columns over the occurrences of this whole stream.
/// </param>
internal sealed record RegistryRosterFallbackAssignment(
    RegistryRosterFallbackKey Key,
    IReadOnlyList<AnyLessonId> Lessons,
    IReadOnlyList<AnyLessonId> AttendanceStreamLessons,
    HashSet<Name> AllowedSourceNames);

internal sealed class RegistryRosterFallback
{
    private static readonly IEqualityComparer<Name> NameComparer =
        Name_IgnoreDiacritics_AllowNoPatronymic_EqualityComparer.Instance;

    private sealed class LessonRoutingState
    {
        public HashSet<GroupId> Audience { get; } = [];
        public HashSet<Uri> Uris { get; } = [];
    }

    private readonly record struct SourceGroupKey(
        RegistryRosterFallbackKey FallbackKey,
        string PrimaryRoutingSignature);

    private sealed class SourceGroup(RegistryRosterFallbackKey key)
    {
        public RegistryRosterFallbackKey Key { get; } = key;
        public List<AnyLessonId> Lessons { get; } = [];
        public HashSet<GroupId> AllLessonGroups { get; } = [];
        public HashSet<Uri> PrimaryDestinationUris { get; } = [];
        public HashSet<Name> AttendanceNames { get; } = new(NameComparer);
    }

    private readonly Schedule _schedule;
    private readonly IReadOnlyList<RegistryLessonDestination> _destinations;
    private readonly Dictionary<Name, Name> _aliases;
    private readonly List<SourceGroup> _sourceGroups;
    private readonly Dictionary<RegistryRosterFallbackKey, List<AnyLessonId>> _attendanceStreamLessons;

    private RegistryRosterFallback(
        Schedule schedule,
        IReadOnlyList<RegistryLessonDestination> destinations,
        Dictionary<Name, Name> aliases,
        List<SourceGroup> sourceGroups,
        Dictionary<RegistryRosterFallbackKey, List<AnyLessonId>> attendanceStreamLessons)
    {
        _schedule = schedule;
        _destinations = destinations;
        _aliases = aliases;
        _sourceGroups = sourceGroups;
        _attendanceStreamLessons = attendanceStreamLessons;
    }

    public bool HasCandidates => _sourceGroups.Count > 0;

    internal static bool IsEligibleHost(GroupLink group)
    {
        if (group.Groups.IsWildcard || group.Groups.IsCombined)
        {
            return false;
        }

        if (!group.Groups.Value.IsSingleGroup)
        {
            return false;
        }

        if (group.GroupPartition.SubGroup != SubGroup.All)
        {
            return false;
        }

        if (group.IsAdditionalCourses)
        {
            return false;
        }

        return true;
    }

    internal static IReadOnlyList<RegistryLessonDestination> OrderDestinations(
        IReadOnlyList<RegistryLessonDestination> destinations,
        IReadOnlyDictionary<Uri, Dictionary<AnyLessonId, LessonGroups>> routed,
        Schedule schedule)
    {
        var primary = new List<RegistryLessonDestination>(destinations.Count);
        var deferredHosts = new List<RegistryLessonDestination>();
        foreach (var destination in destinations)
        {
            bool hasRoutedNonLecture = routed[destination.Group.Uri].Keys.Any(id =>
            {
                var lessonType = schedule.Get(id).Lesson.Type;
                return SharedLessonSession.NormalizeRegistryType(lessonType) != LessonType.Curs;
            });
            if (IsEligibleHost(destination.Group) && !hasRoutedNonLecture)
            {
                deferredHosts.Add(destination);
            }
            else
            {
                primary.Add(destination);
            }
        }

        if (deferredHosts.Count == 0)
        {
            return destinations;
        }

        primary.AddRange(deferredHosts);
        return primary;
    }

    internal static RegistryRosterFallback Create(
        Schedule schedule,
        BuiltRegistryConfig config,
        CourseId courseId,
        IReadOnlyList<RegistryLessonDestination> destinations,
        IReadOnlyDictionary<Uri, Dictionary<AnyLessonId, LessonGroups>> routed,
        StudentAttendanceList boundAttendance)
    {
        var aliases = StudentNameRemapHelper.BuildAliases(config.StudentNames);
        var lessonRouting = new Dictionary<AnyLessonId, LessonRoutingState>();
        foreach (var destination in destinations)
        {
            foreach (var entry in routed[destination.Group.Uri])
            {
                var lesson = schedule.Get(entry.Key).Lesson;
                if (SharedLessonSession.NormalizeRegistryType(lesson.Type) == LessonType.Curs)
                {
                    continue;
                }

                if (!lessonRouting.TryGetValue(entry.Key, out var state))
                {
                    state = new LessonRoutingState();
                    lessonRouting[entry.Key] = state;
                }

                foreach (var parent in entry.Value)
                {
                    state.Audience.Add(parent);
                }

                state.Uris.Add(destination.Group.Uri);
            }
        }

        var groupsByKey = new Dictionary<SourceGroupKey, SourceGroup>();
        foreach (var entry in lessonRouting
                     .OrderBy(item => item.Key.Regularity)
                     .ThenBy(item => item.Key.Id))
        {
            var lessonId = entry.Key;
            var lesson = schedule.Get(lessonId).Lesson;
            var partition = RegistryLessonRouting.ProjectPartition(config, schedule, lesson);
            var audience = new LessonGroups();
            foreach (var parent in entry.Value.Audience)
            {
                audience.Add(parent);
            }

            var key = new RegistryRosterFallbackKey(
                CourseId: courseId,
                LessonType: lesson.Type,
                Partition: partition,
                Audience: audience.Ordered());
            var routingSignature = string.Join(
                '\0',
                entry.Value.Uris
                    .Select(uri => uri.AbsoluteUri)
                    .Order(StringComparer.Ordinal));
            var groupKey = new SourceGroupKey(key, routingSignature);
            if (!groupsByKey.TryGetValue(groupKey, out var group))
            {
                group = new SourceGroup(key);
                groupsByKey[groupKey] = group;
            }

            group.Lessons.Add(lessonId);
            foreach (var parent in lesson.Groups)
            {
                group.AllLessonGroups.Add(parent);
            }

            group.PrimaryDestinationUris.UnionWith(entry.Value.Uris);
        }

        var attendanceStreamLessons = new Dictionary<RegistryRosterFallbackKey, List<AnyLessonId>>();
        foreach (var group in groupsByKey.Values)
        {
            if (!attendanceStreamLessons.TryGetValue(group.Key, out var streamLessons))
            {
                streamLessons = [];
                attendanceStreamLessons[group.Key] = streamLessons;
            }

            streamLessons.AddRange(group.Lessons);
        }

        var activeGroups = new List<SourceGroup>();
        foreach (var group in groupsByKey.Values)
        {
            var studentsKey = new StudentsLookupKey(
                courseId: group.Key.CourseId,
                groups: group.Key.Audience,
                groupPartition: group.Key.Partition,
                lessonType: group.Key.LessonType);
            foreach (var source in boundAttendance.StudentNameSources(studentsKey))
            {
                if (!source.HasAttendanceData)
                {
                    continue;
                }

                if (!source.Key.Groups.IsSubSetOf(group.Key.Audience))
                {
                    continue;
                }

                foreach (var student in source.Names)
                {
                    group.AttendanceNames.Add(student.Key);
                }
            }

            if (group.AttendanceNames.Count == 0)
            {
                continue;
            }

            bool hasAnyDisjointHost = destinations.Any(candidate => IsDisjointEligibleHost(candidate.Group, group));
            if (hasAnyDisjointHost)
            {
                activeGroups.Add(group);
            }
        }

        return new RegistryRosterFallback(
            schedule,
            destinations,
            aliases,
            activeGroups,
            attendanceStreamLessons);
    }

    internal bool HasPotentiallyUncoveredDisjointSourceForHost(
        GroupLink hostGroup,
        IReadOnlyDictionary<Uri, HtmlStudent[]> cachedRosters,
        IReadOnlySet<Uri> failedOrSkippedDestinations)
    {
        if (!IsEligibleHost(hostGroup))
        {
            return false;
        }

        foreach (var group in _sourceGroups)
        {
            if (!IsDisjointEligibleHost(hostGroup, group))
            {
                continue;
            }

            if (HasSkippedPrimaryDestination(group, failedOrSkippedDestinations))
            {
                continue;
            }

            if (!AreAllAttendanceNamesCoveredByCachedPrimaryRosters(group, cachedRosters))
            {
                return true;
            }
        }

        return false;
    }

    internal async Task<IReadOnlyList<RegistryRosterFallbackAssignment>> ResolveForHostAsync(
        GroupLink hostGroup,
        HtmlStudent[] hostRoster,
        Func<Uri, Task<HtmlStudent[]?>> getRosterAsync,
        IReadOnlySet<Uri> failedOrSkippedDestinations,
        RegistrySyncDiagnostics? diagnostics)
    {
        if (!IsEligibleHost(hostGroup))
        {
            return [];
        }

        if (hostRoster.Length == 0)
        {
            return [];
        }

        if (_sourceGroups.Count == 0)
        {
            return [];
        }

        var assignments = new List<RegistryRosterFallbackAssignment>();
        foreach (var group in _sourceGroups)
        {
            if (!IsDisjointEligibleHost(hostGroup, group))
            {
                continue;
            }

            if (HasSkippedPrimaryDestination(group, failedOrSkippedDestinations))
            {
                continue;
            }

            StudentNameRemapHelper.MatchActiveRosterNames(
                hostRoster,
                group.AttendanceNames,
                _aliases,
                matchedNames: out var hostMatched,
                ambiguousNames: out var hostAmbiguous);
            if (hostMatched.Count == 0 && hostAmbiguous.Count == 0)
            {
                continue;
            }

            var primaryCovered = new HashSet<Name>(NameComparer);
            bool primaryComplete = true;
            foreach (var primaryUri in group.PrimaryDestinationUris)
            {
                var primaryRoster = await getRosterAsync(primaryUri);
                if (primaryRoster is null)
                {
                    primaryComplete = false;
                    break;
                }

                CollectActiveMatches(primaryRoster, group.AttendanceNames, primaryCovered);
            }

            if (!primaryComplete)
            {
                continue;
            }

            hostMatched.ExceptWith(primaryCovered);
            hostAmbiguous.ExceptWith(primaryCovered);
            if (hostAmbiguous.Count > 0)
            {
                ReportSkipped(
                    diagnostics,
                    group.Key,
                    RegistryRosterFallbackSkipReason.AmbiguousStudentName,
                    hostAmbiguous);
            }

            if (hostMatched.Count == 0)
            {
                continue;
            }

            var ownGroupSubgroupSkipped = new HashSet<Name>(NameComparer);
            bool subgroupComplete = true;
            foreach (var candidate in _destinations)
            {
                if (!IsOwnGroupSiblingSubgroup(candidate.Group, group))
                {
                    continue;
                }

                if (failedOrSkippedDestinations.Contains(candidate.Group.Uri))
                {
                    subgroupComplete = false;
                    break;
                }

                var subgroupRoster = await getRosterAsync(candidate.Group.Uri);
                if (subgroupRoster is null)
                {
                    subgroupComplete = false;
                    break;
                }

                CollectActiveMatches(subgroupRoster, hostMatched, ownGroupSubgroupSkipped);
            }

            if (!subgroupComplete)
            {
                continue;
            }

            if (ownGroupSubgroupSkipped.Count > 0)
            {
                hostMatched.ExceptWith(ownGroupSubgroupSkipped);
                ReportSkipped(
                    diagnostics,
                    group.Key,
                    RegistryRosterFallbackSkipReason.OwnGroupSubgroupEnrollment,
                    ownGroupSubgroupSkipped);
            }

            if (hostMatched.Count == 0)
            {
                continue;
            }

            var ambiguousHostSkipped = new HashSet<Name>(NameComparer);
            bool peerHostsComplete = true;
            foreach (var candidate in _destinations)
            {
                if (candidate.Group.Uri == hostGroup.Uri)
                {
                    continue;
                }

                if (!IsDisjointEligibleHost(candidate.Group, group))
                {
                    continue;
                }

                if (failedOrSkippedDestinations.Contains(candidate.Group.Uri))
                {
                    peerHostsComplete = false;
                    break;
                }

                var peerRoster = await getRosterAsync(candidate.Group.Uri);
                if (peerRoster is null)
                {
                    peerHostsComplete = false;
                    break;
                }

                CollectActiveMatches(peerRoster, hostMatched, ambiguousHostSkipped);
            }

            if (!peerHostsComplete)
            {
                continue;
            }

            if (ambiguousHostSkipped.Count > 0)
            {
                hostMatched.ExceptWith(ambiguousHostSkipped);
                ReportSkipped(
                    diagnostics,
                    group.Key,
                    RegistryRosterFallbackSkipReason.AmbiguousHost,
                    ambiguousHostSkipped);
            }

            if (hostMatched.Count == 0)
            {
                continue;
            }

            assignments.Add(new RegistryRosterFallbackAssignment(
                Key: group.Key,
                Lessons: group.Lessons,
                AttendanceStreamLessons: _attendanceStreamLessons[group.Key],
                AllowedSourceNames: hostMatched));
        }

        return assignments;
    }

    private bool AreAllAttendanceNamesCoveredByCachedPrimaryRosters(
        SourceGroup group,
        IReadOnlyDictionary<Uri, HtmlStudent[]> cachedRosters)
    {
        var covered = new HashSet<Name>(NameComparer);
        foreach (var primaryUri in group.PrimaryDestinationUris)
        {
            if (!cachedRosters.TryGetValue(primaryUri, out var roster))
            {
                return false;
            }

            CollectActiveMatches(roster, group.AttendanceNames, covered);
        }

        return covered.Count >= group.AttendanceNames.Count;
    }

    private void CollectActiveMatches(
        HtmlStudent[] roster,
        IReadOnlySet<Name> targetNames,
        HashSet<Name> matched)
    {
        foreach (var student in roster)
        {
            if (student.IsExpelled)
            {
                continue;
            }

            var name = StudentNameParser.Parse(student.Name);
            var sourceName = _aliases.GetValueOrDefault(key: name, defaultValue: name);
            if (targetNames.Contains(sourceName))
            {
                matched.Add(sourceName);
            }
        }
    }

    private void ReportSkipped(
        RegistrySyncDiagnostics? diagnostics,
        RegistryRosterFallbackKey key,
        RegistryRosterFallbackSkipReason reason,
        HashSet<Name> students)
    {
        if (diagnostics is null || students.Count == 0)
        {
            return;
        }

        var courseName = _schedule.Get(key.CourseId).FullName;
        var groupNames = key.Audience.ToString(_schedule);
        var orderedStudents = students
            .OrderBy(student => student.ToString(), StringComparer.Ordinal)
            .ToArray();
        diagnostics.ReportRegistryRosterFallbackSkipped(
            course: courseName,
            @group: groupNames,
            lessonType: key.LessonType,
            partition: key.Partition,
            reason: reason,
            students: orderedStudents);
    }

    private static bool HasSkippedPrimaryDestination(
        SourceGroup group,
        IReadOnlySet<Uri> failedOrSkippedDestinations)
    {
        foreach (var primaryUri in group.PrimaryDestinationUris)
        {
            if (failedOrSkippedDestinations.Contains(primaryUri))
            {
                return true;
            }
        }

        return false;
    }

    private static bool IsDisjointEligibleHost(GroupLink candidate, SourceGroup group)
    {
        if (!IsEligibleHost(candidate))
        {
            return false;
        }

        foreach (var hostGroupId in candidate.Groups.Value)
        {
            if (group.Key.Audience.Contains(hostGroupId))
            {
                return false;
            }

            if (group.AllLessonGroups.Contains(hostGroupId))
            {
                return false;
            }
        }

        return true;
    }

    private static bool IsOwnGroupSiblingSubgroup(GroupLink candidate, SourceGroup group)
    {
        if (candidate.IsAdditionalCourses)
        {
            return false;
        }

        if (candidate.GroupPartition.SubGroup == SubGroup.All)
        {
            return false;
        }

        if (group.PrimaryDestinationUris.Contains(candidate.Uri))
        {
            return false;
        }

        foreach (var parent in group.Key.Audience)
        {
            if (candidate.Groups.Value.Contains(parent))
            {
                return true;
            }
        }

        return false;
    }
}
