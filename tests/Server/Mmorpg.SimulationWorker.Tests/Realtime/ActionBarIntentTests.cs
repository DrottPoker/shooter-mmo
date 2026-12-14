using System.Net;
using Mmorpg.GameProtocol;
using Mmorpg.SimulationWorker.GameServiceApi;
using Mmorpg.Testing.Content;
using static Mmorpg.SimulationWorker.Tests.Realtime.RealtimeCombatTests;

namespace Mmorpg.SimulationWorker.Tests.Realtime;

// A change of the action bar: the worker refuses an item that is not a consumable of its ability
// catalog without asking GameService, keeps one change per simulation session in flight under a
// budget of its own apart from the ability bar's, keeps a stored item that its catalog lacks in a
// slot the change leaves empty, and once GameService stored the bar takes it and sends the
// owner the new bar before the result. A refused or failed change leaves the bar as it was. A
// character without a stored bar has an empty one.
public sealed class ActionBarIntentTests
{
    private const string Healing = "potion.minor_healing";
    private const string Mana = "potion.minor_mana";

    private static readonly string[] EmptyBar = ["", "", "", "", "", "", "", "", "", ""];

    [Fact]
    public void AJoinSendsAnEmptyBar()
    {
        using var fixture = Fixture();

        var player = fixture.Join(1, "Bar Hero");

        Assert.Equal(EmptyBar, Assert.Single(player.ActionBars()).Slots);
    }

    [Fact]
    public async Task AStoredBarReachesTheStoreAndTheOwnerBeforeTheResult()
    {
        using var fixture = Fixture();
        var player = fixture.Join(1, "Bar Hero");
        var intent = Intent(Healing, "", "", "", "", "", "", "", Mana, Healing);

        fixture.SendActionBarIntent(player, intent);
        await fixture.WaitForOperationsAsync();
        fixture.ProcessCompletions();

        var request = Assert.Single(fixture.GameService.ActionBarChanges);
        Assert.Equal([Healing, null, null, null, null, null, null, null, Mana, Healing], request.Slots);
        Assert.Equal(player.Context.Session!.SimulationSessionToken, request.SessionToken);
        Assert.Empty(fixture.GameService.AbilityBarChanges);
        var result = Assert.Single(player.ActionBarResults());
        Assert.Equal((intent.OperationId, true), (result.OperationId, result.Succeeded));
        Assert.Equal(intent.Slots, player.ActionBars()[^1].Slots);
        var sent = player.Peer.Sent.Select(value => value.Type).ToList();
        Assert.True(
            sent.LastIndexOf(RealtimeMessageType.OwnerActionBar) < sent.IndexOf(RealtimeMessageType.ActionBarIntentResult),
            "The new bar comes before the result.");
        var session = player.Context.Session;
        Assert.True(fixture.ActionBars.TryGet(session.CharacterId, session.SimulationSessionId, out var bar));
        Assert.Equal(request.Slots, bar);
    }

    [Theory]
    [InlineData("potion.nothing")]
    [InlineData("ability.mend")]
    public void AnItemThatIsNotAConsumableIsRefusedWithoutAskingGameService(string itemId)
    {
        using var fixture = Fixture();
        var player = fixture.Join(1, "Bar Hero");

        fixture.SendActionBarIntent(player, Intent(itemId, "", "", "", "", "", "", "", "", ""));

        var result = Assert.Single(player.ActionBarResults());
        Assert.Equal((false, RealtimeActionBarErrorCodes.Invalid), (result.Succeeded, result.Error!.Code));
        Assert.Empty(fixture.GameService.ActionBarChanges);
        Assert.Single(player.ActionBars());
    }

    [Fact]
    public async Task ASecondChangeWhileTheFirstWaitsIsBusy()
    {
        using var fixture = Fixture();
        var player = fixture.Join(1, "Bar Hero");
        var answer = new TaskCompletionSource<HttpResponseMessage>(TaskCreationOptions.RunContinuationsAsynchronously);
        fixture.GameService.OnActionBarChange = (_, _, _) => answer.Task;
        var first = Intent(Healing, "", "", "", "", "", "", "", "", "");
        var second = Intent(Mana, "", "", "", "", "", "", "", "", "");

        fixture.SendActionBarIntent(player, first);
        fixture.SendActionBarIntent(player, second);

        var busy = Assert.Single(player.ActionBarResults());
        Assert.Equal((second.OperationId, RealtimeActionBarErrorCodes.Busy), (busy.OperationId, busy.Error!.Code));

        // The ability bar keeps a change in flight of its own.
        fixture.SendAbilityBarIntent(player, new RealtimeAbilityBarIntent(Guid.NewGuid(), ["ability.mend", "", "", "", "", "", "", "", "", ""]));
        Assert.Empty(player.AbilityBarResults());

        answer.SetResult(ScriptedGameServiceHandler.Json(new SimulationActionBar([Healing, null, null, null, null, null, null, null, null, null])));
        await fixture.WaitForOperationsAsync();
        fixture.ProcessCompletions();
        Assert.True(player.ActionBarResults()[^1].Succeeded);
        Assert.True(Assert.Single(player.AbilityBarResults()).Succeeded);
    }

    [Fact]
    public async Task AGameServiceRefusalLeavesTheBarAsItWas()
    {
        using var fixture = Fixture();
        var player = fixture.Join(1, "Bar Hero");
        fixture.GameService.OnActionBarChange = (_, _, _) => Task.FromResult(
            ScriptedGameServiceHandler.Problem(HttpStatusCode.BadRequest, "invalid_action_bar", "The bar has another shape."));

        fixture.SendActionBarIntent(player, Intent(Mana, "", "", "", "", "", "", "", "", ""));
        await fixture.WaitForOperationsAsync();
        fixture.ProcessCompletions();

        // A refusal is final, so the worker asks once.
        Assert.Single(fixture.GameService.ActionBarChanges);
        var result = Assert.Single(player.ActionBarResults());
        Assert.Equal((false, "invalid_action_bar"), (result.Succeeded, result.Error!.Code));
        Assert.Single(player.ActionBars());
        var session = player.Context.Session!;
        Assert.True(fixture.ActionBars.TryGet(session.CharacterId, session.SimulationSessionId, out var bar));
        Assert.Equal(new string?[10], bar);
    }

    // GameService holds an item that is no consumable of this worker's catalog. The owner never
    // sees it, and a change that leaves its slot empty stores it again.
    [Fact]
    public async Task AChangeKeepsAStoredItemThatTheCatalogLacksInASlotItLeavesEmpty()
    {
        using var fixture = Fixture();
        var player = fixture.Join(1, "Bar Hero");
        var session = player.Context.Session!;
        fixture.ActionBars.Register(
            session.CharacterId,
            session.SimulationSessionId,
            session.SimulationSessionToken,
            [Healing, "potion.removed", Mana, null, null, null, null, null, null, null]);
        var intent = Intent(Healing, "", "", Mana, "", "", "", "", "", "");

        fixture.SendActionBarIntent(player, intent);
        await fixture.WaitForOperationsAsync();
        fixture.ProcessCompletions();

        var request = Assert.Single(fixture.GameService.ActionBarChanges);
        Assert.Equal([Healing, "potion.removed", null, Mana, null, null, null, null, null, null], request.Slots);
        Assert.True(Assert.Single(player.ActionBarResults()).Succeeded);
        Assert.Equal(intent.Slots, player.ActionBars()[^1].Slots);
        Assert.True(fixture.ActionBars.TryGet(session.CharacterId, session.SimulationSessionId, out var bar));
        Assert.Equal([Healing, null, null, Mana, null, null, null, null, null, null], bar);
    }

    // The worker already knows that GameService does not answer, so it refuses at once.
    [Fact]
    public void AChangeWhileGameServiceIsUnavailableIsRefusedWithoutACall()
    {
        using var fixture = Fixture();
        var player = fixture.Join(1, "Bar Hero");
        fixture.Availability.HeartbeatFailed("auth_service_unavailable");
        var intent = Intent(Healing, "", "", "", "", "", "", "", "", "");

        fixture.SendActionBarIntent(player, intent);

        var result = Assert.Single(player.ActionBarResults());
        Assert.Equal(
            (intent.OperationId, GameServiceAvailability.UnavailableCode),
            (result.OperationId, result.Error!.Code));
        Assert.Empty(fixture.GameService.ActionBarChanges);
        Assert.Single(player.ActionBars());
    }

    [Fact]
    public void ChangesBeyondTheirOwnBudgetAreRateLimited()
    {
        using var fixture = Fixture();
        var player = fixture.Join(1, "Bar Hero");

        for (var index = 0; index < 5; index++)
        {
            fixture.SendActionBarIntent(player, Intent("potion.nothing", "", "", "", "", "", "", "", "", ""));
        }

        Assert.Equal(
            [.. Enumerable.Repeat(RealtimeActionBarErrorCodes.Invalid, 4), RealtimeActionBarErrorCodes.RateLimited],
            player.ActionBarResults().Select(result => result.Error!.Code));

        // The action bar's budget is its own: the ability bar's still holds its whole burst of four.
        // Timestamp 0 lies before the bucket's last refill, so the drain adds no tokens.
        var abilityBarQuota = player.Context.AbilityBarIntentQuota;
        for (var index = 0; index < 4; index++)
        {
            Assert.True(abilityBarQuota.TryConsume(1d, 0L), $"Ability bar intent {index + 1} of the burst.");
        }

        Assert.False(abilityBarQuota.TryConsume(1d, 0L), "The burst is four.");
    }

    private static RealtimeActionBarIntent Intent(params string[] slots)
    {
        return new RealtimeActionBarIntent(Guid.NewGuid(), slots);
    }

    private static CombatTickFixture Fixture()
    {
        return new CombatTickFixture(TestRules(), TestCatalog(), abilities: AbilityCatalogTestData.Compile());
    }
}
