namespace ScheduleLib.Cli;

public static class CliRuntime
{
    public static string ResolvePath(string path) => ResolvePath(path: path, basePath: Environment.CurrentDirectory);

    public static string ResolvePath(string path, string basePath)
    {
        if (string.IsNullOrWhiteSpace(path))
        {
            throw new EmptyDirectoryPathException(path);
        }

        return Path.GetFullPath(path: path, basePath: basePath);
    }

    internal sealed class EmptyDirectoryPathException : ArgumentException
    {
        internal EmptyDirectoryPathException(string? directoryPath)
            : base("Directory paths must not be empty.")
            => DirectoryPath = directoryPath;

        public string? DirectoryPath { get; }
    }

    internal sealed class ScheduleSourceDirectoryNotFoundException : DirectoryNotFoundException
    {
        internal ScheduleSourceDirectoryNotFoundException(string sourcePath)
            : base($"Schedule source directory does not exist: {sourcePath}")
            => SourcePath = sourcePath;

        public string SourcePath { get; }
    }
}
