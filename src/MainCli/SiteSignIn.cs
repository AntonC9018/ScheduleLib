using Anton.Utilities.ScopedConfigs;
using Microsoft.Extensions.Logging;
using ScheduleLib.Application.Config;
using ScheduleLib.Scraping.Common;
using ScheduleLib.Scraping.Common.Config;
using Credentials = ScheduleLib.Scraping.Common.Credentials;

namespace ScheduleLib.Cli;

public sealed class RegistryAuthenticationException(string message, Exception? innerException = null)
    : Exception(message, innerException);

/// <summary>
/// Signs in to a university site with the selected teacher's credentials. What the credential source
/// or the site reported may contain private data, so only the types of the causes are logged.
/// </summary>
internal sealed class SiteSignIn(string site, ILogger logger)
{
    public Credentials FindCredentials<TConfig>(CredentialsResolver<TConfig> resolver)
        where TConfig : class, ILayeredData<TConfig>
    {
        var missing = $"{site} credentials are missing; configure the selected teacher's existing credential source.";
        Credentials? credentials;
        try
        {
            credentials = resolver.Get();
        }
        catch (CredentialsMissingException error)
        {
            throw Translated(missing, error);
        }

        if (!HasLoginAndPassword(credentials))
        {
            throw new RegistryAuthenticationException(missing);
        }

        return credentials;
    }

    public async Task<T> Connect<T>(Func<Task<T>> connect)
    {
        try
        {
            return await connect();
        }
        catch (ScrapingAuthenticationException error)
        {
            throw Translated($"{site} authentication failed using configured credentials.", error);
        }
    }

    private RegistryAuthenticationException Translated(string message, Exception cause) =>
        TranslatedFailureLog.Translated(logger, new RegistryAuthenticationException(message, cause));

    private static bool HasLoginAndPassword(
        [System.Diagnostics.CodeAnalysis.NotNullWhen(true)]
        Credentials? credentials)
    {
        if (credentials is null)
        {
            return false;
        }

        if (string.IsNullOrWhiteSpace(credentials.Login))
        {
            return false;
        }

        if (string.IsNullOrWhiteSpace(credentials.Password))
        {
            return false;
        }

        return true;
    }
}
