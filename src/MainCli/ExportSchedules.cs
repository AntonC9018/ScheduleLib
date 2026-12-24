using Anton.Utilities.DependencyInjection.ScopePlans;
using CommandDotNet;
using ScheduleLib.Application.Core;

namespace ScheduleLib.Cli;

[Command(
    "pdf",
    Description =
        "Generate all group, partition and teacher PDFs for the latest period. No teacher profile is required.")]
public sealed class ExportPdfCommand(ScopeForkFactory<ExportPdfWorkflow> workflows, CliRun run)
{
    [DefaultCommand]
    public Task<int> Run(
        SourceArguments source,
        OutputArguments destination,
        ResultArguments result,
        CancellationToken cancellationToken = default,
        SettingsArguments? settings = null)
    {
        return run.Export<ExportPdfWorkflow, ScheduleExportResult>(
            workflows,
            new(
                "export pdf",
                destination,
                result),
            cancellationToken);
    }
}

[Command(
    "ics",
    Description =
        "Generate all group, partition and teacher ICS calendars for the latest period; calendars with missing semester dates are reported and skipped. No teacher profile is required.")]
public sealed class ExportIcsCommand(ScopeForkFactory<ExportIcsWorkflow> workflows, CliRun run)
{
    [DefaultCommand]
    public Task<int> Run(
        SourceArguments source,
        OutputArguments destination,
        ResultArguments result,
        CancellationToken cancellationToken = default,
        SettingsArguments? settings = null)
    {
        return run.Export<ExportIcsWorkflow, ScheduleExportResult>(
            workflows,
            new(
                "export ics",
                destination,
                result),
            cancellationToken);
    }
}

public sealed class ExportPdfWorkflow(
    ResolvedSettings settings,
    LatestPeriodExport latestPeriod,
    GeneratePdfsForGroupsAndTeachersTaskHandler handler)
    : IExportWorkflow<ScheduleExportResult>
{
    public async Task Run(ExportRun<ScheduleExportResult> export, CancellationToken cancellationToken)
    {
        latestPeriod.Select(export);
        await export.Artifacts.Open(settings, cancellationToken);
        await handler.Run(new()
        {
            CancellationToken = cancellationToken,
            PublishArtifact = export.Artifacts.Publish,
        });
        ScheduleFiles.WarnWhenNone(export);
        await export.Artifacts.Complete(cancellationToken);
    }
}

public sealed class ExportIcsWorkflow(
    ResolvedSettings settings,
    LatestPeriodExport latestPeriod,
    GenerateIcsCalendarsTaskHandler handler)
    : IExportWorkflow<ScheduleExportResult>
{
    public async Task Run(ExportRun<ScheduleExportResult> export, CancellationToken cancellationToken)
    {
        latestPeriod.Select(export);
        await export.Artifacts.Open(settings, cancellationToken);
        await handler.RunAsync(new()
        {
            CancellationToken = cancellationToken,
            PublishArtifact = export.Artifacts.Publish,
            ReportOmission = export.Warnings.Add,
        });
        ScheduleFiles.WarnWhenNone(export);
        await export.Artifacts.Complete(cancellationToken);
    }
}

internal static class ScheduleFiles
{
    public static void WarnWhenNone(ExportRun<ScheduleExportResult> export)
    {
        if (export.Artifacts.PublishedPaths.Count == 0)
        {
            export.Warnings.Add("No artifacts were generated for the latest period.");
        }
    }
}
