using System.Security.Cryptography;
using System.Text.Json;
using FmiWebsiteInterop;

namespace FmiScheduleUpdates;

public sealed record ScheduleSourceHash(
    int Year,
    string Url,
    string Sha256,
    DateOnly? UploadDate)
{
    public static ScheduleSourceHash Of(FmiScheduleDownload download)
    {
        var contentHash = SHA256.HashData(download.Content);
        var link = download.Link;
        return new(
            link.Year,
            Url: link.Url.AbsoluteUri,
            Sha256: Convert.ToHexStringLower(contentHash),
            link.UploadDate);
    }
}

public sealed record ScheduleUpdateState(int Version, DateOnly PeriodStart, IReadOnlyList<ScheduleSourceHash> Sources);

public sealed record ScheduleUpdate(
    DateOnly PeriodStart,
    IReadOnlyList<FmiScheduleDownload> Downloads,
    IReadOnlyList<ScheduleSourceHash> Sources)
{
    /// <summary>
    /// The timetables of dated lessons and exams. What can't be read in them is reported and doesn't
    /// stop the import.
    /// </summary>
    public IReadOnlyList<DatedSource> DatedSources { get; init; } = [];

    /// <summary>
    /// The weekly PDFs of the other semester. Only their groups are taken, because those have exams
    /// whichever semester their own PDF is of.
    /// </summary>
    public IReadOnlyList<FmiScheduleDownload> GroupSources { get; init; } = [];
}

public sealed record ScheduleUpdateResult(bool Updated, DateOnly PeriodStart);

/// <summary>Commits the hash checkpoint only after the consumer successfully imports and exports the complete snapshot.</summary>
public sealed class FmiScheduleUpdater(
    Func<CancellationToken, Task<IReadOnlyList<FmiScheduleDownload>>> download,
    TimeProvider? clock = null)
{
    private readonly TimeProvider _clock = clock ?? TimeProvider.System;

    private static readonly JsonSerializerOptions Json = new()
    {
        WriteIndented = true,
    };

    public async Task<ScheduleUpdateResult> RunAsync(
        string stateFile,
        Func<ScheduleUpdate, CancellationToken, Task> importAndExport,
        CancellationToken cancellationToken = default)
    {
        stateFile = Path.GetFullPath(stateFile);

        var stateDirectory = Path.GetDirectoryName(stateFile)!;
        Directory.CreateDirectory(stateDirectory);

        // FileShare.None rejects concurrent writers before either starts downloading.
        await using var gate = new FileStream(
            $"{stateFile}.lock",
            FileMode.OpenOrCreate,
            FileAccess.ReadWrite,
            FileShare.None);
        ScheduleUpdateState? previous = null;
        if (File.Exists(stateFile))
        {
            await using var input = File.OpenRead(stateFile);
            previous = await JsonSerializer.DeserializeAsync<ScheduleUpdateState>(
                    input,
                    Json,
                    cancellationToken)
                ?? throw new FormatException("Empty schedule hash checkpoint.");

            bool IsInvalidCheckpoint()
            {
                if (previous.Version != 1)
                {
                    return true;
                }

                if (previous.Sources is null)
                {
                    return true;
                }

                if (!previous.Sources.Select(s => s.Year)
                        .Order()
                        .SequenceEqual(new[]
                        {
                            1,
                            2,
                            3,
                        }))
                {
                    return true;
                }

                static bool HasInvalidHash(ScheduleSourceHash source)
                {
                    if (source.Sha256 is not { Length: 64 })
                    {
                        return true;
                    }

                    if (source.Sha256.Any(c => !char.IsAsciiHexDigit(c)))
                    {
                        return true;
                    }

                    return false;
                }

                if (previous.Sources.Any(HasInvalidHash))
                {
                    return true;
                }

                return false;
            }

            if (IsInvalidCheckpoint())
            {
                throw new FormatException("Invalid or unsupported schedule hash checkpoint.");
            }
        }
        var downloads = await download(cancellationToken);
        if (!downloads.Select(d => d.Link.Year)
                .Order()
                .SequenceEqual(new[]
                {
                    1,
                    2,
                    3,
                }))
        {
            throw new FormatException("An update requires all three bachelor schedules.");
        }

        var sources = downloads.Select(ScheduleSourceHash.Of)
            .ToArray();
        var changed = sources.Where(source =>
            {
                var previousHash = previous?.Sources.SingleOrDefault(saved => saved.Year == source.Year)?.Sha256;
                return !string.Equals(
                    previousHash,
                    source.Sha256,
                    StringComparison.OrdinalIgnoreCase);
            })
            .ToArray();
        if (changed.Length == 0 && previous?.Sources.Count == sources.Length)
        {
            return new(false, previous.PeriodStart);
        }

        var today = DateOnly.FromDateTime(_clock.GetLocalNow().DateTime);
        // A single period represents this complete snapshot. Each changed source
        // contributes its upload date, or today when the site supplies none.
        var period = changed.Select(s => s.UploadDate ?? today)
            .DefaultIfEmpty(today)
            .Max();
        if (period > today)
        {
            throw new FutureScheduleUploadDateException(period);
        }

        await importAndExport(
            new(
                period,
                downloads,
                sources),
            cancellationToken);
        cancellationToken.ThrowIfCancellationRequested();
        var temporary = $"{stateFile}.{Guid.NewGuid().ToString("N")}.tmp";
        try
        {
            await using (var output = new FileStream(
                             temporary,
                             FileMode.CreateNew,
                             FileAccess.Write,
                             FileShare.None))
            {
                await JsonSerializer.SerializeAsync(
                    output,
                    new ScheduleUpdateState(
                        1,
                        period,
                        sources),
                    Json,
                    cancellationToken);
                output.Flush(flushToDisk: true);
            }
            File.Move(
                sourceFileName: temporary,
                destFileName: stateFile,
                overwrite: true);
        }
        finally
        {
            if (File.Exists(temporary))
            {
                File.Delete(temporary);
            }
        }
        return new(true, period);
    }
}
