using Dapper;
using Mmorpg.GameService.Placement.Contracts;
using Mmorpg.GameService.Platform.Database;
using Npgsql;

namespace Mmorpg.GameService.Placement;

// Finds the live workers that run another ability catalog than this build. No seeder mirrors that
// catalog, and ShardService refuses every join to such a worker.
internal sealed class WorkerAbilityCatalogCheck(
    NpgsqlDataSource dataSource,
    PlacementModuleOptions options,
    IServedContent content) : IRunningCatalogCheck
{
    public async Task<IReadOnlyList<string>> FindDifferencesAsync(CancellationToken cancellationToken)
    {
        await using var connection = await dataSource.OpenConnectionAsync(cancellationToken);
        if (!await connection.ExecuteScalarAsync<bool>(new CommandDefinition(
            "select to_regclass('simulation_workers') is not null;",
            cancellationToken: cancellationToken)))
        {
            return [];
        }

        var workers = await connection.QueryAsync<string>(new CommandDefinition(
            """
            select id
            from simulation_workers
            where is_online
              and last_heartbeat_at > now() - make_interval(secs => @HeartbeatTimeoutSeconds)
              and ability_catalog_revision <> @AbilityCatalogRevision
            order by id;
            """,
            new
            {
                HeartbeatTimeoutSeconds = (int)options.WorkerHeartbeatTimeout.TotalSeconds,
                content.AbilityCatalogRevision
            },
            cancellationToken: cancellationToken));
        return [.. workers.Select(worker => $"Worker {worker} runs another ability catalog.")];
    }
}
