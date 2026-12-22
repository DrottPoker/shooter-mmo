using System.Diagnostics;
using Dapper;
using Mmorpg.GameService.Items.Contracts;
using Mmorpg.GameService.Testing;
using Mmorpg.Testing;

namespace Mmorpg.GameService.Items.Tests;

// The lock order in docs/GAME_SERVICE_MODULES.md for a durable Mob corpse and a join of its owner.
public sealed class MobCorpseLockOrderIntegrationTests
{
    [PostgresIntegrationFact]
    public async Task ACorpseThatWaitsForAJoinOfItsOwnerDoesNotHoldTheWorker()
    {
        await using var context = await PostgresIntegrationTestContext.CreateAsync();
        var world = new ItemScenarioWorld(context);
        var owner = await world.RegisterAsync("corpse_owner");
        // A join registers the worker runtime whose lease the corpse command checks.
        await world.JoinAsync(owner);

        await using var connection = await context.DataSource.OpenConnectionAsync();
        await using var join = await connection.BeginTransactionAsync();
        await connection.ExecuteAsync(
            "select 1 from characters where id = @Id for update;", new { owner.Character.Id }, join);
        var corpse = context.CorpseService.CreatePersistentMobCorpseAsync(
            ItemScenarioWorld.WorkerId,
            new CreatePersistentMobCorpseRequest(
                Guid.NewGuid(),
                Guid.NewGuid(),
                ItemScenarioWorld.WorkerId,
                ItemScenarioWorld.WorkerRuntimeId,
                ItemScenarioWorld.ShardId,
                "mob.feral_alpha",
                1.5d,
                0d,
                -2d,
                0d,
                0d,
                0d,
                1d,
                ItemScenarioWorld.MobCorpsePresentationKey,
                600d,
                [new MobCorpseLootEntryRequest(Guid.NewGuid(), "fixture.ore", 1)])
            {
                OwnerCharacterId = owner.Character.Id
            },
            CancellationToken.None);
        var started = Stopwatch.GetTimestamp();
        while (await context.ExecuteScalarIntAsync(
            "select count(*) from pg_stat_activity where datname = current_database() and wait_event_type = 'Lock';") == 0)
        {
            Assert.False(corpse.IsCompleted);
            Assert.True(Stopwatch.GetElapsedTime(started) < TimeSpan.FromSeconds(20), "The corpse never waited for its owner.");
            await Task.Delay(20);
        }

        await connection.ExecuteAsync(
            "set local lock_timeout = '10s'; select 1 from simulation_workers where id = @WorkerId for no key update;",
            new { ItemScenarioWorld.WorkerId },
            join);
        await join.CommitAsync();

        var created = await corpse.WaitAsync(TimeSpan.FromSeconds(20));
        Assert.True(created.Succeeded, created.Error?.Message);
    }
}
