namespace Mmorpg.GameService.Accounts;

// Refreshes the gauges of the Shard Groups, and says once when two groups begin to report the same Shard.
internal sealed class ShardGroupMetricsReporterService(
    ShardGroupReports reports,
    ShardGroupMetrics metrics,
    ILogger<ShardGroupMetricsReporterService> logger) : BackgroundService
{
    private static readonly TimeSpan Interval = TimeSpan.FromSeconds(15);

    private HashSet<(string GroupId, string ShardId)> disputed = [];

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        await RefreshAsync(stoppingToken);
        using var timer = new PeriodicTimer(Interval);
        while (await timer.WaitForNextTickAsync(stoppingToken))
        {
            await RefreshAsync(stoppingToken);
        }
    }

    public async Task RefreshAsync(CancellationToken cancellationToken)
    {
        try
        {
            var states = await reports.ReadStatesAsync(cancellationToken);
            metrics.ObserveGroups(states);
            var current = states
                .SelectMany(state => state.DisputedShardIds.Select(shardId => (state.GroupId, shardId)))
                .ToHashSet();
            foreach (var (groupId, shardId) in current.Except(disputed))
            {
                logger.LogError(
                    "Shard Group {GroupId} reports the Shard {ShardId}, which another group has. Its players never reach it there.",
                    groupId,
                    shardId);
            }

            disputed = current;
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
        }
        catch (Exception exception)
        {
            // Unknown is not answering, and not silent either: the alert of the directory covers it.
            metrics.ObserveGroups([]);
            logger.LogError(exception, "The state of the Shard Groups could not be read.");
        }
    }
}
