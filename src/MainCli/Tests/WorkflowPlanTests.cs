using Anton.Utilities.DependencyInjection.ScopePlans;
using Microsoft.Extensions.DependencyInjection;
using ScheduleLib;
using ScheduleLib.Application.Config;
using ScheduleLib.Cli;

public sealed class WorkflowPlanTests
{
    [Fact]
    public void CommandsAndTheirWorkflowsHaveNoPlanErrors()
    {
        var services = new ServiceCollection();
        using var run = new CliRun();
        CliServices.Configure(services, run);

        Assert.Empty(services.FindPlanErrors());
    }

    /// <summary>
    /// The other tests replace the connectors, and part of what they need comes from factories
    /// that the plan check cannot look into.
    /// </summary>
    [Theory]
    [InlineData(typeof(RegistryConnector))]
    [InlineData(typeof(RegistryHistoryConnector))]
    [InlineData(typeof(IMoodleConnector))]
    [InlineData(typeof(IGoogleConnector<BuiltGoogleDriveConfig, IDriveSyncProvider>))]
    [InlineData(typeof(IGoogleConnector<BuiltGoogleCalendarConfig, ICalendarSyncProvider>))]
    public async Task ConnectorCanBeCreatedWithoutConnecting(Type connector)
    {
        await using var services = CliTestHost.CreateServices(CliTestHost.FixtureSchedule);
        await using var scope = await services.OpenScope<LoadedSchedule>(CliTestHost.FixtureSource);

        Assert.NotNull(scope.Services.GetRequiredService(connector));
    }
}
