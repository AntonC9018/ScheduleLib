using Anton.Utilities.DependencyInjection.ScopePlans;
using Anton.Utilities.ScopedConfigs;
using CommandDotNet;
using ScheduleLib.Application.Config;

namespace ScheduleLib.Cli;

public sealed partial class Commands
{
    [Subcommand] public DriveCommands? Drive { get; set; }
}

[Command(
    "drive",
    Description = "Generate and preview or apply the existing schedule bundle using provisioned Google authorization.")]
public sealed class DriveCommands
{
    [Subcommand] public DrivePublishCommand? Publish { get; set; }
}

[Command(
    "publish",
    Description =
        "Generate all-teacher XLSX, free-room XLSX, group/partition/teacher PDF and ICS files. Workbook/PDF/ICS use the latest period; free rooms use all weekly periods. Preview actual Drive account/folder and all creates/updates/deletes by default. --apply recomputes under a local account/folder lock. Matching names are always updated; unmatched remote files are deleted. Requires a teacher --profile and provisioned auth login google; no consent is opened.")]
public sealed class DrivePublishCommand(ScopeForkFactory<DrivePublishWorkflow> workflows, CliRun run)
{
    private static readonly GoogleFailureMessages Messages = new()
    {
        Timeout = "Drive request timed out or was interrupted before remote application.",
        Network = "Drive remote state request failed. Check the connection and retry.",
        Busy = "Another operation owns this output or actual Drive account/folder.",
        Access = "Local Drive bundle or lock state is inaccessible.",
        Rejected = "Drive rejected the remote state request.",
        Unexpected = "Drive publication failed before remote application.",
        Io = "",
        IncludeIoDetails = true,
    };

    [DefaultCommand]
    public async Task<int> Run(
        SourceArguments source,
        SettingsArguments settings,
        OutputArguments destination,
        ResultArguments resultArgs,
        ApplyArguments apply,
        CancellationToken cancellationToken = default)
    {
        using var context = run.CreateContext(
            "drive publish",
            resultArgs,
            cancellationToken);
        if (!context.Start())
        {
            return CliExit.InvalidArguments;
        }

        var sync = new RemoteRun<DriveSyncResult>(context, apply.Apply);
        var artifacts = new CommandArtifacts(context, destination);
        var publication = new DrivePublication(sync, artifacts);
        var token = context.Cancellation.Token;
        var (exit, errors) = await Publish();
        var data = publication.Sync.Result;
        var paths = await context.CompleteArtifacts(exit);
        return context.Finish(new CliCompletion<DriveSyncResult?>(
            exit,
            errors,
            data)
        {
            Summary = Summary(context.Artifacts, data),
            Paths = paths,
            Actions = data?.Actions.Select(x => $"{x.Action} {x.Name}; id {x.FileId}")
                    .ToArray()
                ?? [],
            Warnings = [.. context.Warnings, .. data?.Warnings ?? []],
            Status = CliCommandContext.Status(exit, publication.Sync.SuccessStatus),
            RenderHuman = status =>
            {
                if (data is not null)
                {
                    context.Output.WriteHuman(
                        $"{status}: account {data.AccountEmail} ({data.Account}); folder {data.Folder.Name} ({data.Folder.Id})");
                }
            },
        });

        async Task<CliFailure> Publish()
        {
            try
            {
                CheckDirectories([destination.Directory, source.DataDirectory, source.CacheDirectory]);
            }
            catch (InvalidDirectoryArgumentException error)
            {
                return Classify(error);
            }

            return await publication.Sync.Execute(
                workflows,
                workflow => workflow.Run(publication, token),
                Classify);
        }

        CliFailure Classify(Exception error)
        {
            return CliRemoteFailure.ClassifyGoogle(
                error,
                context,
                settings.Profile,
                Messages,
                partialBundle: context.Artifacts?.IsPartial == true);
        }
    }

    private static void CheckDirectories(string?[] paths)
    {
        foreach (var path in paths.OfType<string>())
        {
            try
            {
                CliRuntime.ResolvePath(path);
            }
            catch (ArgumentException error)
            {
                throw new InvalidDirectoryArgumentException(
                    message: "Invalid directory argument. Supply a nonempty valid path.",
                    path: path,
                    error);
            }
            catch (NotSupportedException error)
            {
                throw new InvalidDirectoryArgumentException(
                    message: "Invalid directory argument. Supply a supported path.",
                    path: path,
                    error);
            }
            catch (PathTooLongException error)
            {
                throw new InvalidDirectoryArgumentException(
                    message: "Directory argument is too long.",
                    path: path,
                    error);
            }
        }
    }

    private static object Summary(RunOutput? output, DriveSyncResult? data)
    {
        var artifactCount = output?.PublishedPaths.Count ?? 0;
        if (data is null)
        {
            return new
            {
                outputDirectory = output?.DirectoryPath,
                artifactCount,
            };
        }

        return new
        {
            outputDirectory = output?.DirectoryPath,
            artifactCount,
            data.Account,
            data.AccountEmail,
            folder = new
            {
                data.Folder.Id,
                data.Folder.Name,
            },
            actionCount = data.Actions.Count,
            outcomeCount = data.Outcomes.Count,
        };
    }
}

/// <summary>The bundle a publication writes locally and what it then does in Drive.</summary>
public sealed record DrivePublication(RemoteRun<DriveSyncResult> Sync, CommandArtifacts Artifacts);

/// <summary>Checks the Drive settings, and loads the schedule only when they allow the publication.</summary>
public sealed class DrivePublishWorkflow(ResolvedSettings settings, ScopeForkFactory<DriveBundlePublisher> publishers)
{
    public Task Run(DrivePublication publication, CancellationToken cancellationToken)
    {
        CheckSettings();
        return publishers.RunAsync(
            _ => { },
            publisher => publisher.Run(publication, cancellationToken),
            cancellationToken);
    }

    private void CheckSettings()
    {
        if (settings.Profile is null)
        {
            throw new TeacherProfileRequiredException();
        }

        var configured = settings.Get(GoogleDriveConfig.Key);
        if (configured?.Credentials is null || string.IsNullOrWhiteSpace(configured.DriveFolderName))
        {
            throw new DriveSettingsMissingException();
        }
    }
}

public sealed class DriveBundlePublisher(
    ResolvedSettings settings,
    DriveBundle bundle,
    DataProvider<BuiltGoogleDriveConfig> driveConfig,
    IGoogleConnector<BuiltGoogleDriveConfig, IDriveSyncProvider> connector)
{
    public async Task Run(DrivePublication publication, CancellationToken cancellationToken)
    {
        var config = driveConfig.Get() ?? throw new DriveConfigurationMissingException();
        using var provider = await connector.Connect(config, cancellationToken);
        var sync = publication.Sync;
        await publication.Artifacts.Open(settings, cancellationToken);
        var artifacts = await bundle.Generate(
            publication.Artifacts,
            sync.Warnings,
            cancellationToken);
        await publication.Artifacts.Complete(cancellationToken, RunStatus.Generated);
        try
        {
            var result = await DriveSync.Run(
                provider,
                config.DriveFolderName,
                artifacts,
                sync.Apply,
                cancellationToken,
                onOutcome: sync.Stream);
            sync.Result = ExplainLogin(result);
        }
        catch (DriveStreamingException error)
        {
            sync.Result = error.PartialResult;
        }
    }

    private DriveSyncResult ExplainLogin(DriveSyncResult result)
    {
        if (result.ExitCode != CliExit.AuthenticationRequired)
        {
            return result;
        }

        var login = new AuthenticationRequiredException(provider: "google", teacher: settings.Profile!);
        return result with
        {
            Errors = [login.Message],
        };
    }
}

public sealed class DriveSettingsMissingException()
    : CommandFailureException(
        CliExit.InvalidConfiguration,
        "Google Drive credentials and folder name are required for this profile.");

public sealed class DriveConfigurationMissingException()
    : CommandFailureException(
        CliExit.InvalidConfiguration,
        "Google Drive configuration is missing for this profile.");

public sealed class InvalidDirectoryArgumentException(string message, string path, Exception inner)
    : CommandFailureException(CliExit.InvalidArguments,
        message,
        inner)
{
    public string Path { get; } = path;
}
