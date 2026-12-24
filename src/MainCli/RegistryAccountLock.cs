using System.Security.Cryptography;
using System.Text;
using ScheduleLib.Application.Core;

namespace ScheduleLib.Cli;

public interface IRegistryAccountLock
{
    Task<IAsyncDisposable> Acquire(RegistryDestination target, CancellationToken token);
}

public sealed class RegistryAccountLock : IRegistryAccountLock
{
    public async Task<IAsyncDisposable> Acquire(RegistryDestination target, CancellationToken token)
    {
        // Coordinate both registry commands on the same real account and registry, across project/profile aliases.
        var hash = Convert.ToHexStringLower(
            SHA256.HashData(Encoding.UTF8.GetBytes($"{target.Destination.TrimEnd('/')}\n{target.Account}")));
        return await LocalFileLock.Acquire(RegistryLockFiles.Path($"registry-{hash}.lock"), token);
    }
}

internal static class RegistryLockFiles
{
    public static string Path(string fileName)
    {
        var dataDirectory = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        return System.IO.Path.Combine(
            dataDirectory,
            "ScheduleLib",
            "locks",
            fileName);
    }
}
