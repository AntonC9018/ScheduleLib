using System.Text.Json;
using FmiScheduleUpdates;
using ScheduleLib;
using ScheduleLib.Application.Core;
using ScheduleLib.Application.Core.Helper;
using ScheduleLib.Generation;
using ScheduleLib.ScheduleDefaults;

namespace FmiScheduleImport;

public static class FmiPdfImport
{
    public static async Task GenerateAsync(
        ScheduleUpdate update,
        string outputPath,
        bool strict = false,
        CancellationToken cancellationToken = default)
    {
        if (Directory.Exists(outputPath)
            && Directory.EnumerateFileSystemEntries(outputPath)
                .Any())
        {
            throw new IOException("Output directory must be absent or empty.");
        }

        var imported = FmiScheduleImporter.Import(
            update,
            strict,
            cancellationToken);
        var schedule = imported.Schedule;
        var cells = imported.Cells;
        if (imported.SourceConflicts is { } conflicts)
        {
            await Console.Error.WriteLineAsync($"Source conflicts retained in generated documents:\n{conflicts}");
        }

        string directory = Path.GetFullPath(outputPath);
        var output = new OutputDirectory(directory);
        output.Initialize();

        var reportPath = Path.Combine(outputPath, "import-report.json");
        await File.WriteAllTextAsync(
            path: reportPath,
            contents: JsonSerializer.Serialize(
                new
                {
                    update.PeriodStart,
                    Cells = cells.Count,
                    Groups = schedule.Groups.Length,
                    Teachers = schedule.Teachers.Length,
                    Lessons = schedule.EnumerateAllLessons()
                        .Count(),
                    imported.SourceConflicts,
                    CohortProjection =
                        "Teaching-section Gr.1/Gr.2 are options of the humanistic choice bloc, independently of academic-group I/II. Shared lectures belong to both.",
                },
                new JsonSerializerOptions
                {
                    WriteIndented = true,
                }));
        var schedulePath = Path.Combine(outputPath, "schedule.json");
        await ScheduleSerializer.Serialize()
            .Input(schedule)
            .Output(schedulePath)
            .ExecuteAsync(cancellationToken);
        LessonTextDisplayHandler.Services lessonTextDisplayServices = new(
            new SubGroupNumberDisplayHandler(),
            new ParityDisplayHandler(),
            new LessonTypeDisplayHandler());
        var lessonTimeConfig = imported.TimeConfig;
        var timeSlotDisplay = new TimeSlotDisplayHandler();
        var dayNameProvider = new DayNameProvider();
        var specializationRegistry = Config.SpecializationRegistry;
        var handler = new GeneratePdfsForGroupsAndTeachersTaskHandler(
            lessonTextDisplayServices,
            lessonTimeConfig,
            timeSlotDisplay,
            dayNameProvider,
            specializationRegistry,
            schedule);
        await handler.Run(new()
        {
            CancellationToken = cancellationToken,
            OutputDirectory = output,
        });
        var sourceDirectory = Path.Combine(outputPath, "sources");
        Directory.CreateDirectory(sourceDirectory);
        foreach (var source in update.Downloads)
        {
            await File.WriteAllBytesAsync(
                Path.Combine(sourceDirectory, $"orar{source.Link.Year}.pdf"),
                source.Content,
                cancellationToken);
        }

        await File.WriteAllTextAsync(
            path: Path.Combine(sourceDirectory, "cells.json"),
            contents: JsonSerializer.Serialize(
                cells,
                new JsonSerializerOptions
                {
                    WriteIndented = true,
                }),
            cancellationToken);
        await File.WriteAllTextAsync(
            path: Path.Combine(sourceDirectory, "sources.json"),
            contents: JsonSerializer.Serialize(
                update.Sources,
                new JsonSerializerOptions
                {
                    WriteIndented = true,
                }),
            cancellationToken);
    }
}
