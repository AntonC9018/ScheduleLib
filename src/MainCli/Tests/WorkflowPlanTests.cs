using Anton.Utilities.DependencyInjection.ScopePlans;
using Microsoft.Extensions.DependencyInjection;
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
}
