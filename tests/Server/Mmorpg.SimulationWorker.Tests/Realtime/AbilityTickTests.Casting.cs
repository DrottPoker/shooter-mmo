using Mmorpg.GameProtocol;
using Mmorpg.GameSimulation;
using Mmorpg.SimulationWorker.Combat;
using Mmorpg.SimulationWorker.GameServiceApi;
using Mmorpg.SimulationWorker.Realtime;
using Mmorpg.WorldData.Actors;
using Mmorpg.WorldData.Combat;
using Mmorpg.WorldData.Items;
using static Mmorpg.SimulationWorker.Tests.Realtime.LingeringBodyReconnectOrderTests;
using static Mmorpg.SimulationWorker.Tests.Realtime.RealtimeCombatTests;

namespace Mmorpg.SimulationWorker.Tests.Realtime;

// Abilities with a cast time tick by tick. Fire Bolt casts for 60 ticks, costs 12 mana at the
// release, and has an own cooldown of 240 ticks; its bolt flies like the wand's, one tick at the
// distance of the pair. A wand winds up for 6 ticks and attacks every 30; a rod has no projectile.
// Slow Strike is a Melee ability that casts for 30 ticks, and so does Walking Cast, which may be
// used while moving. Twin Shot is a Ranged ability with two shots of the bow's damage that casts
// for 30 ticks.
public sealed partial class AbilityTickTests
{
    private const uint FireBoltCast = 60;
    private const uint FireBoltCooldown = 240;
    private const uint SlowStrikeCast = 30;
    private const uint TwinShotCast = 30;

    // The cast starts in the phase of the intent: the global cooldown runs, the own cooldown does
    // not, nothing is spent, the attack in its windup ends at no cost, and AbilityStarted names the
    // release tick. The intent succeeded.
    [Fact]
    public void ACastStartsWithTheGlobalCooldownAndSpendsNothing()
    {
        using var fixture = Fixture();
        var (caster, target) = Pair(fixture, Wielded(Wand));
        fixture.SendCombatIntent(caster, RealtimeCombatIntent.CreateAttackTarget(Guid.NewGuid(), target.EntityId));
        RunUntil(fixture, () => Events(caster).Any(value => value.Kind == RealtimeCombatEventKind.AttackStarted), "the attack's start");
        var attackStart = fixture.ServerTick;

        var used = Use(fixture, caster, FireBolt, target.EntityId);

        AssertUsed(caster);
        var combatant = fixture.CombatantOf(caster);
        Assert.Equal(
            (100, (uint?)(used + GlobalCooldown), false, (PendingAttack?)null, attackStart),
            (combatant.Mana, combatant.AbilityCooldowns!.GlobalEndTick, combatant.AbilityCooldowns.IsRunning(FireBolt, used), combatant.Pending, combatant.NextAttackTick));
        Assert.Equal(
            new ActiveCast(combatant.Cast!.Value.Ability, target.EntityId, used, used + FireBoltCast, caster.Entity.Movement.State.Position, combatant.EquipmentSignature),
            combatant.Cast);
        Assert.Equal(FireBolt, combatant.Cast.Value.Ability.Id);
        var started = EventsOfTick(caster, used).ToArray();
        Assert.Equal(
            $"AttackCancelled@0 AbilityStarted@{used + FireBoltCast}",
            Trace(started));
        Assert.Equal(
            (target.EntityId, RealtimeCombatAttackStyle.Magic, RealtimeCombatAttackHand.MainHand, FireBolt),
            (started[1].TargetEntityId, started[1].AttackStyle, started[1].AttackHand, started[1].AbilityId));
        var state = caster.AbilityStates()[^1];
        Assert.Equal((used, used + GlobalCooldown, 0), (state.ServerTick, state.GlobalCooldownEndTick, state.Cooldowns.Length));
        Assert.Equal(100, fixture.CombatantOf(target).Health);
    }

    // At exactly its release tick the cast spends its mana, starts its own cooldown, and sends
    // AbilityReleased with the bolt's impact tick; the bolt lands then, after its flight, with 30
    // damage, Fire Bolt's base, as the caster has no Magic Power. The global cooldown is not
    // started a second time.
    [Fact]
    public void ACastReleasesAtItsReleaseTickAndItsBoltLandsAfterTheFlight()
    {
        using var fixture = Fixture();
        var (caster, target) = Pair(fixture, Wielded(Wand));
        var used = Use(fixture, caster, FireBolt, target.EntityId);
        var combatant = fixture.CombatantOf(caster);

        RunTicks(fixture, (int)FireBoltCast - 1);
        Assert.Equal(used + FireBoltCast - 1, fixture.ServerTick);
        Assert.NotNull(combatant.Cast);
        Assert.Equal(100, combatant.Mana);
        Assert.DoesNotContain(Events(caster), value => value.Kind == RealtimeCombatEventKind.AbilityReleased);

        fixture.RunTick();
        var release = fixture.ServerTick;
        Assert.Equal(used + FireBoltCast, release);
        Assert.Null(combatant.Cast);
        Assert.Equal(88, combatant.Mana);
        Assert.Null(combatant.AbilityCooldowns!.GlobalEndTick);
        Assert.Equal([(FireBolt, release + FireBoltCooldown)], combatant.AbilityCooldowns.EndTicks.Select(value => (value.Key, value.Value)));
        var released = Assert.Single(EventsOfTick(caster, release), value => value.Kind == RealtimeCombatEventKind.AbilityReleased);
        Assert.Equal((release + 1, RealtimeCombatAttackStyle.Magic, FireBolt), (released.Tick, released.AttackStyle, released.AbilityId));
        Assert.DoesNotContain(EventsOfTick(caster, release), value => value.Kind == RealtimeCombatEventKind.Hit);
        Assert.Equal(100, fixture.CombatantOf(target).Health);
        var state = caster.AbilityStates()[^1];
        Assert.Equal(
            (release, release, release + FireBoltCooldown),
            (state.ServerTick, state.GlobalCooldownEndTick, Assert.Single(state.Cooldowns).EndTick));

        fixture.RunTick();
        var hit = EventsOfTick(caster, release + 1).First(value => value.Kind == RealtimeCombatEventKind.Hit);
        Assert.Equal((30, RealtimeCombatDamageType.Fire, 70), (hit.Damage, hit.DamageType, hit.HealthAfter));
        Assert.Equal(70, fixture.CombatantOf(target).Health);
    }

    // AbilityReleased names the tick at which the ability's effects land, as AttackReleased names
    // the impact of a shot: the release tick plus the flight for a bolt, at the tick of its Hit,
    // and the release tick itself for an ability that hits at once, Melee or from a weapon without
    // a projectile. A longer flight moves the tick with it.
    [Fact]
    public void TheReleaseNamesTheTickAtWhichTheEffectsLand()
    {
        var flights = new List<uint>();
        foreach (var distance in new[] { 1f, 9f })
        {
            using var fixture = Fixture();
            var (caster, target) = Pair(fixture, Wielded(Wand));
            fixture.Teleport(caster, 0f, 0f, 0f);
            fixture.Teleport(target, 0f, distance, 180f);
            var used = Use(fixture, caster, FireBolt, target.EntityId);
            var release = used + FireBoltCast;
            RunTicks(fixture, (int)FireBoltCast);
            var released = Assert.Single(EventsOfTick(caster, release), value => value.Kind == RealtimeCombatEventKind.AbilityReleased);
            Assert.True(released.Tick > release, $"A bolt at {distance} m flies.");

            RunUntil(
                fixture,
                () => Events(caster).Any(value => value.Kind == RealtimeCombatEventKind.Hit && value.DamageType == RealtimeCombatDamageType.Fire),
                "the bolt's hit");
            Assert.Equal(released.Tick, fixture.ServerTick);
            flights.Add(released.Tick - release);
        }

        Assert.True(flights[1] > flights[0], "A longer flight moves the tick with it.");

        using var rodFixture = Fixture();
        var (rodCaster, rodTarget) = Pair(rodFixture, Wielded(Rod));
        var rodUsed = Use(rodFixture, rodCaster, FireBolt, rodTarget.EntityId);
        RunTicks(rodFixture, (int)FireBoltCast);
        Assert.Equal(
            rodUsed + FireBoltCast,
            Assert.Single(Events(rodCaster), value => value.Kind == RealtimeCombatEventKind.AbilityReleased).Tick);

        using var swordFixture = Fixture();
        var (swordsman, swordTarget) = Pair(swordFixture, Wielded(Sword));
        var struck = Use(swordFixture, swordsman, HeavyStrike, swordTarget.EntityId);
        Assert.Equal(
            struck,
            Assert.Single(Events(swordsman), value => value.Kind == RealtimeCombatEventKind.AbilityReleased).Tick);
    }

    // A Magic ability from a weapon without a projectile, and a Melee ability, hit at the release,
    // and the first attack after it waits its weapon's whole interval.
    [Fact]
    public void ACastWithoutAProjectileHitsAtTheRelease()
    {
        using var fixture = Fixture();
        var (caster, target) = Pair(fixture, Wielded(Rod));
        var used = Use(fixture, caster, FireBolt, target.EntityId);
        var release = used + FireBoltCast;
        RunTicks(fixture, (int)(FireBoltCast + SwordInterval));

        var released = Events(caster).Skip(1).ToArray();
        Assert.Equal(
            $"AbilityReleased@{release} Hit AttackStarted@{release + SwordInterval} AttackReleased@{release + SwordInterval} Hit",
            Trace(released));
        Assert.Equal((30, 70), (released[1].Damage, released[1].HealthAfter));

        using var swordFixture = Fixture();
        var (swordsman, swordTarget) = Pair(swordFixture, Wielded(Sword));
        var struck = Use(swordFixture, swordsman, SlowStrike, swordTarget.EntityId);
        RunTicks(swordFixture, (int)SlowStrikeCast);
        Assert.Equal(
            $"AbilityReleased@{struck + SlowStrikeCast} Hit",
            Trace(EventsOfTick(swordsman, struck + SlowStrikeCast)));
        Assert.Equal(90, swordFixture.CombatantOf(swordTarget).Health);
    }

    // A step cancels the cast: nothing is spent, no own cooldown starts, and the global cooldown
    // stays as the start set it.
    [Fact]
    public void AStepCancelsTheCast()
    {
        using var fixture = Fixture();
        var (caster, target) = Pair(fixture, Wielded(Wand));
        var used = Use(fixture, caster, FireBolt, target.EntityId);
        RunTicks(fixture, 10);

        Step(caster);
        fixture.RunTick();

        AssertCancelledAt(fixture, caster, target, used, fixture.ServerTick);
    }

    // A client that catches up on its inputs moves several steps in one tick: here a short walk
    // and a stop, so the caster stands still at the combat phase, but elsewhere. The cast is
    // cancelled as by any step. The movement runs only in a fixture with world actors.
    [Fact]
    public void AMoveAndStopInsideOneTickCancelsTheCast()
    {
        using var fixture = Fixture(worldActors: RealtimeMobAiTests.WolvesAt([40f], damage: 1, aggression: WorldActorAggressionIds.Defensive));
        var (caster, target) = Pair(fixture, Wielded(Wand));
        var used = Use(fixture, caster, FireBolt, target.EntityId);
        RunTicks(fixture, 10);
        var movement = caster.Entity.Movement;
        var start = movement.State;

        // The walk, then two stops, so the backlog lets the walk and the first stop run together.
        Assert.Equal(
            MovementInputAcceptance.Accepted,
            movement.AcceptInputs(new RealtimeMovementInputBatch(
                [new RealtimeMovementInput(1, 1, 1), new RealtimeMovementInput(2, 2, 0), new RealtimeMovementInput(3, 3, 0)],
                new RealtimeMovementPath(1, [new RealtimeMovementPathWaypoint(start.PositionX + 0.05f, 0f, start.PositionZ)]))));
        fixture.RunTick();

        Assert.Equal(2u, movement.LastProcessedInputSequence);
        Assert.True(movement.IsStandingStill);
        Assert.NotEqual(start.PositionX, movement.State.PositionX);
        AssertCancelledAt(fixture, caster, target, used, fixture.ServerTick);
    }

    // A relocation by the server, such as a teleport, leaves the caster standing still elsewhere
    // and cancels the cast; so does one straight up, which the caster then falls from.
    [Fact]
    public void ATeleportCancelsTheCast()
    {
        using var fixture = Fixture();
        var (caster, target) = Pair(fixture, Wielded(Wand));
        var used = Use(fixture, caster, FireBolt, target.EntityId);
        RunTicks(fixture, 10);

        var position = caster.Entity.Movement.State;
        fixture.Teleport(caster, position.PositionX + 1f, position.PositionZ, position.YawDegrees);
        Assert.True(caster.Entity.Movement.IsStandingStill);
        fixture.RunTick();
        AssertCancelledAt(fixture, caster, target, used, fixture.ServerTick);

        using var liftFixture = Fixture();
        var (lifted, liftTarget) = Pair(liftFixture, Wielded(Wand));
        var liftUsed = Use(liftFixture, lifted, FireBolt, liftTarget.EntityId);
        RunTicks(liftFixture, 10);

        var ground = lifted.Entity.Movement.State;
        lifted.Entity.Movement.Teleport(PlayerMovementSimulation.CreateInitialState(
            liftFixture.Config.MovementSimulation,
            liftFixture.CollisionWorld,
            ground.PositionX,
            ground.PositionY + 3f,
            ground.PositionZ,
            ground.YawDegrees));
        Assert.True(lifted.Entity.Movement.IsStandingStill);
        liftFixture.RunTick();
        AssertCancelledAt(liftFixture, lifted, liftTarget, liftUsed, liftFixture.ServerTick);
    }

    // A caster that stands still for the whole cast, while its movement steps every tick on the
    // ground, keeps its place exactly and releases.
    [Fact]
    public void StandingStillForTheWholeCastReleases()
    {
        using var fixture = Fixture(worldActors: RealtimeMobAiTests.WolvesAt([40f], damage: 1, aggression: WorldActorAggressionIds.Defensive));
        var (caster, target) = Pair(fixture, Wielded(Wand));
        Assert.Equal(
            MovementInputAcceptance.Accepted,
            caster.Entity.Movement.AcceptInputs(new RealtimeMovementInputBatch([new RealtimeMovementInput(1, 1, 0)], null)));
        RunTicks(fixture, 5);
        Assert.True(caster.Entity.Movement.State.IsGrounded);
        var used = Use(fixture, caster, FireBolt, target.EntityId);
        var start = caster.Entity.Movement.State.Position;

        RunTicks(fixture, (int)FireBoltCast);

        var now = caster.Entity.Movement.State.Position;
        Assert.Equal((start.X, start.Y, start.Z), (now.X, now.Y, now.Z));
        Assert.DoesNotContain(Events(caster), value => value.Kind == RealtimeCombatEventKind.AbilityCancelled);
        Assert.Single(EventsOfTick(caster, used + FireBoltCast), value => value.Kind == RealtimeCombatEventKind.AbilityReleased);
    }

    // The target dies during the cast, or can no longer be attacked, as when the Shard stops
    // allowing attacks on other characters.
    [Fact]
    public void ATargetThatDiesOrBecomesInvalidCancelsTheCast()
    {
        using var fixture = Fixture();
        var (caster, target) = Pair(fixture, Wielded(Wand));
        var used = Use(fixture, caster, FireBolt, target.EntityId);
        fixture.RunTick();

        fixture.CombatantOf(target).LifeState = RealtimeCombatLifeState.Dead;
        fixture.RunTick();
        AssertCancelledAt(fixture, caster, target, used, fixture.ServerTick);

        using var peacefulFixture = Fixture();
        var (peacefulCaster, peacefulTarget) = Pair(peacefulFixture, Wielded(Wand));
        var peacefulUsed = Use(peacefulFixture, peacefulCaster, FireBolt, peacefulTarget.EntityId);
        peacefulFixture.ShardRules.Set(new ShardRuleSet("test", PlayerVersusPlayer: false));
        peacefulFixture.RunTick();
        AssertCancelledAt(peacefulFixture, peacefulCaster, peacefulTarget, peacefulUsed, peacefulFixture.ServerTick);
    }

    // A new item in an equipment slot starts the lockout, which cancels the cast.
    [Fact]
    public void AnEquipmentChangeCancelsTheCast()
    {
        using var fixture = Fixture();
        var wand = Wielded(Wand);
        var (caster, target) = Pair(fixture, wand);
        var used = Use(fixture, caster, FireBolt, target.EntityId);

        Commit(fixture, caster, 2, wand, Wielded(Mail, BodySlot));
        fixture.RunTick();

        AssertCancelledAt(fixture, caster, target, used, fixture.ServerTick);
        Assert.NotNull(fixture.CombatantOf(caster).LockoutEndTick);
    }

    // Without a lockout, new equipment that still meets the weapon requirement cancels the cast.
    [Fact]
    public void AnEquipmentChangeCancelsTheCastWithoutALockout()
    {
        using var fixture = Fixture(rules: NoLockoutRules());
        var wand = Wielded(Wand);
        var (caster, target) = Pair(fixture, wand);
        var used = Use(fixture, caster, FireBolt, target.EntityId);

        Commit(fixture, caster, 2, wand, Wielded(Mail, BodySlot));
        fixture.RunTick();

        AssertCancelledAt(fixture, caster, target, used, fixture.ServerTick);
        Assert.Null(fixture.CombatantOf(caster).LockoutEndTick);
    }

    // Without a lockout, a main hand that no longer meets the weapon requirement cancels the cast.
    [Fact]
    public void AMainHandThatNoLongerFitsCancelsTheCast()
    {
        using var fixture = Fixture(rules: NoLockoutRules());
        var (caster, target) = Pair(fixture, Wielded(Wand));
        var used = Use(fixture, caster, FireBolt, target.EntityId);

        Commit(fixture, caster, 2, Wielded(Sword));
        fixture.RunTick();

        Assert.Null(fixture.CombatantOf(caster).LockoutEndTick);
        AssertCancelledAt(fixture, caster, target, used, fixture.ServerTick);
    }

    // At the release tick a wall between the two, or too little mana, cancels the cast.
    [Fact]
    public void ACastWithoutSightOrManaAtItsReleaseIsCancelled()
    {
        using var fixture = Fixture();
        var (caster, target) = Pair(fixture, Wielded(Wand));
        fixture.Teleport(caster, 0f, 0f, 0f);
        fixture.Teleport(target, 0f, 1.8f, 0f);
        fixture.RunTick();
        var used = Use(fixture, caster, FireBolt, target.EntityId);
        RunTicks(fixture, (int)FireBoltCast - 1);
        fixture.DynamicCollision.Upsert(new CollisionBox(
            999,
            CollisionLayers.CombatQueries,
            new SimulationVector3(0f, 1.3f, 0.9f),
            new SimulationVector3(2f, 1.3f, 0.05f),
            SimulationQuaternion.Identity));
        fixture.RunTick();
        AssertCancelledAt(fixture, caster, target, used, used + FireBoltCast);

        using var manaFixture = Fixture();
        var (manaCaster, manaTarget) = Pair(manaFixture, Wielded(Wand));
        var manaUsed = Use(manaFixture, manaCaster, FireBolt, manaTarget.EntityId);
        manaFixture.CombatantOf(manaCaster).Mana = 11;
        RunTicks(manaFixture, (int)FireBoltCast - 1);
        Assert.NotNull(manaFixture.CombatantOf(manaCaster).Cast);
        manaFixture.RunTick();
        AssertCancelledAt(manaFixture, manaCaster, manaTarget, manaUsed, manaUsed + FireBoltCast, mana: 11);
    }

    // A caster killed during the cast loses it with the death, which sends AbilityCancelled; one
    // whose connection ended, a lingering body, has no view to cast in and loses it as well.
    [Fact]
    public void ACasterThatDiesOrLeavesLosesItsCast()
    {
        using var fixture = Fixture();
        var (caster, target) = Pair(fixture, Wielded(Wand));
        var killer = fixture.Join(3, "Killer", Wielded(Sword));
        fixture.ShowEveryoneToEveryone();
        fixture.RunTick();
        var used = Use(fixture, caster, FireBolt, target.EntityId);
        fixture.CombatantOf(caster).Health = 10;

        var killed = Use(fixture, killer, HeavyStrike, caster.EntityId);

        var combatant = fixture.CombatantOf(caster);
        Assert.False(combatant.IsAlive);
        Assert.Null(combatant.Cast);
        Assert.Equal(
            "AbilityCancelled@0",
            Trace(EventsOfTick(caster, killed).Where(value => value.Kind == RealtimeCombatEventKind.AbilityCancelled)));
        Assert.Equal((uint?)(used + GlobalCooldown), combatant.AbilityCooldowns!.GlobalEndTick);
        Assert.False(combatant.AbilityCooldowns.IsRunning(FireBolt, killed));
        Assert.Equal(100, fixture.CombatantOf(target).Health);

        using var leftFixture = Fixture();
        var (leaver, leftTarget) = Pair(leftFixture, Wielded(Wand));
        Use(leftFixture, leaver, FireBolt, leftTarget.EntityId);
        leftFixture.Leave(leaver);
        leftFixture.RunTick();
        Assert.Null(leftFixture.CombatantOf(leaver).Cast);
        RunTicks(leftFixture, (int)FireBoltCast);
        Assert.Equal(100, leftFixture.CombatantOf(leftTarget).Health);
        Assert.Equal(100, leftFixture.CombatantOf(leaver).Mana);
    }

    // A caster that casts is refused every ability, instant or cast, with ability_casting, right
    // after the equipment lockout: before the weapon, the cooldowns, and the target.
    [Fact]
    public void ACasterThatCastsIsRefusedEveryAbility()
    {
        using var fixture = Fixture();
        var (caster, target) = Pair(fixture, Wielded(Wand));
        Use(fixture, caster, FireBolt, target.EntityId);

        AssertRefused(fixture, caster, Jab, target.EntityId, RealtimeAbilityErrorCodes.Casting);
        AssertRefused(fixture, caster, FireBolt, target.EntityId, RealtimeAbilityErrorCodes.Casting);
        AssertRefused(fixture, caster, HeavyStrike, 0, RealtimeAbilityErrorCodes.Casting);
        Assert.NotNull(fixture.CombatantOf(caster).Cast);
    }

    // No attack starts with either hand while the cast runs. The main hand starts a whole interval
    // after the release and the off hand falls in half its interval behind it.
    [Fact]
    public void NoAttackStartsDuringTheCastAndTheRhythmBeginsAgainAfterIt()
    {
        using var fixture = Fixture();
        var (caster, target) = Pair(fixture, Wielded(Sword), Wielded(Sword, ItemEquipmentSlotIds.OffHand));
        fixture.SendCombatIntent(caster, RealtimeCombatIntent.CreateAttackTarget(Guid.NewGuid(), target.EntityId));
        RunUntil(fixture, () => Events(caster).Count(value => value.Kind == RealtimeCombatEventKind.AttackReleased) >= 2, "an attack of each hand");

        var used = Use(fixture, caster, SlowStrike, target.EntityId);
        var before = Events(caster).Count;
        RunTicks(fixture, (int)SlowStrikeCast - 1);
        Assert.DoesNotContain(
            Events(caster).Skip(before),
            value => value.Kind is RealtimeCombatEventKind.AttackStarted or RealtimeCombatEventKind.AttackReleased);

        fixture.RunTick();
        var release = used + SlowStrikeCast;
        RunTicks(fixture, (int)SwordInterval + 20);
        var started = Events(caster)
            .Skip(before)
            .Where(value => value.Kind == RealtimeCombatEventKind.AttackStarted)
            .Select(value => (value.AttackHand, value.Tick))
            .Take(2);
        Assert.Equal(
            [
                (RealtimeCombatAttackHand.MainHand, release + SwordInterval + Windup),
                (RealtimeCombatAttackHand.OffHand, release + SwordInterval + (SwordInterval / 2) + Windup)
            ],
            started);
    }

    // The impacts land first, then the casts advance, then the intents take effect. A bolt of a
    // second caster lands in the release tick of the first caster's cast, which releases after
    // it, and the first caster's Jab of that tick succeeds, as its cast just ended.
    [Fact]
    public void AnImpactACastAndAnIntentOfOneTickResolveInTheirOrder()
    {
        using var fixture = Fixture();
        var (caster, target) = Pair(fixture, Wielded(Wand));
        var other = fixture.Join(3, "Other", Wielded(Wand));
        fixture.ShowEveryoneToEveryone();
        fixture.RunTick();
        fixture.SendCombatIntent(other, RealtimeCombatIntent.CreateAttackTarget(Guid.NewGuid(), target.EntityId));
        RunUntil(fixture, () => Events(other).Any(value => value.Kind == RealtimeCombatEventKind.AttackReleased), "the other's bolt");
        var impact = Events(other).First(value => value.Kind == RealtimeCombatEventKind.AttackReleased).Tick;

        // The other's bolts land every 30 ticks from the first impact; the cast releases on one.
        RunUntil(fixture, () => (fixture.ServerTick + 1 + FireBoltCast - impact) % 30 == 0, "a tick in step");
        var used = Use(fixture, caster, FireBolt, target.EntityId);
        var release = used + FireBoltCast;
        RunTicks(fixture, (int)FireBoltCast - 1);
        fixture.SendAbilityIntent(caster, new RealtimeAbilityIntent(Guid.NewGuid(), Jab, target.EntityId));
        fixture.RunTick();
        Assert.Equal(release, fixture.ServerTick);

        AssertUsed(caster);
        var ofTick = target.Received<RealtimeCombatEventBatch>(RealtimeMessageType.CombatEventBatch, RealtimeProtocol.TryDecodeCombatEventBatch)
            .Where(batch => batch.ServerTick == release)
            .SelectMany(batch => batch.Events)
            .Select(value => (value.Kind, value.SourceEntityId, value.AbilityId))
            .Take(4);
        Assert.Equal(
            [
                (RealtimeCombatEventKind.Hit, other.EntityId, string.Empty),
                (RealtimeCombatEventKind.AbilityReleased, caster.EntityId, FireBolt),
                (RealtimeCombatEventKind.AbilityReleased, caster.EntityId, Jab),
                (RealtimeCombatEventKind.Hit, caster.EntityId, string.Empty)
            ],
            ofTick);
    }

    // A change of the bar, a new attack target, or a cleared one leaves the cast on its own target.
    [Fact]
    public void TheBarAndTheAttackTargetDoNotTouchTheCast()
    {
        using var fixture = Fixture();
        var (caster, target) = Pair(fixture, Wielded(Wand));
        var other = fixture.Join(3, "Other");
        fixture.ShowEveryoneToEveryone();
        fixture.RunTick();
        var used = Use(fixture, caster, FireBolt, target.EntityId);

        fixture.SetAbilityBar(caster, Jab, null, null, null, null, null, null, null, null, null);
        fixture.SendCombatIntent(caster, RealtimeCombatIntent.CreateAttackTarget(Guid.NewGuid(), other.EntityId));
        fixture.RunTick();
        Assert.Equal(other.EntityId, fixture.CombatantOf(caster).TargetEntityId);
        fixture.SendCombatIntent(caster, RealtimeCombatIntent.CreateClearTarget(Guid.NewGuid()));
        fixture.RunTick();
        Assert.Equal(0ul, fixture.CombatantOf(caster).TargetEntityId);
        RunTicks(fixture, (int)(used + FireBoltCast - fixture.ServerTick) + 1);

        Assert.Contains(Events(caster), value => value.Kind == RealtimeCombatEventKind.AbilityReleased && value.TargetEntityId == target.EntityId);
        Assert.DoesNotContain(Events(caster), value => value.Kind == RealtimeCombatEventKind.AbilityCancelled);
        Assert.Equal(70, fixture.CombatantOf(target).Health);
        Assert.Equal(100, fixture.CombatantOf(other).Health);
    }

    // A cast that starts before the wrap of the server tick releases at its tick after it.
    [Fact]
    public void ACastReleasesAtItsTickAcrossTheWrap()
    {
        using var fixture = Fixture(startTick: uint.MaxValue - 70);
        var (caster, target) = Pair(fixture, Wielded(Wand));
        var used = Use(fixture, caster, FireBolt, target.EntityId);
        var release = unchecked(used + FireBoltCast);
        Assert.True(release < used);

        RunTicks(fixture, (int)FireBoltCast - 1);
        Assert.NotNull(fixture.CombatantOf(caster).Cast);
        fixture.RunTick();

        Assert.Equal(release, fixture.ServerTick);
        Assert.Null(fixture.CombatantOf(caster).Cast);
        Assert.Contains(EventsOfTick(caster, release), value => value.Kind == RealtimeCombatEventKind.AbilityReleased);
        Assert.Equal(
            [(FireBolt, unchecked(release + FireBoltCooldown))],
            fixture.CombatantOf(caster).AbilityCooldowns!.EndTicks.Select(value => (value.Key, value.Value)));
    }

    // A released cast that kills follows the death path of every hit: the hit and the death go out
    // in one batch, and the player's death begins.
    [Fact]
    public void AReleasedCastThatKillsFollowsTheDeathPath()
    {
        using var fixture = Fixture();
        var (caster, target) = Pair(fixture, Wielded(Wand));
        fixture.CombatantOf(target).Health = 10;
        var used = Use(fixture, caster, FireBolt, target.EntityId);

        RunTicks(fixture, (int)FireBoltCast + 1);

        Assert.Equal(
            [RealtimeCombatEventKind.Hit, RealtimeCombatEventKind.Died],
            EventsOfTick(caster, used + FireBoltCast + 1).Select(value => value.Kind).Where(kind => kind is RealtimeCombatEventKind.Hit or RealtimeCombatEventKind.Died));
        Assert.False(fixture.CombatantOf(target).IsAlive);
        Assert.True(fixture.PlayerCombat.TryGet(target.Context.Session!.SimulationSessionId, out var session));
        Assert.NotNull(session.Death);
    }

    // A cast of an ability that is usable while moving goes on while the caster walks, and ends
    // when the caster changes place, here through a transition next to where it stood: the
    // relocation cancels it at once, and AbilityCancelled goes out with the next phase.
    [Fact]
    public void AChangeOfPlaceCancelsACastThatIsUsableWhileMoving()
    {
        using var fixture = Fixture();
        var (caster, target) = Pair(fixture, Wielded(Sword));
        fixture.SetAbilityBar(caster, WalkingCast, null, null, null, null, null, null, null, null, null);
        var used = Use(fixture, caster, WalkingCast, target.EntityId);
        AssertUsed(caster);
        Step(caster);
        RunTicks(fixture, 5);
        Assert.False(caster.Entity.Movement.IsStandingStill);
        Assert.NotNull(fixture.CombatantOf(caster).Cast);

        var position = caster.Entity.Movement.State;
        fixture.Core.Relocation.Move(
            caster.Entity,
            PlayerMovementSimulation.CreateInitialState(
                fixture.Config.MovementSimulation,
                fixture.CollisionWorld,
                position.PositionX,
                0f,
                position.PositionZ,
                position.YawDegrees),
            "transition",
            throughTransition: true);
        Assert.Null(fixture.CombatantOf(caster).Cast);
        fixture.RunTick();

        AssertCancelledAt(fixture, caster, target, used, fixture.ServerTick, abilityId: WalkingCast);
    }

    // Twin Shot casts for 30 ticks and spends one arrow for each of its two shots. Its start
    // checks the arrows without spending them, and its release spends them.
    [Fact]
    public void ARangedCastChecksItsArrowsAtTheStartAndSpendsThemAtTheRelease()
    {
        using var shortFixture = Fixture();
        var (shortOfArrows, shortTarget) = Pair(shortFixture, Wielded(Test.Bow), Quiver(1));
        shortFixture.SetAbilityBar(shortOfArrows, TwinShot, null, null, null, null, null, null, null, null, null);
        AssertRefused(shortFixture, shortOfArrows, TwinShot, shortTarget.EntityId, RealtimeAbilityErrorCodes.AmmunitionMissing);

        using var fixture = Fixture();
        var (archer, target) = Pair(fixture, Wielded(Test.Bow), Quiver(2));
        fixture.SetAbilityBar(archer, TwinShot, null, null, null, null, null, null, null, null, null);
        var used = Use(fixture, archer, TwinShot, target.EntityId);
        AssertUsed(archer);
        StopAttacking(fixture, archer);
        Assert.True(fixture.PlayerCombat.TryGet(archer.Context.Session!.SimulationSessionId, out var session));
        var combatant = fixture.CombatantOf(archer);
        RunTicks(fixture, (int)TwinShotCast - 1);
        Assert.NotNull(combatant.Cast);
        Assert.Equal((0, 2), (session.PendingShots, fixture.Combat.GetLiveAmmunition(combatant).Quantity));

        fixture.RunTick();

        Assert.Single(EventsOfTick(archer, used + TwinShotCast), value => value.Kind == RealtimeCombatEventKind.AbilityReleased);
        Assert.Equal((2, 0), (session.PendingShots, fixture.Combat.GetLiveAmmunition(combatant).Quantity));
    }

    // GameService commits one arrow less in the same stack during the cast, as when one went
    // elsewhere: the release finds too few and cancels, and spends nothing.
    [Fact]
    public void ARangedCastWhoseArrowsRanOutIsCancelledAtTheRelease()
    {
        using var fixture = Fixture();
        var bow = Wielded(Test.Bow);
        var quiver = Quiver(2);
        var (archer, target) = Pair(fixture, bow, quiver);
        fixture.SetAbilityBar(archer, TwinShot, null, null, null, null, null, null, null, null, null);
        var used = Use(fixture, archer, TwinShot, target.EntityId);
        AssertUsed(archer);
        StopAttacking(fixture, archer);
        Commit(fixture, archer, 2, bow, quiver with { Quantity = 1, Revision = 2 });

        RunTicks(fixture, (int)TwinShotCast);

        AssertCancelledAt(fixture, archer, target, used, used + TwinShotCast, abilityId: TwinShot);
        Assert.Null(fixture.CombatantOf(archer).LockoutEndTick);
        Assert.True(fixture.PlayerCombat.TryGet(archer.Context.Session!.SimulationSessionId, out var session));
        Assert.Equal((0, 1), (session.PendingShots, fixture.Combat.GetLiveAmmunition(fixture.CombatantOf(archer)).Quantity));
    }

    // A hostile cast ends when its target leaves the caster's view, or leaves the simulation.
    [Fact]
    public void AHostileCastEndsWhenItsTargetIsLost()
    {
        AssertHostileTargetLost(LeaveTheView, targetRemains: true);
        AssertHostileTargetLost(
            (fixture, caster, target) =>
            {
                fixture.Core.Registries.Hooks.RaisePlayerRemoved(target.Context, target.Context.Session!, target.EntityId);
                Assert.False(fixture.Combat.TryGetCombatant(target.EntityId, out _));
            },
            targetRemains: false);
    }

    // The caster and its target stand where the loss leaves the caster, so only the target goes.
    private static void AssertHostileTargetLost(Action<CombatTickFixture, CombatTickPlayer, CombatTickPlayer> lose, bool targetRemains)
    {
        using var fixture = Fixture(interestManager: NarrowInterest());
        var (caster, target) = Pair(fixture, Wielded(Wand));
        fixture.Teleport(caster, 0f, 0f, 0f);
        fixture.Teleport(target, 0f, 1.8f, 180f);
        fixture.RunTick();
        var used = Use(fixture, caster, FireBolt, target.EntityId);
        AssertUsed(caster);
        RunTicks(fixture, 10);

        lose(fixture, caster, target);
        fixture.RunTick();

        if (targetRemains)
        {
            AssertCancelledAt(fixture, caster, target, used, fixture.ServerTick);
        }
        else
        {
            var combatant = fixture.CombatantOf(caster);
            Assert.Null(combatant.Cast);
            var cancel = Assert.Single(Events(caster), value => value.Kind == RealtimeCombatEventKind.AbilityCancelled);
            Assert.Equal((target.EntityId, FireBolt), (cancel.TargetEntityId, cancel.AbilityId));
            Assert.Contains(EventsOfTick(caster, fixture.ServerTick), value => value.Kind == RealtimeCombatEventKind.AbilityCancelled);
            Assert.Equal(100, combatant.Mana);
            Assert.Empty(combatant.AbilityCooldowns!.EndTicks);
        }

        RunTicks(fixture, (int)FireBoltCast);
        Assert.DoesNotContain(Events(caster), value => value.Kind == RealtimeCombatEventKind.AbilityReleased);
    }

    // The cast was cancelled at the tick: AbilityCancelled went out with tick 0, nothing was spent,
    // no own cooldown started, the global cooldown kept the end its start set, and the target was
    // not hit.
    private static void AssertCancelledAt(
        CombatTickFixture fixture,
        CombatTickPlayer caster,
        CombatTickPlayer target,
        uint used,
        uint cancelled,
        int mana = 100,
        string abilityId = FireBolt)
    {
        var combatant = fixture.CombatantOf(caster);
        Assert.Null(combatant.Cast);
        var cancel = Assert.Single(Events(caster), value => value.Kind == RealtimeCombatEventKind.AbilityCancelled);
        Assert.Equal((0u, target.EntityId, abilityId), (cancel.Tick, cancel.TargetEntityId, cancel.AbilityId));
        Assert.Contains(EventsOfTick(caster, cancelled), value => value.Kind == RealtimeCombatEventKind.AbilityCancelled);
        Assert.DoesNotContain(Events(caster), value => value.Kind == RealtimeCombatEventKind.AbilityReleased);
        Assert.Equal(mana, combatant.Mana);
        Assert.False(combatant.AbilityCooldowns!.IsRunning(abilityId, cancelled));
        Assert.Empty(combatant.AbilityCooldowns.EndTicks);
        var global = used + GlobalCooldown;
        Assert.True(
            combatant.AbilityCooldowns.GlobalEndTick == global
                || (combatant.AbilityCooldowns.GlobalEndTick is null && CombatTicks.IsReached(cancelled, global)));
        Assert.Equal(100, fixture.CombatantOf(target).Health);
    }

    // A stack of the given number of arrows in the ammunition slot.
    private static SimulationEquippedItem Quiver(int arrows)
    {
        return new SimulationEquippedItem(ItemEquipmentSlotIds.Ammunition, Guid.NewGuid(), Test.Arrow, arrows, 1);
    }

    // The caster starts to walk the given distance on, two metres by default.
    private static void Step(CombatTickPlayer caster, float distance = 2f)
    {
        var position = caster.Entity.Movement.State;
        Assert.Equal(
            MovementInputAcceptance.Accepted,
            caster.Entity.Movement.AcceptInputs(new RealtimeMovementInputBatch(
                [new RealtimeMovementInput(1, 1, 1)],
                new RealtimeMovementPath(1, [new RealtimeMovementPathWaypoint(position.PositionX + distance, 0f, position.PositionZ)]))));
    }

    // The test rules without an equipment lockout.
    private static CombatRules NoLockoutRules()
    {
        return CombatRules.FromDocument(new CombatRulesDocument
        {
            formatVersion = CombatRulesFormat.Version,
            player = new PlayerCombatRulesDocument
            {
                respawnDelaySeconds = 0.5f,
                combatTimeoutSeconds = 10f,
                healthRegenerationPerSecond = 0,
                manaRegenerationPerSecond = 0,
                equipmentLockoutSeconds = 0f,
                attackGlobalCooldownSeconds = 0f
            },
            ammunition = new AmmunitionRulesDocument { batchIntervalSeconds = 5f },
            mobs = new MobRulesDocument { killCreditRangeMeters = 100f },
            ruleSets = [new ShardRuleSetDocument { id = "test", playerVersusPlayer = true }]
        });
    }
}
