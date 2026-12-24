using Anton.Utilities.LayeredData;
using Microsoft.Extensions.DependencyInjection;
using OnlineRegistry.OnlineRegistry.Impl;
using ScheduleLib.Scraping.Common.Config;

namespace ScheduleLib.OnlineRegistry.Tests;

/// <summary>Registry configs merged and built the way the application does it.</summary>
internal static class TestRegistryConfig
{
    private static readonly ServiceProvider _Services = CreateServices();

    private static ServiceProvider CreateServices()
    {
        var services = new ServiceCollection();
        services.AddOnlineRegistryLayeredData();
        services.AddScrapingCommonLayeredData();
        return services.BuildServiceProvider();
    }

    public static IMerger<T> Merger<T>() => _Services.GetRequiredService<IMerger<T>>();

    /// <summary>Builds a config with synthetic credentials, and defaults wherever they exist.</summary>
    public static BuiltRegistryConfig Build(Action<RegistryConfig>? configure = null)
    {
        var config = new RegistryConfig
        {
            Credentials = new ValueCredentialsSource
            {
                Value = new()
                {
                    Login = "synthetic",
                    Password = "synthetic",
                },
            },
            EquationCommandsDerivation = new AnyDayDerivation(),
        };
        configure?.Invoke(config);
        return _Services.GetRequiredService<IDataMapper<RegistryConfig, BuiltRegistryConfig>>()
            .Map(config);
    }
}
