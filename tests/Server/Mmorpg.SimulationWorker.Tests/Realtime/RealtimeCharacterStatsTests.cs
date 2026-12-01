using Mmorpg.GameProtocol;
using Mmorpg.GameSimulation;
using Mmorpg.SimulationWorker.GameServiceApi;
using Mmorpg.SimulationWorker.Items;
using Mmorpg.SimulationWorker.Sessions;
using Mmorpg.WorldData.Items;
using static Mmorpg.SimulationWorker.Tests.Realtime.RealtimeCombatTests;

namespace Mmorpg.SimulationWorker.Tests.Realtime;

// The owner's stat sheet: every stat and the Gear Power of the character, after every join and
// whenever an equip changed either, with the owner combat state of the same tick, to the owner
// alone and also while it is dead. A development bot is no combatant and gets none.
public sealed class RealtimeCharacterStatsTests
{
    // The jerkin's Gear Power as the item compiler would store it.
    private const int JerkinGearPowerTenths = 180;

    // A reconnect of the same session gets the sheet again.
    [Fact]
    public async Task AJoinAndAReconnectSendTheSheetAfterJoinAcceptedAndABotGetsNone()
    {
        await using var harness = RealtimeServerHarness.Create(new RealtimeServerHarnessOptions
        {
            ItemCatalog = TestCatalog(),
            CombatRules = TestRules()
        });
        var character = harness.AddCharacter("Sheet Reader");
        harness.GameService.AddCharacter(character);
        var bot = harness.AddCharacter("Sheetless Bot", isSyntheticBot: true);
        await harness.StartAsync();

        var first = await harness.JoinAsync(character, "first");
        await harness.PollUntilAsync(() => Sheets(first).Count == 1, "the joined sheet");

        AssertBaseSheet(Sheets(first)[0]);
        Assert.True(
            first.IndexOfFirst(RealtimeMessageType.JoinAccepted)
                < first.IndexOfFirst(RealtimeMessageType.OwnerCharacterStats));

        var reconnect = character with
        {
            Ticket = "ticket-sheet-reconnect",
            SimulationSessionToken = "sheet-reconnected-token"
        };
        harness.GameService.AddCharacter(reconnect);
        var second = await harness.JoinAsync(reconnect, "second");
        await harness.PollUntilAsync(() => Sheets(second).Count == 1, "the reconnected sheet");
        Assert.True(second.JoinAccepted!.IsReconnect);
        AssertBaseSheet(Sheets(second)[0]);

        var botClient = await harness.JoinAsync(bot);
        await harness.PollForAsync(TimeSpan.FromMilliseconds(300));
        Assert.Empty(Sheets(botClient));
    }

    // The equip's sheet leaves in the same flush as the owner state with the new maximum health,
    // and the viewer only ever gets its own sheet.
    [Fact]
    public void EquippingAnItemWithStatsSendsTheOwnerANewSheetAndTheViewerNone()
    {
        using var fixture = new CombatTickFixture(TestRules(), PoweredCatalog());
        var wearer = fixture.Join(1, "Sheet Wearer");
        var viewer = fixture.Join(2, "Sheet Viewer");
        fixture.ShowEveryoneToEveryone();
        fixture.RunTick();
        AssertBaseSheet(Assert.Single(Sheets(wearer)));
        AssertBaseSheet(Assert.Single(Sheets(viewer)));

        Commit(fixture, wearer, 2, JerkinEquipped());
        fixture.RunTick();

        var sheets = Sheets(wearer);
        Assert.Equal(2, sheets.Count);
        Assert.Equal(GearStatIds.All, sheets[1].Stats.Select(stat => stat.StatId));
        Assert.Equal((110, 100, 4), (Value(sheets[1], GearStatIds.Health), Value(sheets[1], GearStatIds.Mana), Value(sheets[1], GearStatIds.Armor)));
        Assert.Equal(JerkinGearPowerTenths, sheets[1].GearPowerTenths);
        var sent = wearer.Peer.Sent.Select(packet => packet.Type).ToList();
        var lastSheet = sent.LastIndexOf(RealtimeMessageType.OwnerCharacterStats);
        Assert.Equal(RealtimeMessageType.OwnerCombatState, sent[lastSheet - 1]);
        Assert.Equal(110, wearer.OwnerStates()[^1].MaximumHealth);
        Assert.Single(Sheets(viewer));
        Assert.Equal(0, fixture.LoopGuard.TotalFailures);
    }

    // A new item state that leaves the equipment as it was, such as a looted item in the bag,
    // changes neither the stats nor the Gear Power and sends no sheet.
    [Fact]
    public void ANewItemStateThatChangesNoEquipmentSendsNoSheet()
    {
        using var fixture = new CombatTickFixture(TestRules(), PoweredCatalog());
        var wearer = fixture.Join(1, "Steady Wearer", JerkinEquipped());
        fixture.RunTick();
        Assert.Equal(JerkinGearPowerTenths, Assert.Single(Sheets(wearer)).GearPowerTenths);

        Commit(fixture, wearer, 2, JerkinEquipped());
        fixture.RunTick();
        fixture.RunTick();

        Assert.Single(Sheets(wearer));
    }

    // A dead character's gear went to its corpse, and the committed state without it reaches its
    // sheet at once, before the respawn.
    [Fact]
    public void ADeadCharacterGetsTheSheetOfItsCommittedItems()
    {
        using var fixture = new CombatTickFixture(TestRules(), PoweredCatalog());
        var wearer = fixture.Join(1, "Fallen Wearer", JerkinEquipped());
        fixture.RunTick();
        fixture.CombatantOf(wearer).LifeState = RealtimeCombatLifeState.Dead;

        Commit(fixture, wearer, 2);
        fixture.RunTick();

        var sheets = Sheets(wearer);
        Assert.Equal(2, sheets.Count);
        AssertBaseSheet(sheets[1]);
        Assert.False(fixture.CombatantOf(wearer).IsAlive);
    }

    // A player without a peer, a lingering body, gets no sheet when its gear changes.
    [Fact]
    public void ALingeringBodyGetsNoSheet()
    {
        using var fixture = new CombatTickFixture(TestRules(), PoweredCatalog());
        var wearer = fixture.Join(1, "Absent Wearer");
        var session = wearer.Context.Session!;
        fixture.RunTick();
        Assert.Single(Sheets(wearer));
        fixture.Leave(wearer);

        Commit(fixture, session, 2, JerkinEquipped());
        fixture.RunTick();

        Assert.Single(Sheets(wearer));
        Assert.Equal(JerkinGearPowerTenths, fixture.CombatantOf(wearer).GearPowerTenths);
    }

    private static void AssertBaseSheet(RealtimeOwnerCharacterStats sheet)
    {
        Assert.Equal(GearStatIds.All, sheet.Stats.Select(stat => stat.StatId));
        Assert.Equal(
            [100, 100, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0],
            sheet.Stats.Select(stat => stat.Value));
        Assert.Equal(0, sheet.GearPowerTenths);
    }

    private static int Value(RealtimeOwnerCharacterStats sheet, string statId)
    {
        return sheet.Stats.Single(stat => stat.StatId == statId).Value;
    }

    // The test catalog with the jerkin's Gear Power, which the item compiler stores.
    private static ItemCatalogRuntimeDocument PoweredCatalog()
    {
        var catalog = TestCatalog();
        catalog.Definitions.Single(definition => definition.Id == Jerkin).GearPowerTenths = JerkinGearPowerTenths;
        return catalog;
    }

    // GameService commits a new item state for the player, as an equip or unequip answer does.
    private static void Commit(CombatTickFixture fixture, CombatTickPlayer player, long revision, params SimulationEquippedItem[] equipment)
    {
        Commit(fixture, player.Context.Session!, revision, equipment);
    }

    private static void Commit(CombatTickFixture fixture, ActiveSimulationSession session, long revision, params SimulationEquippedItem[] equipment)
    {
        Assert.Equal(
            ItemStateApplyResult.Applied,
            fixture.ItemStates.ApplyCommitted(
                session.CharacterId,
                session.SimulationSessionId,
                CharacterItemState.Create(new PlayerCarryState(revision, 0, 200), equipment),
                out _));
    }

    private static IReadOnlyList<RealtimeOwnerCharacterStats> Sheets(CombatTickPlayer player)
    {
        return player.Received<RealtimeOwnerCharacterStats>(
            RealtimeMessageType.OwnerCharacterStats,
            RealtimeProtocol.TryDecodeOwnerCharacterStats);
    }

    private static IReadOnlyList<RealtimeOwnerCharacterStats> Sheets(RealtimeRecordingClient client)
    {
        return client.Decode<RealtimeOwnerCharacterStats>(
            RealtimeMessageType.OwnerCharacterStats,
            RealtimeProtocol.TryDecodeOwnerCharacterStats);
    }
}
