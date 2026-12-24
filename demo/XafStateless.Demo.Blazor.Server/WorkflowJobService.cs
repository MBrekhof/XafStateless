using XafStateless.Module.Services;

namespace XafStateless.Demo.Blazor.Server;

/// <summary>Host-owned loops that run the workflows' background work (CARD-3680). Several side by side, so that one long job does not
/// hold up the rest; more nodes may run them too.</summary>
public sealed class WorkflowJobService(WorkflowJobRunner runner, ILogger<WorkflowJobService> log) : BackgroundService
{
    const int Loops = 3;

    protected override Task ExecuteAsync(CancellationToken stoppingToken) =>
        Task.WhenAll(Enumerable.Range(0, Loops).Select(_ => Task.Run(() => Loop(stoppingToken), stoppingToken)));

    async Task Loop(CancellationToken stoppingToken)
    {
        while (true)
        {
            try { while (await runner.RunNextAsync(stoppingToken)) { } }   // until nothing is due
            catch (Exception ex) when (!stoppingToken.IsCancellationRequested) { log.LogError(ex, "Background work failed"); }   // the database is away: try again
            await Task.Delay(TimeSpan.FromSeconds(5), stoppingToken);
        }
    }
}
