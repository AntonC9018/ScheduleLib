using Anton.Utilities.DependencyInjection.ScopePlans;
using CommandDotNet;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using ScheduleLib.Application.Core;
using ScheduleLib.Core.Services;
using ScheduleLib.Theses.Parsing;

namespace ScheduleLib.Cli;

[Command(
    "pre-defense",
    Description =
        "Generate year-thesis (An) commission workbooks from the existing coded commission configuration and thesis source. Missing commissions are a prerequisite error. A selected profile does not filter commissions; this command does not discover commissions or publish remotely.")]
public sealed class ExportPreDefenseCommand(ScopeForkFactory<ExportPreDefenseWorkflow> workflows, CliRun run)
{
    [DefaultCommand]
    public Task<int> Run(
        OutputArguments destination,
        ResultArguments resultArgs,
        SettingsArguments settings,
        CancellationToken cancellationToken = default)
    {
        return run.Export<ExportPreDefenseWorkflow, TeacherExportResult>(
            workflows,
            TeacherExportRequest.Create(
                "export pre-defense",
                destination,
                resultArgs),
            cancellationToken);
    }
}

public sealed class ExportPreDefenseWorkflow(
    ResolvedSettings settings,
    ThesesListProvider thesesList,
    [FromKeyedServices(NameMappingKeys.Teacher)]
    INameRemapper nameRemapper,
    IOptions<PreDefenseOptions> options)
    : IExportWorkflow<TeacherExportResult>
{
    public async Task Run(ExportRun<TeacherExportResult> export, CancellationToken cancellationToken)
    {
        export.Result.Teacher = settings.Profile;
        var handler = new ListsForPredzashitaTaskHandler(
            thesesList,
            new WarningLogger<ListsForPredzashitaTaskHandler>(
                NullLogger<ListsForPredzashitaTaskHandler>.Instance,
                export.Warnings.Add),
            nameRemapper,
            options);
        if (handler.GetConfigurationError() is { } configurationError)
        {
            throw new InvalidCommissionsException(configurationError);
        }

        await export.Artifacts.Open(settings, cancellationToken);
        var workbooks = await handler.BuildWorkbooks(
            ThesisType.An,
            reportError: error => export.ReportInputError(new ThesisListErrorMessage(error)),
            cancellationToken);
        foreach (var (number, students) in workbooks.OrderBy(x => x.Key))
        {
            await export.Artifacts.Publish(
                $"comisia_{number}.xlsx",
                async (stream, token) =>
                {
                    await ListsForPredzashitaTaskHandler.WriteAsync(
                        number,
                        students,
                        stream,
                        token);
                    TeacherWorkbook.Verify(stream, token);
                },
                cancellationToken);
            export.Result.WorkbookCount++;
        }

        await export.Artifacts.Complete(cancellationToken);
        cancellationToken.ThrowIfCancellationRequested();
    }
}

public sealed class InvalidCommissionsException(string reason)
    : CommandFailureException(CliExit.InvalidConfiguration, reason);
