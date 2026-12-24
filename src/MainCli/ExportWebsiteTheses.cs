using Anton.Utilities.DependencyInjection.ScopePlans;
using CommandDotNet;
using FmiWebsiteInterop.Teachers;
using FmiWebsiteInterop.Theses;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using ScheduleLib.Application.Core.Helper;
using ScheduleLib.Core.Services;
using ScheduleLib.Theses.Parsing;

namespace ScheduleLib.Cli;

public sealed class WebsiteThesesResult : WebsiteExportResult
{
    public SortedSet<string> MissingSlugs { get; } = new(StringComparer.Ordinal);
}

[Command(
    "website-theses",
    Description =
        "Generate per-teacher website thesis JSON files and a ZIP locally from the configured thesis input. Teacher slug mapping keeps its existing behavior. Nothing is published to the website.")]
public sealed class ExportWebsiteThesesCommand(ScopeForkFactory<ExportWebsiteThesesWorkflow> workflows, CliRun run)
{
    [DefaultCommand]
    public Task<int> Run(
        SourceArguments source,
        OutputArguments destination,
        ResultArguments resultArgs,
        CancellationToken cancellationToken = default,
        SettingsArguments? settings = null)
    {
        return run.Export<ExportWebsiteThesesWorkflow, WebsiteThesesResult>(
            workflows,
            WebsiteExportRequest.Create(
                "export website-theses",
                destination,
                resultArgs),
            cancellationToken);
    }
}

public sealed class ExportWebsiteThesesWorkflow : IExportWorkflow<WebsiteThesesResult>
{
    private readonly ResolvedSettings _settings;
    private readonly ThesesListProvider _thesesList;
    private readonly ItUsmWebsiteTeacherDataProvider _teacherData;
    private readonly INameRemapper _nameRemapper;
    private readonly ILogger<ThesesConversionTaskHandler> _logger;

    // schedule is not read: requiring it loads the schedule first, so that an invalid source still
    // stops the export and the name remapper has seen every teacher of the schedule.
    public ExportWebsiteThesesWorkflow(
        ResolvedSettings settings,
        Schedule schedule,
        ThesesListProvider thesesList,
        ItUsmWebsiteTeacherDataProvider teacherData,
        [FromKeyedServices(NameMappingKeys.Teacher)]
        INameRemapper nameRemapper,
        ILogger<ThesesConversionTaskHandler> logger)
    {
        _settings = settings;
        _thesesList = thesesList;
        _teacherData = teacherData;
        _nameRemapper = nameRemapper;
        _logger = logger;
    }

    public async Task Run(ExportRun<WebsiteThesesResult> export, CancellationToken cancellationToken)
    {
        var slugByTeacher = await _teacherData.SlugMap(cancellationToken);
        WebsiteArtifacts.ValidateNames(slugByTeacher.Values.Select(x => $"{x}.json"));
        var artifacts = new WebsiteArtifacts<WebsiteThesesResult>(export);
        await AddTheses(
            artifacts,
            export,
            cancellationToken);

        await export.Artifacts.Open(_settings, cancellationToken);
        await artifacts.Publish(
            zipName: "theses.zip",
            noFilesWarning: "No website thesis files were generated.",
            cancellationToken);
        await export.Artifacts.Complete(cancellationToken);
    }

    private async Task AddTheses(
        WebsiteArtifacts<WebsiteThesesResult> artifacts,
        ExportRun<WebsiteThesesResult> export,
        CancellationToken cancellationToken)
    {
        void ReportMissingSlug(string warning)
        {
            export.Result.MissingSlugs.Add(ExtractTeacher(warning));
            export.Warnings.Add(warning);
        }

        var handler = new ThesesConversionTaskHandler(
            _thesesList,
            _teacherData,
            _nameRemapper,
            new WarningLogger<ThesesConversionTaskHandler>(_logger, ReportMissingSlug));
        var stagingRoot = Path.Combine(
            Path.GetTempPath(),
            $"schedulelib-theses-{export.RunId}");
        try
        {
            var staging = new OutputDirectory(Path.Combine(stagingRoot, "theses"));
            staging.Initialize(clear: true);
            await handler.Handle(
                cancellationToken,
                staging,
                reportError: error => export.ReportInputError(new ThesisListErrorMessage(error)));
            foreach (var file in staging.FilePaths(
                         "*.json",
                         new()
                         {
                             RecurseSubdirectories = false,
                         }))
            {
                var content = await File.ReadAllBytesAsync(staging.BuildPath(file.Path), cancellationToken);
                artifacts.Add(Path.GetFileName(file.Path), content);
            }
        }
        finally
        {
            if (Directory.Exists(stagingRoot))
            {
                Directory.Delete(stagingRoot, recursive: true);
            }
        }
    }

    private static string ExtractTeacher(string warning)
    {
        var first = warning.IndexOf('\'');
        var last = warning.LastIndexOf('\'');
        if (first >= 0 && last > first)
        {
            return warning[(first + 1)..last];
        }

        return warning;
    }
}
