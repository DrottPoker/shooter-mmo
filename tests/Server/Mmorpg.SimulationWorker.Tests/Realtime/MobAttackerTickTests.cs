using Mmorpg.GameProtocol;
using Mmorpg.GameSimulation;
using Mmorpg.SimulationWorker.Realtime;
using Mmorpg.WorldData.Actors;
using static Mmorpg.SimulationWorker.Tests.Realtime.LingeringBodyReconnectOrderTests;
using static Mmorpg.SimulationWorker.Tests.Realtime.RealtimeCombatTests;

namespace Mmorpg.SimulationWorker.Tests.Realtime;

// Whom a fighting Mob goes for tick by tick when its target is gone, and when it gives up: a
// defensive wolf 6 m from the World spawn whose bites take 1 health. Hits are handed to the Mob
// system as combat does, so no test waits for weapons.
public sealed class MobAttackerTickTests
{
    // A dead attacker respawns elsewhere, so the wolf stays with the one beside it, whatever damage
    // the dead one dealt, and walks home once nobody is left, also when both respawned.
    [Fact]
    public async Task AMobDoesNotGoAfterAnAttackerThatDiedAndRespawned()
    {
        using var fixture = Fixture();
        var (wolf, strongest, other) = Fight(fixture);
        Hit(fixture, wolf, strongest, 50);
        Hit(fixture, wolf, other, 10);
        RunUntil(fixture, () => wolf.TargetEntityId == strongest.EntityId, "the wolf to fight the strongest attacker");

        fixture.CombatantOf(strongest).Health = 1;
        await RunUntilAsync(fixture, () => !fixture.CombatantOf(strongest).IsAlive, "the wolf to kill it");
        await RunUntilAsync(fixture, () => fixture.CombatantOf(strongest).IsAlive, "it to respawn");
        RunUntil(fixture, () => wolf.TargetEntityId == other.EntityId, "the wolf to turn to the other");

        fixture.CombatantOf(other).Health = 1;
        await RunUntilAsync(fixture, () => !fixture.CombatantOf(other).IsAlive, "the wolf to kill the other");
        RunUntil(fixture, () => wolf.LifeState == RealtimeCombatLifeState.Evading, "the wolf to walk home");
        Assert.Equal(0ul, wolf.TargetEntityId);
    }

    // An arrow that lands while its shooter is dead hurts the wolf and gives it nobody to go after.
    [Fact]
    public void AHitOfADeadShooterMakesItNoAttacker()
    {
        using var fixture = Fixture();
        var (wolf, shooter, _) = Fight(fixture);
        fixture.CombatantOf(shooter).LifeState = RealtimeCombatLifeState.Dead;

        Hit(fixture, wolf, shooter, 5);

        Assert.Empty(wolf.DamageLedger);
    }

    // Going after an attacker beyond the leash would end the fight, so the wolf turns to the one it
    // can reach; without one it walks home.
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void AMobInAFightPassesOverAnAttackerBeyondItsLeash(bool anotherBeside)
    {
        using var fixture = Fixture(leashRange: 8f);
        var (wolf, target, beside) = Fight(fixture);
        var runaway = fixture.Join(3, "Runaway");
        fixture.Teleport(runaway, -10f, -1f, 0f);
        Hit(fixture, wolf, target, 5);
        RunUntil(fixture, () => wolf.TargetEntityId == target.EntityId, "the wolf to fight back");
        Hit(fixture, wolf, runaway, 50);
        if (anotherBeside)
        {
            Hit(fixture, wolf, beside, 1);
        }

        fixture.CombatantOf(target).LifeState = RealtimeCombatLifeState.Dead;
        RunUntil(fixture, () => wolf.TargetEntityId != target.EntityId, "the wolf to choose again");

        Assert.Equal(anotherBeside ? beside.EntityId : 0ul, wolf.TargetEntityId);
        Assert.Equal(anotherBeside ? RealtimeCombatLifeState.Alive : RealtimeCombatLifeState.Evading, wolf.LifeState);
    }

    // The leash belongs to a fight: a wolf at rest answers a hit from beyond it.
    [Fact]
    public void AMobAtRestAnswersAHitFromBeyondItsLeash()
    {
        using var fixture = Fixture(leashRange: 8f);
        var (wolf, archer, _) = Fight(fixture);
        fixture.Teleport(archer, -10f, -1f, 0f);

        Hit(fixture, wolf, archer, 5);
        RunUntil(fixture, () => wolf.TargetEntityId == archer.EntityId, "the wolf to go for the archer");

        Assert.Equal(RealtimeCombatLifeState.Alive, wolf.LifeState);
    }

    // The attacker is high above the wolf, which finds no way to it: hits do not hold the wolf
    // there past its give-up time. One on the ground keeps it in the fight.
    [Theory]
    [InlineData(12f, true)]
    [InlineData(0f, false)]
    public void AMobGivesUpAnAttackerItCannotReach(float height, bool givesUp)
    {
        using var fixture = Fixture(leashRange: 60f, giveUpSeconds: 2f);
        var (wolf, attacker, _) = Fight(fixture);

        Assert.Equal(givesUp, ShootFrom(fixture, wolf, attacker, 12 * fixture.TickRateHz, _ => (-4f, height, -1f)) is not null);
    }

    // The wolf is about to give up an attacker it cannot reach. When that one comes down and keeps
    // running ahead of it, or dies while another shoots from the ground, the wolf has a way again,
    // so the hits keep it in the fight.
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void AMobFightsOnWhenItFindsAWayAgain(bool sameAttacker)
    {
        using var measured = Fixture(leashRange: 60f, giveUpSeconds: 2f);
        var (measuredWolf, measuredAttacker, _) = Fight(measured);
        var givesUpAfter = ShootFrom(measured, measuredWolf, measuredAttacker, 12 * measured.TickRateHz, _ => (-4f, 12f, -1f));
        Assert.NotNull(givesUpAfter);

        using var fixture = Fixture(leashRange: 60f, giveUpSeconds: 2f);
        var (wolf, attacker, other) = Fight(fixture);
        // A circle at 5 m/s, faster than the wolf, so it never gets there.
        (float X, float Height, float Z) Around(int tick)
        {
            var angle = MathF.PI + (tick * 5f / (8f * fixture.TickRateHz));
            return (8f * MathF.Cos(angle), 0f, 8f * MathF.Sin(angle));
        }

        Place(fixture, other, Around(0));
        Assert.Null(ShootFrom(fixture, wolf, attacker, givesUpAfter.Value - 20, _ => (-4f, 12f, -1f)));
        if (!sameAttacker)
        {
            fixture.CombatantOf(attacker).LifeState = RealtimeCombatLifeState.Dead;
        }

        Assert.Null(ShootFrom(fixture, wolf, sameAttacker ? attacker : other, 6 * fixture.TickRateHz, Around));
    }

    // Hits the wolf three times a second from the given place of each tick, and returns after how
    // many ticks it gave up, or null.
    private static int? ShootFrom(
        CombatTickFixture fixture,
        Combatant wolf,
        CombatTickPlayer attacker,
        int ticks,
        Func<int, (float X, float Height, float Z)> place)
    {
        fixture.CombatantOf(attacker).AdminInvulnerable = true;
        for (var tick = 0; tick < ticks; tick++)
        {
            Place(fixture, attacker, place(tick));
            if (tick % 10 == 0)
            {
                Hit(fixture, wolf, attacker, 1);
            }

            fixture.RunTick();
            if (wolf.LifeState == RealtimeCombatLifeState.Evading)
            {
                return tick;
            }
        }

        return null;
    }

    private static void Place(CombatTickFixture fixture, CombatTickPlayer player, (float X, float Height, float Z) place)
    {
        player.Entity.Movement.Teleport(PlayerMovementSimulation.CreateInitialState(
            fixture.Config.MovementSimulation,
            fixture.CollisionWorld,
            place.X,
            place.Height,
            place.Z,
            0f));
    }

    private static void Hit(CombatTickFixture fixture, Combatant wolf, CombatTickPlayer attacker, int damage)
    {
        fixture.Mobs.OnAttacked(wolf, attacker.EntityId, damage, fixture.ServerTick);
    }

    // The wolf at rest and two players within its reach.
    private static (Combatant Wolf, CombatTickPlayer First, CombatTickPlayer Second) Fight(CombatTickFixture fixture)
    {
        RunTicks(fixture, fixture.TickRateHz);
        var first = fixture.Join(1, "First Attacker");
        var second = fixture.Join(2, "Second Attacker");
        var actor = fixture.WorldActors!.ListActors().First(value => value.Definition.Id == "mob.feral_wolf");
        fixture.Teleport(first, actor.PositionX - 1.2f, actor.PositionZ, 90f);
        fixture.Teleport(second, actor.PositionX, actor.PositionZ + 1.5f, 180f);
        fixture.ShowEveryoneToEveryone();
        fixture.RunTick();
        Assert.True(fixture.Combat.TryGetCombatant(actor.NetworkEntityId, out var wolf));
        return (wolf, first, second);
    }

    private static CombatTickFixture Fixture(float leashRange = 30f, float giveUpSeconds = 60f)
    {
        var world = RealtimeMobAiTests.WolvesAt([6f], damage: 1, leashRange: leashRange, aggression: WorldActorAggressionIds.Defensive);
        foreach (var brain in world.Catalog.BrainProfiles)
        {
            brain.GiveUpSeconds = giveUpSeconds;
        }

        return new CombatTickFixture(TestRules(), TestCatalog(), worldActors: world, random: new LowestRoll());
    }
}
