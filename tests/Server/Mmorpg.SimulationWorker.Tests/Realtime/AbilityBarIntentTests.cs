using System.Net;
using Mmorpg.GameProtocol;
using Mmorpg.SimulationWorker.GameServiceApi;
using Mmorpg.SimulationWorker.Realtime;
using Mmorpg.Testing.Content;
using static Mmorpg.SimulationWorker.Tests.Realtime.RealtimeCombatTests;

namespace Mmorpg.SimulationWorker.Tests.Realtime;

// A change of the ability bar: the worker refuses an ability its catalog lacks without asking
// GameService, keeps one change per simulation session in flight under a budget of its own, sends
// the bar once more after an answer that may hide a commit, keeps a stored ability that its catalog
// lacks in a slot the change leaves empty, and once GameService stored the bar takes it and sends
// the owner the new bar before the result. A refused or failed change leaves the bar as it was. The
// real ability catalog gives the default bar Fire Bolt, Heavy Strike, and Mend in the first three
// slots.
public sealed class AbilityBarIntentTests
{
    private const string HeavyStrike = "ability.heavy_strike";
    private const string FireBolt = "ability.fire_bolt";
    private const string Mend = "ability.mend";
    private const string Removed = "ability.removed";

    private static readonly string[] DefaultBar = [FireBolt, HeavyStrike, Mend, "", "", "", "", "", "", ""];

    [Fact]
    public void AJoinSendsTheDefaultBar()
    {
        using var fixture = Fixture();

        var player = fixture.Join(1, "Bar Hero");

        Assert.Equal(DefaultBar, Assert.Single(player.AbilityBars()).Slots);
    }

    [Fact]
    public async Task AStoredBarReachesTheStoreAndTheOwnerBeforeTheResult()
    {
        using var fixture = Fixture();
        var player = fixture.Join(1, "Bar Hero");
        var intent = Intent(Mend, "", "", "", "", "", "", "", "", Mend);

        fixture.SendAbilityBarIntent(player, intent);
        await fixture.WaitForOperationsAsync();
        fixture.ProcessCompletions();

        var request = Assert.Single(fixture.GameService.AbilityBarChanges);
        Assert.Equal([Mend, null, null, null, null, null, null, null, null, Mend], request.Slots);
        Assert.Equal(player.Context.Session!.SimulationSessionToken, request.SessionToken);
        var result = Assert.Single(player.AbilityBarResults());
        Assert.Equal((intent.OperationId, true), (result.OperationId, result.Succeeded));
        Assert.Equal(intent.Slots, player.AbilityBars()[^1].Slots);
        var sent = player.Peer.Sent.Select(value => value.Type).ToList();
        Assert.True(
            sent.LastIndexOf(RealtimeMessageType.OwnerAbilityBar) < sent.IndexOf(RealtimeMessageType.AbilityBarIntentResult),
            "The new bar comes before the result.");
        var session = player.Context.Session;
        Assert.False(fixture.AbilityBars.IsOnBar(session.CharacterId, session.SimulationSessionId, HeavyStrike));
        Assert.True(fixture.AbilityBars.IsOnBar(session.CharacterId, session.SimulationSessionId, Mend));
    }

    [Theory]
    [InlineData("ability.nothing")]
    [InlineData("potion.minor_healing")]
    public void AnAbilityThatTheCatalogLacksIsRefusedWithoutAskingGameService(string abilityId)
    {
        using var fixture = Fixture();
        var player = fixture.Join(1, "Bar Hero");

        fixture.SendAbilityBarIntent(player, Intent(abilityId, "", "", "", "", "", "", "", "", ""));

        var result = Assert.Single(player.AbilityBarResults());
        Assert.Equal((false, RealtimeAbilityBarErrorCodes.Invalid), (result.Succeeded, result.Error!.Code));
        Assert.Empty(fixture.GameService.AbilityBarChanges);
        Assert.Single(player.AbilityBars());
    }

    [Fact]
    public async Task ASecondChangeWhileTheFirstWaitsIsBusy()
    {
        using var fixture = Fixture();
        var player = fixture.Join(1, "Bar Hero");
        var answer = new TaskCompletionSource<HttpResponseMessage>(TaskCreationOptions.RunContinuationsAsynchronously);
        fixture.GameService.OnAbilityBarChange = (_, _, _) => answer.Task;
        var first = Intent(HeavyStrike, "", "", "", "", "", "", "", "", "");
        var second = Intent(Mend, "", "", "", "", "", "", "", "", "");

        fixture.SendAbilityBarIntent(player, first);
        fixture.SendAbilityBarIntent(player, second);

        var busy = Assert.Single(player.AbilityBarResults());
        Assert.Equal((second.OperationId, RealtimeAbilityBarErrorCodes.Busy), (busy.OperationId, busy.Error!.Code));
        answer.SetResult(ScriptedGameServiceHandler.Json(new SimulationAbilityBar([HeavyStrike, null, null, null, null, null, null, null, null, null])));
        await fixture.WaitForOperationsAsync();
        fixture.ProcessCompletions();
        Assert.True(player.AbilityBarResults()[^1].Succeeded);

        // Once the first is answered, the next change runs.
        fixture.GameService.OnAbilityBarChange = (_, request, _) => Task.FromResult(ScriptedGameServiceHandler.Json(new SimulationAbilityBar(request.Slots)));
        fixture.SendAbilityBarIntent(player, second);
        await fixture.WaitForOperationsAsync();
        fixture.ProcessCompletions();
        Assert.True(player.AbilityBarResults()[^1].Succeeded);
        Assert.Equal(second.Slots, player.AbilityBars()[^1].Slots);
    }

    // The transport reuses the id of a peer that left. A new connection with that id and another
    // session changes its bar while the change of the session that left still waits; a second
    // change of that session is still busy.
    [Fact]
    public async Task ANewConnectionWithThePeerIdOfOneThatLeftDuringAChangeIsNotBusy()
    {
        using var fixture = Fixture();
        var first = fixture.Join(1, "First Bar Hero");
        var firstSessionId = first.Context.Session!.SimulationSessionId;
        var answer = new TaskCompletionSource<HttpResponseMessage>(TaskCreationOptions.RunContinuationsAsynchronously);
        fixture.GameService.OnAbilityBarChange = (sessionId, request, _) => sessionId == firstSessionId
            ? answer.Task
            : Task.FromResult(ScriptedGameServiceHandler.Json(new SimulationAbilityBar(request.Slots)));
        fixture.SendAbilityBarIntent(first, Intent(HeavyStrike, "", "", "", "", "", "", "", "", ""));
        var again = Intent(Mend, "", "", "", "", "", "", "", "", "");
        fixture.SendAbilityBarIntent(first, again);
        var busy = Assert.Single(first.AbilityBarResults());
        Assert.Equal((again.OperationId, RealtimeAbilityBarErrorCodes.Busy), (busy.OperationId, busy.Error!.Code));

        fixture.Leave(first);
        var second = fixture.Join(1, "Second Bar Hero");
        var change = Intent(Mend, "", "", "", "", "", "", "", "", "");
        fixture.SendAbilityBarIntent(second, change);
        Assert.Empty(second.AbilityBarResults());

        answer.SetResult(ScriptedGameServiceHandler.Json(new SimulationAbilityBar([HeavyStrike, null, null, null, null, null, null, null, null, null])));
        await fixture.WaitForOperationsAsync();
        fixture.ProcessCompletions();
        var result = Assert.Single(second.AbilityBarResults());
        Assert.Equal((change.OperationId, true), (result.OperationId, result.Succeeded));
        Assert.Equal(change.Slots, second.AbilityBars()[^1].Slots);
        Assert.Equal(2, fixture.GameService.AbilityBarChanges.Count);
    }

    // A timeout may hide a commit, and storing a whole bar again is harmless, so the worker sends
    // the same bar once more half a second later; the success that follows is the answer.
    [Fact]
    public async Task ATimeoutAndThenASuccessStoresTheBarAfterTwoCalls()
    {
        var time = new SteppedTimeProvider(DateTimeOffset.UtcNow);
        using var fixture = Fixture(time);
        var player = fixture.Join(1, "Bar Hero");
        var calls = 0;
        fixture.GameService.OnAbilityBarChange = (_, request, _) => Interlocked.Increment(ref calls) == 1
            ? throw new TaskCanceledException("timeout")
            : Task.FromResult(ScriptedGameServiceHandler.Json(new SimulationAbilityBar(request.Slots)));
        var intent = Intent(Mend, "", "", "", "", "", "", "", "", "");

        fixture.SendAbilityBarIntent(player, intent);
        await WaitForTheRepeatDelayAsync(time);
        Assert.Single(fixture.GameService.AbilityBarChanges);
        time.Advance(SlotBarIntentHandler.ChangeRetryDelay);
        await fixture.WaitForOperationsAsync();
        fixture.ProcessCompletions();

        Assert.Equal(2, fixture.GameService.AbilityBarChanges.Count);
        Assert.All(fixture.GameService.AbilityBarChanges, request => Assert.Equal([Mend, null, null, null, null, null, null, null, null, null], request.Slots));
        var result = Assert.Single(player.AbilityBarResults());
        Assert.Equal((intent.OperationId, true), (result.OperationId, result.Succeeded));
        Assert.Equal(intent.Slots, player.AbilityBars()[^1].Slots);
        var session = player.Context.Session!;
        Assert.True(fixture.AbilityBars.IsOnBar(session.CharacterId, session.SimulationSessionId, Mend));
        Assert.False(fixture.AbilityBars.IsOnBar(session.CharacterId, session.SimulationSessionId, FireBolt));
    }

    // Two calls at most: a second timeout answers the change with its code and leaves the bar.
    [Fact]
    public async Task TwoTimeoutsAnswerTheFailureAndLeaveTheBarAsItWas()
    {
        var time = new SteppedTimeProvider(DateTimeOffset.UtcNow);
        using var fixture = Fixture(time);
        var player = fixture.Join(1, "Bar Hero");
        fixture.GameService.OnAbilityBarChange = (_, _, _) => throw new TaskCanceledException("timeout");

        fixture.SendAbilityBarIntent(player, Intent(Mend, "", "", "", "", "", "", "", "", ""));
        await WaitForTheRepeatDelayAsync(time);
        time.Advance(SlotBarIntentHandler.ChangeRetryDelay);
        await fixture.WaitForOperationsAsync();
        fixture.ProcessCompletions();

        Assert.Equal(SlotBarIntentHandler.MaximumChangeAttempts, fixture.GameService.AbilityBarChanges.Count);
        Assert.Equal(0, time.PendingTimers);
        var result = Assert.Single(player.AbilityBarResults());
        Assert.Equal((false, "auth_service_timeout"), (result.Succeeded, result.Error!.Code));
        Assert.Single(player.AbilityBars());
        var session = player.Context.Session!;
        Assert.True(fixture.AbilityBars.TryGet(session.CharacterId, session.SimulationSessionId, out var bar));
        Assert.Equal(DefaultBar, bar.Select(slot => slot ?? string.Empty));
    }

    // GameService holds an ability that this worker's catalog lacks, such as one a newer worker
    // knows. The owner never sees it, and a change that leaves its slot empty stores it again; a
    // slot the change fills replaces it, and an ability of the catalog that the change leaves out
    // goes.
    [Fact]
    public async Task AChangeKeepsAStoredAbilityThatTheCatalogLacksInASlotItLeavesEmpty()
    {
        using var fixture = Fixture();
        var player = fixture.Join(1, "Bar Hero");
        var session = player.Context.Session!;
        fixture.AbilityBars.Register(
            session.CharacterId,
            session.SimulationSessionId,
            session.SimulationSessionToken,
            [FireBolt, Removed, HeavyStrike, "ability.gone", null, null, null, null, null, null]);
        var intent = Intent(FireBolt, "", "", Mend, "", "", "", "", "", "");

        fixture.SendAbilityBarIntent(player, intent);
        await fixture.WaitForOperationsAsync();
        fixture.ProcessCompletions();

        var request = Assert.Single(fixture.GameService.AbilityBarChanges);
        Assert.Equal([FireBolt, Removed, null, Mend, null, null, null, null, null, null], request.Slots);
        Assert.True(Assert.Single(player.AbilityBarResults()).Succeeded);
        Assert.Equal(intent.Slots, player.AbilityBars()[^1].Slots);
        Assert.True(fixture.AbilityBars.TryGet(session.CharacterId, session.SimulationSessionId, out var bar));
        Assert.Equal([FireBolt, null, null, Mend, null, null, null, null, null, null], bar);

        // The stored bar GameService returned keeps the ability for the next change too.
        fixture.SendAbilityBarIntent(player, Intent("", "", "", "", "", "", "", "", "", ""));
        await fixture.WaitForOperationsAsync();
        fixture.ProcessCompletions();
        Assert.Equal([null, Removed, null, null, null, null, null, null, null, null], fixture.GameService.AbilityBarChanges[^1].Slots);
    }

    // The worker already knows that GameService does not answer, so it refuses at once.
    [Fact]
    public void AChangeWhileGameServiceIsUnavailableIsRefusedWithoutACall()
    {
        using var fixture = Fixture();
        var player = fixture.Join(1, "Bar Hero");
        fixture.Availability.HeartbeatFailed("auth_service_unavailable");
        var intent = Intent(Mend, "", "", "", "", "", "", "", "", "");

        fixture.SendAbilityBarIntent(player, intent);

        var result = Assert.Single(player.AbilityBarResults());
        Assert.Equal(
            (intent.OperationId, GameServiceAvailability.UnavailableCode),
            (result.OperationId, result.Error!.Code));
        Assert.Empty(fixture.GameService.AbilityBarChanges);
        Assert.Single(player.AbilityBars());
    }

    // GameService refuses the change because the account session ended: the owner gets the
    // refusal, its connection ends, and the character stays as a body.
    [Fact]
    public async Task ARefusalThatEndsTheAccountSessionEndsTheConnectionAndKeepsTheBody()
    {
        using var fixture = Fixture();
        var player = fixture.Join(1, "Bar Hero");
        fixture.GameService.OnAbilityBarChange = (_, _, _) => Task.FromResult(ScriptedGameServiceHandler.Problem(
            HttpStatusCode.Unauthorized,
            GameServiceOutcome.AccountSessionEndedCode,
            "The account session of this simulation session ended."));

        fixture.SendAbilityBarIntent(player, Intent(Mend, "", "", "", "", "", "", "", "", ""));
        await fixture.WaitForOperationsAsync();
        fixture.ProcessCompletions();

        Assert.Single(fixture.GameService.AbilityBarChanges);
        var result = Assert.Single(player.AbilityBarResults());
        Assert.Equal((false, GameServiceOutcome.AccountSessionEndedCode), (result.Succeeded, result.Error!.Code));
        Assert.Equal(RealtimeMessageType.ServerDisconnect, player.Peer.Sent[^1].Type);
        Assert.Null(player.Context.Session);
        Assert.True(fixture.Core.Bodies.IsBody(player.EntityId));
    }

    [Fact]
    public async Task AGameServiceRefusalLeavesTheBarAsItWas()
    {
        using var fixture = Fixture();
        var player = fixture.Join(1, "Bar Hero");
        fixture.GameService.OnAbilityBarChange = (_, _, _) => Task.FromResult(
            ScriptedGameServiceHandler.Problem(HttpStatusCode.BadRequest, "invalid_ability_bar", "The bar has another shape."));

        fixture.SendAbilityBarIntent(player, Intent(Mend, "", "", "", "", "", "", "", "", ""));
        await fixture.WaitForOperationsAsync();
        fixture.ProcessCompletions();

        // A refusal is final, so the worker asks once.
        Assert.Single(fixture.GameService.AbilityBarChanges);
        var result = Assert.Single(player.AbilityBarResults());
        Assert.Equal((false, "invalid_ability_bar"), (result.Succeeded, result.Error!.Code));
        Assert.Single(player.AbilityBars());
        var session = player.Context.Session!;
        Assert.True(fixture.AbilityBars.TryGet(session.CharacterId, session.SimulationSessionId, out var bar));
        Assert.Equal(DefaultBar, bar.Select(slot => slot ?? string.Empty));
    }

    [Fact]
    public void ChangesBeyondTheirOwnBudgetAreRateLimited()
    {
        using var fixture = Fixture();
        var player = fixture.Join(1, "Bar Hero");

        for (var index = 0; index < 5; index++)
        {
            fixture.SendAbilityBarIntent(player, Intent("ability.nothing", "", "", "", "", "", "", "", "", ""));
        }

        Assert.Equal(
            [.. Enumerable.Repeat(RealtimeAbilityBarErrorCodes.Invalid, 4), RealtimeAbilityBarErrorCodes.RateLimited],
            player.AbilityBarResults().Select(result => result.Error!.Code));

        // The ability bar's budget is its own: the combat budget still holds its whole burst of
        // twelve. Timestamp 0 lies before the bucket's last refill, so the drain adds no tokens.
        var combatQuota = player.Context.CombatIntentQuota;
        for (var index = 0; index < 12; index++)
        {
            Assert.True(combatQuota.TryConsume(1d, 0L), $"Combat intent {index + 1} of the burst.");
        }

        Assert.False(combatQuota.TryConsume(1d, 0L), "The burst is twelve.");
    }

    private static RealtimeAbilityBarIntent Intent(params string[] slots)
    {
        return new RealtimeAbilityBarIntent(Guid.NewGuid(), slots);
    }

    // Waits, at most five seconds, until the change waits half a second before its second call.
    private static async Task WaitForTheRepeatDelayAsync(SteppedTimeProvider time)
    {
        for (var attempt = 0; attempt < 1000 && time.PendingTimers == 0; attempt++)
        {
            await Task.Delay(5);
        }

        Assert.Equal(1, time.PendingTimers);
    }

    private static CombatTickFixture Fixture(TimeProvider? barClock = null)
    {
        return new CombatTickFixture(TestRules(), TestCatalog(), abilities: AbilityCatalogTestData.Compile(), barClock: barClock);
    }
}
