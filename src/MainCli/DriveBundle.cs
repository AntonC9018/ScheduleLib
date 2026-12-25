using ScheduleLib.Application.Core;

namespace ScheduleLib.Cli;

public sealed class DriveBundle(
    LatestPeriodFilteredScheduleProvider latestPeriod,
    GenerateAllTeachersExcelTaskHandler teachers,
    GenerateFreeRoomsTaskHandler freeRooms,
    GeneratePdfsForGroupsAndTeachersTaskHandler pdfs,
    GenerateIcsCalendarsTaskHandler calendars)
{
    /// <summary>Publishes every schedule file; only the files of this call are returned.</summary>
    public async Task<IReadOnlyList<DriveArtifact>> Generate(
        CommandArtifacts output,
        List<string> warnings,
        CancellationToken token)
    {
        var schedule = latestPeriod.Get();
        warnings.Add(
            "Teacher workbook, PDFs and ICS use the latest period and all groups/partitions/teachers; the selected profile is not an export filter. Free rooms inspect every weekly period.");
        await output.Publish(
            "all-teachers.xlsx",
            async (stream, ct) => await teachers.Run(new()
            {
                Schedule = schedule,
                CancellationToken = ct,
                OutputDirectory = stream,
            }),
            token);
        await output.Publish(
            "free-rooms.xlsx",
            async (stream, ct) => await freeRooms.Run(new()
            {
                CancellationToken = ct,
                OutputStream = stream,
            }),
            token);
        await pdfs.Run(new()
        {
            CancellationToken = token,
            PublishArtifact = output.Publish,
        });
        await calendars.RunAsync(new()
        {
            CancellationToken = token,
            PublishArtifact = output.Publish,
            ReportOmission = warnings.Add,
        });
        token.ThrowIfCancellationRequested();

        return output.PublishedPaths.Select(path => new DriveArtifact(Name: Path.GetFileName(path), Path: path))
            .Where(artifact => DriveSync.IsScheduleArtifact(artifact.Name))
            .ToArray();
    }
}
