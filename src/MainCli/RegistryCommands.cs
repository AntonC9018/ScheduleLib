using CommandDotNet;

namespace ScheduleLib.Cli;

public sealed partial class Commands
{
    [Subcommand] public RegistryCommands? Registry { get; set; }
}

[Command("registry")]
public sealed class RegistryCommands
{
    [Subcommand] public RegistrySyncCommand? Sync { get; set; }

    [Subcommand] public RegistryCleanupIntakeLabsCommand? CleanupIntakeLabs { get; set; }

    [Subcommand] public RegistryImportGradesCommand? ImportGrades { get; set; }

    [Subcommand] public RegistryHistoryCommand? History { get; set; }

    [Subcommand] public RegistryHistoryTopicsCommand? HistoryTopics { get; set; }
}

public sealed class ApplyArguments : IArgumentModel
{
    [Option(
        "apply",
        Description = "Recompute current remote state and execute changes. Without this flag, only preview.")]
    public bool Apply { get; set; }
}
