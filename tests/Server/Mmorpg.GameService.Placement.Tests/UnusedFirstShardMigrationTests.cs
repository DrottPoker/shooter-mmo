using Mmorpg.GameService.Placement.Persistence;
using Mmorpg.GameService.Testing;
using Mmorpg.Testing;

namespace Mmorpg.GameService.Placement.Tests;

// The legacy baseline adds local-shard-1 to every new database, and only a game that has a use for
// the Shard keeps it.
public sealed class UnusedFirstShardMigrationTests
{
    [PostgresIntegrationFact]
    public async Task AShardThatAWorkerHasRunStays()
    {
        await using var context = await PostgresIntegrationTestContext.CreateAsync();
        await context.ExecuteAsync(UnusedFirstShardMigration.Sql);
        Assert.Equal("local-shard-1", await ShardsAsync(context));

        // An assignment that ended is a history too, whoever had it.
        await context.ExecuteAsync(
            """
            insert into simulation_workers (id, node_id) values ('next-worker', 'local-node-1');
            update simulation_assignments set worker_id = 'next-worker', released_at = clock_timestamp();
            """);
        await context.ExecuteAsync(UnusedFirstShardMigration.Sql);
        Assert.Equal("local-shard-1", await ShardsAsync(context));
    }

    [PostgresIntegrationFact]
    public async Task AShardThatPlayersKnowStays()
    {
        await using var context = await PostgresIntegrationTestContext.CreateAsync();
        await JoinedPlayers.JoinAsync(context, "known");
        await context.ExecuteAsync(
            """
            delete from simulation_assignments;
            """);

        await context.ExecuteAsync(UnusedFirstShardMigration.Sql);

        Assert.Equal("local-shard-1", await ShardsAsync(context));
    }

    private static Task<string?> ShardsAsync(PostgresIntegrationTestContext context)
    {
        return context.ExecuteScalarStringAsync("select string_agg(id, ' ' order by id) from shards;");
    }
}
