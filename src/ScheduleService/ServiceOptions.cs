using System.ComponentModel.DataAnnotations;

namespace ScheduleService;

/// <summary>The settings of the service, in the configuration section of the same name.</summary>
public sealed class ServiceOptions
{
    public const string Section = "ScheduleService";

    /// <summary>Holds everything that has to survive a restart.</summary>
    [Required]
    public string DataDirectory { get; set; } = "state";

    /// <summary>How often the faculty's website is checked.</summary>
    [Range(typeof(TimeSpan), "00:01:00", "7.00:00:00")]
    public TimeSpan RefreshInterval { get; set; } = TimeSpan.FromHours(1);

    /// <summary>How soon a failed check is repeated.</summary>
    [Range(typeof(TimeSpan), "00:00:10", "7.00:00:00")]
    public TimeSpan RetryInterval { get; set; } = TimeSpan.FromMinutes(5);

    /// <summary>Requests that one client can send in a minute on average.</summary>
    [Range(minimum: 1, maximum: 60_000)]
    public int RequestsPerMinute { get; set; } = 6000;

    /// <summary>Requests that one client can send at once.</summary>
    [Range(minimum: 1, maximum: 60_000)]
    public int RequestBurst { get; set; } = 1000;

    /// <summary>
    /// Addresses or networks, such as 10.0.0.0/8, of the reverse proxies whose X-Forwarded-For is
    /// believed.
    /// </summary>
    public string[] TrustedProxies { get; set; } = [];

    /// <summary>Lets its bearer manage webhooks. Without it, or with an empty one, nobody can.</summary>
    [MinLength(16)]
    public string? AdminKey
    {
        get;
        set
        {
            field = string.IsNullOrEmpty(value)
                ? null
                : value;
        }
    }
}
