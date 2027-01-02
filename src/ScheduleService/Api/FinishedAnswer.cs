using System.Collections.Immutable;
using System.IO.Compression;
using System.Security.Cryptography;
using Microsoft.Net.Http.Headers;

namespace ScheduleService.Api;

/// <summary>
/// The bytes of an answer, as they are and in each compression that made them smaller. Compressing
/// costs more than everything else about a repeated answer, so it happens once.
/// </summary>
internal sealed class FinishedAnswer : IResult
{
    private readonly ImmutableArray<Form> _compressed;
    private readonly IResult _plain;

    private FinishedAnswer(
        IResult plain,
        ImmutableArray<Form> compressed,
        long size)
    {
        _plain = plain;
        _compressed = compressed;
        Size = size;
    }

    /// <summary>In bytes, over all forms.</summary>
    public long Size { get; }

    private sealed record Form(string Encoding, IResult Result);

    private readonly record struct CompressedContent(string Encoding, byte[] Bytes);

    private delegate Stream Compression(Stream output);

    public static FinishedAnswer Create(
        byte[] content,
        string contentType,
        string? fileName = null)
    {
        // Weak, because each form sends the same answer as different bytes.
        var hash = Convert.ToHexStringLower(SHA256.HashData(content));
        var tag = new EntityTagHeaderValue($"\"{hash[..32]}\"", isWeak: true);

        // Most preferred first.
        CompressedContent[] candidates =
        [
            new("br", Compress(content, output => new BrotliStream(output, CompressionLevel.Optimal))),
            new("gzip", Compress(content, output => new GZipStream(output, CompressionLevel.Optimal))),
        ];
        var compressed = candidates
            .Where(candidate => candidate.Bytes.Length < content.Length)
            .ToArray();
        var size = content.Length + compressed.Sum(form => form.Bytes.Length);
        return new(
            CreateResult(content),
            [.. compressed.Select(form => new Form(form.Encoding, CreateResult(form.Bytes)))],
            size);

        IResult CreateResult(byte[] bytes)
        {
            return TypedResults.Bytes(
                bytes,
                contentType: contentType,
                fileDownloadName: fileName,
                entityTag: tag);
        }
    }

    public Task ExecuteAsync(HttpContext httpContext)
    {
        var headers = httpContext.Response.Headers;
        headers.Append(HeaderNames.Vary, HeaderNames.AcceptEncoding);
        var accepted = httpContext.Request
            .GetTypedHeaders()
            .AcceptEncoding;
        var form = _compressed.FirstOrDefault(form => IsAccepted(accepted, form.Encoding));
        if (form is null)
        {
            return _plain.ExecuteAsync(httpContext);
        }

        headers.ContentEncoding = form.Encoding;
        return form.Result.ExecuteAsync(httpContext);
    }

    private static bool IsAccepted(IList<StringWithQualityHeaderValue> accepted, string encoding)
    {
        return accepted.Any(value => value.Quality is not 0
            && value.Value.Equals(encoding, StringComparison.OrdinalIgnoreCase));
    }

    private static byte[] Compress(byte[] content, Compression start)
    {
        using var output = new MemoryStream();
        using (var compression = start(output))
        {
            compression.Write(content);
        }
        return output.ToArray();
    }
}
