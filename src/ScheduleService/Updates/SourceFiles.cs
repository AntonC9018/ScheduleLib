using System.Collections.Immutable;
using System.Security.Cryptography;
using System.Text;
using FmiScheduleUpdates;
using FmiWebsiteInterop;
using Microsoft.Extensions.Options;
using ScheduleService.Timetables;

namespace ScheduleService.Updates;

/// <summary>A file of the website as it was when a timetable was read from it.</summary>
public sealed record SourceFile(string Url, string Sha256)
{
    public static SourceFile Of(Uri url, byte[] content)
    {
        var hash = SHA256.HashData(content);
        return new(Url: url.AbsoluteUri, Sha256: Convert.ToHexStringLower(hash));
    }
}

/// <summary>Everything that a timetable is made from.</summary>
public sealed record TimetableSources
{
    public required SourceSelection Selection { get; init; }
    public required ImmutableArray<FmiScheduleDownload> Lessons { get; init; }

    /// <inheritdoc cref="SourceSelection.LessonsOfOtherSemester"/>
    public required ImmutableArray<FmiScheduleDownload> LessonsOfOtherSemester { get; init; }

    public required ImmutableArray<DatedSource> DatedSources { get; init; }
    public required ImmutableArray<SourceFile> Files { get; init; }

    /// <summary>The files that couldn't be downloaded.</summary>
    public required ImmutableArray<string> Problems { get; init; }

    public bool AreSameAs(TimetableSources? other)
    {
        if (other is null)
        {
            return false;
        }
        if (other.Selection.PeriodStart != Selection.PeriodStart)
        {
            return false;
        }
        if (!other.Selection.Periods.SequenceEqual(Selection.Periods))
        {
            return false;
        }
        if (!other.Files.SequenceEqual(Files))
        {
            return false;
        }
        return true;
    }
}

/// <summary>
/// Downloads the files of a semester. The weekly timetables have to be there. Of the others the last
/// good copy is used when one can't be downloaded, because they are on other sites and nobody should
/// lose the weekly lessons over them.
/// </summary>
public sealed partial class SourceFiles(
    FmiScheduleClient website,
    IOptions<ServiceOptions> options,
    ILogger<SourceFiles> logger)
{
    private readonly string _directory = Path.Combine(options.Value.DataDirectory, "sources");

    public async Task<TimetableSources> DownloadAllAsync(SourceSelection selection, CancellationToken cancellationToken)
    {
        var lessons = await website.DownloadLessonsAsync(selection.Lessons, cancellationToken);
        var lessonsOfOtherSemester = await website.DownloadLessonsAsync(
            selection.LessonsOfOtherSemester,
            cancellationToken);
        var files = lessons.Concat(lessonsOfOtherSemester)
            .Select(download => SourceFile.Of(download.Link.Url, download.Content))
            .ToList();
        var datedSources = new List<DatedSource>();
        var problems = new List<string>();
        RequestedFile[] allRequested = [.. FindDated(selection)];
        foreach (var requested in allRequested)
        {
            var content = await DownloadOrReuseAsync(
                requested,
                problems,
                cancellationToken);
            if (content is null)
            {
                continue;
            }
            files.Add(SourceFile.Of(requested.Url, content));
            datedSources.Add(new(
                requested.Name,
                requested.Kind,
                content));
        }
        DeleteOtherCopies(allRequested);
        return new()
        {
            Selection = selection,
            Lessons = [.. lessons],
            LessonsOfOtherSemester = [.. lessonsOfOtherSemester],
            DatedSources = [.. datedSources],
            Files = [.. files],
            Problems = [.. problems],
        };
    }

    private readonly record struct RequestedFile(
        string Name,
        DatedSourceKind Kind,
        Uri Url);

    private static IEnumerable<RequestedFile> FindDated(SourceSelection selection)
    {
        var partTime = selection.PartTimeLessons.Select(link => new RequestedFile(
            Describe("Part-time lessons", link),
            DatedSourceKind.PartTimeLessons,
            link.Url));
        var exams = selection.Exams.Select(link => new RequestedFile(
            Describe("Exams", link),
            DatedSourceKind.Exams,
            link.Url));
        return partTime.Concat(exams);

        static string Describe(string content, FmiTimetableLink link)
        {
            var years = string.Join(", ", link.Years);
            if (link.Dates is not { } dates)
            {
                return $"{content} of years {years}";
            }
            return $"{content} of years {years} from {dates.Start:yyyy-MM-dd}";
        }
    }

    private async Task<byte[]?> DownloadOrReuseAsync(
        RequestedFile requested,
        List<string> problems,
        CancellationToken cancellationToken)
    {
        bool IsDownloadFailure(Exception e)
        {
            if (cancellationToken.IsCancellationRequested)
            {
                return false;
            }
            if (e is not (HttpRequestException or TaskCanceledException or UnexpectedFmiFileException))
            {
                return false;
            }
            return true;
        }

        var copy = FindCopyPath(requested.Url);
        try
        {
            var content = await DownloadDatedAsync(requested, cancellationToken);
            await AtomicFile.WriteBytesAsync(
                copy,
                content,
                cancellationToken);
            return content;
        }
        catch (Exception e) when (IsDownloadFailure(e))
        {
            LogFailedDownload(requested.Name, e);
        }

        if (!File.Exists(copy))
        {
            problems.Add($"{requested.Name}: can't be downloaded.");
            return null;
        }
        problems.Add($"{requested.Name}: can't be downloaded, so the last copy is used.");
        return await File.ReadAllBytesAsync(copy, cancellationToken);
    }

    private void DeleteOtherCopies(RequestedFile[] requested)
    {
        if (!Directory.Exists(_directory))
        {
            return;
        }
        var used = requested.Select(file => FindCopyPath(file.Url))
            .ToHashSet();
        foreach (var path in Directory.EnumerateFiles(_directory)
                     .Where(path => !used.Contains(path)))
        {
            File.Delete(path);
        }
    }

    private Task<byte[]> DownloadDatedAsync(RequestedFile requested, CancellationToken cancellationToken)
    {
        return requested.Kind switch
        {
            DatedSourceKind.PartTimeLessons => website.DownloadWorkbookAsync(requested.Url, cancellationToken),
            DatedSourceKind.Exams => website.DownloadPdfAsync(requested.Url, cancellationToken),
            _ => throw new UnsupportedDatedSourceKindException(requested.Kind),
        };
    }

    private string FindCopyPath(Uri url)
    {
        var hash = SHA256.HashData(Encoding.UTF8.GetBytes(url.AbsoluteUri));
        return Path.Combine(_directory, Convert.ToHexStringLower(hash));
    }

    [LoggerMessage(LogLevel.Warning, "{Source} can't be downloaded")]
    private partial void LogFailedDownload(string source, Exception e);
}
