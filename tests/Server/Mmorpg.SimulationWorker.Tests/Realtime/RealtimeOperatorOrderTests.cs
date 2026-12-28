using System.Net;
using Mmorpg.GameProtocol;
using Mmorpg.SimulationWorker.GameServiceApi;

namespace Mmorpg.SimulationWorker.Tests.Realtime;

// The orders of operators for characters in the World. The heartbeat lists them, the worker asks
// GameService to carry each one out once, and the player sees the new balance or progression
// without having asked for anything.
public sealed class RealtimeOperatorOrderTests
{
    [Fact]
    public async Task GoldReachesThePlayerOnceHoweverOftenTheOrderIsListed()
    {
        await using var harness = RealtimeServerHarness.Create();
        var character = harness.AddCharacter("Rewarded Walker") with { ItemStateRevision = 4, CarriedWeight = 12 };
        harness.GameService.AddCharacter(character);
        harness.GameService.OnOperatorOrder = (orderId, request, _) => Task.FromResult(CommittedGold(orderId, request));
        await harness.StartAsync();
        var client = await harness.JoinAsync(character);
        var order = new SimulationCharacterOrder(Guid.NewGuid(), character.SimulationSessionId);

        harness.OperatorOrders.Put([order]);
        await harness.PollUntilAsync(() => ItemChanges(client).Count == 1, "the ordered gold");

        // A list that was read before the commit still names the order.
        harness.OperatorOrders.Put([order]);
        await harness.PollForAsync(TimeSpan.FromMilliseconds(300));

        var change = Assert.Single(ItemChanges(client));
        Assert.Equal(
            (Guid.Empty, 4L, 5L, 250_100L),
            (change.OperationId, change.PreviousItemStateRevision, change.CarryState.ItemStateRevision, change.Currency));
        Assert.Equal([(character.SimulationSessionId, order.OrderId)], harness.GameService.OperatorOrders);
        Assert.Null(client.ServerDisconnect);
    }

    [Fact]
    public async Task ExperienceReachesThePlayerAsAnAdminChange()
    {
        await using var harness = RealtimeServerHarness.Create();
        var character = harness.AddCharacter("Taught Walker") with { Progression = new SimulationProgression(12, 3400, 9800, 0) };
        harness.GameService.AddCharacter(character);
        harness.GameService.OnOperatorOrder = (orderId, request, _) => Task.FromResult(ScriptedGameServiceHandler.Json(
            Committed(orderId, request) with
            {
                Progression = new SimulationProgressionChange(request.CharacterId, 13, 100, 9900, 0, 6500, 1)
            }));
        await harness.StartAsync();
        var client = await harness.JoinAsync(character);

        harness.OperatorOrders.Put([new SimulationCharacterOrder(Guid.NewGuid(), character.SimulationSessionId)]);
        await harness.PollUntilAsync(() => Progressions(client).Count == 2, "the ordered experience");

        var change = Progressions(client)[1];
        Assert.Equal(
            (13, 6500L, 1, RealtimeProgressionChangeReason.Admin),
            (change.Level, change.ExperienceGained, change.LevelsGained, change.Reason));
    }

    // GameService may have committed before the answers were lost, and then lists the order no more.
    // The worker asks again all the same, or the player would not see the gold until the next join.
    [Fact]
    public async Task AnOrderWithoutAnAnswerIsAskedAgainAlsoWhenItIsNoLongerListed()
    {
        await using var harness = RealtimeServerHarness.Create();
        var character = harness.AddCharacter("Patient Walker") with { ItemStateRevision = 4, CarriedWeight = 12 };
        harness.GameService.AddCharacter(character);
        harness.GameService.OnOperatorOrder = (_, _, _) => Task.FromResult(ScriptedGameServiceHandler.Problem(
            HttpStatusCode.ServiceUnavailable, "item_transaction_timeout", "The item transaction timed out."));
        await harness.StartAsync();
        var client = await harness.JoinAsync(character);
        var orderId = Guid.NewGuid();
        harness.OperatorOrders.Put([new SimulationCharacterOrder(orderId, character.SimulationSessionId)]);
        await harness.PollUntilAsync(() => harness.GameService.OperatorOrders.Count > 0, "the first attempt");
        await harness.PollForAsync(TimeSpan.FromMilliseconds(300));
        Assert.Empty(ItemChanges(client));

        harness.GameService.OnOperatorOrder = (id, request, _) => Task.FromResult(CommittedGold(id, request));
        harness.OperatorOrders.Put([]);
        await harness.PollUntilAsync(() => ItemChanges(client).Count == 1, "the gold of the second attempt");

        Assert.All(harness.GameService.OperatorOrders, call => Assert.Equal(orderId, call.OrderId));
        Assert.Null(client.ServerDisconnect);
    }

    // A refused order leaves the player alone and runs again only while GameService lists it.
    [Fact]
    public async Task ARefusedOrderChangesNothingAndTheLaneGoesOn()
    {
        await using var harness = RealtimeServerHarness.Create();
        var character = harness.AddCharacter("Spared Walker") with { ItemStateRevision = 4, CarriedWeight = 12 };
        harness.GameService.AddCharacter(character);
        var refused = Guid.NewGuid();
        var granted = Guid.NewGuid();
        harness.GameService.OnOperatorOrder = (orderId, request, _) => Task.FromResult(orderId == refused
            ? ScriptedGameServiceHandler.Problem(HttpStatusCode.UnprocessableEntity, "currency_insufficient", "Too little gold.")
            : CommittedGold(orderId, request));
        await harness.StartAsync();
        var client = await harness.JoinAsync(character);

        harness.OperatorOrders.Put(
        [
            new SimulationCharacterOrder(refused, character.SimulationSessionId),
            new SimulationCharacterOrder(granted, character.SimulationSessionId)
        ]);
        await harness.PollUntilAsync(() => ItemChanges(client).Count == 1, "the order behind the refused one");
        harness.OperatorOrders.Put([]);
        await harness.PollForAsync(TimeSpan.FromMilliseconds(300));

        Assert.Equal([refused, granted], harness.GameService.OperatorOrders.Select(call => call.OrderId));
        Assert.Null(client.ServerDisconnect);
    }

    // The character left between the heartbeat and the tick, or is another worker's.
    [Fact]
    public async Task AnOrderForASessionWithoutAPlayerIsLeftToGameService()
    {
        await using var harness = RealtimeServerHarness.Create();
        var bot = harness.AddCharacter("Unpaid Bot", isSyntheticBot: true);
        await harness.StartAsync();
        await harness.JoinAsync(bot);

        harness.OperatorOrders.Put(
        [
            new SimulationCharacterOrder(Guid.NewGuid(), Guid.NewGuid()),
            new SimulationCharacterOrder(Guid.NewGuid(), bot.SimulationSessionId)
        ]);
        await harness.PollForAsync(TimeSpan.FromMilliseconds(300));

        Assert.Empty(harness.GameService.OperatorOrders);
    }

    private static HttpResponseMessage CommittedGold(Guid orderId, SimulationOperatorOrderRequest request)
    {
        return ScriptedGameServiceHandler.Json(Committed(orderId, request) with
        {
            CharacterRevisions = [new SimulationItemCharacterRevision(request.CharacterId, 5, 12, 200, 250_100)],
            CharacterState = CharacterStateTestData.Create(request.CharacterId, 5, 12, 200),
            ItemChanges = []
        });
    }

    private static SimulationItemTransactionResponse Committed(Guid orderId, SimulationOperatorOrderRequest request)
    {
        return new SimulationItemTransactionResponse(
            orderId, "operator_order", true, null, [], [], [], [], CharacterStateTestData.Create(request.CharacterId, 0));
    }

    private static IReadOnlyList<RealtimeOwnerItemStateChanged> ItemChanges(RealtimeRecordingClient client)
    {
        return client.Decode<RealtimeOwnerItemStateChanged>(
            RealtimeMessageType.OwnerItemStateChanged,
            RealtimeProtocol.TryDecodeOwnerItemStateChanged);
    }

    private static IReadOnlyList<RealtimeOwnerProgressionChanged> Progressions(RealtimeRecordingClient client)
    {
        return client.Decode<RealtimeOwnerProgressionChanged>(
            RealtimeMessageType.OwnerProgressionChanged,
            RealtimeProtocol.TryDecodeOwnerProgressionChanged);
    }
}
