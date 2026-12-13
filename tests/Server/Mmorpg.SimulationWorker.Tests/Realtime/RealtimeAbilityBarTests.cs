using Mmorpg.GameProtocol;
using Mmorpg.SimulationWorker.GameServiceApi;
using Mmorpg.Testing.Content;

namespace Mmorpg.SimulationWorker.Tests.Realtime;

// The ability bar over the wire: every join sends the owner the bar that GameService stored, or
// the default bar of a character without one and of a development bot, and a bot cannot change
// its bar.
public sealed class RealtimeAbilityBarTests
{
    private const string HeavyStrike = "ability.heavy_strike";
    private const string FireBolt = "ability.fire_bolt";
    private const string Mend = "ability.mend";

    [Fact]
    public async Task AJoinSendsTheStoredBarOrTheDefaultBar()
    {
        await using var harness = Create();
        var stored = harness.AddCharacter("Stored Bar") with
        {
            AbilityBar = new SimulationAbilityBar([null, Mend, null, null, "ability.removed", null, null, null, null, HeavyStrike])
        };
        harness.GameService.AddCharacter(stored);
        var fresh = harness.AddCharacter("Fresh Bar");
        await harness.StartAsync();

        var storedClient = await harness.JoinAsync(stored);
        var freshClient = await harness.JoinAsync(fresh);
        await harness.PollUntilAsync(() => Bars(storedClient).Any() && Bars(freshClient).Any(), "the ability bars");

        // An ability that left the catalog leaves its slot empty.
        Assert.Equal(["", Mend, "", "", "", "", "", "", "", HeavyStrike], Assert.Single(Bars(storedClient)).Slots);
        Assert.Equal([FireBolt, HeavyStrike, Mend, "", "", "", "", "", "", ""], Assert.Single(Bars(freshClient)).Slots);
    }

    [Fact]
    public async Task ADevelopmentBotHasTheDefaultBarAndCannotChangeIt()
    {
        await using var harness = Create();
        var bot = harness.AddCharacter("Bar Bot", isSyntheticBot: true);
        await harness.StartAsync();
        var botClient = await harness.JoinAsync(bot);
        await harness.PollUntilAsync(() => Bars(botClient).Any(), "the bot's ability bar");
        Assert.Equal([FireBolt, HeavyStrike, Mend, "", "", "", "", "", "", ""], Assert.Single(Bars(botClient)).Slots);

        var change = new RealtimeAbilityBarIntent(Guid.NewGuid(), [Mend, "", "", "", "", "", "", "", "", ""]);
        botClient.Send(RealtimeProtocol.EncodeAbilityBarIntent(change));
        await harness.PollUntilAsync(() => Results(botClient).Any(), "the bot refusal");

        var result = Assert.Single(Results(botClient));
        Assert.Equal((change.OperationId, RealtimeAbilityBarErrorCodes.Unavailable), (result.OperationId, result.Error!.Code));
        Assert.Empty(harness.GameService.AbilityBarChanges);
        Assert.Single(Bars(botClient));
    }

    private static RealtimeServerHarness Create()
    {
        return RealtimeServerHarness.Create(new RealtimeServerHarnessOptions { Abilities = AbilityCatalogTestData.Compile() });
    }

    private static IReadOnlyList<RealtimeOwnerAbilityBar> Bars(RealtimeRecordingClient client)
    {
        return client.Decode<RealtimeOwnerAbilityBar>(RealtimeMessageType.OwnerAbilityBar, RealtimeProtocol.TryDecodeOwnerAbilityBar);
    }

    private static IReadOnlyList<RealtimeAbilityBarIntentResult> Results(RealtimeRecordingClient client)
    {
        return client.Decode<RealtimeAbilityBarIntentResult>(
            RealtimeMessageType.AbilityBarIntentResult,
            RealtimeProtocol.TryDecodeAbilityBarIntentResult);
    }
}
