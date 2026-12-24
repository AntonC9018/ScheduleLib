using System.Text.Json;
using Microsoft.Extensions.Configuration;
using ScheduleLib.Application.Config;
using ScheduleLib.Application.Core;

namespace ScheduleLib.Cli;

/// <summary>A provider's local authorization of one teacher; only <see cref="Login"/> contacts the provider.</summary>
public interface IProviderAuthorization
{
    static abstract AuthProvider Provider { get; }

    static abstract string DisplayName { get; }

    static abstract CliFailure Classify(Exception error, bool cancellationRequested);

    Task Login(string profile, CancellationToken token);

    Task Logout(string profile, CancellationToken token);

    Task<AuthStatus> Status(string profile, CancellationToken token);
}

public sealed class GoogleAuthorization(
    ResolvedSettings settings,
    GoogleAuthentication authentication,
    IServiceProvider services) : IProviderAuthorization
{
    public static AuthProvider Provider => AuthProvider.google;

    public static string DisplayName => "Google";

    public Task Login(string profile, CancellationToken token)
    {
        var credentials = new[]
            {
                settings.Get(GoogleCalendarConfig.Key)?.Credentials,
                settings.Get(GoogleDriveConfig.Key)?.Credentials,
            }
            .Where(x => x is not null)
            .Select(x => x!.Build())
            .ToArray();
        if (credentials.Length == 0)
        {
            throw new GoogleClientConfigurationMissingException();
        }

        return authentication.Login(profile, services)
            .WithCredentials(credentials)
            .Execute(token);
    }

    public Task Logout(string profile, CancellationToken token) => authentication.Logout(profile, token);

    public Task<AuthStatus> Status(string profile, CancellationToken token) => authentication.Status(profile, token);

    public static CliFailure Classify(Exception error, bool cancellationRequested)
    {
        return error switch
        {
            OperationCanceledException => new(CliExit.Cancelled, ["Cancelled."]),
            CommandFailureException e => new(e.ExitCode, [e.Message]),
            AuthenticationRequiredException e => new(CliExit.AuthenticationRequired, [e.Message]),
            LocalOperationBusyException => new(
                CliExit.Busy,
                ["Another authentication operation owns this teacher's local state."]),
            JsonException e => new(CliExit.InvalidConfiguration, [e.Message]),
            DirectoryNotFoundException e => new(CliExit.InvalidConfiguration, [e.Message]),
            IOException => new(CliExit.IoFailure, ["Could not read or update local authorization state."]),
            UnauthorizedAccessException => new(CliExit.IoFailure, ["Local authorization state is inaccessible."]),
            _ => new(
                CliExit.Unexpected,
                ["Authentication operation failed. Check the configured Google client credentials."]),
        };
    }
}

public sealed class MicrosoftAuthorization(MicrosoftAuthentication authentication, IMicrosoftClientSource client)
    : IProviderAuthorization
{
    public static AuthProvider Provider => AuthProvider.microsoft;

    public static string DisplayName => "Microsoft";

    public Task Login(string profile, CancellationToken token)
    {
        return authentication.Login(
            client.Load(),
            profile,
            token);
    }

    public Task Logout(string profile, CancellationToken token) => authentication.Logout(profile, token);

    public Task<AuthStatus> Status(string profile, CancellationToken token) => authentication.Status(profile, token);

    public static CliFailure Classify(Exception error, bool cancellationRequested)
    {
        return error switch
        {
            OperationCanceledException when cancellationRequested => new(CliExit.Cancelled, ["Cancelled."]),
            CommandFailureException e => new(e.ExitCode, [e.Message]),
            AuthenticationRequiredException e => new(CliExit.AuthenticationRequired, [e.Message]),
            LocalOperationBusyException => new(
                CliExit.Busy,
                ["Another Microsoft authentication operation owns this profile's local state."]),
            JsonException e => new(CliExit.InvalidConfiguration, [e.Message]),
            DirectoryNotFoundException e => new(CliExit.InvalidConfiguration, [e.Message]),
            IOException => new(CliExit.IoFailure, ["Could not read or update local Microsoft authorization state."]),
            UnauthorizedAccessException => new(
                CliExit.IoFailure,
                ["Local Microsoft authorization state is inaccessible."]),
            _ => new(CliExit.Unexpected, ["Microsoft authentication operation failed unexpectedly."]),
        };
    }
}

public sealed class GoogleClientConfigurationMissingException()
    : CommandFailureException(
        CliExit.InvalidConfiguration,
        "Google client configuration is missing for this profile.");

public sealed class MicrosoftAuthConfig
{
    public required string TenantId { get; init; }
    public required string ClientId { get; init; }
}

/// <summary>Read only to sign in, so the other commands work without a configured client.</summary>
public interface IMicrosoftClientSource
{
    MicrosoftAuthConfig Load();
}

public sealed class MicrosoftClientSource : IMicrosoftClientSource
{
    public MicrosoftAuthConfig Load()
    {
        var configuration = new ConfigurationBuilder()
            .AddUserSecrets(typeof(Commands).Assembly)
            .Build();
        try
        {
            var microsoftAuthConfig = configuration.GetRequiredSection("Microsoft")
                .Get<MicrosoftAuthConfig>();
            if (microsoftAuthConfig is null)
            {
                throw new EmptyMicrosoftAuthSectionException();
            }

            return microsoftAuthConfig;
        }
        catch (InvalidOperationException)
        {
            throw new JsonException(
                "Microsoft TenantId and ClientId must be configured in the existing Microsoft user-secrets section.");
        }
    }
}
