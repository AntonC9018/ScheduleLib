using System.Security.Cryptography;
using System.Text.Json;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Net.Http.Headers;
using ScheduleService.Updates;

namespace ScheduleService.Api;

/// <summary>
/// Keeps finished answers, so that a popular question costs one lookup. An answer belongs to a version
/// of the timetable, and those of older versions are dropped when nobody asks for them.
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

    private sealed record Answer(byte[] Content, EntityTagHeaderValue Tag);

    public IResult Json<T>(
        PublishedTimetable timetable,
        string question,
        Func<T> create)
    {
        var answer = Get(
            timetable,
            question,
            () => JsonSerializer.SerializeToUtf8Bytes(create(), ServiceJson.Options));
        return TypedResults.Bytes(
            answer.Content,
            "application/json; charset=utf-8",
            entityTag: answer.Tag);
    }

    public IResult File(
        PublishedTimetable timetable,
        string fileName,
        string question,
        Func<byte[]> create)
    {
        var answer = Get(
            timetable,
            question,
            create);
        return TypedResults.Bytes(
            answer.Content,
            contentType: "text/calendar; charset=utf-8",
            fileDownloadName: fileName,
            entityTag: answer.Tag);
    }

    public void Dispose()
    {
        _answers.Dispose();
    }

    private Answer Get(
        PublishedTimetable timetable,
        string question,
        Func<byte[]> create)
    {
        var key = (timetable.Version, question);
        if (_answers.TryGetValue(key, out Answer? cached))
        {
            return cached!;
        }

        var content = create();
        var hash = Convert.ToHexStringLower(SHA256.HashData(content));

        // Weak, because compression sends the same answer as different bytes.
        var tag = new EntityTagHeaderValue($"\"{hash[..32]}\"", isWeak: true);
        var answer = new Answer(content, tag);
        using var entry = _answers.CreateEntry(key);
        entry.Value = answer;
        entry.Size = content.Length;
        entry.SlidingExpiration = UnusedLifetime;
        return answer;
    }
}
