using System.IO.Compression;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace ScheduleLib.Cli;

public abstract class WebsiteExportResult : ExportResult
{
    [JsonPropertyOrder(-1)] public int FileCount { get; internal set; }

    [JsonPropertyOrder(-1)] public string? ZipPath { get; internal set; }

    internal override string Counts => $"{FileCount} files";
}

internal static class WebsiteExportRequest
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
                ReadsTeacherWebsite = true,
            },
        };
    }
}

/// <summary>The files one website export uploads: a JSON file per teacher and a ZIP of all of them.</summary>
internal sealed class WebsiteArtifacts<TResult>(ExportRun<TResult> export) where TResult : WebsiteExportResult
{
    private readonly SortedDictionary<string, byte[]> _files = new(StringComparer.Ordinal);
    private readonly HashSet<string> _names = new(StringComparer.OrdinalIgnoreCase);

    public void Add(string name, byte[] content)
    {
        if (!_names.Add(name))
        {
            throw new DuplicateWebsiteArtifactNameException(name);
        }

        _files.Add(name, content);
        export.Result.FileCount = _files.Count;
    }

    public async Task Publish(
        string zipName,
        string noFilesWarning,
        CancellationToken cancellationToken)
    {
        WebsiteArtifacts.ValidateNames(_files.Keys);
        foreach (var (name, content) in _files)
        {
            // Parsing is the check that the file is valid JSON.
            using var _ = JsonDocument.Parse(content);
            await PublishBytes(
                name,
                content,
                cancellationToken);
        }

        var zip = await WebsiteArtifacts.Zip(_files, cancellationToken);
        var zipPath = await PublishBytes(
            zipName,
            zip,
            cancellationToken);
        WebsiteArtifacts.VerifyZip(zipPath, _files.Keys);
        export.Result.ZipPath = zipPath;
        if (_files.Count == 0)
        {
            export.Warnings.Add(noFilesWarning);
        }
    }

    private Task<string> PublishBytes(
        string name,
        byte[] content,
        CancellationToken cancellationToken)
    {
        return export.Artifacts.Publish(
            name,
            async (stream, token) => await stream.WriteAsync(content, token),
            cancellationToken);
    }
}

internal static class WebsiteArtifacts
{
    private static readonly char[] PathCharacters = ['\\', '/', ':'];

    private static readonly HashSet<string> ReservedNames = new(StringComparer.OrdinalIgnoreCase)
    {
        "schedulelib-manifest.json",
        ".schedulelib-output.lock",
    };

    /// <summary>
    /// Slugs come from the website and become file names, so each must be a plain name that is unique
    /// regardless of case and is not a file the output directory keeps for itself.
    /// </summary>
    public static void ValidateNames(IEnumerable<string> names)
    {
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var name in names)
        {
            if (!IsPlainFileName(name) || ReservedNames.Contains(name))
            {
                throw new InvalidWebsiteArtifactNameException(name);
            }

            if (!seen.Add(name))
            {
                throw new DuplicateWebsiteArtifactNameException(name);
            }
        }
    }

    private static bool IsPlainFileName(string name)
    {
        if (string.IsNullOrWhiteSpace(name) || name is "." or "..")
        {
            return false;
        }

        if (name != Path.GetFileName(name))
        {
            return false;
        }

        if (name.IndexOfAny(PathCharacters) >= 0)
        {
            return false;
        }

        return true;
    }

    public static async Task<byte[]> Zip(
        IReadOnlyDictionary<string, byte[]> files,
        CancellationToken cancellationToken)
    {
        using var buffer = new MemoryStream();
        await using (var zip = new ZipArchive(
                         buffer,
                         ZipArchiveMode.Create,
                         leaveOpen: true))
        {
            foreach (var (name, content) in files)
            {
                var entry = zip.CreateEntry(name, CompressionLevel.SmallestSize);
                await using var entryStream = await entry.OpenAsync(cancellationToken);
                await entryStream.WriteAsync(content, cancellationToken);
            }
        }

        return buffer.ToArray();
    }

    public static void VerifyZip(string zipPath, IEnumerable<string> expectedNames)
    {
        using var zip = ZipFile.OpenRead(zipPath);
        var actual = zip.Entries.Where(x => !string.IsNullOrEmpty(x.Name))
            .Select(x => x.FullName)
            .ToHashSet(StringComparer.Ordinal);
        var expected = expectedNames.ToHashSet(StringComparer.Ordinal);
        if (!actual.SetEquals(expected))
        {
            var missing = expected.Except(actual, StringComparer.Ordinal)
                .OrderBy(x => x, StringComparer.Ordinal)
                .ToArray();
            var extra = actual.Except(expected, StringComparer.Ordinal)
                .OrderBy(x => x, StringComparer.Ordinal)
                .ToArray();
            throw WebsiteZipContentMismatch.CreateException(
                zipPath,
                missing: missing,
                extra: extra);
        }
    }
}

internal sealed class DuplicateWebsiteArtifactNameException : IOException
{
    internal DuplicateWebsiteArtifactNameException(string artifactName)
        : base($"Duplicate website artifact name: {artifactName}")
        => ArtifactName = artifactName;

    public string ArtifactName { get; }
}

internal sealed class InvalidWebsiteArtifactNameException : IOException
{
    internal InvalidWebsiteArtifactNameException(string? artifactName)
        : base($"Invalid website artifact name: {artifactName}")
        => ArtifactName = artifactName;

    public string? ArtifactName { get; }
}

internal sealed record WebsiteZipContentMismatch(
    string ZipPath,
    IReadOnlyList<string> Missing,
    IReadOnlyList<string> Extra)
{
    internal static InvalidDataException CreateException(
        string zipPath,
        string[] missing,
        string[] extra)
    {
        // InvalidDataException is sealed; preserve callers' existing catch contract.
#pragma warning disable CR1600 // Typed failure context is attached below instead of subclassing a sealed framework type.
        var error = new InvalidDataException(
            $"ZIP content mismatch in {zipPath}: missing [{string.Join(", ", missing)}], extra [{string.Join(", ", extra)}].");
#pragma warning restore CR1600
        error.Data[typeof(WebsiteZipContentMismatch)] = new WebsiteZipContentMismatch(
            zipPath,
            Missing: Array.AsReadOnly((string[]) missing.Clone()),
            Extra: Array.AsReadOnly((string[]) extra.Clone()));
        return error;
    }
}
