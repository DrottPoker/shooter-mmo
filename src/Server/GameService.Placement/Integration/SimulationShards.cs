using Dapper;
using Mmorpg.GameService.Accounts.Contracts;
using Npgsql;

namespace Mmorpg.GameService.Placement.Integration;

internal sealed class SimulationShards(
    NpgsqlDataSource dataSource,
    PlacementModuleOptions options) : IGroupShards
{
    public async Task<IReadOnlyList<string>> ReadOnlineIdsAsync(CancellationToken cancellationToken)
    {
        await using var connection = await dataSource.OpenConnectionAsync(cancellationToken);
        return (await connection.QueryAsync<string>(new CommandDefinition(
            """
            select distinct assignment.shard_id
            from simulation_assignments assignment
            join simulation_workers worker on worker.id = assignment.worker_id
            where assignment.released_at is null
              and worker.is_online
              and worker.last_heartbeat_at + make_interval(secs => @HeartbeatTimeoutSeconds) > now()
            order by assignment.shard_id;
            """,
            new { HeartbeatTimeoutSeconds = options.WorkerHeartbeatTimeout.TotalSeconds },
            cancellationToken: cancellationToken))).ToArray();
    }
}
