using CommandDotNet;
using ScheduleLib.Cli;

/// <summary>Runs the exports through the CLI host.</summary>
internal class ExportFixture : CliFixture
{
    public Task<int> TeachersExcel(
        SourceArguments source,
        OutputArguments destination,
        ResultArguments result,
        CancellationToken cancellationToken = default,
        SettingsArguments? settings = null) =>
        Run("teachers-excel", cancellationToken, source, destination, result, settings);

    public Task<int> FreeRooms(
        SourceArguments source,
        OutputArguments destination,
        ResultArguments result,
        CancellationToken cancellationToken = default,
        SettingsArguments? settings = null) =>
        Run("free-rooms", cancellationToken, source, destination, result, settings);

    public Task<int> Pdf(
        SourceArguments source,
        OutputArguments destination,
        ResultArguments result,
        CancellationToken cancellationToken = default,
        SettingsArguments? settings = null) =>
        Run("pdf", cancellationToken, source, destination, result, settings);

    public Task<int> Ics(
        SourceArguments source,
        OutputArguments destination,
        ResultArguments result,
        CancellationToken cancellationToken = default,
        SettingsArguments? settings = null) =>
        Run("ics", cancellationToken, source, destination, result, settings);

    public Task<int> LabDeadlines(
        SourceArguments source,
        OutputArguments destination,
        ResultArguments result,
        SettingsArguments settings,
        CancellationToken cancellationToken = default) =>
        Run("lab-deadlines", cancellationToken, source, destination, result, settings);

    public Task<int> PreDefense(
        OutputArguments destination,
        ResultArguments result,
        SettingsArguments settings,
        CancellationToken cancellationToken = default) =>
        Run("pre-defense", cancellationToken, destination, result, settings);

    public Task<int> WebsiteSchedules(
        SourceArguments source,
        OutputArguments destination,
        ResultArguments result,
        CancellationToken cancellationToken = default,
        SettingsArguments? settings = null) =>
        Run("website-schedules", cancellationToken, source, destination, result, settings);

    public Task<int> WebsiteTheses(
        SourceArguments source,
        OutputArguments destination,
        ResultArguments result,
        CancellationToken cancellationToken = default,
        SettingsArguments? settings = null) =>
        Run("website-theses", cancellationToken, source, destination, result, settings);

    private Task<int> Run(string command, CancellationToken cancellationToken, params IArgumentModel?[] arguments) =>
        RunCommand(["export", command], cancellationToken, arguments);
}
