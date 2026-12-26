using Anton.Utilities.DependencyInjection.ScopePlans;
using Anton.Utilities.Layers;
using Anton.Utilities.ScopedConfigs;
using Argon;
using AutoConstructor.Attributes;
using Microsoft.Extensions.DependencyInjection;
using ScheduleFromDoc.Tests;
using ScheduleLib;
using ScheduleLib.Application.Config;
using ScheduleLib.Application.Core;
using ScheduleLib.Application.Core.Helper;
using ScheduleLib.Dates;
using ScheduleLib.Parsing;
using ScheduleLib.Parsing.CourseName;
using Tests.ScheduleCommon;

public sealed class IntegrationTest
{
    private readonly record struct FixtureSetup(ServiceProvider ServiceProvider, TreeBuilder ConfigBuilder);

    [Fact]
    public async Task LessonTopicsMergeTest()
    {
        var fixture = Fixture();
        var list = new List<LessonTopicsConfig?>();
        foreach (var marker in fixture.ConfigBuilder
                     .GetAllMarkers()
                     .OrderBy(x => x.RequireTeacherName().ToString()))
        {
            await using var scope = await fixture.ServiceProvider.OpenScopeAsync<DataProvider>(
                inputs => inputs.Add(marker),
                CancellationToken.None);
            var config = scope.Handler.Get<LessonTopicsConfig>();
            list.Add(config);
        }

        await Verify(list)
            .UseStrictJson()
            .AddExtraSettings(x =>
            {
                x.DefaultValueHandling = DefaultValueHandling.Include;
                x.TypeNameHandling = TypeNameHandling.Auto;
            });
    }

    [Fact]
    public Task MarkerScopeRejectsAMissingMarker() => AssertRequiresMarker<DataProvider>();

    /// <summary>A typed provider resolves the untyped one in a lambda, which its plan still follows.</summary>
    [Fact]
    public Task TypedProviderScopeRejectsAMissingMarker() =>
        AssertRequiresMarker<DataProvider<BuiltGoogleCalendarConfig>>();

    private async Task AssertRequiresMarker<THandler>()
        where THandler : class
    {
        var fixture = Fixture();
        var marker = ScopeNode.Unkeyed(typeof(TeacherLayerConfig));
        var plan = fixture.ServiceProvider.GetRequiredService<ScopePlan<THandler>>()
            .Plan;
        Assert.Contains(expected: marker, collection: plan.Seeds);

        async Task OpenWithoutMarker()
        {
            await using var scope = await fixture.ServiceProvider.OpenScopeAsync<THandler>(CancellationToken.None);
        }

        var error = await Assert.ThrowsAsync<MissingSeedsException>(OpenWithoutMarker);
        Assert.Equal(expected: marker, actual: Assert.Single(error.Seeds));
    }

    [Fact]
    public async Task TopicsLoaderTest()
    {
        var fixture = Fixture();
        using var cancellationTokenSource = IntegrationTestHelper.CreateCts();
        var cancellationToken = cancellationTokenSource.Token;
        var source = new ScheduleSource(DataDirectory: "data");
        var teacher = new TeacherLayerConfig
        {
            TeacherName = NameHelper.Parse("Curmanschii Anton"),
        };
        await using var scope = await fixture.ServiceProvider.OpenScopeAsync<LoadedSchedule>(
            inputs => inputs.Add(source)
                .Add(teacher),
            cancellationToken);
        var serviceProvider = scope.Services;

        var filteredSchedule = serviceProvider.GetRequiredService<LatestPeriodFilteredScheduleProvider>()
            .Get();

        var outputDirectory = new OutputDirectory("output");
        outputDirectory.Initialize();

        const string outputPath = "output.xlsx";
        await using var outputFile = outputDirectory.OpenFile(
            outputPath,
            FileMode.Create,
            FileAccess.ReadWrite);

        var task = ActivatorUtilities.GetServiceOrCreateInstance<GenerateAllTeachersExcelTaskHandler>(serviceProvider);

        await task.Run(new()
        {
            Schedule = filteredSchedule,
            CancellationToken = cancellationToken,
            OutputDirectory = outputFile,
            StringBuilder = new(),
        });
        outputDirectory.TryOpenFileInExplorer(outputPath);
    }

    private FixtureSetup Fixture()
    {
        var services = new ServiceCollection();
        services.AddAllServices();

        services.Configure<StudyYearOptions>(x =>
        {
            x.StudyYear = new(2025);
            x.Semester = Semester.Sem2;
        });
        services.Configure<RegularSeminarDateConfig>(x =>
        {
            x.Day = DayOfWeek.Wednesday;
            x.Time = new(hour: 15, minute: 00);
        });

        services.RemoveScopeValue<LoadedSchedule>();
        services.AddInitialized<LoadedSchedule, TestScheduleInitializer>();

        var serviceProvider = services.BuildServiceProvider(options: new()
        {
            ValidateOnBuild = true,
            ValidateScopes = true,
        });
        var builder = serviceProvider.GetRequiredService<TreeBuilder>();
        TestBuilderHelper.Configure(builder);

        return new(serviceProvider, builder);
    }
}

/// <summary>Loads the saved test schedule instead of the schedule sources.</summary>
[AutoConstructor]
public sealed partial class TestScheduleInitializer : IInitializer<LoadedSchedule>
{
    private readonly CourseNameUnifierConfig _courseNames;

    public async ValueTask<LoadedSchedule> InitializeAsync(CancellationToken cancellationToken)
    {
        await using var input = File.OpenRead(ScheduleTestHelper.TestSchedulePath);
        var model = await ScheduleSerializer.Deserialize(input, cancellationToken);
        var schedule = SerializationModels.ConvertToSchedule(model);
        return LoadedSchedule.Create(schedule, _courseNames);
    }
}
