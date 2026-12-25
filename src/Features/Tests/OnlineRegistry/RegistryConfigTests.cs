using Anton.Utilities.BasicOperations;
using ScheduleLib.OnlineRegistry;
using ScheduleLib.OnlineRegistry.Tests;
using ScheduleLib.Scraping.Common;

namespace ScheduleLib.Tests.OnlineRegistry;

public sealed class RegistryConfigTests
{
    [Fact]
    public void LaterGroupMatchRuleReplacesMatchingFacultyAndSubGroupKey()
    {
        var merger = RegistryGroupMatchRuleOperations.List;

        var existingRule = Rule(
            faculty: "DJ",
            subGroup: "eng",
            Language.En,
            matchByLanguage: true,
            allowParentGroup: true);
        var unrelatedRule = Rule(
            faculty: "IA",
            subGroup: "eng",
            Language.En,
            matchByLanguage: true);
        var replacementRule = Rule(
            faculty: "DJ",
            subGroup: "eng",
            Language.Ro,
            matchByLanguage: false);

        var result = merger.Merge(@from: [replacementRule], @into: [existingRule, unrelatedRule]);

        Assert.Equal(expected: 2, actual: result.Count);
        Assert.Contains(
            result,
            rule =>
            {
                if (rule.Faculty != "DJ")
                {
                    return false;
                }

                if (rule.SubGroup != "eng")
                {
                    return false;
                }

                if (rule.Language != Language.Ro)
                {
                    return false;
                }

                if (rule.MatchByLanguage is true)
                {
                    return false;
                }

                if (rule.AllowParentGroup is not true)
                {
                    return true;
                }

                return false;
            });
        Assert.Contains(
            result,
            rule =>
            {
                if (rule.Faculty != "IA")
                {
                    return false;
                }
                if (rule.SubGroup != "eng")
                {
                    return false;
                }
                if (rule.Language != Language.En)
                {
                    return false;
                }

                if (rule.MatchByLanguage is true)
                {
                    return true;
                }

                return false;
            });
    }

    [Fact]
    public void BuildUsesDefaultDelayWhenUnset()
    {
        var built = TestRegistryConfig.Build();
        Assert.Equal(expected: RegistryConfig.DefaultHttpCallDelay, actual: built.HttpCallDelay);
    }

    [Fact]
    public void BuildPreservesCustomDelay()
    {
        var built = BuildWithDelay(TimeSpan.FromSeconds(2));
        var expected2 = TimeSpan.FromSeconds(2);
        var actual2 = built.HttpCallDelay;
        Assert.Equal(expected: expected2, actual: actual2);
    }

    [Fact]
    public void BuildAllowsZeroDelayForExperiments()
    {
        var built = BuildWithDelay(TimeSpan.Zero);
        Assert.Equal(expected: TimeSpan.Zero, actual: built.HttpCallDelay);
    }

    [Fact]
    public void BuildRejectsNegativeDelay()
    {
        var delay = TimeSpan.FromSeconds(-1);
        Assert.Throws<InvalidRegistryHttpCallDelayException>(() => BuildWithDelay(delay));
    }

    private static BuiltRegistryConfig BuildWithDelay(TimeSpan delay)
    {
        return TestRegistryConfig.Build(x =>
        {
            x.HttpCallDelay = delay;
        });
    }

    [Fact]
    public void LaterHttpCallDelayOverridesEarlierLayer()
    {
        var merger = RegistryConfigOperations.Instance;

        var overridden = merger.Merge(
            @from: new RegistryConfig
            {
                HttpCallDelay = TimeSpan.FromSeconds(1),
            },
            @into: new RegistryConfig
            {
                HttpCallDelay = TimeSpan.FromSeconds(5),
            });
        var expected2 = TimeSpan.FromSeconds(1);
        TimeSpan? expected3 = expected2;
        var actual2 = overridden.HttpCallDelay;
        Assert.Equal(expected: expected3, actual: actual2);

        var inherit = merger.Merge(
            @from: new RegistryConfig(),
            @into: new RegistryConfig
            {
                HttpCallDelay = TimeSpan.FromSeconds(5),
            });
        var expected4 = TimeSpan.FromSeconds(5);
        TimeSpan? expected5 = expected4;
        var actual3 = inherit.HttpCallDelay;
        Assert.Equal(expected: expected5, actual: actual3);
    }

    [Fact]
    public void HistoryHandlerAllowsZeroDelayForExperiments()
    {
        using var inner = new StubHandler();
        var index = new Uri("https://registry.test/studregistry/LessonAttendance");

        using var guard = new RegistryHistoryRequestHandler(
            inner,
            index: index,
            login: new Uri(index, "../Account/Login"),
            TimeSpan.Zero);
        guard.CompleteAuthentication();
        Assert.NotNull(guard);
    }

    [Fact]
    public void HistoryHandlerRejectsNegativeDelay()
    {
        using var inner = new StubHandler();
        var index = new Uri("https://registry.test/studregistry/LessonAttendance");
        Assert.Throws<ArgumentOutOfRangeException>(() =>
        {
            HttpMessageHandler inner2 = inner;
            var index2 = index;
            Uri login2 = new(index, "../Account/Login");
            var spacing = TimeSpan.FromSeconds(-1);
            var registryHistoryRequestHandler = new RegistryHistoryRequestHandler(
                inner2,
                index: index2,
                login: login2,
                spacing);
            return registryHistoryRequestHandler;
        });
    }

    [Fact]
    public void RegistryScrapingDelayValidationRejectsNegativeSpacing()
    {
        var builder = new ScrapingContextBuilder();
        Assert.Throws<ArgumentOutOfRangeException>(() =>
        {
            var b = builder;
            var delay = TimeSpan.FromSeconds(-1);
            RegistryScraping.AddDefaultConfigWithoutHandlers(b, delay);
        });
    }

    [Fact]
    public void RegistryScrapingDelayValidationAllowsZeroSpacing()
    {
        var builder = new ScrapingContextBuilder();
        RegistryScraping.AddDefaultConfigWithoutHandlers(builder, TimeSpan.Zero);
    }

    private static RegistryGroupMatchRule Rule(
        string faculty,
        string subGroup,
        Language language,
        bool matchByLanguage,
        bool allowParentGroup = false)
    {
        return new()
        {
            Faculty = faculty,
            SubGroup = subGroup,
            Language = language,
            MatchByLanguage = matchByLanguage,
            AllowParentGroup = allowParentGroup,
        };
    }

    private sealed class StubHandler : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken token)
        {
            var result = new HttpResponseMessage(System.Net.HttpStatusCode.OK);
            var fromResult = Task.FromResult(result);
            return fromResult;
        }
    }
}
