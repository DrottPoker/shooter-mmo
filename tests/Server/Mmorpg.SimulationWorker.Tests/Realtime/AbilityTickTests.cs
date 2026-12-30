using Mmorpg.GameProtocol;
using Mmorpg.GameSimulation;
using Mmorpg.SimulationWorker.Combat;
using Mmorpg.SimulationWorker.GameServiceApi;
using Mmorpg.SimulationWorker.Items;
using Mmorpg.SimulationWorker.Realtime;
using Mmorpg.Testing.Content;
using Mmorpg.WorldData.Abilities;
using Mmorpg.WorldData.Actors;
using Mmorpg.WorldData.Combat;
using Mmorpg.WorldData.Items;
using static Mmorpg.SimulationWorker.Tests.Realtime.LingeringBodyReconnectOrderTests;
using static Mmorpg.SimulationWorker.Tests.Realtime.RealtimeCombatTests;

namespace Mmorpg.SimulationWorker.Tests.Realtime;

// Abilities tick by tick: an ability intent waits for the combat phase of the next tick, where
// the worker checks it in its fixed order and answers it, and a used Heavy Strike deals its damage
// at once and starts its cooldowns. The casts are in AbilityTickTests.Casting.cs, and what an
// ability and the attacks do to each other in AbilityTickTests.SwingTimer.cs; the rules of the
// other files start no global cooldown at an attack. The abilities are the real catalog's, compiled,
// with test abilities of other shapes beside them. At 30 ticks per second the global cooldown is
// 45 ticks and Heavy Strike's own 360; a sword deals 10 to 20 every second with a reach of 2 m.
public sealed partial class AbilityTickTests
{
    private const string HeavyStrike = "ability.heavy_strike";
    private const string FireBolt = "ability.fire_bolt";
    private const string Mend = "ability.mend";
    private const string AimedShot = "ability.test_aimed_shot";
    private const string Jab = "ability.test_jab";
    private const string Drain = "ability.test_drain";
    private const string Cleave = "ability.test_cleave";
    private const string Flurry = "ability.test_flurry";
    private const string SlowStrike = "ability.test_slow_strike";
    private const string Renew = "ability.test_renew";

    // Off the default bar, which holds the first ten abilities in ordinal order.
    private const string Soothe = "ability.test_soothe";
    private const string TwinShot = "ability.test_twin_shot";
    private const string WalkingCast = "ability.test_walking_cast";
    private const string Sword = "test.sword";
    private const string Wand = "test.wand";
    private const string Rod = "test.rod";
    private const string Mail = "test.mail";
    private const string Robe = "test.robe";
    private const string BodySlot = "body";
    private const uint GlobalCooldown = 45;
    private const uint HeavyStrikeCooldown = 360;
    private const uint Windup = 6;

    // Heavy Strike deals base 0 + (roll x 150 + Melee Power 50 x 40) / 100, rounded half away
    // from zero, and a critical hit at a roll of at most the mail's 25 doubles it. The weapon roll
    // comes first, then the critical roll; the bare target makes no roll.
    [Theory]
    [InlineData(17, 26, 46, false)]
    [InlineData(12, 25, 76, true)]
    public void HeavyStrikeDealsItsRolledAmountAtOnce(int weaponRoll, int criticalRoll, int damage, bool critical)
    {
        var random = new SequenceRoll(weaponRoll, criticalRoll);
        using var fixture = Fixture(random);
        var (caster, target) = Pair(fixture, Wielded(Sword), Wielded(Mail, BodySlot));

        var used = Use(fixture, caster, HeavyStrike, target.EntityId);

        // The attack on the new target starts its interval after the ability.
        Assert.Equal([(weaponRoll, 10, 20), (criticalRoll, 1, 100)], random.Rolls);
        var result = Assert.Single(caster.AbilityResults());
        Assert.True(result.Succeeded);
        Assert.Equal(HeavyStrike, result.AbilityId);
        var events = Events(caster);
        var released = events[0];
        Assert.Equal(
            (RealtimeCombatEventKind.AbilityReleased, target.EntityId, used, RealtimeCombatAttackStyle.Melee, RealtimeCombatAttackHand.MainHand, HeavyStrike),
            (released.Kind, released.TargetEntityId, released.Tick, released.AttackStyle, released.AttackHand, released.AbilityId));
        var hit = events[1];
        Assert.Equal(
            (RealtimeCombatEventKind.Hit, damage, 100 - damage, critical, string.Empty),
            (hit.Kind, hit.Damage, hit.HealthAfter, hit.Critical, hit.AbilityId));
        Assert.Equal(100 - damage, fixture.CombatantOf(target).Health);
    }

    // The intent takes effect in the combat phase of the next tick, not when it arrives.
    [Fact]
    public void AnAbilityTakesEffectInTheNextCombatPhase()
    {
        using var fixture = Fixture();
        var (caster, target) = Pair(fixture, Wielded(Sword));

        fixture.SendAbilityIntent(caster, new RealtimeAbilityIntent(Guid.NewGuid(), HeavyStrike, target.EntityId));
        Assert.Empty(caster.AbilityResults());
        Assert.Equal(100, fixture.CombatantOf(target).Health);
        Assert.Null(fixture.CombatantOf(caster).AbilityCooldowns!.GlobalEndTick);

        fixture.RunTick();
        AssertUsed(caster);
        Assert.Equal(85, fixture.CombatantOf(target).Health);
    }

    // Every check refuses with its own code, and a refused ability changes nothing.
    [Fact]
    public void AnUnknownAbilityIsRefused()
    {
        using var fixture = Fixture();
        var (caster, target) = Pair(fixture, Wielded(Sword));

        AssertRefused(fixture, caster, "ability.nothing", target.EntityId, RealtimeAbilityErrorCodes.Unknown);
    }

    // An ability off the caster's bar is refused right after the check that it exists: before
    // the check that this slice supports it, and before every check of the character.
    [Fact]
    public void AnAbilityOffTheBarIsRefusedRightAfterTheCheckThatItExists()
    {
        using var fixture = Fixture();
        var (caster, target) = Pair(fixture, Wielded(Mail, BodySlot));
        fixture.SetAbilityBar(caster, Jab, null, null, null, null, null, null, null, null, Jab);

        AssertRefused(fixture, caster, "ability.nothing", target.EntityId, RealtimeAbilityErrorCodes.Unknown);
        AssertRefused(fixture, caster, FireBolt, target.EntityId, RealtimeAbilityErrorCodes.NotOnBar);
        AssertRefused(fixture, caster, HeavyStrike, target.EntityId, RealtimeAbilityErrorCodes.NotOnBar);
        AssertRefused(fixture, caster, HeavyStrike, 0, RealtimeAbilityErrorCodes.NotOnBar);

        // An ability of a later slice off the bar is refused for the bar, not for the slice.
        AssertRefused(fixture, caster, Renew, target.EntityId, RealtimeAbilityErrorCodes.NotOnBar);

        // On the bar, the next check speaks: Heavy Strike needs a weapon, and Renew is not
        // available yet.
        fixture.SetAbilityBar(caster, null, null, null, null, null, null, null, null, Renew, HeavyStrike);
        AssertRefused(fixture, caster, HeavyStrike, target.EntityId, RealtimeAbilityErrorCodes.WeaponRequired);
        AssertRefused(fixture, caster, Renew, target.EntityId, RealtimeAbilityErrorCodes.NotAvailable);
    }

    // The combat phase reads the bar as it stands then: a change between the intent and its phase
    // decides.
    [Fact]
    public void TheBarOfTheCombatPhaseDecides()
    {
        using var fixture = Fixture();
        var (caster, target) = Pair(fixture, Wielded(Sword));

        fixture.SendAbilityIntent(caster, new RealtimeAbilityIntent(Guid.NewGuid(), HeavyStrike, target.EntityId));
        fixture.SetAbilityBar(caster, Mend, null, null, null, null, null, null, null, null, null);
        fixture.RunTick();
        var refused = caster.AbilityResults()[^1];
        Assert.Equal((false, RealtimeAbilityErrorCodes.NotOnBar), (refused.Succeeded, refused.Error?.Code));
        Assert.Equal(100, fixture.CombatantOf(target).Health);

        fixture.SendAbilityIntent(caster, new RealtimeAbilityIntent(Guid.NewGuid(), HeavyStrike, target.EntityId));
        fixture.SetAbilityBar(caster, null, null, null, null, HeavyStrike, null, null, null, null, null);
        fixture.RunTick();
        AssertUsed(caster);
        Assert.Equal(85, fixture.CombatantOf(target).Health);
    }

    // A character that the store holds no bar for uses nothing.
    [Fact]
    public void ACharacterWithoutABarUsesNothing()
    {
        using var fixture = Fixture();
        var (caster, target) = Pair(fixture, Wielded(Sword));
        var session = caster.Context.Session!;
        fixture.AbilityBars.Remove(session.CharacterId, session.SimulationSessionId);

        AssertRefused(fixture, caster, HeavyStrike, target.EntityId, RealtimeAbilityErrorCodes.NotOnBar);
    }

    // An ability of the caster only, which this slice does not use yet.
    [Fact]
    public void AnAbilityOfALaterSliceIsNotAvailable()
    {
        using var fixture = Fixture();
        var (caster, target) = Pair(fixture, Wielded(Sword));
        fixture.SetAbilityBar(caster, Renew, null, null, null, null, null, null, null, null, null);

        AssertRefused(fixture, caster, Renew, target.EntityId, RealtimeAbilityErrorCodes.NotAvailable);
        AssertRefused(fixture, caster, Renew, 0, RealtimeAbilityErrorCodes.NotAvailable);
    }

    // The lockout holds to the tick before its end, and is cleared once it ended.
    [Fact]
    public void AnEquipmentChangeHoldsAbilitiesForTheLockout()
    {
        using var fixture = Fixture();
        var sword = Wielded(Sword);
        var (caster, target) = Pair(fixture, sword);
        Commit(fixture, caster, 2, sword, Wielded(Mail, BodySlot));
        fixture.RunTick();
        var lockoutEnd = fixture.CombatantOf(caster).LockoutEndTick!.Value;

        AssertRefused(fixture, caster, HeavyStrike, target.EntityId, RealtimeAbilityErrorCodes.EquipmentLockout);
        RunTicks(fixture, (int)(lockoutEnd - 2 - fixture.ServerTick));
        AssertRefused(fixture, caster, HeavyStrike, target.EntityId, RealtimeAbilityErrorCodes.EquipmentLockout);
        Assert.Equal(lockoutEnd, Use(fixture, caster, HeavyStrike, target.EntityId));
        AssertUsed(caster);
        Assert.Null(fixture.CombatantOf(caster).LockoutEndTick);
    }

    // An item state that committed between two combat phases holds an ability of the next phase,
    // which runs before the attacks notice the change.
    [Fact]
    public void AnEquipmentChangeSinceTheLastPhaseHoldsAnAbilityOfTheNextPhase()
    {
        using var fixture = Fixture();
        var sword = Wielded(Sword);
        var (caster, target) = Pair(fixture, sword);
        Commit(fixture, caster, 2, sword, Wielded(Mail, BodySlot));

        AssertRefused(fixture, caster, HeavyStrike, target.EntityId, RealtimeAbilityErrorCodes.EquipmentLockout);
        Assert.NotNull(fixture.CombatantOf(caster).LockoutEndTick);
    }

    // Heavy Strike asks for a Melee weapon in the main hand, and Cleave for an axe.
    [Fact]
    public void AnAbilityNeedsTheWeaponItAsksFor()
    {
        using var fixture = Fixture();
        var (caster, target) = Pair(fixture, Wielded(Test.Bow));

        AssertRefused(fixture, caster, HeavyStrike, target.EntityId, RealtimeAbilityErrorCodes.WeaponRequired);

        using var swordFixture = Fixture();
        var (swordsman, swordTarget) = Pair(swordFixture, Wielded(Sword));
        AssertRefused(swordFixture, swordsman, Cleave, swordTarget.EntityId, RealtimeAbilityErrorCodes.WeaponRequired);

        using var bareFixture = Fixture();
        var (bare, bareTarget) = Pair(bareFixture);
        AssertRefused(bareFixture, bare, HeavyStrike, bareTarget.EntityId, RealtimeAbilityErrorCodes.WeaponRequired);
    }

    // A Ranged ability with a share of the weapon's damage needs an arrow, spends one, and rolls
    // the bow's 10 to 18 and the arrow's 0 to 0 at the release; its arrow flies like the bow's and
    // hits after the flight, one tick at this distance. The bow's own shots begin an interval
    // after it, as the ability made the target the attack target.
    [Fact]
    public void ARangedAbilityNeedsAndSpendsAnArrow()
    {
        using var fixture = Fixture();
        var (caster, target) = Pair(fixture, Wielded(Test.Bow));
        AssertRefused(fixture, caster, AimedShot, target.EntityId, RealtimeAbilityErrorCodes.AmmunitionMissing);

        using var stocked = Fixture();
        var (archer, archerTarget) = Pair(
            stocked,
            Wielded(Test.Bow),
            new SimulationEquippedItem(ItemEquipmentSlotIds.Ammunition, Guid.NewGuid(), Test.Arrow, 5, 1));
        var used = Use(stocked, archer, AimedShot, archerTarget.EntityId);

        AssertUsed(archer);
        Assert.DoesNotContain(EventsOfTick(archer, used), value => value.Kind == RealtimeCombatEventKind.Hit);
        Assert.Equal(100, stocked.CombatantOf(archerTarget).Health);
        stocked.RunTick();
        var events = Events(archer);
        Assert.Equal(
            (RealtimeCombatEventKind.AbilityReleased, used + 1, RealtimeCombatEventKind.Hit, 10),
            (events[0].Kind, events[0].Tick, EventsOfTick(archer, used + 1).First().Kind, EventsOfTick(archer, used + 1).First().Damage));
        Assert.DoesNotContain(events, value => value.Kind == RealtimeCombatEventKind.AttackStarted);
        Assert.True(stocked.PlayerCombat.TryGet(archer.Context.Session!.SimulationSessionId, out var session));
        Assert.Equal(1, session.PendingShots);
        Assert.Equal(4, stocked.Combat.GetLiveAmmunition(stocked.CombatantOf(archer)).Quantity);
    }

    // The own cooldown ends at its exact tick; the global one ended long before.
    [Fact]
    public void AnAbilityWaitsForItsOwnCooldownToTheTick()
    {
        using var fixture = Fixture();
        var (caster, target) = Pair(fixture, Wielded(Sword));
        var used = Use(fixture, caster, HeavyStrike, target.EntityId);
        AssertUsed(caster);
        StopAttacking(fixture, caster);

        RunTicks(fixture, (int)HeavyStrikeCooldown - 2);
        AssertRefused(fixture, caster, HeavyStrike, target.EntityId, RealtimeAbilityErrorCodes.OnCooldown);
        Assert.Equal(used + HeavyStrikeCooldown, Use(fixture, caster, HeavyStrike, target.EntityId));
        AssertUsed(caster);
    }

    // Jab has no cooldown of its own and obeys the global one, which ends at its exact tick.
    [Fact]
    public void AnAbilityWaitsForTheGlobalCooldownToTheTick()
    {
        using var fixture = Fixture();
        var (caster, target) = Pair(fixture, Wielded(Sword));
        var used = Use(fixture, caster, HeavyStrike, target.EntityId);
        AssertUsed(caster);
        StopAttacking(fixture, caster);

        RunTicks(fixture, (int)GlobalCooldown - 2);
        AssertRefused(fixture, caster, Jab, target.EntityId, RealtimeAbilityErrorCodes.GlobalCooldown);
        Assert.Equal(used + GlobalCooldown, Use(fixture, caster, Jab, target.EntityId));
        AssertUsed(caster);
        StopAttacking(fixture, caster);
        fixture.RunTick();

        // Drain ignores the global cooldown, which Jab started again, and fails only on its mana.
        Assert.True(fixture.CombatantOf(caster).AbilityCooldowns!.IsGlobalCooldownRunning(fixture.ServerTick));
        AssertRefused(fixture, caster, Drain, target.EntityId, RealtimeAbilityErrorCodes.NotEnoughMana);
    }

    // The server tick wraps between the use and the end of both cooldowns.
    [Fact]
    public void CooldownsEndAtTheirTicksAcrossTheWrap()
    {
        using var fixture = Fixture(startTick: uint.MaxValue - 40);
        var (caster, target) = Pair(fixture, Wielded(Sword));

        var used = Use(fixture, caster, HeavyStrike, target.EntityId);
        AssertUsed(caster);
        StopAttacking(fixture, caster);
        fixture.RunTick();

        var state = caster.AbilityStates()[^1];
        Assert.Equal(unchecked(used + GlobalCooldown), state.GlobalCooldownEndTick);
        Assert.Equal(
            [(HeavyStrike, unchecked(used + HeavyStrikeCooldown))],
            state.Cooldowns.Select(cooldown => (cooldown.AbilityId, cooldown.EndTick)));
        Assert.True(state.GlobalCooldownEndTick < used);

        RunTicks(fixture, (int)GlobalCooldown - 3);
        AssertRefused(fixture, caster, Jab, target.EntityId, RealtimeAbilityErrorCodes.GlobalCooldown);
        Assert.Equal(unchecked(used + GlobalCooldown), Use(fixture, caster, Jab, target.EntityId));
        AssertUsed(caster);
        StopAttacking(fixture, caster);
        fixture.RunTick();

        RunTicks(fixture, (int)(HeavyStrikeCooldown - GlobalCooldown - 3));
        AssertRefused(fixture, caster, HeavyStrike, target.EntityId, RealtimeAbilityErrorCodes.OnCooldown);
        Assert.Equal(unchecked(used + HeavyStrikeCooldown), Use(fixture, caster, HeavyStrike, target.EntityId));
        AssertUsed(caster);
    }

    // A player who joins past tick 2^31, or just before the wrap, has no timer that reads as ahead:
    // it is out of combat, regenerates, has no lockout, which its owner state says as 0, attacks
    // at once, and uses an ability.
    [Theory]
    [InlineData(2_147_483_648u + 7u)]
    [InlineData(uint.MaxValue - 3u)]
    public void AFreshPlayerFightsAtAnyServerTick(uint startTick)
    {
        using var fixture = Fixture(startTick: startTick, rules: TestRules(healthRegenerationPerSecond: 1));
        var caster = fixture.Join(1, "Caster", Wielded(Sword));
        var target = fixture.Join(2, "Training Target");
        fixture.ShowEveryoneToEveryone();
        fixture.RunTick();

        var combatant = fixture.CombatantOf(caster);
        Assert.False(combatant.InCombat);
        Assert.Null(combatant.LockoutEndTick);
        var joined = caster.OwnerStates()[^1];
        Assert.Equal((false, 0u), (joined.InCombat, joined.LockoutEndTick));

        combatant.Health = 50;
        fixture.RunTick();
        Assert.Equal(51, combatant.Health);

        fixture.SendCombatIntent(caster, RealtimeCombatIntent.CreateAttackTarget(Guid.NewGuid(), target.EntityId));
        fixture.RunTick();
        var started = Assert.Single(Events(caster), value => value.Kind == RealtimeCombatEventKind.AttackStarted);
        Assert.Equal(unchecked(fixture.ServerTick + Windup), started.Tick);

        Use(fixture, caster, HeavyStrike, target.EntityId);
        AssertUsed(caster);
    }

    // A hostile ability needs a target, and the target checks of the attacks apply.
    [Fact]
    public void AnAbilityNeedsAnAttackableTarget()
    {
        using var fixture = Fixture();
        var (caster, _) = Pair(fixture, Wielded(Sword));

        AssertRefused(fixture, caster, HeavyStrike, 0, RealtimeAbilityErrorCodes.TargetRequired);
        AssertRefused(fixture, caster, HeavyStrike, caster.EntityId, RealtimeCombatErrorCodes.TargetSelf);
        AssertRefused(fixture, caster, HeavyStrike, 987_654, RealtimeCombatErrorCodes.TargetNotFound);
    }

    // Heavy Strike needs the caster to stand still; Jab may be used while moving.
    [Fact]
    public void AMovingCasterUsesOnlyAbilitiesThatAllowIt()
    {
        using var fixture = Fixture();
        var (caster, target) = Pair(fixture, Wielded(Sword));
        var position = caster.Entity.Movement.State;
        Assert.Equal(
            MovementInputAcceptance.Accepted,
            caster.Entity.Movement.AcceptInputs(new RealtimeMovementInputBatch(
                [new RealtimeMovementInput(1, 1, 1)],
                new RealtimeMovementPath(1, [new RealtimeMovementPathWaypoint(position.PositionX + 2f, 0f, position.PositionZ)]))));
        fixture.RunTick();
        Assert.False(caster.Entity.Movement.IsStandingStill);

        AssertRefused(fixture, caster, HeavyStrike, target.EntityId, RealtimeAbilityErrorCodes.Moving);
        Use(fixture, caster, Jab, target.EntityId);
        AssertUsed(caster);
    }

    // Heavy Strike reaches as far as the sword; a wall that blocks sight refuses it as well.
    [Fact]
    public void TheTargetMustBeInRangeAndInSight()
    {
        using var fixture = Fixture();
        var (caster, target) = Pair(fixture, Wielded(Sword));
        fixture.Teleport(caster, 0f, 0f, 0f);
        fixture.Teleport(target, 0f, 5f, 0f);
        AssertRefused(fixture, caster, HeavyStrike, target.EntityId, RealtimeAbilityErrorCodes.OutOfRange);

        fixture.Teleport(target, 0f, 1.8f, 0f);
        fixture.DynamicCollision.Upsert(new CollisionBox(
            999,
            CollisionLayers.CombatQueries,
            new SimulationVector3(0f, 1.3f, 0.9f),
            new SimulationVector3(2f, 1.3f, 0.05f),
            SimulationQuaternion.Identity));
        AssertRefused(fixture, caster, HeavyStrike, target.EntityId, RealtimeAbilityErrorCodes.LineOfSightBlocked);

        Assert.True(fixture.DynamicCollision.Remove(999));
        Use(fixture, caster, HeavyStrike, target.EntityId);
        AssertUsed(caster);
    }

    // Drain costs more mana than the caster has.
    [Fact]
    public void AnAbilityNeedsItsMana()
    {
        using var fixture = Fixture();
        var (caster, target) = Pair(fixture, Wielded(Sword));

        AssertRefused(fixture, caster, Drain, target.EntityId, RealtimeAbilityErrorCodes.NotEnoughMana);
        Assert.Equal(100, fixture.CombatantOf(caster).Mana);
    }

    [Fact]
    public void ADeadCasterUsesNoAbility()
    {
        using var fixture = Fixture();
        var (caster, target) = Pair(fixture, Wielded(Sword));
        fixture.CombatantOf(caster).LifeState = RealtimeCombatLifeState.Dead;

        AssertRefused(fixture, caster, HeavyStrike, target.EntityId, RealtimeCombatErrorCodes.CharacterDead);
    }

    // Two intents of one caster in one phase: each is checked after the one before it took
    // effect, so a cast that started refuses the second with ability_casting, and an instant
    // ability's global cooldown refuses the second with the global cooldown.
    [Fact]
    public void TheSecondIntentOfAPhaseIsCheckedAfterTheFirstTookEffect()
    {
        using var fixture = Fixture();
        var (caster, target) = Pair(fixture, Wielded(Wand));
        fixture.SendAbilityIntent(caster, new RealtimeAbilityIntent(Guid.NewGuid(), FireBolt, target.EntityId));
        fixture.SendAbilityIntent(caster, new RealtimeAbilityIntent(Guid.NewGuid(), Jab, target.EntityId));
        fixture.RunTick();

        Assert.Equal(
            [(FireBolt, true, (string?)null), (Jab, false, RealtimeAbilityErrorCodes.Casting)],
            caster.AbilityResults().Select(value => (value.AbilityId, value.Succeeded, value.Error?.Code)));
        Assert.Equal(FireBolt, fixture.CombatantOf(caster).Cast!.Value.Ability.Id);

        using var swordFixture = Fixture();
        var (swordsman, swordTarget) = Pair(swordFixture, Wielded(Sword));
        swordFixture.SendAbilityIntent(swordsman, new RealtimeAbilityIntent(Guid.NewGuid(), HeavyStrike, swordTarget.EntityId));
        swordFixture.SendAbilityIntent(swordsman, new RealtimeAbilityIntent(Guid.NewGuid(), Jab, swordTarget.EntityId));
        swordFixture.RunTick();

        Assert.Equal(
            [(HeavyStrike, true, (string?)null), (Jab, false, RealtimeAbilityErrorCodes.GlobalCooldown)],
            swordsman.AbilityResults().Select(value => (value.AbilityId, value.Succeeded, value.Error?.Code)));
        Assert.Equal(85, swordFixture.CombatantOf(swordTarget).Health);
    }

    // An instant friendly ability heals at once and starts the global cooldown in the phase of its
    // use. It engages nobody: a hostile character named as its target leaves the attack target
    // empty and the caster out of combat, and the heal lands on the caster.
    [Fact]
    public void AnInstantFriendlyAbilityHealsAtOnceAndEngagesNoTarget()
    {
        using var fixture = Fixture();
        var (caster, target) = Pair(fixture);
        fixture.SetAbilityBar(caster, Soothe, null, null, null, null, null, null, null, null, null);
        var combatant = fixture.CombatantOf(caster);
        combatant.Health = 50;
        var combatUntil = combatant.InCombatUntilTick;

        var used = Use(fixture, caster, Soothe, target.EntityId);

        AssertUsed(caster);
        Assert.Null(combatant.Cast);
        Assert.Equal((60, (uint?)(used + GlobalCooldown)), (combatant.Health, combatant.AbilityCooldowns!.GlobalEndTick));
        Assert.Equal((0ul, combatUntil, false), (combatant.TargetEntityId, combatant.InCombatUntilTick, combatant.InCombat));
        var events = EventsOfTick(caster, used).ToArray();
        Assert.Equal($"AbilityReleased@{used} Healed@0", Trace(events));
        Assert.Equal((caster.EntityId, caster.EntityId), (events[0].TargetEntityId, events[1].TargetEntityId));
        Assert.Equal(100, fixture.CombatantOf(target).Health);
        Assert.Equal((used, used + GlobalCooldown), (caster.AbilityStates()[^1].ServerTick, caster.AbilityStates()[^1].GlobalCooldownEndTick));
    }

    // The combat phase reads the Shard's rules once at its start. An attack intent that arrives
    // after the rules changed is judged by the reading of the last phase; the next phase reads the
    // new rules, so its ability intent is refused and the attack target goes.
    [Fact]
    public void AChangedRuleSetTakesEffectFromTheNextCombatPhase()
    {
        using var fixture = Fixture();
        var (caster, target) = Pair(fixture, Wielded(Sword));
        var combatant = fixture.CombatantOf(caster);
        fixture.ShardRules.Set(new ShardRuleSet("test", PlayerVersusPlayer: false));

        fixture.SendCombatIntent(caster, RealtimeCombatIntent.CreateAttackTarget(Guid.NewGuid(), target.EntityId));
        var accepted = caster.Received<RealtimeCombatIntentResult>(RealtimeMessageType.CombatIntentResult, RealtimeProtocol.TryDecodeCombatIntentResult)[^1];
        Assert.Equal((true, target.EntityId), (accepted.Succeeded, combatant.TargetEntityId));

        fixture.SendAbilityIntent(caster, new RealtimeAbilityIntent(Guid.NewGuid(), HeavyStrike, target.EntityId));
        fixture.RunTick();

        var refused = caster.AbilityResults()[^1];
        Assert.Equal((false, RealtimeCombatErrorCodes.PlayerVersusPlayerDisabled), (refused.Succeeded, refused.Error?.Code));
        Assert.Equal(0ul, combatant.TargetEntityId);
        Assert.DoesNotContain(Events(caster), value => value.Kind is RealtimeCombatEventKind.AttackStarted or RealtimeCombatEventKind.AbilityReleased);
        Assert.Equal(100, fixture.CombatantOf(target).Health);

        fixture.SendCombatIntent(caster, RealtimeCombatIntent.CreateAttackTarget(Guid.NewGuid(), target.EntityId));
        var refusedAttack = caster.Received<RealtimeCombatIntentResult>(RealtimeMessageType.CombatIntentResult, RealtimeProtocol.TryDecodeCombatIntentResult)[^1];
        Assert.Equal((false, RealtimeCombatErrorCodes.PlayerVersusPlayerDisabled), (refusedAttack.Succeeded, refusedAttack.Error?.Code));
    }

    // A kill by an ability dies in the same combat phase as a kill by an attack: the hit and the
    // death go out in one batch, and the Mob's death begins with the caster's kill credit.
    [Fact]
    public void AnAbilityThatKillsAMobKillsItInTheSamePhase()
    {
        using var fixture = Fixture(
            worldActors: RealtimeMobAiTests.WolvesAt([6f], damage: 1, aggression: WorldActorAggressionIds.Defensive),
            quests: true);
        RunTicks(fixture, fixture.TickRateHz);
        var caster = fixture.Join(1, "Caster", Wielded(Sword));
        var wolf = fixture.WorldActors!.ListActors().First(actor => actor.Definition.Id == "mob.feral_wolf");
        fixture.Teleport(caster, wolf.PositionX, wolf.PositionZ + 1f, 180f);
        fixture.ShowEveryoneToEveryone();
        fixture.RunTick();
        Assert.True(fixture.Combat.TryGetCombatant(wolf.NetworkEntityId, out var mob));
        mob.Health = 10;

        var used = Use(fixture, caster, HeavyStrike, wolf.NetworkEntityId);

        AssertUsed(caster);
        Assert.Equal(
            [RealtimeCombatEventKind.AbilityReleased, RealtimeCombatEventKind.Hit, RealtimeCombatEventKind.Died],
            EventsOfTick(caster, used).Where(value => value.TargetEntityId == wolf.NetworkEntityId).Select(value => value.Kind));
        Assert.False(mob.IsAlive);
        Assert.Equal(caster.EntityId, mob.TagEntityId);

        // Its death began: the wolf has no corpse to wait for, so it despawned after the flush.
        Assert.Equal(0, fixture.MobDeaths.PendingDeaths);
        Assert.False(fixture.Combat.TryGetCombatant(wolf.NetworkEntityId, out _));
        Assert.True(fixture.PlayerCombat.TryGet(caster.Context.Session!.SimulationSessionId, out var session));
        Assert.True(session.HasKillCredits);
    }

    // The death of a player fails after the death of a Mob in the same phase: the Mob is credited
    // once, no later phase begins its death again, and the player's own death still commits.
    [Fact]
    public void ADeathThatFailsRepeatsNoOtherDeath()
    {
        using var fixture = Fixture(
            worldActors: RealtimeMobAiTests.WolvesAt([6f], damage: 1, aggression: WorldActorAggressionIds.Defensive),
            quests: true);
        RunTicks(fixture, fixture.TickRateHz);
        var hunter = fixture.Join(1, "Hunter", Wielded(Sword));
        var killer = fixture.Join(2, "Killer", Wielded(Sword));
        var victim = fixture.Join(3, "Victim");
        var wolf = fixture.WorldActors!.ListActors().First(actor => actor.Definition.Id == "mob.feral_wolf");
        fixture.Teleport(hunter, wolf.PositionX, wolf.PositionZ + 1f, 180f);
        fixture.ShowEveryoneToEveryone();
        fixture.RunTick();
        Assert.True(fixture.Combat.TryGetCombatant(wolf.NetworkEntityId, out var mob));
        Assert.True(fixture.PlayerCombat.TryGet(hunter.Context.Session!.SimulationSessionId, out var session));
        mob.Health = 1;
        fixture.CombatantOf(victim).Health = 1;
        fixture.Combat.CloseWorldInteraction = (_, _, _) => throw new InvalidOperationException("The death fails.");

        fixture.SendAbilityIntent(hunter, new RealtimeAbilityIntent(Guid.NewGuid(), HeavyStrike, wolf.NetworkEntityId));
        Use(fixture, killer, HeavyStrike, victim.EntityId);
        Assert.Equal(1, fixture.LoopGuard.TotalFailures);
        Assert.True(fixture.PlayerCombat.TryGet(victim.Context.Session!.SimulationSessionId, out var dead));
        Assert.NotNull(dead.Death);
        var credits = session.KillCredits.Count + (session.InFlightKillCredit is null ? 0 : 1);
        RunTicks(fixture, 3);

        Assert.Equal(1, credits);
        Assert.Equal(credits, session.KillCredits.Count + (session.InFlightKillCredit is null ? 0 : 1));
        Assert.Equal(1, fixture.LoopGuard.TotalFailures);
    }

    // A player killed by an ability dies in the same phase, and its death begins at once.
    [Fact]
    public void AnAbilityThatKillsAPlayerKillsItInTheSamePhase()
    {
        using var fixture = Fixture();
        var (caster, target) = Pair(fixture, Wielded(Sword));
        fixture.CombatantOf(target).Health = 10;

        var used = Use(fixture, caster, HeavyStrike, target.EntityId);

        AssertUsed(caster);
        Assert.Equal(
            [RealtimeCombatEventKind.AbilityReleased, RealtimeCombatEventKind.Hit, RealtimeCombatEventKind.Died],
            EventsOfTick(caster, used).Select(value => value.Kind));
        Assert.False(fixture.CombatantOf(target).IsAlive);
        Assert.True(fixture.PlayerCombat.TryGet(target.Context.Session!.SimulationSessionId, out var session));
        Assert.NotNull(session.Death);
    }

    // Flurry strikes twice. Its first strike kills, so the second still makes its weapon and
    // critical rolls in their order and deals nothing.
    [Fact]
    public void AnAbilityWhoseFirstEffectKillsMakesItsRollsAndDealsNoMore()
    {
        var random = new SequenceRoll(15, 90, 18, 90);
        using var fixture = Fixture(random);
        var (caster, target) = Pair(fixture, Wielded(Sword), Wielded(Mail, BodySlot));
        fixture.CombatantOf(target).Health = 10;

        var used = Use(fixture, caster, Flurry, target.EntityId);

        AssertUsed(caster);
        Assert.Equal([(15, 10, 20), (90, 1, 100), (18, 10, 20), (90, 1, 100)], random.Rolls);
        Assert.Equal(
            [RealtimeCombatEventKind.AbilityReleased, RealtimeCombatEventKind.Hit, RealtimeCombatEventKind.Died],
            EventsOfTick(caster, used).Select(value => value.Kind));
        Assert.Equal(0, fixture.CombatantOf(target).Health);
    }

    // Two casters strike one target in one phase. The first kills it, and the second, checked
    // after the first took effect, is refused because the target is dead, and changes nothing.
    [Fact]
    public void TheSecondAbilityOnATargetThatTheFirstKilledIsRefused()
    {
        using var fixture = Fixture();
        RunTicks(fixture, fixture.TickRateHz);
        var first = fixture.Join(1, "First", Wielded(Sword));
        var target = fixture.Join(2, "Training Target");
        var second = fixture.Join(3, "Second", Wielded(Sword));
        fixture.ShowEveryoneToEveryone();
        fixture.RunTick();
        fixture.CombatantOf(target).Health = 10;

        fixture.SendAbilityIntent(first, new RealtimeAbilityIntent(Guid.NewGuid(), HeavyStrike, target.EntityId));
        fixture.SendAbilityIntent(second, new RealtimeAbilityIntent(Guid.NewGuid(), HeavyStrike, target.EntityId));
        fixture.RunTick();

        AssertUsed(first);
        var refused = Assert.Single(second.AbilityResults());
        Assert.Equal((false, RealtimeCombatErrorCodes.TargetDead), (refused.Succeeded, refused.Error?.Code));
        Assert.Empty(Events(second));
        Assert.Null(fixture.CombatantOf(second).AbilityCooldowns!.GlobalEndTick);
        Assert.Equal(0ul, fixture.CombatantOf(second).TargetEntityId);
    }

    // An intent whose peer left before the combat phase is dropped without an answer.
    [Fact]
    public void AnIntentOfAPeerThatLeftIsDropped()
    {
        using var fixture = Fixture();
        var (caster, target) = Pair(fixture, Wielded(Sword));

        fixture.SendAbilityIntent(caster, new RealtimeAbilityIntent(Guid.NewGuid(), HeavyStrike, target.EntityId));
        fixture.Leave(caster);
        fixture.RunTick();

        Assert.Empty(caster.AbilityResults());
        Assert.DoesNotContain(target.Received<RealtimeCombatEventBatch>(RealtimeMessageType.CombatEventBatch, RealtimeProtocol.TryDecodeCombatEventBatch)
            .SelectMany(batch => batch.Events), value => value.Kind == RealtimeCombatEventKind.AbilityReleased);
        Assert.Equal(100, fixture.CombatantOf(target).Health);
        Assert.Null(fixture.CombatantOf(caster).AbilityCooldowns!.GlobalEndTick);
    }

    // The owner gets its ability state after the join, with no cooldown and a global cooldown
    // that is over, again in the phase of each use and after each reconnect; a cooldown that ends
    // sends nothing.
    [Fact]
    public void TheOwnerGetsItsAbilityStateOnJoinAndAfterEachChange()
    {
        using var fixture = Fixture();
        var (caster, target) = Pair(fixture, Wielded(Sword));
        var joined = Assert.Single(caster.AbilityStates());
        Assert.Equal((joined.ServerTick, 0), (joined.GlobalCooldownEndTick, joined.Cooldowns.Length));
        Assert.DoesNotContain(target.AbilityStates(), state => state.Cooldowns.Length > 0);

        var used = Use(fixture, caster, HeavyStrike, target.EntityId);
        AssertUsed(caster);
        var afterUse = caster.AbilityStates()[^1];
        Assert.Equal(2, caster.AbilityStates().Count);
        Assert.Equal((used, used + GlobalCooldown), (afterUse.ServerTick, afterUse.GlobalCooldownEndTick));
        Assert.Equal(
            [(HeavyStrike, used + HeavyStrikeCooldown)],
            afterUse.Cooldowns.Select(cooldown => (cooldown.AbilityId, cooldown.EndTick)));
        Assert.Single(target.AbilityStates());
        StopAttacking(fixture, caster);
        fixture.RunTick();

        // A reconnect joins the same combatant again, and its running cooldowns come again.
        fixture.Core.Registries.Hooks.RaisePlayerJoined(caster.Context, caster.Entity);
        fixture.RunTick();
        var reconnected = caster.AbilityStates()[^1];
        Assert.Equal(3, caster.AbilityStates().Count);
        Assert.Equal(
            (used + 2, used + GlobalCooldown, used + HeavyStrikeCooldown),
            (reconnected.ServerTick, reconnected.GlobalCooldownEndTick, Assert.Single(reconnected.Cooldowns).EndTick));

        RunTicks(fixture, (int)HeavyStrikeCooldown + 5);
        Assert.Equal(3, caster.AbilityStates().Count);
        Assert.True(fixture.CombatantOf(caster).AbilityCooldowns!.IsEmpty);

        // A refused ability changes nothing.
        AssertRefused(fixture, caster, Drain, target.EntityId, RealtimeAbilityErrorCodes.NotEnoughMana);
        fixture.RunTick();
        Assert.Equal(3, caster.AbilityStates().Count);
    }

    // More cooldowns run than the owner's ability state carries, by its count limit and by the
    // packet size. The cooldowns of the abilities on the owner's bar, which come last in ordinal
    // order here, are kept first; the others fill what is left from the start of the ordinal
    // order; and the state lists what it carries in ordinal order.
    [Fact]
    public void AFullAbilityStateKeepsTheCooldownsOfTheBar()
    {
        using var fixture = Fixture();
        var (caster, _) = Pair(fixture);
        fixture.SetAbilityBar(caster, Mend, null, null, null, null, null, null, null, null, HeavyStrike);
        var cooldowns = fixture.CombatantOf(caster).AbilityCooldowns!;
        var others = Enumerable.Range(0, RealtimeProtocolLimits.MaximumAbilityCooldowns + 6)
            .Select(index => $"ability.a_cooldown_{index:D3}")
            .ToArray();
        foreach (var abilityId in others.Append(HeavyStrike).Append(Mend))
        {
            cooldowns.Start(abilityId, 600, 0, fixture.ServerTick);
        }

        Assert.Equal([.. others, HeavyStrike, Mend], cooldowns.EndTicks.Keys);
        fixture.CombatantOf(caster).MarkAbilityStateChanged();
        fixture.RunTick();

        var sent = caster.AbilityStates()[^1].Cooldowns.Select(cooldown => cooldown.AbilityId).ToArray();
        Assert.InRange(sent.Length, 3, RealtimeProtocolLimits.MaximumAbilityCooldowns);
        Assert.Equal([.. others.Take(sent.Length - 2), HeavyStrike, Mend], sent);
    }

    private static CombatTickFixture Fixture(
        ICombatRandom? random = null,
        uint startTick = 0,
        CombatRules? rules = null,
        WorldActorRuntime? worldActors = null,
        bool quests = false,
        SimulationInterestManager? interestManager = null,
        bool sessions = false)
    {
        var catalog = TestCatalog();
        catalog.WeaponFamilies =
        [
            .. catalog.WeaponFamilies,
            new ItemWeaponFamilyEntry
            {
                Id = "sword",
                CombatStyle = CombatStyleIds.Melee,
                AmmunitionFamily = string.Empty,
                ProjectileSpeed = 0f,
                WindupSeconds = 0.2f
            },
            new ItemWeaponFamilyEntry
            {
                Id = "wand",
                CombatStyle = CombatStyleIds.Magic,
                AmmunitionFamily = string.Empty,
                ProjectileSpeed = 20f,
                WindupSeconds = 0.2f
            },
            new ItemWeaponFamilyEntry
            {
                Id = "rod",
                CombatStyle = CombatStyleIds.Magic,
                AmmunitionFamily = string.Empty,
                ProjectileSpeed = 0f,
                WindupSeconds = 0f
            }
        ];
        catalog.Definitions =
        [
            .. catalog.Definitions,
            new ItemDefinition
            {
                Id = Sword,
                Category = ItemCategoryIds.Weapon,
                EquipmentSlots = [ItemEquipmentSlotIds.MainHand, ItemEquipmentSlotIds.OffHand],
                Weapon = new ItemWeaponEntry
                {
                    WeaponFamily = "sword",
                    DamageType = DamageTypeIds.Normal,
                    MinimumDamage = 10,
                    MaximumDamage = 20,
                    AttackIntervalSeconds = 1f,
                    Range = 2f,
                    ManaCost = 0
                }
            },
            MagicWeapon(Wand, "wand"),
            MagicWeapon(Rod, "rod"),
            new ItemDefinition
            {
                Id = Mail,
                Category = "armor",
                Stats =
                [
                    new ItemStatValueEntry { StatId = GearStatIds.MeleePower, Value = 50 },
                    new ItemStatValueEntry { StatId = GearStatIds.CriticalChance, Value = 25 }
                ]
            },
            new ItemDefinition
            {
                Id = Robe,
                Category = "armor",
                Stats = [new ItemStatValueEntry { StatId = GearStatIds.HealingPower, Value = 20 }]
            }
        ];
        var fixture = new CombatTickFixture(
            rules ?? TestRules(),
            catalog,
            worldActors: worldActors,
            sessions: sessions,
            quests: quests,
            random: random ?? new LowestRoll(),
            abilities: Abilities(),
            startTick: startTick,
            interestManager: interestManager);
        Assert.Equal(30, fixture.TickRateHz);
        return fixture;
    }

    // The real catalog, with its 1.5 s global cooldown, and abilities of other shapes.
    private static AbilityCatalogRuntimeDocument Abilities()
    {
        var catalog = AbilityCatalogTestData.Compile();
        catalog.Abilities =
        [
            .. catalog.Abilities,
            Ability(AimedShot, CombatStyleIds.Ranged, Requirement(style: CombatStyleIds.Ranged), WeaponRange(), 0, 6f, true, false, Damage(0, 100)),
            Ability(Jab, CombatStyleIds.Melee, Requirement(), FixedRange(3f), 0, 0f, true, true, Damage(5, 0)),
            Ability(Drain, CombatStyleIds.Magic, Requirement(), FixedRange(10f), 200, 0f, false, false, Damage(5, 0)),
            Ability(Cleave, CombatStyleIds.Melee, Requirement(families: ["axe"]), WeaponRange(), 0, 0f, true, false, Damage(0, 100)),
            Ability(Flurry, CombatStyleIds.Melee, Requirement(style: CombatStyleIds.Melee), WeaponRange(), 0, 0f, true, false, Damage(0, 100), Damage(0, 100)),
            Cast(Ability(SlowStrike, CombatStyleIds.Melee, Requirement(style: CombatStyleIds.Melee), WeaponRange(), 0, 0f, true, false, Damage(0, 100)), 1f),
            OnTheCasterOnly(Ability(Renew, AbilityCombatStyleIds.None, null!, FixedRange(0f), 0, 0f, true, false, Heal(10))),
            Friendly(Ability(Soothe, AbilityCombatStyleIds.None, null!, FixedRange(10f), 0, 0f, true, false, Heal(10))),
            Cast(Ability(TwinShot, CombatStyleIds.Ranged, Requirement(style: CombatStyleIds.Ranged), WeaponRange(), 0, 3f, true, false, Damage(0, 100), Damage(0, 100)), 1f),
            Cast(Ability(WalkingCast, CombatStyleIds.Melee, Requirement(style: CombatStyleIds.Melee), WeaponRange(), 0, 2f, true, true, Damage(5, 0)), 1f)
        ];
        return catalog;
    }

    // The ability of the friendly target rule with the caster as the fallback.
    private static AbilityDefinition Friendly(AbilityDefinition ability)
    {
        ability.TargetRule = AbilityTargetRuleIds.FriendlyOrSelf;
        return ability;
    }

    // The ability of the self target rule, whose heal lands on the caster.
    private static AbilityDefinition OnTheCasterOnly(AbilityDefinition ability)
    {
        ability.TargetRule = AbilityTargetRuleIds.Self;
        foreach (var effect in ability.Effects)
        {
            effect.Recipient = AbilityEffectRecipientIds.Self;
        }

        return ability;
    }

    private static AbilityEffectDefinition Heal(int baseAmount)
    {
        return new AbilityEffectDefinition
        {
            Kind = AbilityEffectKindIds.Heal,
            Recipient = AbilityEffectRecipientIds.Target,
            DamageType = string.Empty,
            Amount = new AbilityAmountDefinition { Base = baseAmount, WeaponPercent = 0, Stat = GearStatIds.HealingPower, StatPercent = 100 }
        };
    }

    private static AbilityDefinition Cast(AbilityDefinition ability, float castTimeSeconds)
    {
        ability.CastTimeSeconds = castTimeSeconds;
        return ability;
    }

    // A Magic weapon of the family that deals 10 to 20 every second with a reach of 10 m and costs
    // no mana, for either hand.
    private static ItemDefinition MagicWeapon(string id, string family)
    {
        return new ItemDefinition
        {
            Id = id,
            Category = ItemCategoryIds.Weapon,
            EquipmentSlots = [ItemEquipmentSlotIds.MainHand, ItemEquipmentSlotIds.OffHand],
            Weapon = new ItemWeaponEntry
            {
                WeaponFamily = family,
                DamageType = DamageTypeIds.Normal,
                MinimumDamage = 10,
                MaximumDamage = 20,
                AttackIntervalSeconds = 1f,
                Range = 10f,
                ManaCost = 0
            }
        };
    }

    private static AbilityDefinition Ability(
        string id,
        string combatStyle,
        AbilityWeaponRequirementDefinition requirement,
        AbilityRangeDefinition range,
        int manaCost,
        float cooldownSeconds,
        bool globalCooldown,
        bool usableWhileMoving,
        params AbilityEffectDefinition[] effects)
    {
        return new AbilityDefinition
        {
            Id = id,
            CombatStyle = combatStyle,
            WeaponRequirement = requirement,
            TargetRule = AbilityTargetRuleIds.Hostile,
            Range = range,
            ManaCost = manaCost,
            CastTimeSeconds = 0f,
            CooldownSeconds = cooldownSeconds,
            GlobalCooldown = globalCooldown,
            UsableWhileMoving = usableWhileMoving,
            Effects = effects
        };
    }

    private static AbilityWeaponRequirementDefinition Requirement(string style = "", string[]? families = null)
    {
        return new AbilityWeaponRequirementDefinition { CombatStyle = style, WeaponFamilies = families ?? [] };
    }

    private static AbilityRangeDefinition WeaponRange()
    {
        return new AbilityRangeDefinition { Kind = AbilityRangeKindIds.Weapon, Distance = 0f };
    }

    private static AbilityRangeDefinition FixedRange(float distance)
    {
        return new AbilityRangeDefinition { Kind = AbilityRangeKindIds.Fixed, Distance = distance };
    }

    private static AbilityEffectDefinition Damage(int baseAmount, int weaponPercent)
    {
        return new AbilityEffectDefinition
        {
            Kind = AbilityEffectKindIds.Damage,
            Recipient = AbilityEffectRecipientIds.Target,
            DamageType = DamageTypeIds.Normal,
            Amount = new AbilityAmountDefinition { Base = baseAmount, WeaponPercent = weaponPercent, Stat = string.Empty, StatPercent = 0 }
        };
    }

    // The caster with the given equipment and a bare target at the same spot, after a second of a
    // World that already ran and one tick that sends the owner states.
    private static (CombatTickPlayer Caster, CombatTickPlayer Target) Pair(CombatTickFixture fixture, params SimulationEquippedItem[] equipment)
    {
        RunTicks(fixture, fixture.TickRateHz);
        var caster = fixture.Join(1, "Caster", equipment);
        var target = fixture.Join(2, "Training Target");
        fixture.ShowEveryoneToEveryone();
        fixture.RunTick();
        return (caster, target);
    }

    // The caster sends the intent and the next tick runs, whose combat phase answers it; returns
    // the tick of that phase.
    private static uint Use(CombatTickFixture fixture, CombatTickPlayer caster, string abilityId, ulong targetEntityId)
    {
        fixture.SendAbilityIntent(caster, new RealtimeAbilityIntent(Guid.NewGuid(), abilityId, targetEntityId));
        fixture.RunTick();
        return fixture.ServerTick;
    }

    private static void AssertUsed(CombatTickPlayer caster)
    {
        var result = caster.AbilityResults()[^1];
        Assert.True(result.Succeeded, result.Error?.Code);
    }

    // The caster drops its target, so its attacks stop and the target outlives a long test. The
    // cancellation of an attack in its windup goes out with the next tick.
    private static void StopAttacking(CombatTickFixture fixture, CombatTickPlayer caster)
    {
        fixture.SendCombatIntent(caster, RealtimeCombatIntent.CreateClearTarget(Guid.NewGuid()));
    }

    // The ability is refused with the code in the next combat phase, and it changed nothing: not
    // the mana, the cooldowns, the arrows, the target, the attack status, the swing timers, or the
    // attack in its windup, and it sent no ability state and no combat event.
    private static void AssertRefused(CombatTickFixture fixture, CombatTickPlayer caster, string abilityId, ulong targetEntityId, string code)
    {
        var combatant = fixture.CombatantOf(caster);
        var before = Snapshot(fixture, caster);
        var cooldowns = combatant.AbilityCooldowns!.EndTicks.ToArray();
        var abilityStates = caster.AbilityStates().Count;
        var events = AllEvents(caster).Count;

        Use(fixture, caster, abilityId, targetEntityId);

        var result = caster.AbilityResults()[^1];
        Assert.Equal((abilityId, false, code), (result.AbilityId, result.Succeeded, result.Error?.Code));
        Assert.Equal(before, Snapshot(fixture, caster));
        Assert.Equal(cooldowns, combatant.AbilityCooldowns.EndTicks.ToArray());
        Assert.Equal(abilityStates, caster.AbilityStates().Count);
        Assert.Equal(events, AllEvents(caster).Count);
    }

    private static RefusalSnapshot Snapshot(CombatTickFixture fixture, CombatTickPlayer caster)
    {
        var combatant = fixture.CombatantOf(caster);
        Assert.True(fixture.PlayerCombat.TryGet(caster.Context.Session!.SimulationSessionId, out var session));
        return new RefusalSnapshot(
            combatant.Mana,
            combatant.AbilityCooldowns!.GlobalEndTick,
            session.PendingShots,
            fixture.Combat.GetLiveAmmunition(combatant).Quantity,
            combatant.TargetEntityId,
            combatant.AttackStatus,
            combatant.NextAttackTick,
            combatant.OffHandNextAttackTick,
            combatant.Pending);
    }

    private static SimulationEquippedItem Wielded(string definitionId, string slot = ItemEquipmentSlotIds.MainHand)
    {
        return new SimulationEquippedItem(slot, Guid.NewGuid(), definitionId, 1, 1);
    }

    // Every combat event the player's peer received, in order.
    private static IReadOnlyList<RealtimeCombatEvent> AllEvents(CombatTickPlayer player)
    {
        return player.Received<RealtimeCombatEventBatch>(RealtimeMessageType.CombatEventBatch, RealtimeProtocol.TryDecodeCombatEventBatch)
            .SelectMany(batch => batch.Events)
            .ToArray();
    }

    // The caster's own events, as its peer received them, in order.
    private static IReadOnlyList<RealtimeCombatEvent> Events(CombatTickPlayer caster)
    {
        return AllEvents(caster).Where(value => value.SourceEntityId == caster.EntityId).ToArray();
    }

    // The caster's own events of the batches of one tick, in order.
    private static IEnumerable<RealtimeCombatEvent> EventsOfTick(CombatTickPlayer caster, uint serverTick)
    {
        return caster.Received<RealtimeCombatEventBatch>(RealtimeMessageType.CombatEventBatch, RealtimeProtocol.TryDecodeCombatEventBatch)
            .Where(batch => batch.ServerTick == serverTick)
            .SelectMany(batch => batch.Events)
            .Where(value => value.SourceEntityId == caster.EntityId);
    }

    // The events as "AttackStarted@124 Hit": each kind, with the tick of a start or release.
    private static string Trace(IEnumerable<RealtimeCombatEvent> events)
    {
        return string.Join(
            " ",
            events.Select(value => value.Kind == RealtimeCombatEventKind.Hit
                ? "Hit"
                : value.Kind + "@" + value.Tick.ToString(System.Globalization.CultureInfo.InvariantCulture)));
    }

    // GameService commits a new item state for the player, as an equip answer does.
    private static void Commit(CombatTickFixture fixture, CombatTickPlayer player, long revision, params SimulationEquippedItem[] equipment)
    {
        var session = player.Context.Session!;
        Assert.Equal(
            ItemStateApplyResult.Applied,
            fixture.ItemStates.ApplyCommitted(
                session.CharacterId,
                session.SimulationSessionId,
                CharacterItemState.Create(new PlayerCarryState(revision, 0, 200), equipment),
                out _));
    }

    private readonly record struct RefusalSnapshot(
        int Mana,
        uint? GlobalCooldownEndTick,
        int PendingShots,
        int LiveArrows,
        ulong TargetEntityId,
        RealtimeCombatAttackStatus AttackStatus,
        uint NextAttackTick,
        uint OffHandNextAttackTick,
        PendingAttack? Pending);

    // The test's item ids that RealtimeCombatTests keeps to itself.
    private static class Test
    {
        public const string Bow = "test.bow";
        public const string Staff = "test.staff";
        public const string Arrow = "test.arrow";
    }

    // Returns the given rolls in order, each within its bounds, and the lowest value after them.
    private sealed class SequenceRoll(params int[] values) : ICombatRandom
    {
        private int index;

        public List<(int Value, int Minimum, int Maximum)> Rolls { get; } = [];

        public int NextInclusive(int minimum, int maximum)
        {
            var value = index < values.Length ? values[index++] : minimum;
            Assert.InRange(value, minimum, maximum);
            Rolls.Add((value, minimum, maximum));
            return value;
        }
    }
}
