using System.Diagnostics;
using Anton.Utilities.Building;
using Anton.Utilities.Layers;
using Anton.Utilities.ScopedConfigs;
using AutoConstructor.Attributes;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using ScheduleLib.Application.Config;
using ScheduleLib.Application.Core.Topics;
using ScheduleLib.Dates;
using ScheduleLib.OnlineRegistry;

namespace ScheduleLib.Application.Core;

[AutoConstructor]
public sealed partial class AddLessonsToOnlineRegistryForCurrentTeacherTaskHandler
{
    private readonly ContextProvider _context;
    private readonly RegistrySyncDiagnostics _diagnostics;
    private readonly IOptions<StudyYearOptions> _studyYear;
    private readonly AddLessonsToOnlineRegistryTaskHandler _handler;
    private readonly StudentAttendanceLoader _attendanceLoader;
    private readonly CurrentTeacherLessonFilterProvider _lessonFilterProvider;
    private readonly LessonTopicsOfCurrentTeacherLoader _topicsLoader;

    // Maybe make a builder, make it possible to override default stuff,
    // then execute from builder (so it's not forced for the current teacher only).
    public async Task<IReadOnlyList<RegistrySyncAction>> Plan(
        IRegistrySyncNavigator navigator,
        CancellationToken cancellationToken)
    {
        return await _handler.Plan(
            new()
            {
                Navigator = navigator,
                Diagnostics = _diagnostics,
                Attendance = _attendanceLoader.Load(),
                HasAttendanceSources = _attendanceLoader.HasSources,
                LessonTopics = await _topicsLoader.Load(cancellationToken),
                Semester = _studyYear.Value.Semester,
                LessonFilter = _lessonFilterProvider.Get(),
            },
            cancellationToken,
            explicitApply: true);
    }

    public async Task PlanGroups(
        IRegistrySyncNavigator navigator,
        Func<IReadOnlyList<RegistrySyncAction>, Task<bool>> onGroupPlanned,
        CancellationToken cancellationToken)
    {
        await _handler.PlanGroups(
            new()
            {
                Navigator = navigator,
                Diagnostics = _diagnostics,
                Attendance = _attendanceLoader.Load(),
                HasAttendanceSources = _attendanceLoader.HasSources,
                LessonTopics = await _topicsLoader.Load(cancellationToken),
                Semester = _studyYear.Value.Semester,
                LessonFilter = _lessonFilterProvider.Get(),
            },
            onGroupPlanned,
            cancellationToken,
            explicitApply: true);
    }

    public async ValueTask Execute(CancellationToken cancellationToken)
    {
        var attendance = _attendanceLoader.Load();
        var topics = await _topicsLoader.Load(cancellationToken);

        // Passed manually, because this might be reconfigured to target another semester.
        var semester = _studyYear.Value.Semester;
        var handler = _handler;
        var navigator = await _context.CreateRegistryNavigator(cancellationToken);
        var lessonFilter = _lessonFilterProvider.Get();

        await handler.Run(new()
        {
            Navigator = navigator,
            Diagnostics = _diagnostics,
            Attendance = attendance,
            HasAttendanceSources = _attendanceLoader.HasSources,
            LessonTopics = topics,
            Semester = semester,
            LessonFilter = lessonFilter,
        });
    }

    public Task PlanIntakeLabCleanup(
        IRegistrySyncNavigator navigator,
        Func<IReadOnlyList<RegistrySyncAction>, Task<bool>> onGroupPlanned,
        CancellationToken cancellationToken)
    {
        return _handler.PlanIntakeLabCleanup(
            navigator,
            _studyYear.Value.Semester,
            _lessonFilterProvider.Get(),
            _diagnostics,
            onGroupPlanned,
            cancellationToken);
    }
}

public sealed class ContextProvider(IServiceProvider sp) : IDisposable
{
    // Don't even reuse for now.
    private RegistryScrapingContext _scrapingContext;

    private ValueTask<RegistryScrapingContext> MakeRegistryContext(CancellationToken cancellationToken)
    {
        return sp.MakeRegistryContext(cancellationToken);
    }

    public async ValueTask<OnlineRegistryNavigator> CreateRegistryNavigator(CancellationToken cancellationToken)
    {
        Debug.Assert(_scrapingContext.IsNull);
        _scrapingContext = await MakeRegistryContext(cancellationToken);
        var ret = _scrapingContext.Navigator(sp, cancellationToken);
        return ret;
    }

    public void Dispose()
    {
        if (!_scrapingContext.IsNull)
        {
            _scrapingContext.Dispose();
        }
    }
}

[AutoConstructor]
public sealed partial class LessonTopicsOfCurrentTeacherLoader
{
    private readonly IOptions<StudyYearOptions> _studyYear;
    private readonly IServiceProvider _sp;
    private readonly DataProvider<LessonTopicsConfig> _lessonTopicsConfig;
    private readonly ScopeFilteredScheduleProvider _scheduleProvider;

    public async ValueTask<ILessonTopics> Load(CancellationToken cancellationToken)
    {
        var config = _lessonTopicsConfig.Get();
        if (config == null)
        {
            return NoLessonTopics.Instance;
        }

        var filteredSchedule = _scheduleProvider.Get();
        var builder = ActivatorUtilities.CreateInstance<AllLessonTopicsDatabaseBuilder>(_sp, filteredSchedule);
        builder.Semester = _studyYear.Value.Semester.AsOrdinal();
        foreach (var x in config.Sources)
        {
            var source = x.Create(_sp);
            await source.Configure(builder, cancellationToken);
        }
        foreach (var x in config.FallbackProviders)
        {
            if (x.Provider is not { } provider)
            {
                throw new RequiredValueMissingException(typeof(LessonNameProviderConfig), nameof(x.Provider));
            }

            builder.FallbackProvider(x.LessonType, provider);
        }
        var topics = builder.Build();
        return topics;
    }
}

[AutoConstructor]
public sealed partial class CurrentTeacherLessonFilterProvider
{
    private readonly DataProvider<RegistryLessonFilterConfig> _lessonFilterConfig;
    private readonly IServiceProvider _sp;

    public ILessonFilter Get()
    {
        var b = _sp.LessonFilterBuilder()
            .CurrentTeacher();

        if (_lessonFilterConfig.Get() is { } filterConfig)
        {
            if (filterConfig.SkipAttendance is { } att)
            {
                b = b.SkipAttendance(att);
            }
        }
        return b.Create();
    }
}
