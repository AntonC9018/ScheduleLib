using CommandDotNet;

namespace ScheduleLib.Cli;

public sealed class OutputArguments : IArgumentModel
{
    [Option(
        "output",
        Description =
            "Destination directory. Defaults to a unique run under output. Only unchanged manifest-owned files may be replaced.")]
    public string? Directory { get; set; }
}

[Command("export")]
public sealed class ExportCommands
{
    [Subcommand] public ExportTeachersExcelCommand? TeachersExcel { get; set; }

    [Subcommand] public ExportFreeRoomsCommand? FreeRooms { get; set; }

    [Subcommand] public ExportPdfCommand? Pdf { get; set; }

    [Subcommand] public ExportIcsCommand? Ics { get; set; }

    [Subcommand] public ExportLabDeadlinesCommand? LabDeadlines { get; set; }

    [Subcommand] public ExportPreDefenseCommand? PreDefense { get; set; }

    [Subcommand] public ExportWebsiteSchedulesCommand? WebsiteSchedules { get; set; }

    [Subcommand] public ExportWebsiteThesesCommand? WebsiteTheses { get; set; }
}
