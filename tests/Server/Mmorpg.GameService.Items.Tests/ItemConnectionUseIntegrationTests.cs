using Mmorpg.GameService.Items.Contracts;
using Mmorpg.GameService.Placement.Contracts;
using Mmorpg.GameService.Testing;
using Mmorpg.Testing;

namespace Mmorpg.GameService.Items.Tests;

// An operation that waits for a second connection while it holds one can stop a busy GameService,
// because every connection of the pool may wait in the same way. A pool of one shows it at once.
public sealed class ItemConnectionUseIntegrationTests
{
    [PostgresIntegrationFact]
    public async Task LootAllOfAMobUsesOneConnectionAtATime()
    {
        await using var context = await PostgresIntegrationTestContext.CreateAsync();
        var world = new ItemScenarioWorld(context);
        var player = await world.RegisterAsync("one_connection_loot");
        var session = await world.JoinAsync(player);
        var grantId = Guid.NewGuid();
        var state = await world.LoadStateAsync(player.Character.Id);
        await using var process = context.WithOneConnection();

        var result = await process.CorpseService.GrantLiveMobLootAllAsync(
            session.WorkerId,
            session.SimulationSessionId,
            new SimulationMobLootAllRequest(
                Guid.NewGuid(),
                session.AccountId,
                session.CharacterId,
                state.Revision,
                session.WorkerId,
                session.WorkerRuntimeId,
                session.ShardId,
                session.SimulationSessionToken,
                Guid.NewGuid(),
                "mob.feral_wolf",
                [new MobCorpseLootEntryRequest(grantId, "fixture.ore", 3)]),
            CancellationToken.None);

        Assert.True(result.Succeeded, result.Error?.Message);
        Assert.Equal([grantId], result.Value!.GrantedGrantIds);
    }

    // The kernel looks for a committed result of the operation when the session is not live.
    [PostgresIntegrationFact]
    public async Task AnOperationOfASessionThatIsNotLiveUsesOneConnectionAtATime()
    {
        await using var context = await PostgresIntegrationTestContext.CreateAsync();
        var world = new ItemScenarioWorld(context);
        var player = await world.RegisterAsync("one_connection_ended");
        var session = await world.JoinAsync(player);
        var state = await world.LoadStateAsync(player.Character.Id);
        await using var process = context.WithOneConnection();

        var result = await process.ItemTransactionService.ExecuteAsync(
            new ItemTransactionRequest<GrantMobLootAllCommand>(
                Guid.NewGuid(),
                ItemScenarioWorld.SimulationActor(session with { SimulationSessionToken = "another-token" }),
                new GrantMobLootAllCommand(
                    session.CharacterId,
                    state.Revision,
                    Guid.NewGuid(),
                    "mob.feral_wolf",
                    [new MobLootGrantEntry(Guid.NewGuid(), "fixture.ore", 3)])),
            CancellationToken.None);

        Assert.False(result.Succeeded);
        Assert.False(result.IsReplay);
    }

    [PostgresIntegrationFact]
    public async Task TheExpiryOfCorpsesUsesOneConnectionAtATime()
    {
        await using var context = await PostgresIntegrationTestContext.CreateAsync();
        var world = new ItemScenarioWorld(context);
        var player = await world.RegisterAsync("one_connection_expiry");
        var state = await world.LoadStateAsync(player.Character.Id);
        await world.GrantAsync(player.Character.Id, "fixture.ore", 3, state.PermanentInventoryContainerId, 0);
        await world.ProcessDeathAsync(player.Character.Id);
        await context.ExecuteAsync(
            """
            update corpses
            set created_at = now() - interval '3 days',
                expires_at = now() - interval '3 days' + interval '5 minutes';
            """);
        await using var process = context.WithOneConnection();

        Assert.Equal(1, await process.CorpseService.ExpireDueCorpsesAsync(8, CancellationToken.None));
    }
}
