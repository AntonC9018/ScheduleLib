using System.Collections.Immutable;
using FmiScheduleUpdates;
using Microsoft.Extensions.Options;
using ScheduleService.Timetables;

namespace ScheduleService.Updates;

/// <param name="Sources">The files that the timetable was read from.</param>
/// <param name="Version">The version of the timetable.</param>
/// <param name="ChangedAt">When the service first saw this version.</param>
/// <param name="Timetable">The lessons.</param>
public sealed record StoredTimetable(
    ImmutableArray<ScheduleSourceHash> Sources,
    string Version,
    DateTimeOffset ChangedAt,
    Timetable Timetable);

/// <summary>Keeps the last imported timetable, so a restart doesn't depend on the website.</summary>
public sealed class TimetableStore(IOptions<ServiceOptions> options)
{
    private readonly string _path = Path.Combine(options.Value.DataDirectory, "timetable.json");

    public async Task<StoredTimetable?> TryLoadAsync(CancellationToken cancellationToken)
    {
        return await AtomicFile.TryReadAsync<StoredTimetable>(_path, cancellationToken);
    }

    public async Task SaveAsync(StoredTimetable timetable, CancellationToken cancellationToken)
    {
        await AtomicFile.WriteAsync(
            _path,
            timetable,
            cancellationToken);
    }
}
