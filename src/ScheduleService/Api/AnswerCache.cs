using System.Text.Json;
using Microsoft.Extensions.Caching.Memory;
using ScheduleService.Updates;

namespace ScheduleService.Api;

/// <summary>
/// Keeps finished answers, already compressed, so that a popular question costs one lookup. An answer
/// belongs to a version of the timetable, and those of older versions are dropped when nobody asks
/// for them.
/// </summary>
public sealed class AnswerCache : IDisposable
{
    public const string CacheControl = "public, max-age=30";

    private const long MaxBytes = 64 * 1024 * 1024;
    private static readonly TimeSpan UnusedLifetime = TimeSpan.FromMinutes(30);
    private readonly MemoryCache _answers = new(new MemoryCacheOptions
    {
        SizeLimit = MaxBytes,
    });

    public IResult Json<T>(
        PublishedTimetable timetable,
        string question,
        Func<T> create)
    {
        return Get(
            timetable,
            question,
            () =>
            {
                var content = JsonSerializer.SerializeToUtf8Bytes(create(), ServiceJson.Options);
                return FinishedAnswer.Create(content, contentType: "application/json; charset=utf-8");
            });
    }

    public IResult Calendar(
        PublishedTimetable timetable,
        string fileName,
        string question,
        Func<byte[]> create)
    {
        return Get(
            timetable,
            question,
            () =>
            {
                var content = create();
                return FinishedAnswer.Create(
                    content,
                    contentType: "text/calendar; charset=utf-8",
                    fileName: fileName);
            });
    }

    public void Dispose()
    {
        _answers.Dispose();
    }

    private FinishedAnswer Get(
        PublishedTimetable timetable,
        string question,
        Func<FinishedAnswer> create)
    {
        var key = (timetable.Version, question);
        if (_answers.TryGetValue(key, out FinishedAnswer? cached))
        {
            return cached!;
        }

        var answer = create();
        using var entry = _answers.CreateEntry(key);
        entry.Value = answer;
        entry.Size = answer.TotalBytes;
        entry.SlidingExpiration = UnusedLifetime;
        return answer;
    }
}
