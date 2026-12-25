using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using QuizModels;
using ScheduleLib.Application.Config;
using ScheduleLib.Application.Core;
using ScheduleLib.Dates;
using ScheduleLib.OnlineRegistry;
using ScheduleLib.Scraping.Common.Config;

namespace ScheduleLib.Cli;

/// <summary>Uses the already authenticated registry connection; planning never submits grade forms.</summary>
public interface IRegistryGradePlanner
{
    Task<RegistryGradePlan> Plan(string quizId, CancellationToken token);
}

public interface IMoodleConnector
{
    Task<MoodleScrapingContext> Connect(Scraping.Common.Credentials credentials, CancellationToken token);
}

public sealed class MoodleConnector(IServiceProvider services) : IMoodleConnector
{
    public Task<MoodleScrapingContext> Connect(Scraping.Common.Credentials credentials, CancellationToken token)
    {
        return MoodleScrapingContext.Create(
            services,
            credentials,
            token);
    }
}

public sealed class RegistryGradePlanner(
    CopyGradesFromMoodleForTestTaskHandler grades,
    IOptions<StudyYearOptions> studyYear,
    CredentialsResolver<MoodleConfig> credentialsResolver,
    IRegistryConnection registry,
    IMoodleConnector moodle,
    ILogger<RegistryAuthenticationException> logger) : IRegistryGradePlanner
{
    public async Task<RegistryGradePlan> Plan(string quizId, CancellationToken token)
    {
        var signIn = new SiteSignIn("Moodle", logger);
        var credentials = signIn.FindCredentials(credentialsResolver);
        using var context = await signIn.Connect(() => moodle.Connect(credentials, token));
        var quiz = await context.ScrapeQuizAttempts(quizId, cancellationToken: token);
        return await grades.Plan(new()
        {
            Quiz = quiz,
            RegistryNavigator = registry.CreateNavigator(token),
            Semester = studyYear.Value.Semester,
            CancellationToken = token,
        });
    }
}
