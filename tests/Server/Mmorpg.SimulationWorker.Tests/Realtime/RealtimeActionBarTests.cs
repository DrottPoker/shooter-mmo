using Mmorpg.GameProtocol;
using Mmorpg.SimulationWorker.GameServiceApi;
using Mmorpg.Testing.Content;

namespace Mmorpg.SimulationWorker.Tests.Realtime;

// The action bar over the wire: every join sends the owner the bar that GameService stored, or an
// empty bar for a character without one and for a development bot, and a bot cannot change its
// bar.
public sealed class RealtimeActionBarTests
{
    private const string Healing = "potion.minor_healing";
    private const string Mana = "potion.minor_mana";

    [Fact]
    public async Task AJoinSendsTheStoredBarOrAnEmptyBar()
    {
        await using var harness = Create();
        var stored = harness.AddCharacter("Stored Bar") with
        {
            ActionBar = new SimulationActionBar([Healing, null, "potion.removed", null, null, null, null, null, Mana, Healing])
        };
        harness.GameService.AddCharacter(stored);
        var fresh = harness.AddCharacter("Fresh Bar");
        await harness.StartAsync();

        var storedClient = await harness.JoinAsync(stored);
        var freshClient = await harness.JoinAsync(fresh);
        await harness.PollUntilAsync(() => Bars(storedClient).Any() && Bars(freshClient).Any(), "the action bars");

        // An item that is no longer a consumable leaves its slot empty.
        Assert.Equal([Healing, "", "", "", "", "", "", "", Mana, Healing], Assert.Single(Bars(storedClient)).Slots);
        Assert.Equal(["", "", "", "", "", "", "", "", "", ""], Assert.Single(Bars(freshClient)).Slots);
    }

    [Fact]
    public async Task ADevelopmentBotHasAnEmptyBarAndCannotChangeIt()
    {
        await using var harness = Create();
        var bot = harness.AddCharacter("Bar Bot", isSyntheticBot: true);
        await harness.StartAsync();
        var botClient = await harness.JoinAsync(bot);
        await harness.PollUntilAsync(() => Bars(botClient).Any(), "the bot's action bar");
        Assert.Equal(["", "", "", "", "", "", "", "", "", ""], Assert.Single(Bars(botClient)).Slots);

        var change = new RealtimeActionBarIntent(Guid.NewGuid(), [Healing, "", "", "", "", "", "", "", "", ""]);
        botClient.Send(RealtimeProtocol.EncodeActionBarIntent(change));
        await harness.PollUntilAsync(() => Results(botClient).Any(), "the bot refusal");

        var result = Assert.Single(Results(botClient));
        Assert.Equal((change.OperationId, RealtimeActionBarErrorCodes.Unavailable), (result.OperationId, result.Error!.Code));
        Assert.Empty(harness.GameService.ActionBarChanges);
        Assert.Single(Bars(botClient));
    }

    private static RealtimeServerHarness Create()
    {
        return RealtimeServerHarness.Create(new RealtimeServerHarnessOptions { Abilities = AbilityCatalogTestData.Compile() });
    }

    private static IReadOnlyList<RealtimeOwnerActionBar> Bars(RealtimeRecordingClient client)
    {
        return client.Decode<RealtimeOwnerActionBar>(RealtimeMessageType.OwnerActionBar, RealtimeProtocol.TryDecodeOwnerActionBar);
    }

    private static IReadOnlyList<RealtimeActionBarIntentResult> Results(RealtimeRecordingClient client)
    {
        return client.Decode<RealtimeActionBarIntentResult>(
            RealtimeMessageType.ActionBarIntentResult,
            RealtimeProtocol.TryDecodeActionBarIntentResult);
    }
}
