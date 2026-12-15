using Mmorpg.GameProtocol;
using Mmorpg.SimulationWorker.Corpses;
using Mmorpg.SimulationWorker.Realtime;
using Mmorpg.WorldData.Actors;
using static Mmorpg.SimulationWorker.Tests.Realtime.LingeringBodyReconnectOrderTests;
using static Mmorpg.SimulationWorker.Tests.Realtime.RealtimeCombatTests;
using Kind = Mmorpg.GameProtocol.RealtimePartyIntentKind;

namespace Mmorpg.SimulationWorker.Tests.Realtime;

public sealed partial class AbilityTickTests
{
    [Fact]
    public void SharedKillFreezesSeatsBeforeRemovalChecksRangeIndependentlyAndResets()
    {
        using var fixture = Fixture(worldActors: RealtimeMobAiTests.WolvesAt(
            [6f], damage: 1, aggression: WorldActorAggressionIds.Defensive));
        var (first, second) = Pair(fixture, Wielded(Sword));
        var third = fixture.Join(3, "Replacement");
        var mob = SharedWolf(fixture);
        var wolf = mob.Actor!;
        fixture.Teleport(first, wolf.PositionX, wolf.PositionZ + 1f, 180f);
        fixture.ShowEveryoneToEveryone();
        fixture.RunTick();
        Group(fixture, first, second);
        Use(fixture, first, HeavyStrike, mob.EntityId);
        Assert.True(LastState(second).TagIncludesViewer);
        Assert.False(LastState(third).TagIncludesViewer);
        PartyAction(fixture, first, Kind.Remove, PartyState(first).Members[1].SeatId);
        Group(fixture, first, third);
        fixture.Teleport(first, -10f, -10f, 0f);
        var eligible = MobKillCredits.Resolve(mob, fixture.Entities, 10f);
        Assert.Equal(second.EntityId, Assert.Single(eligible).EntityId);
        Assert.True(mob.IncludesViewer(second.Entity.Session.CharacterId));
        Assert.False(mob.IncludesViewer(third.Entity.Session.CharacterId));
        mob.ClearCredit();
        Assert.Empty(MobKillCredits.Resolve(mob, fixture.Entities, 100f));

        RealtimeCombatantState LastState(CombatTickPlayer player) => player.Received<RealtimeCombatantState>(
            RealtimeMessageType.CombatantState, RealtimeProtocol.TryDecodeCombatantState).Last(state => state.EntityId == mob.EntityId);
    }

    [Fact]
    public void SharedKillWorldBossOnlyCreditsEffectiveHealingOfADamageDealerOncePerFight()
    {
        var world = RealtimeMobAiTests.WolvesAt([6f], damage: 1, aggression: WorldActorAggressionIds.Defensive);
        world.Catalog.Actors.Single(value => value.Id == "mob.feral_wolf").KillCredit = WorldActorKillCreditIds.Contributors;
        using var fixture = Fixture(worldActors: world);
        var (healer, dealer) = Pair(fixture);
        var mob = SharedWolf(fixture);
        Group(fixture, healer, dealer);
        mob.Contributors.Add(dealer.Entity.Session.CharacterId);
        Use(fixture, healer, Mend, dealer.EntityId);
        RunTicks(fixture, 13 * fixture.TickRateHz);
        Assert.Empty(mob.Healers);
        fixture.CombatantOf(dealer).Health = 40;
        Use(fixture, healer, Mend, dealer.EntityId);
        RunTicks(fixture, 3 * fixture.TickRateHz);
        Assert.Contains(healer.Entity.Session.CharacterId, mob.Healers);
        Assert.Equal(2, MobKillCredits.Resolve(mob, fixture.Entities, 100f).Count);
        mob.Contributors.Add(healer.Entity.Session.CharacterId);
        Assert.Equal(2, MobKillCredits.Resolve(mob, fixture.Entities, 100f).Count);
        mob.ClearCredit();
        Assert.Empty(MobKillCredits.Resolve(mob, fixture.Entities, 100f));
    }

    [Fact]
    public void SharedKillRollsExpireAcrossTickWrapAndUseSeparateRotationsForGoldAndStacks()
    {
        using var fixture = Fixture();
        var (one, two) = Pair(fixture);
        var three = fixture.Join(3, "Third");
        var party = new Party();
        var roster = new PartyRoster();
        var credits = new List<MobKillCredit>();
        foreach (var member in new[] { one, two, three })
        {
            roster.Add(party, member.Entity.Session, member.EntityId);
            credits.Add(new MobKillCredit(member.Entity.Session.CharacterId, member.EntityId));
        }

        var tag = new PartyTag(party);
        Assert.Equal(0, tag.Rotation.NextItem(tag, credits));
        Assert.Equal(0, tag.Rotation.NextGold(tag, credits));
        Assert.Equal(1, tag.Rotation.NextGold(tag, credits));
        var clock = new RealtimeSimulationClock(uint.MaxValue - 10);
        var rolls = new PartyLootRolls(clock, new LowestRoll(), 1);
        var notices = new List<RealtimePartyLootRoll>();
        rolls.Send = (_, roll) => notices.Add(roll);
        List<int> winners = [];
        rolls.Start(tag, credits, new MobCorpseLootSeed("material.wolf_pelt", 1, true), winners.Add);
        var id = notices[0].RollId;
        rolls.Answer(credits[0].CharacterId, id, false);
        rolls.Answer(credits[0].CharacterId, id, true);
        rolls.Answer(Guid.NewGuid(), id, true);
        for (var tick = 0; tick < 29; tick++)
        {
            clock.Advance();
            rolls.ProcessTick();
        }

        Assert.Empty(winners);
        rolls.Joined(credits[2].CharacterId);
        Assert.Equal(1, notices[^1].SecondsLeft);
        clock.Advance();
        rolls.Answer(credits[2].CharacterId, id, true);
        rolls.ProcessTick();
        rolls.ProcessTick();
        Assert.Equal(1, Assert.Single(winners));
        Assert.Equal(1, tag.Rotation.NextItem(tag, [credits[0], credits[2]]));
        Assert.Equal(0, tag.Rotation.NextItem(tag, credits));
    }

    private static Combatant SharedWolf(CombatTickFixture fixture)
    {
        var wolf = fixture.WorldActors!.ListActors().First(actor => actor.Definition.Id == "mob.feral_wolf");
        Assert.True(fixture.Combat.TryGetCombatant(wolf.NetworkEntityId, out var mob));
        return mob;
    }
}
