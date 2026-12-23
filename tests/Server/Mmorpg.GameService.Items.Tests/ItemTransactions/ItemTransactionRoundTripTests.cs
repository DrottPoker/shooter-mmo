using Dapper;
using Mmorpg.GameService.Items;
using Mmorpg.GameService.Items.Contracts;
using Mmorpg.GameService.Testing;
using Mmorpg.Testing;
using static Mmorpg.GameService.Testing.ItemScenarioWorld;

namespace Mmorpg.GameService.Items.Tests.ItemTransactions;

// The round trips of the item transaction kernel. The goldens pin each operation's round
// trips; the budget here states the ceiling of the most frequent one, so a change cannot
// quietly take the kernel's batches apart. The other tests check that a statement which fails
// inside a batch ends the transaction as it did when it travelled alone.
public sealed class ItemTransactionRoundTripTests
{
    // A worker's relocation between two inventory slots. It took 33 round trips when every
    // statement travelled alone, and holds one of the pool's connections through all of them.
    private const int RelocationRoundTripBudget = 9;

    private const string ItemLockStatement = "select id from item_instances where id = any($1) order by id for update";

    private static readonly ItemOperationsOptions ShortLockTimeout = ItemOperationsOptions.CreateDefaults() with
    {
        TransactionTimeout = TimeSpan.FromSeconds(2),
        LockTimeout = TimeSpan.FromMilliseconds(100)
    };

    [PostgresIntegrationFact]
    public async Task AWorkerRelocationStaysWithinItsRoundTripBudget()
    {
        await using var context = await PostgresIntegrationTestContext.CreateAsync();
        var world = new ItemScenarioWorld(context);
        await using var traced = TracedItemTransactions.Create(context, typeof(ItemTransactionRoundTripTests).Assembly);
        var player = await world.RegisterAsync("round_trip_budget");
        var characterId = player.Character.Id;
        var state = await world.LoadStateAsync(characterId);
        var oreId = await world.GrantAsync(characterId, "fixture.ore", 5, state.PermanentInventoryContainerId, 0);
        var session = await world.JoinAsync(player);
        state = await world.LoadStateAsync(characterId);
        var ore = await world.LoadItemAsync(oreId);

        var (result, trace) = await traced.TraceAsync(service => service.ExecuteAsync(
            new ItemTransactionRequest<RelocateItemCommand>(
                Guid.NewGuid(),
                SimulationActor(session),
                new RelocateItemCommand(
                    characterId,
                    state.Revision,
                    oreId,
                    ore.Revision,
                    state.PermanentInventoryContainerId,
                    1)),
            CancellationToken.None));

        AssertCommitted(result);
        Assert.True(
            trace.RoundTrips <= RelocationRoundTripBudget,
            $"A worker relocation took {trace.RoundTrips} round trips, above its budget of "
            + $"{RelocationRoundTripBudget}:{Environment.NewLine}"
            + string.Join(Environment.NewLine, trace.RoundTripLines));
    }

    // The mutation scope locks containers, items, and policies in one round trip. A lock
    // timeout on the items still ends the transaction with the timeout and releases the claim,
    // so the same operation runs once the lock is free.
    [PostgresIntegrationFact]
    public async Task ALockTimeoutInsideABatchReleasesTheClaim()
    {
        await using var context = await PostgresIntegrationTestContext.CreateAsync();
        var world = new ItemScenarioWorld(context);
        await using var traced = TracedItemTransactions.Create(
            context,
            typeof(ItemTransactionRoundTripTests).Assembly,
            ShortLockTimeout);
        var player = await world.RegisterAsync("batch_lock_timeout");
        var characterId = player.Character.Id;
        var state = await world.LoadStateAsync(characterId);
        var oreId = await world.GrantAsync(characterId, "fixture.ore", 5, state.PermanentInventoryContainerId, 0);
        state = await world.LoadStateAsync(characterId);
        var ore = await world.LoadItemAsync(oreId);
        var request = new ItemTransactionRequest<RelocateItemCommand>(
            Guid.NewGuid(),
            ItemTransactionActor.ForOfflineAccount(player.Registration.AccountId),
            new RelocateItemCommand(
                characterId,
                state.Revision,
                oreId,
                ore.Revision,
                state.PermanentInventoryContainerId,
                1));

        await using (var blocker = await context.DataSource.OpenConnectionAsync())
        {
            await using var blockerTransaction = await blocker.BeginTransactionAsync();
            await blocker.ExecuteAsync(
                "select id from item_instances where id = @ItemInstanceId for update;",
                new { ItemInstanceId = oreId },
                blockerTransaction);

            var (timedOut, trace) = await traced.TraceAsync(service =>
                service.ExecuteAsync(request, CancellationToken.None));

            Assert.False(timedOut.Succeeded);
            Assert.Equal(ItemTransactionErrorCodes.ItemTransactionTimeout, timedOut.Error!.Code);
            var itemLock = trace.RoundTripLines
                .Select((line, index) => (line, index))
                .Single(entry => entry.line.EndsWith(ItemLockStatement, StringComparison.Ordinal))
                .index;
            Assert.NotEqual(SqlTraceRecorder.RoundTripLine, trace.RoundTripLines[itemLock - 1]);
            Assert.Equal("c1 rollback", trace.RoundTripLines[^1]);
            await blockerTransaction.RollbackAsync();
        }

        await using (var verify = await context.DataSource.OpenConnectionAsync())
        {
            Assert.Equal(
                0,
                await verify.ExecuteScalarAsync<int>(
                    "select count(*) from item_operations where operation_id = @OperationId;",
                    new { request.OperationId }));
        }

        AssertCommitted(await traced.Service.ExecuteAsync(request, CancellationToken.None));
    }

    // The session lock, the worker read, and the assignment lock share a round trip. When a
    // check of the first two fails and the assignment lock times out, that check still decides
    // the answer, as it did when the lock never ran.
    [PostgresIntegrationFact]
    public Task AFailedWorkerCheckWinsOverTheAssignmentLockOfItsRoundTrip()
    {
        return AssertAuthorityCheckWinsAsync(false, ItemTransactionErrorCodes.WorkerRuntimeChanged);
    }

    // The session's check comes before the worker's, which fails here too.
    [PostgresIntegrationFact]
    public Task AReleasedSessionWinsOverTheWorkerCheckAndTheAssignmentLock()
    {
        return AssertAuthorityCheckWinsAsync(true, ItemTransactionErrorCodes.SimulationSessionInvalid);
    }

    private static async Task AssertAuthorityCheckWinsAsync(bool sessionReleased, string expectedCode)
    {
        await using var context = await PostgresIntegrationTestContext.CreateAsync();
        var world = new ItemScenarioWorld(context);
        await using var traced = TracedItemTransactions.Create(
            context,
            typeof(ItemTransactionRoundTripTests).Assembly,
            ShortLockTimeout);
        var player = await world.RegisterAsync("worker_check_first");
        var characterId = player.Character.Id;
        var state = await world.LoadStateAsync(characterId);
        var oreId = await world.GrantAsync(characterId, "fixture.ore", 5, state.PermanentInventoryContainerId, 0);
        var session = await world.JoinAsync(player);
        state = await world.LoadStateAsync(characterId);
        var ore = await world.LoadItemAsync(oreId);
        await world.ExecuteSqlAsync(
            "update simulation_workers set runtime_id = 'replacement-runtime' where id = @WorkerId;",
            new { WorkerId });
        if (sessionReleased)
        {
            await world.ExecuteSqlAsync(
                "update character_simulation_sessions set released_at = now() where id = @SimulationSessionId;",
                new { session.SimulationSessionId });
        }

        var request = new ItemTransactionRequest<RelocateItemCommand>(
            Guid.NewGuid(),
            SimulationActor(session),
            new RelocateItemCommand(
                characterId,
                state.Revision,
                oreId,
                ore.Revision,
                state.PermanentInventoryContainerId,
                1));

        await using var blocker = await context.DataSource.OpenConnectionAsync();
        await using var blockerTransaction = await blocker.BeginTransactionAsync();
        await blocker.ExecuteAsync(
            """
            select id
            from simulation_assignments
            where worker_id = @WorkerId
              and shard_id = @ShardId
              and released_at is null
            for update;
            """,
            new { WorkerId, ShardId },
            blockerTransaction);

        var (result, trace) = await traced.TraceAsync(service =>
            service.ExecuteAsync(request, CancellationToken.None));

        Assert.False(result.Succeeded);
        Assert.Equal(expectedCode, result.Error!.Code);
        Assert.Contains(
            trace.RoundTripLines,
            line => line.Contains("for share of assignment", StringComparison.Ordinal));
        await blockerTransaction.RollbackAsync();
    }

    // The reads of a relocation travel together, but its checks still decide in the order of the
    // statements: the item first, then the destination, then the slot. A rejected one changes
    // nothing, and the operation keeps its stored rejection.
    [PostgresIntegrationFact]
    public async Task ARelocationRejectsInTheOrderOfItsChecks()
    {
        await using var context = await PostgresIntegrationTestContext.CreateAsync();
        var world = new ItemScenarioWorld(context);
        await using var traced = TracedItemTransactions.Create(context, typeof(ItemTransactionRoundTripTests).Assembly);
        var player = await world.RegisterAsync("relocation_order");
        var stranger = await world.RegisterAsync("relocation_stranger");
        var characterId = player.Character.Id;
        var inventoryId = (await world.LoadStateAsync(characterId)).PermanentInventoryContainerId;
        var strangerInventoryId = (await world.LoadStateAsync(stranger.Character.Id)).PermanentInventoryContainerId;
        var oreId = await world.GrantAsync(characterId, "fixture.ore", 5, inventoryId, 0);
        await world.GrantAsync(characterId, "fixture.ore", 5, inventoryId, 1);
        var revision = (await world.LoadStateAsync(characterId)).Revision;
        var ore = await world.LoadItemAsync(oreId);

        async Task<string> RejectedAsync(Guid itemId, long itemRevision, Guid containerId, int slot)
        {
            var result = await traced.Service.ExecuteAsync(
                new ItemTransactionRequest<RelocateItemCommand>(
                    Guid.NewGuid(),
                    ItemTransactionActor.ForOfflineAccount(player.Registration.AccountId),
                    new RelocateItemCommand(characterId, revision, itemId, itemRevision, containerId, slot)),
                CancellationToken.None);
            Assert.False(result.Succeeded);
            return result.Error!.Code;
        }

        var missing = Guid.NewGuid();
        Assert.Equal(
            ItemTransactionErrorCodes.ItemNotFound,
            await RejectedAsync(missing, 0, strangerInventoryId, 1));
        Assert.Equal(
            ItemTransactionErrorCodes.ItemStateConflict,
            await RejectedAsync(oreId, ore.Revision + 1, strangerInventoryId, 1));
        Assert.Equal(
            ItemTransactionErrorCodes.ItemNotOwned,
            await RejectedAsync(oreId, ore.Revision, strangerInventoryId, 1));
        Assert.Equal(
            ItemTransactionErrorCodes.ItemNotFound,
            await RejectedAsync(oreId, ore.Revision, missing, 1));
        Assert.Equal(
            ItemTransactionErrorCodes.ItemSlotIncompatible,
            await RejectedAsync(oreId, ore.Revision, inventoryId, 10_000));
        Assert.Equal(
            ItemTransactionErrorCodes.ItemSlotOccupied,
            await RejectedAsync(oreId, ore.Revision, inventoryId, 1));
        Assert.Equal(ore.Revision, (await world.LoadItemAsync(oreId)).Revision);
        Assert.Equal(revision, (await world.LoadStateAsync(characterId)).Revision);
    }
}
