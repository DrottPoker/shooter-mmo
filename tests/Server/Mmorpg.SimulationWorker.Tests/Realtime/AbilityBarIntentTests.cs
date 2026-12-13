using System.Net;
using Mmorpg.GameProtocol;
using Mmorpg.SimulationWorker.GameServiceApi;
using Mmorpg.Testing.Content;
using static Mmorpg.SimulationWorker.Tests.Realtime.RealtimeCombatTests;

namespace Mmorpg.SimulationWorker.Tests.Realtime;

// A change of the ability bar: the worker refuses an ability its catalog lacks without asking
// GameService, keeps one change per peer in flight under a budget of its own, and once GameService
// stored the bar takes it and sends the owner the new bar before the result. A refused or failed
// change leaves the bar as it was. The real ability catalog gives the default bar Fire Bolt, Heavy
// Strike, and Mend in the first three slots.
public sealed class AbilityBarIntentTests
{
    private const string HeavyStrike = "ability.heavy_strike";
    private const string FireBolt = "ability.fire_bolt";
    private const string Mend = "ability.mend";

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

    [Fact]
    public void AnAbilityThatTheCatalogLacksIsRefusedWithoutAskingGameService()
    {
        using var fixture = Fixture();
        var player = fixture.Join(1, "Bar Hero");

        fixture.SendAbilityBarIntent(player, Intent("ability.nothing", "", "", "", "", "", "", "", "", ""));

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

    private static CombatTickFixture Fixture()
    {
        return new CombatTickFixture(TestRules(), TestCatalog(), abilities: AbilityCatalogTestData.Compile());
    }
}
