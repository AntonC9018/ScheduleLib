using OnlineRegistry.OnlineRegistry.Impl;
using ScheduleLib.Scraping.Common.Config;

namespace ScheduleLib.OnlineRegistry.Tests;

/// <summary>Registry configs built the way the application does it.</summary>
internal static class TestRegistryConfig
{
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
        return config.Build();
    }
}
