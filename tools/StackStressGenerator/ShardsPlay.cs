using System.Diagnostics;
using Mmorpg.SimulationWorker.GameServiceApi;

namespace Mmorpg.Tools.StackStressGenerator;

// What the players of a game-service run do: each makes a character, joins its Shard, and then
// plays at the scenario's rates. The client's calls go over the players' own HTTP client and the
// worker's calls about a player over its Shard's.
internal sealed class ShardsPlay(
    StressGeneratorOptions options,
    ShardsPlayRates rates,
    FullStackStressClient client,
    string collisionRevision,
    int lootStackSize,
    ShardsSchedule schedule,
    ShardsCalls calls)
{
    // One sword, the item that a player moves.
    private const string Kit = "sword";

    // The worker's own name for the operation, ItemOperationKinds.Relocate, is internal.
    private const string RelocateOperation = "relocate";

    // Before the ramp, at the concurrency of the scenario. A player without a character does not
    // join, which fails the run.
    public async Task CreateCharacterAsync(ShardsPlayer player, CancellationToken cancellationToken)
    {
        var created = await calls.RunAsync(
            ShardsCallKind.CharacterCreate,
            async token =>
            {
                player.CharacterId = (await client.CreateCharacterAsync(
                    player.AccountToken,
                    $"Stack {options.RunId} {player.Index}",
                    token)).Id;
                return null;
            },
            cancellationToken);
        if (!created)
        {
            return;
        }

        await calls.RunAsync(
            ShardsCallKind.Kit,
            async token =>
            {
                var kit = await client.SeedKitAsync(
                    player.AccountToken,
                    player.CharacterId,
                    Kit,
                    options.RunId,
                    options.FixtureSecret!,
                    token);
                player.Items = new ShardsItemState(kit.Inventory, lootStackSize);
                return null;
            },
            cancellationToken);
    }

    // The ticket is due with the ramp; the worker consumes it as soon as the client has it.
    // Returns whether the player joined and plays.
    public async Task<bool> JoinAsync(ShardsPlayer player, long due, CancellationToken cancellationToken)
    {
        if (player.Items is null)
        {
            return false;
        }

        FullStackJoinShardResponse? ticket = null;
        var joined = await calls.Start(
                ShardsCallKind.JoinTicket,
                due,
                async token =>
                {
                    ticket = await client.JoinShardAsync(
                        player.AccountToken,
                        player.Shard.ShardId,
                        options.WorldId,
                        collisionRevision,
                        player.CharacterId,
                        token);
                    return null;
                },
                cancellationToken)
            && await calls.RunAsync(
                ShardsCallKind.JoinConsume,
                token => player.Shard.ConsumeJoinTicketAsync(ticket!, player, token),
                cancellationToken)
            && await calls.RunAsync(
                ShardsCallKind.QuestLogRead,
                token => player.Shard.ReadQuestLogAsync(player.Session!, token),
                cancellationToken);
        if (joined)
        {
            StartPlaying(player, cancellationToken);
        }

        return joined;
    }

    // Every kind of call has its own seeded times, so the same seed offers the same load. A
    // client checks its session at a fixed interval; the rest comes at random times.
    private void StartPlaying(ShardsPlayer player, CancellationToken cancellationToken)
    {
        var start = Stopwatch.GetTimestamp();
        var sessionChecks = TimeSpan.FromSeconds(rates.SessionCheckIntervalSeconds);
        schedule.Every(
            ShardsSchedule.Add(start, sessionChecks * Random(player, 0).NextDouble()),
            () => sessionChecks,
            due => calls.Start(
                ShardsCallKind.SessionCheck,
                due,
                async token =>
                {
                    await client.ValidateSessionAsync(player.AccountToken, token);
                    return null;
                },
                cancellationToken));
        AtRandom(1, rates.ItemMovesPerMinute, ShardsCallKind.ItemMove, token => OperateAsync(player, MoveAsync, token));
        AtRandom(2, rates.MobLootGrantsPerMinute, ShardsCallKind.MobLootGrant, token => OperateAsync(player, GrantAsync, token));
        AtRandom(3, rates.ItemStateReadsPerMinute, ShardsCallKind.ItemStateRead, async token =>
        {
            await client.GetInventoryAsync(player.AccountToken, player.CharacterId, token);
            return null;
        });

        void AtRandom(int stream, double perMinute, string kind, Func<CancellationToken, Task<string?>> send)
        {
            var random = Random(player, stream);
            schedule.Every(
                ShardsSchedule.Add(start, Next()),
                Next,
                due => calls.Start(kind, due, send, cancellationToken));

            TimeSpan Next() => TimeSpan.FromMinutes(-Math.Log(1d - random.NextDouble()) / perMinute);
        }
    }

    private Random Random(ShardsPlayer player, int stream)
    {
        return new Random(unchecked((((options.Seed * 397) + player.Index) * 397) + stream));
    }

    // One item operation of a player at a time, from the state that the last one left.
    private async Task<string?> OperateAsync(
        ShardsPlayer player,
        Func<ShardsPlayer, ShardsItemState, CancellationToken, Task<GameServiceResult<SimulationItemTransactionResponse>>> send,
        CancellationToken cancellationToken)
    {
        await player.ItemGate.WaitAsync(cancellationToken);
        try
        {
            if (player.Items is null && !await ReadItemsAsync(player, cancellationToken))
            {
                return "item_state_unknown";
            }

            var state = player.Items!;
            player.Items = null;
            var result = await send(player, state, cancellationToken);
            if (result.Value is not { } committed)
            {
                return result.Error!.Code;
            }

            state.Apply(committed);
            player.Items = state;
            return null;
        }
        finally
        {
            player.ItemGate.Release();
        }
    }

    // Reads the items again after an operation whose outcome the player does not know, as a
    // client does.
    private Task<bool> ReadItemsAsync(ShardsPlayer player, CancellationToken cancellationToken)
    {
        return calls.RunAsync(
            ShardsCallKind.ItemStateRead,
            async token =>
            {
                player.Items = new ShardsItemState(
                    await client.GetInventoryAsync(player.AccountToken, player.CharacterId, token),
                    lootStackSize);
                return null;
            },
            cancellationToken);
    }

    private static Task<GameServiceResult<SimulationItemTransactionResponse>> MoveAsync(
        ShardsPlayer player,
        ShardsItemState items,
        CancellationToken cancellationToken)
    {
        var (item, slot) = items.NextMove();
        var session = player.Session!;
        var shard = player.Shard;
        return shard.Client.MutateSimulationItemsAsync(
            session.Id,
            new SimulationItemOperationRequest(
                Guid.NewGuid(),
                session.AccountId,
                session.CharacterId,
                shard.WorkerId,
                shard.RuntimeId,
                shard.ShardId,
                session.Token,
                new SimulationItemAccessRequest(Bank: false, RecoveryStorage: false, InsuranceNpc: false),
                RelocateOperation,
                items.CharacterRevision,
                item.Id,
                item.Revision,
                DestinationContainerId: items.ContainerId,
                DestinationSlotIndex: slot),
            cancellationToken);
    }

    private static Task<GameServiceResult<SimulationItemTransactionResponse>> GrantAsync(
        ShardsPlayer player,
        ShardsItemState items,
        CancellationToken cancellationToken)
    {
        var (stack, slot) = items.NextLoot();
        var session = player.Session!;
        var shard = player.Shard;
        return shard.Client.GrantLiveMobLootAsync(
            session.Id,
            new SimulationMobLootGrantRequest(
                Guid.NewGuid(),
                session.AccountId,
                session.CharacterId,
                items.CharacterRevision,
                shard.WorkerId,
                shard.RuntimeId,
                shard.ShardId,
                session.Token,
                Guid.NewGuid(),
                ShardsItemState.LootActorId,
                ShardsItemState.LootDefinitionId,
                1,
                items.ContainerId,
                items.ContainerRevision,
                slot,
                TargetItemInstanceId: stack?.Id,
                ExpectedTargetItemRevision: stack?.Revision),
            cancellationToken);
    }
}
