using System.Text.Json;

namespace ScheduleService;

/// <summary>Files that are either written completely or not at all.</summary>
internal static class AtomicFile
{
    public static Task WriteAsync<T>(
        string path,
        T content,
        CancellationToken cancellationToken)
    {
        return WriteAsync(
            path,
            output => JsonSerializer.SerializeAsync(
                output,
                content,
                ServiceJson.Options,
                cancellationToken));
    }

    public static Task WriteBytesAsync(
        string path,
        byte[] content,
        CancellationToken cancellationToken)
    {
        return WriteAsync(path, WriteContentAsync);

        async Task WriteContentAsync(FileStream output)
        {
            await output.WriteAsync(content, cancellationToken);
        }
    }

    private static async Task WriteAsync(string path, Func<FileStream, Task> writeContent)
    {
        var directory = Path.GetDirectoryName(path)!;
        Directory.CreateDirectory(directory);
        var temporaryPath = $"{path}.tmp";
        var options = new FileStreamOptions
        {
            Mode = FileMode.Create,
            Access = FileAccess.Write,
        };
        if (!OperatingSystem.IsWindows())
        {
            options.UnixCreateMode = UnixFileMode.UserRead | UnixFileMode.UserWrite;
        }
        await using (var output = new FileStream(temporaryPath, options))
        {
            await writeContent(output);
            output.Flush(flushToDisk: true);
        }
        File.Move(
            sourceFileName: temporaryPath,
            destFileName: path,
            overwrite: true);
    }

    /// <summary>Null when the file doesn't exist.</summary>
    public static async Task<T?> TryReadAsync<T>(string path, CancellationToken cancellationToken)
        where T : class
    {
        if (!File.Exists(path))
        {
            return null;
        }
        await using var input = File.OpenRead(path);
        try
        {
            var content = await JsonSerializer.DeserializeAsync<T>(
                input,
                ServiceJson.Options,
                cancellationToken);
            if (content is null)
            {
                throw new InvalidDataFileException(path, cause: null);
            }
            return content;
        }
        catch (JsonException e)
        {
            throw new InvalidDataFileException(path, e);
        }
    }
}

public sealed class InvalidDataFileException(string path, Exception? cause)
    : Exception($"The data file {path} isn't readable.", cause)
{
    public string Path { get; } = path;
}
