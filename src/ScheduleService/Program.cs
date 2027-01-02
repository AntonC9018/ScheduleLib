using ScheduleService;

if (args is [HealthCommand.Name, var url])
{
    return await HealthCommand.RunAsync(url);
}

var builder = WebApplication.CreateBuilder(args);
builder.Services.AddScheduleService();

var app = builder.Build();
app.UseScheduleService();
await app.RunAsync();
return 0;
