using System.Diagnostics;
using System.Net;
using System.Text.Json;
using Mmorpg.GameProtocol;
using Mmorpg.Server.Common.Items;
using Mmorpg.Tools.SimulationBotClient;
using Mmorpg.WorldData.Items;

namespace Mmorpg.Tools.DeploySmokeTest;

// How a join went: what the character has in the World, how long the directory took to answer, and
// how long it took until the character stood in the World.
public sealed record GroupJoin(CharacterState State, TimeSpan Answered, TimeSpan InWorld);

// One player with one character who joins any Shard, trades with the vendor in the city, sets both
// bars and leaves. Trading is what changes a new character's items and gold with no switch of
// Development: it buys and sells through the worker, as a client does.
public sealed class GroupPlayer(StackApi api, AuthAnswer account, CharacterAnswer character) : IDisposable
{
    private const string VendorActor = "npc.city_services";
    private const string Arrows = "ammunition.bronze_arrow";
    private const string Potion = "potion.minor_healing";
    private const int PotionActionSlot = 3;

    // Where it stands in front of the vendor: inside the reach of an interaction.
    private const float VendorDistance = 2f;

    private const string AlreadyActive = "character_already_active";

    private static readonly TimeSpan AnswerTimeout = TimeSpan.FromSeconds(20);

    private static readonly ItemCatalogRuntimeDocument Catalog = ItemCatalogFileLoader.Load(
        Path.Combine(AppContext.BaseDirectory, "WorldData", "Items", "core.item-catalog.json"));

    private readonly DirectedInputSource steering = new();
    private readonly InteractionAnswers answers = new();
    private SimulationBotWorldView? world;
    private Uri? group;
    private long bodyGoneAt;

    public string Name => character.Name;

    public Guid CharacterId => character.Id;

    public string SessionToken => account.SessionToken;

    public RealtimeBot? Bot { get; private set; }

    // What it had when it left the World last, which the next join must show again.
    public CharacterState? LeftWith { get; private set; }

    private SimulationBotWorldView World => world ?? throw new SmokeException($"{Name} is not in a World.");

    // The time covers the join request, in which a character that lives in the other group moves, and
    // the realtime connection. A body that still stands in the World is waited out before it.
    public async Task<GroupJoin> JoinAsync(string shardId, CancellationToken cancellationToken)
    {
        await WaitForBodyAsync(cancellationToken);
        var versions = await api.ReadJoinVersionsAsync(shardId, cancellationToken);
        group = await api.FindGroupAsync(shardId, cancellationToken);
        long started;
        StackResponse response;
        for (var attempt = 0; ; attempt++)
        {
            started = Stopwatch.GetTimestamp();
            response = await api.AskToJoinAsync(SessionToken, shardId, CharacterId, versions, cancellationToken);
            if (response.ProblemCode != AlreadyActive || attempt >= 20)
            {
                break;
            }

            await Task.Delay(TimeSpan.FromSeconds(1), cancellationToken);
        }

        if (!response.IsSuccess)
        {
            throw new SmokeException($"{Name} cannot join {shardId}: {(int)response.Status} {response.ProblemCode}.");
        }

        var answered = Stopwatch.GetElapsedTime(started);
        var join = response.Read<JoinAnswer>();
        world = new SimulationBotWorldView(Name, collectCombatEvents: false);
        steering.Stand();
        Bot?.Dispose();
        Bot = new RealtimeBot(
            1,
            Name,
            join.ToIdentity(1, account.AccountId, Name),
            join.Endpoint.Host,
            join.Endpoint.UdpPort,
            steering,
            answers,
            world);
        Bot.Start();
        await UntilAsync(() => Bot.State == SimulationBotClientState.Joined, "is not in the World", cancellationToken);
        var inWorld = Stopwatch.GetElapsedTime(started);
        await UntilAsync(
            () => world is { AbilityBar: not null, ActionBar: not null, Progression: not null },
            "got no bars and no level",
            cancellationToken);
        var start = World.Session!.InitialPlayerState;
        var state = await ReadStateAsync(
            new SimulationBotPosition(start.PositionX, start.PositionY, start.PositionZ), cancellationToken);
        return new GroupJoin(state, answered, inWorld);
    }

    // Buys arrows and potions, and sells one of the potions that it has. A new character has 100 gold,
    // and a potion costs 25.
    public async Task TradeAsync(int arrows, int potions, CancellationToken cancellationToken)
    {
        await UntilAsync(() => Vendor is not null, "sees no vendor", cancellationToken);
        await WalkAsync(Vendor!.Position.X, Vendor.Position.Z - VendorDistance, cancellationToken);
        var session = Guid.Parse(World.Session!.SimulationSessionId);
        var opening = RealtimeWorldInteractionIntent.CreateOpen(
            Guid.NewGuid(),
            session,
            RealtimeWorldInteractionTargetKind.WorldActor,
            Vendor.EntityId,
            Vendor.RuntimeActorId,
            Vendor.InteractionRevision);
        await SendAsync("open the shop", opening, cancellationToken);
        await UntilAsync(() => World.OpenInteraction is not null, "sees no shop", cancellationToken);

        await BuyAsync(session, Arrows, arrows, cancellationToken);
        if (potions > 0)
        {
            await BuyAsync(session, Potion, potions, cancellationToken);
        }

        await SellOneAsync(session, Potion, cancellationToken);

        var open = World.OpenInteraction!;
        await SendAsync(
            "close the shop",
            RealtimeWorldInteractionIntent.CreateClose(
                Guid.NewGuid(),
                session,
                open.InteractionSessionId,
                open.TargetKind,
                open.TargetEntityId,
                open.TargetRuntimeId,
                Vendor.InteractionRevision),
            cancellationToken);
    }

    // Turns the ability bar around and puts a potion on the action bar, so neither is a new character's.
    public async Task ArrangeBarsAsync(CancellationToken cancellationToken)
    {
        var abilities = World.AbilityBar!.Slots.Reverse().ToArray();
        var actions = World.ActionBar!.Slots.ToArray();
        actions[PotionActionSlot] = Potion;
        if (abilities.All(string.IsNullOrEmpty))
        {
            throw new SmokeException("The ability bar of a new character is empty, so its order proves nothing.");
        }

        Bot!.Client.SendAbilityBar(new RealtimeAbilityBarIntent(Guid.NewGuid(), abilities));
        await UntilAsync(() => World.AbilityBar!.Slots.SequenceEqual(abilities), "keeps no ability bar", cancellationToken);
        Bot.Client.SendActionBar(new RealtimeActionBarIntent(Guid.NewGuid(), actions));
        await UntilAsync(() => World.ActionBar!.Slots.SequenceEqual(actions), "keeps no action bar", cancellationToken);
    }

    // Walks there in a straight line, or as far as the World lets it, and stands still.
    public async Task WalkAsync(float x, float z, CancellationToken cancellationToken)
    {
        steering.WalkTo(x, z);
        var last = World.OwnPosition;
        var movedAt = Stopwatch.GetTimestamp();
        await UntilAsync(
            () =>
            {
                var place = World.OwnPosition;
                if (Distance(place, last) > 0.01d)
                {
                    (last, movedAt) = (place, Stopwatch.GetTimestamp());
                }

                return Stopwatch.GetElapsedTime(movedAt) > TimeSpan.FromSeconds(1);
            },
            "never stands still",
            cancellationToken);
        steering.Stand();
    }

    public async Task LeaveAsync(CancellationToken cancellationToken)
    {
        Bot!.BeginLeave();
        await UntilAsync(() => Bot.State == SimulationBotClientState.Completed, "does not leave", cancellationToken);

        // The place is saved when the body goes.
        bodyGoneAt = Stopwatch.GetTimestamp() + ((Bot.Capture().BodySeconds + 1) * Stopwatch.Frequency);
        LeftWith = await ReadStateAsync(World.OwnPosition, cancellationToken);
        Bot.Dispose();
        Bot = null;
    }

    public Task WaitForBodyAsync(CancellationToken cancellationToken)
    {
        var wait = Stopwatch.GetElapsedTime(Stopwatch.GetTimestamp(), bodyGoneAt);
        return wait > TimeSpan.Zero ? Task.Delay(wait, cancellationToken) : Task.CompletedTask;
    }

    // What the group has of the character, or null when it does not have it.
    public async Task<IReadOnlyDictionary<string, string>?> ReadItemsAsync(Uri asked, CancellationToken cancellationToken)
    {
        var response = await api.ReadItemStateAsync(asked, SessionToken, CharacterId, cancellationToken);
        return response.IsSuccess ? CharacterState.ReadItems(response.Body) : null;
    }

    public void Dispose()
    {
        Bot?.Dispose();
    }

    private SimulationBotWorldActor? Vendor =>
        World.Actors.Values.FirstOrDefault(actor => actor.ActorDefinitionId == VendorActor);

    private async Task<CharacterState> ReadStateAsync(SimulationBotPosition place, CancellationToken cancellationToken)
    {
        var items = await ReadItemsAsync(group!, cancellationToken)
            ?? throw new SmokeException($"The group at {group!.AbsolutePath} does not have the items of {Name}.");
        return new CharacterState(
            items,
            World.Progression!.Level,
            World.Progression.Experience,
            World.AbilityBar!.Slots,
            World.ActionBar!.Slots,
            place);
    }

    private async Task BuyAsync(Guid session, string definitionId, int quantity, CancellationToken cancellationToken)
    {
        var (shop, vendor, definition) = FindOffer(definitionId);
        if (!VendorPricing.TryGetPurchasePrice(definition, vendor, quantity, out var price))
        {
            throw new SmokeException($"{definitionId} has no price.");
        }

        await SendAsync(
            $"buy {quantity} {definitionId} for {price}",
            Trade(session, shop, RealtimeCapabilityActionKind.VendorPurchase, quantity, price, offer: definitionId),
            cancellationToken);
    }

    private async Task SellOneAsync(Guid session, string definitionId, CancellationToken cancellationToken)
    {
        var (shop, vendor, definition) = FindOffer(definitionId);
        VendorPricing.TryGetSalePrice(definition, vendor, 1, out var price);
        var response = await api.ReadItemStateAsync(group!, SessionToken, CharacterId, cancellationToken);
        var (itemId, revision) = FindItem(response.Body, definitionId);
        await SendAsync(
            $"sell one {definitionId} for {price}",
            Trade(session, shop, RealtimeCapabilityActionKind.VendorSale, 1, price, itemId, revision),
            cancellationToken);
    }

    private (RealtimeWorldActorCapability Shop, VendorProfileDefinition Vendor, ItemDefinition Definition) FindOffer(
        string definitionId)
    {
        var shop = World.OpenInteraction!.Capabilities.Single(
            capability => capability is { Kind: RealtimeWorldActorCapabilityKind.Vendor, IsAvailable: true });
        return (
            shop,
            Catalog.Vendors.Single(vendor => vendor.Id == shop.ProfileId),
            Catalog.Definitions.Single(definition => definition.Id == definitionId));
    }

    private RealtimeWorldInteractionIntent Trade(
        Guid session,
        RealtimeWorldActorCapability shop,
        RealtimeCapabilityActionKind action,
        int quantity,
        long price,
        Guid itemId = default,
        long itemRevision = 0,
        string offer = "")
    {
        var open = World.OpenInteraction!;
        return RealtimeWorldInteractionIntent.CreateCapabilityAction(
            Guid.NewGuid(),
            session,
            open.InteractionSessionId,
            open.TargetKind,
            open.TargetEntityId,
            open.TargetRuntimeId,
            Vendor!.InteractionRevision,
            shop.Id,
            shop.Kind,
            shop.Revision,
            action,
            World.Items.ServerRevision,
            itemId,
            itemRevision,
            offerDefinitionId: offer,
            quantity: quantity,
            expectedPrice: price,
            questId: string.Empty,
            questObjectiveId: string.Empty,
            rewardChoiceDefinitionId: string.Empty);
    }

    private async Task SendAsync(string what, RealtimeWorldInteractionIntent intent, CancellationToken cancellationToken)
    {
        RealtimeError? error = null;
        if (!Bot!.Client.SendWorldInteraction(intent))
        {
            throw new SmokeException($"{Name} cannot {what}: it is {Bot.State}.");
        }

        await UntilAsync(() => answers.TryTake(intent.OperationId, out error), $"got no answer to {what}", cancellationToken);
        if (error is not null)
        {
            throw new SmokeException($"{Name} cannot {what}: {error.Code}.");
        }
    }

    private async Task UntilAsync(Func<bool> condition, string failure, CancellationToken cancellationToken)
    {
        if (!await RealtimeBot.PollUntilAsync([Bot!], condition, AnswerTimeout, cancellationToken))
        {
            throw new SmokeException($"{Name} {failure} ({Bot!.State} {Bot.Capture().FailureCode}).");
        }
    }

    private static (Guid ItemId, long Revision) FindItem(string itemState, string definitionId)
    {
        using var document = JsonDocument.Parse(itemState);
        var item = document.RootElement.GetProperty("permanentInventory").GetProperty("slots").EnumerateArray()
            .Select(slot => slot.GetProperty("item"))
            .First(item => item.ValueKind == JsonValueKind.Object
                && item.GetProperty("definitionId").GetString() == definitionId);
        return (item.GetProperty("itemInstanceId").GetGuid(), item.GetProperty("revision").GetInt64());
    }

    private static double Distance(SimulationBotPosition one, SimulationBotPosition other)
    {
        return Math.Sqrt(Math.Pow(one.X - other.X, 2) + Math.Pow(one.Y - other.Y, 2) + Math.Pow(one.Z - other.Z, 2));
    }
}

// Walks straight to the point that the test names, and stands without one.
public sealed class DirectedInputSource : ISimulationBotInputSource
{
    private (float X, float Z)? target;
    private RealtimeMovementPath? path;
    private uint pathId;

    public void WalkTo(float x, float z)
    {
        (target, path) = ((x, z), null);
    }

    public void Stand()
    {
        (target, path) = (null, null);
    }

    public RealtimeMovementPath? SelectPath(
        uint clientTick,
        RealtimeJoinAccepted joinedSession,
        SimulationBotPosition position)
    {
        if (path is null && target is { } point)
        {
            path = new RealtimeMovementPath(++pathId, [new RealtimeMovementPathWaypoint(point.X, position.Y, point.Z)]);
        }

        return path;
    }
}

// The answers to what the player did in the World, by operation.
public sealed class InteractionAnswers : ISimulationBotRealtimeObserver
{
    // The error of each answer, or null when the worker did what it was asked.
    private readonly Dictionary<Guid, RealtimeError?> errors = [];

    public bool TryTake(Guid operationId, out RealtimeError? error)
    {
        return errors.Remove(operationId, out error);
    }

    // The worker answers an open that succeeds with this alone.
    public void OnWorldInteractionOpened(RealtimeWorldInteractionOpened opened)
    {
        ArgumentNullException.ThrowIfNull(opened);
        errors[opened.OperationId] = null;
    }

    public void OnWorldInteractionResult(RealtimeWorldInteractionResult result)
    {
        ArgumentNullException.ThrowIfNull(result);
        errors[result.OperationId] = result.Succeeded ? null : result.Error;
    }

    public void OnJoined(RealtimeJoinAccepted session)
    {
    }

    public void OnItemOperationResult(RealtimeItemOperationResult result)
    {
    }

    public void OnCorpsePresence(RealtimeCorpsePresenceSnapshotChunk chunk)
    {
    }

    public void OnCorpseInteractionResult(RealtimeCorpseInteractionResult result)
    {
    }

    public void OnCorpseViewState(RealtimeCorpseViewStateChunk chunk)
    {
    }

    public void OnCorpseViewClosed(RealtimeCorpseViewClosed closed)
    {
    }
}
