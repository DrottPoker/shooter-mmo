using Mmorpg.GameService.Accounts.Contracts;

namespace Mmorpg.GameService.Placement;

// Tells the directory about the group's Shards every few seconds, whether anything changed or not:
// the directory shows the Shards of a group that is silent as offline.
internal sealed class ShardReportHostedService(
    IServiceScopeFactory scopes,
    ILogger<ShardReportHostedService> logger) : BackgroundService
{
    public static readonly TimeSpan Interval = TimeSpan.FromSeconds(5);

    // The first report goes before the process answers anyone, so nobody is shown an old list.
    public override async Task StartAsync(CancellationToken cancellationToken)
    {
        await ReportAsync(cancellationToken);
        await base.StartAsync(cancellationToken);
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        using var timer = new PeriodicTimer(Interval);
        while (await timer.WaitForNextTickAsync(stoppingToken))
        {
            await ReportAsync(stoppingToken);
        }
    }

    private async Task ReportAsync(CancellationToken cancellationToken)
    {
        try
        {
            await using var scope = scopes.CreateAsyncScope();
            await scope.ServiceProvider.GetRequiredService<ShardReporter>().ReportAsync(cancellationToken);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
        }
        catch (Exception exception)
        {
            logger.LogWarning(exception, "The Shards of the group could not be reported to the directory.");
        }
    }
}

internal sealed class ShardReporter(
    ShardService shards,
    IDirectoryShards directory,
    OwnShardGroup group,
    PlacementModuleOptions options)
{
    public async Task ReportAsync(CancellationToken cancellationToken)
    {
        var listed = (await shards.ListShardsAsync(cancellationToken)).Value!;
        await directory.ReportAsync(
            group.Id,
            new ShardGroupReport([.. listed], options.SessionLeaseLifetimeSeconds),
            cancellationToken);
    }
}
