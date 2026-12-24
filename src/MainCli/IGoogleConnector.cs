namespace ScheduleLib.Cli;

/// <summary>Signs in with stored Google authorization and never opens consent; the caller disposes the provider.</summary>
public interface IGoogleConnector<in TConfig, TProvider>
{
    Task<TProvider> Connect(TConfig config, CancellationToken token);
}
