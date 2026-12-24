using DocumentFormat.OpenXml.Packaging;

namespace ScheduleLib.Cli;

public sealed class TeacherExportResult : ExportResult
{
    public string? Teacher { get; set; }

    public int WorkbookCount { get; set; }

    internal override string Counts => $"{WorkbookCount} workbooks";
}

internal static class TeacherExportRequest
{
    public static ExportRequest Create(
        string command,
        OutputArguments destination,
        ResultArguments result)
    {
        return new(
            command,
            destination,
            result)
        {
            Failures = new()
            {
                PublishesArtifacts = true,
                ReportsTimeoutMessage = true,
            },
            JsonReportsCancellation = true,
        };
    }
}

internal static class TeacherWorkbook
{
    public static void Verify(Stream stream, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        stream.Position = 0;
        using var workbook = SpreadsheetDocument.Open(stream, false);
        if (workbook.WorkbookPart?.WorksheetParts.Any() != true)
        {
            throw new InvalidDataException("Generated workbook has no usable worksheet.");
        }
    }
}
