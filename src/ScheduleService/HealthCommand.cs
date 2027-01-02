namespace ScheduleService;

/// <summary>Asks a running service whether it is ready. The container has no other tool for it.</summary>
internal static class HealthCommand
{
    public const string Name = "health";

    public static async Task<int> RunAsync(string url)
    {
        using var http = new HttpClient();
        http.Timeout = TimeSpan.FromSeconds(5);
        try
        {
            using var response = await http.GetAsync(url);
            if (response.IsSuccessStatusCode)
            {
                return 0;
            }
            return 1;
        }
        catch (Exception e) when (e is HttpRequestException or TaskCanceledException)
        {
            await Console.Error.WriteLineAsync(e.Message);
            return 1;
        }
    }
}
