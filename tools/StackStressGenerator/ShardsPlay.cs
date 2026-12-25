using System.Collections.Concurrent;
using System.Diagnostics;
using Mmorpg.SimulationWorker.GameServiceApi;

namespace Mmorpg.Tools.StackStressGenerator;

// What the players of a game-service run do: each makes a character, joins its Shard, and then
// plays at the scenario's rates, and moves to a Shard of the other group when the scenario has moves.
// The client's calls go over the players' own HTTP client and the worker's calls about a player over
// its Shard's.
internal sealed class ShardsPlay(
    StressGeneratorOptions options,
    ShardsPlayRates rates,
    IReadOnlyList<FullStackStressClient> clients,
    IReadOnlyList<ShardsSyntheticShard> shards,
    ShardsPlacement placement,
    string collisionRevision,
    int lootStackSize,
    ShardsSchedule schedule,
    ShardsCalls calls)
{
    // One sword, the item that a player moves.
    private const string Kit = "sword";

    // The worker's own name for the operation, ItemOperationKinds.Relocate, is internal.
    private const string RelocateOperation = "relocate";

    // The codes of a move that lost or doubled something, which fail the run.
    public const string ItemsChangedByMove = "items_changed_by_move";
    public const string GoldChangedByMove = "gold_changed_by_move";

    private const string NotInWorld = "not_in_world";
    private const string ItemsUnknown = "item_state_unknown";

    private readonly ConcurrentDictionary<string, long> kitItems = new(StringComparer.Ordinal);
    private int movesUnderWay;

    // The moves that were due and have not ended, with the reading of the items after them.
    public int MovesUnderWay => Volatile.Read(ref movesUnderWay);

    // The pieces of the kits that the players got, by definition.
    public IReadOnlyDictionary<string, long> KitItems => kitItems;

    // Before the ramp, at the concurrency of the scenario. A player without a character does not
    // join, which fails the run.
    public async Task CreateCharacterAsync(ShardsPlayer player, CancellationToken cancellationToken)
    {
        var created = await calls.RunAsync(
            ShardsCallKind.CharacterCreate,
            async token =>
            {
                player.CharacterId = (await clients[0].CreateCharacterAsync(
                    player.AccountToken,
                    $"Stack {options.RunId} {player.Index}",
                    token)).Id;
                return null;
            },
            cancellationToken);
        if (!created || (clients.Count > 1 && !await PlaceAsync(player, cancellationToken)))
        {
            return;
        }

        await calls.RunAsync(
            ShardsCallKind.Kit,
            async token =>
            {
                var kit = await Client(player).SeedKitAsync(
                    player.AccountToken,
                    player.CharacterId,
                    Kit,
                    options.RunId,
                    options.FixtureSecret!,
                    token);
                player.Items = new ShardsItemState(kit.Inventory, lootStackSize);
                foreach (var item in kit.Inventory.PermanentInventory.Slots.Select(slot => slot.Item).OfType<FullStackItemInstanceResponse>())
                {
                    kitItems.AddOrUpdate(item.DefinitionId, item.Quantity, (_, sum) => sum + item.Quantity);
                }

                return null;
            },
            cancellationToken,
            player.Shard.Group);
    }

    // With two groups a character is born without a home, and only its first join gives it one. The
    // player joins its Shard once and leaves again, so the kit and the gold have somewhere to go.
    private async Task<bool> PlaceAsync(ShardsPlayer player, CancellationToken cancellationToken)
    {
        return await EnterAsync(player, ShardsCallKind.JoinTicket, null, cancellationToken) is null
            && await LeaveAsync(player, cancellationToken);
    }

    private static Task<bool> LeaveAsync(ShardsPlayer player, CancellationToken cancellationToken)
    {
        var session = player.Session!;
        player.Session = null;
        return player.Shard.LetGoAsync(session, cancellationToken);
    }

    private FullStackStressClient Client(ShardsPlayer player) => clients[player.Shard.Group - 1];

    // The ticket is due with the ramp; the worker consumes it as soon as the client has it.
    // Returns whether the player joined and plays.
    public async Task<bool> JoinAsync(ShardsPlayer player, long due, CancellationToken cancellationToken)
    {
        if (player.Items is null)
        {
            return false;
        }

        var joined = await EnterAsync(player, ShardsCallKind.JoinTicket, due, cancellationToken) is null;
        if (joined)
        {
            StartPlaying(player, cancellationToken);
        }

        return joined;
    }

    // From the join ticket until the worker has the player in the World of its Shard. The ticket is a
    // scheduled call when it has a due time. Returns null, or the kind of the call that failed.
    private async Task<string?> EnterAsync(ShardsPlayer player, string ticketKind, long? due, CancellationToken cancellationToken)
    {
        var shard = player.Shard;
        FullStackJoinShardResponse? ticket = null;
        async Task<string?> AskAsync(CancellationToken token)
        {
            ticket = await Client(player).JoinShardAsync(
                player.AccountToken,
                shard.ShardId,
                options.WorldId,
                collisionRevision,
                player.CharacterId,
                token);
            return null;
        }

        var asked = due is { } at
            ? await calls.Start(ticketKind, at, AskAsync, cancellationToken, shard.Group)
            : await calls.RunAsync(ticketKind, AskAsync, cancellationToken, shard.Group);
        if (!asked)
        {
            return ticketKind;
        }

        if (!await calls.RunAsync(
                ShardsCallKind.JoinConsume,
                token => shard.ConsumeJoinTicketAsync(ticket!, player, token),
                cancellationToken,
                shard.Group))
        {
            return ShardsCallKind.JoinConsume;
        }

        return await calls.RunAsync(
            ShardsCallKind.QuestLogRead,
            token => shard.ReadQuestLogAsync(player.Session!, token),
            cancellationToken,
            shard.Group)
                ? null
                : ShardsCallKind.QuestLogRead;
    }

    // Every kind of call has its own seeded random times, so the same seed offers the same load. A
    // client in the World does not ask about its account session: the World connection ends with it.
    private void StartPlaying(ShardsPlayer player, CancellationToken cancellationToken)
    {
        var start = Stopwatch.GetTimestamp();
        AtRandom(1, rates.ItemMovesPerMinute, ShardsCallKind.ItemMove, token => OperateAsync(player, RelocateAsync, token));
        AtRandom(2, rates.MobLootGrantsPerMinute, ShardsCallKind.MobLootGrant, token => OperateAsync(player, GrantAsync, token));
        AtRandom(3, rates.ItemStateReadsPerMinute, ShardsCallKind.ItemStateRead, async token =>
        {
            // A client between two Shards asks nobody about its items.
            if (rates.GroupMovesPerMinute is not null)
            {
                await player.ItemGate.WaitAsync(token);
            }

            try
            {
                await Client(player).GetInventoryAsync(player.AccountToken, player.CharacterId, token);
                return null;
            }
            finally
            {
                if (rates.GroupMovesPerMinute is not null)
                {
                    player.ItemGate.Release();
                }
            }
        });
        if (rates.GroupMovesPerMinute is { } movesPerMinute)
        {
            var interval = ShardsMoves.Interval(movesPerMinute);
            schedule.Every(
                ShardsSchedule.Add(start, interval * Random(player, 4).NextDouble()),
                () => interval,
                due =>
                {
                    Interlocked.Increment(ref movesUnderWay);
                    _ = ChangeGroupAsync(player, due, cancellationToken);
                });
        }

        void AtRandom(int stream, double perMinute, string kind, Func<CancellationToken, Task<string?>> send)
        {
            var random = Random(player, stream);
            schedule.Every(
                ShardsSchedule.Add(start, Next()),
                Next,
                due => calls.Start(kind, due, send, cancellationToken, player.Shard.Group));

            TimeSpan Next() => TimeSpan.FromMinutes(-Math.Log(1d - random.NextDouble()) / perMinute);
        }
    }

    private Random Random(ShardsPlayer player, int stream)
    {
        return new Random(unchecked((((options.Seed * 397) + player.Index) * 397) + stream));
    }

    // One player's move, and then the client's own reading of its items, which must be what it had. The
    // gate is held through both, so nothing else of the player is between them.
    private async Task ChangeGroupAsync(ShardsPlayer player, long due, CancellationToken cancellationToken)
    {
        var holdsGate = false;
        try
        {
            ShardsItemState? before = null;
            var moved = await calls.Start(
                ShardsCallKind.GroupMove,
                due,
                async token =>
                {
                    await player.ItemGate.WaitAsync(token);
                    holdsGate = true;
                    if (player.Session is null)
                    {
                        return NotInWorld;
                    }

                    if (player.Items is null && !await ReadItemsAsync(player, token))
                    {
                        return ItemsUnknown;
                    }

                    before = player.Items;
                    return await MoveAsync(player, token);
                },
                cancellationToken,
                OtherGroup(player.Shard.Group));
            if (moved)
            {
                await CompareItemsAsync(player, before!, cancellationToken);
            }
        }
        finally
        {
            if (holdsGate)
            {
                player.ItemGate.Release();
            }

            Interlocked.Decrement(ref movesUnderWay);
        }
    }

    private static int OtherGroup(int group) => 3 - group;

    // The old Shard saves the player and lets it go, and the player asks for its new one at once. A
    // player whose move fails is in no Shard, as a client that the World shut out.
    private async Task<string?> MoveAsync(ShardsPlayer player, CancellationToken cancellationToken)
    {
        var target = shards[placement.Move(player.Shard.Number) - 1];
        if (!await LeaveAsync(player, cancellationToken))
        {
            return "session_release_failed";
        }

        player.Shard = target;
        return await EnterAsync(player, ShardsCallKind.MoveJoinTicket, null, cancellationToken) is { } failed
            ? failed + "_failed"
            : null;
    }

    private Task<bool> CompareItemsAsync(ShardsPlayer player, ShardsItemState before, CancellationToken cancellationToken)
    {
        return calls.RunAsync(
            ShardsCallKind.ItemStateRead,
            async token =>
            {
                player.Items = null;
                var inventory = await Client(player).GetInventoryAsync(player.AccountToken, player.CharacterId, token);
                player.Items = new ShardsItemState(inventory, lootStackSize);
                return !player.Items.HasSameItemsAs(before)
                    ? ItemsChangedByMove
                    : inventory.Currency != player.Gold ? GoldChangedByMove : null;
            },
            cancellationToken,
            player.Shard.Group);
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
            if (player.Session is null)
            {
                return NotInWorld;
            }

            if (player.Items is null && !await ReadItemsAsync(player, cancellationToken))
            {
                return ItemsUnknown;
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
            player.Session!.ItemStateRevision = state.CharacterRevision;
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
                    await Client(player).GetInventoryAsync(player.AccountToken, player.CharacterId, token),
                    lootStackSize);
                return null;
            },
            cancellationToken,
            player.Shard.Group);
    }

    private static Task<GameServiceResult<SimulationItemTransactionResponse>> RelocateAsync(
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
