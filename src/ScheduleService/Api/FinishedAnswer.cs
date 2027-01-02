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
    private const string PlainEncoding = "identity";
    private readonly ImmutableArray<Form> _compressed;
    private readonly IResult _plain;

    private FinishedAnswer(
        IResult plain,
        ImmutableArray<Form> compressed,
        long totalBytes)
    {
        _plain = plain;
        _compressed = compressed;
        TotalBytes = totalBytes;
    }

    /// <summary>Over all forms.</summary>
    public long TotalBytes { get; }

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
        var totalBytes = content.Length + compressed.Sum(form => form.Bytes.Length);
        return new(
            CreateResult(content),
            [.. compressed.Select(form => new Form(form.Encoding, CreateResult(form.Bytes)))],
            totalBytes);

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
        if (FindPreferred(accepted) is not { } form)
        {
            return _plain.ExecuteAsync(httpContext);
        }

        headers.ContentEncoding = form.Encoding;
        return form.Result.ExecuteAsync(httpContext);
    }

    /// <summary>Null when the client prefers the plain bytes, or accepts nothing else.</summary>
    private Form? FindPreferred(IList<StringWithQualityHeaderValue> accepted)
    {
        var best = _compressed.MaxBy(form => QualityOf(accepted, form.Encoding) ?? 0);
        if (best is null)
        {
            return null;
        }
        var quality = QualityOf(accepted, best.Encoding) ?? 0;
        var qualityOfPlain = QualityOf(accepted, PlainEncoding) ?? 0;
        if (quality <= 0 || quality < qualityOfPlain)
        {
            return null;
        }
        return best;
    }

    /// <summary>How much the client wants an encoding, from 0 to 1. Null when it doesn't say.</summary>
    private static double? QualityOf(IList<StringWithQualityHeaderValue> accepted, string encoding)
    {
        var stated = accepted.FirstOrDefault(value => value.Value.Equals(encoding, StringComparison.OrdinalIgnoreCase));
        if (stated is null)
        {
            return null;
        }
        return stated.Quality ?? 1;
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
