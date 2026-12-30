using Mmorpg.GameProtocol;
using Mmorpg.SimulationWorker.Combat;
using Mmorpg.SimulationWorker.Realtime;
using Mmorpg.WorldData.Items;
using static Mmorpg.SimulationWorker.Tests.Realtime.LingeringBodyReconnectOrderTests;
using static Mmorpg.SimulationWorker.Tests.Realtime.RealtimeCombatTests;

namespace Mmorpg.SimulationWorker.Tests.Realtime;

// What a hostile ability and the attacks do to each other: the release of the ability starts the
// swing timers over, and the release of an attack starts a global cooldown of 0.8 s, 24 ticks, for
// whose end the newest use of an ability waits. The sword attacks every 30 ticks.
public sealed partial class AbilityTickTests
{
    private const uint SwordInterval = 30;
    private const uint AttackGlobalCooldown = 24;

    // Heavy Strike ends an attack in its windup, and the next attack waits a whole interval after
    // it, so the two never land as one double hit.
    [Fact]
    public void AnAbilityEndsTheAttackInItsWindupAndStartsTheSwingTimerOver()
    {
        using var fixture = Fixture();
        var (caster, target) = Pair(fixture, Wielded(Sword));
        Attack(fixture, caster, target);
        RunUntil(fixture, () => Events(caster).Any(value => value.Kind == RealtimeCombatEventKind.AttackStarted), "the attack's start");
        var start = fixture.ServerTick;

        var used = Use(fixture, caster, HeavyStrike, target.EntityId);
        Assert.Equal(used + SwordInterval, fixture.CombatantOf(caster).NextAttackTick);
        RunTicks(fixture, (int)(SwordInterval + Windup));

        Assert.Equal(
            $"AttackStarted@{start + Windup} AttackCancelled@0 AbilityReleased@{used} Hit"
                + $" AttackStarted@{used + SwordInterval + Windup} AttackReleased@{used + SwordInterval + Windup} Hit",
            Trace(Events(caster)));
        Assert.Contains(caster.OwnerStates(), state => state.NextAttackTick == used + SwordInterval);
    }

    // Heavy Strike right before the next attack is due pushes that attack a whole interval away.
    [Fact]
    public void AnAbilityBetweenTwoAttacksStartsTheSwingTimerOver()
    {
        using var fixture = Fixture();
        var (caster, target) = Pair(fixture, Wielded(Sword));
        Attack(fixture, caster, target);
        RunUntil(fixture, () => Released(caster).Length == 1, "the first attack");
        var due = fixture.CombatantOf(caster).NextAttackTick;
        RunUntil(fixture, () => fixture.ServerTick == due - 2, "the tick before the next attack");

        var used = Use(fixture, caster, HeavyStrike, target.EntityId);
        RunUntil(fixture, () => Released(caster).Length == 2, "the second attack");

        Assert.Equal(used + SwordInterval + Windup, fixture.ServerTick);
    }

    // Heavy Strike on a new target takes it as the attack target; the first attack on it waits a
    // whole interval.
    [Fact]
    public void AnAbilityOnANewTargetStartsTheAttacksAfterAnInterval()
    {
        using var fixture = Fixture();
        var (caster, target) = Pair(fixture, Wielded(Sword));

        var used = Use(fixture, caster, HeavyStrike, target.EntityId);
        Assert.Equal(target.EntityId, fixture.CombatantOf(caster).TargetEntityId);
        RunTicks(fixture, (int)SwordInterval);

        Assert.Equal(
            $"AbilityReleased@{used} Hit AttackStarted@{used + SwordInterval + Windup}",
            Trace(Events(caster)));
        Assert.Equal(target.EntityId, Events(caster)[^1].TargetEntityId);
    }

    // Both hands of a dual wielder start over: the main hand attacks an interval after the ability,
    // and the off hand half its interval behind it.
    [Fact]
    public void AnAbilityStartsBothHandsOver()
    {
        using var fixture = Fixture();
        var (caster, target) = Pair(fixture, Wielded(Sword), Wielded(Sword, ItemEquipmentSlotIds.OffHand));
        Attack(fixture, caster, target);
        RunUntil(fixture, () => Released(caster).Length == 1, "the main hand's attack");

        var used = Use(fixture, caster, HeavyStrike, target.EntityId);
        RunUntil(fixture, () => Released(caster).Length == 3, "an attack of each hand");

        Assert.Equal(
            [
                (RealtimeCombatAttackHand.MainHand, used + SwordInterval + Windup),
                (RealtimeCombatAttackHand.OffHand, used + SwordInterval + (SwordInterval / 2) + Windup)
            ],
            Released(caster).Skip(1).Select(value => (value.AttackHand, value.Tick)));
    }

    // A swing timer that runs longer, such as that of a slower weapon that was swapped out, stays,
    // also across the wrap.
    [Theory]
    [InlineData(0u)]
    [InlineData(uint.MaxValue - 60)]
    public void AnAbilityNeverShortensASwingTimer(uint startTick)
    {
        using var fixture = Fixture(startTick: startTick);
        var (caster, target) = Pair(fixture, Wielded(Sword), Wielded(Sword, ItemEquipmentSlotIds.OffHand));
        var combatant = fixture.CombatantOf(caster);
        var later = unchecked(fixture.ServerTick + 70);
        combatant.NextAttackTick = later;

        var used = Use(fixture, caster, HeavyStrike, target.EntityId);

        AssertUsed(caster);
        Assert.Equal((later, unchecked(used + SwordInterval)), (combatant.NextAttackTick, combatant.OffHandNextAttackTick));
    }

    // The release of an attack starts the global cooldown, which the owner sees; its start does not.
    [Fact]
    public void AnAttackStartsAShortGlobalCooldownAtItsRelease()
    {
        using var fixture = Fixture(rules: AttackCooldownRules());
        var (caster, target) = Pair(fixture, Wielded(Sword));
        Attack(fixture, caster, target);
        RunUntil(fixture, () => Events(caster).Any(value => value.Kind == RealtimeCombatEventKind.AttackStarted), "the attack's start");
        Assert.Null(fixture.CombatantOf(caster).AbilityCooldowns!.GlobalEndTick);

        RunUntil(fixture, () => Released(caster).Length == 1, "the attack's release");

        Assert.Equal(fixture.ServerTick + AttackGlobalCooldown, fixture.CombatantOf(caster).AbilityCooldowns!.GlobalEndTick);
        var state = caster.AbilityStates()[^1];
        Assert.Equal((fixture.ServerTick, fixture.ServerTick + AttackGlobalCooldown), (state.ServerTick, state.GlobalCooldownEndTick));
    }

    // A use right after an attack is not answered until the global cooldown ends, also across the
    // wrap; it then takes effect at once.
    [Theory]
    [InlineData(0u)]
    [InlineData(uint.MaxValue - 50)]
    public void AUseRightAfterAnAttackWaitsForTheGlobalCooldown(uint startTick)
    {
        using var fixture = Fixture(rules: AttackCooldownRules(), startTick: startTick);
        var (caster, target, released) = AfterAnAttack(fixture);

        Use(fixture, caster, HeavyStrike, target.EntityId);
        RunTicks(fixture, (int)AttackGlobalCooldown - 2);
        Assert.Empty(caster.AbilityResults());
        fixture.RunTick();

        AssertUsed(caster);
        Assert.Equal(unchecked(released + AttackGlobalCooldown), fixture.ServerTick);
        Assert.Equal(fixture.ServerTick, Events(caster).Single(value => value.Kind == RealtimeCombatEventKind.AbilityReleased).Tick);
        Assert.Single(caster.AbilityResults());
    }

    // Only the end of a global cooldown that is near is worth waiting for: with a tick more left
    // than an attack starts, the use is refused at once.
    [Fact]
    public void AUseLongBeforeTheEndOfTheGlobalCooldownIsRefused()
    {
        using var fixture = Fixture(rules: AttackCooldownRules());
        var (caster, target) = Pair(fixture, Wielded(Sword));
        var used = Use(fixture, caster, HeavyStrike, target.EntityId);
        StopAttacking(fixture, caster);
        RunTicks(fixture, (int)(GlobalCooldown - AttackGlobalCooldown) - 2);

        AssertRefused(fixture, caster, Jab, target.EntityId, RealtimeAbilityErrorCodes.GlobalCooldown);
        Use(fixture, caster, Jab, target.EntityId);
        Assert.Equal(2, caster.AbilityResults().Count);
        RunUntil(fixture, () => caster.AbilityResults().Count == 3, "the answer");

        AssertUsed(caster);
        Assert.Equal(used + GlobalCooldown, fixture.ServerTick);
    }

    // A newer use takes the place of the one that waits, which is answered as replaced, also when
    // both arrive in one phase.
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void ANewerUseReplacesTheOneThatWaits(bool samePhase)
    {
        using var fixture = Fixture(rules: AttackCooldownRules());
        var (caster, target, released) = AfterAnAttack(fixture);

        fixture.SendAbilityIntent(caster, new RealtimeAbilityIntent(Guid.NewGuid(), HeavyStrike, target.EntityId));
        if (!samePhase)
        {
            RunTicks(fixture, 3);
            Assert.Empty(caster.AbilityResults());
        }

        Use(fixture, caster, Jab, target.EntityId);
        Assert.Equal([(HeavyStrike, RealtimeAbilityErrorCodes.Replaced)], Refusals(caster));
        RunUntil(fixture, () => caster.AbilityResults().Count == 2, "the answer to the newer use");

        AssertUsed(caster);
        Assert.Equal((Jab, released + AttackGlobalCooldown), (caster.AbilityResults()[^1].AbilityId, fixture.ServerTick));
    }

    // An order to attack nobody, or somebody else, takes the place of a hostile use that waits or
    // has not reached its phase yet, so the character does not turn back.
    [Theory]
    [InlineData(true, true)]
    [InlineData(true, false)]
    [InlineData(false, true)]
    [InlineData(false, false)]
    public void AnotherAttackOrderReplacesAHostileUse(bool clears, bool waits)
    {
        using var fixture = Fixture(rules: AttackCooldownRules());
        var (caster, target, _) = AfterAnAttack(fixture);
        var other = fixture.Join(3, "Other Target");
        fixture.ShowEveryoneToEveryone();

        fixture.SendAbilityIntent(caster, new RealtimeAbilityIntent(Guid.NewGuid(), HeavyStrike, target.EntityId));
        if (waits)
        {
            RunTicks(fixture, 2);
        }

        fixture.SendCombatIntent(caster, clears
            ? RealtimeCombatIntent.CreateClearTarget(Guid.NewGuid())
            : RealtimeCombatIntent.CreateAttackTarget(Guid.NewGuid(), other.EntityId));
        Assert.Equal([(HeavyStrike, RealtimeAbilityErrorCodes.Replaced)], Refusals(caster));
        RunTicks(fixture, (int)AttackGlobalCooldown + 2);

        Assert.Single(caster.AbilityResults());
        Assert.DoesNotContain(Events(caster), value => value.Kind == RealtimeCombatEventKind.AbilityReleased);
        Assert.Equal(clears ? 0 : other.EntityId, fixture.CombatantOf(caster).TargetEntityId);
    }

    // An attack order on the target of the use, and any attack order for a friendly one, leave it
    // waiting.
    [Fact]
    public void AnAttackOrderLeavesAUseItAgreesWith()
    {
        using var fixture = Fixture(rules: AttackCooldownRules());
        var (caster, target, _) = AfterAnAttack(fixture);
        Use(fixture, caster, HeavyStrike, target.EntityId);
        Attack(fixture, caster, target);
        RunUntil(fixture, () => caster.AbilityResults().Count == 1, "the answer to the hostile use");
        AssertUsed(caster);

        using var friendly = Fixture(rules: AttackCooldownRules());
        var (healer, enemy, _) = AfterAnAttack(friendly);
        Use(friendly, healer, Mend, 0);
        StopAttacking(friendly, healer);
        Assert.Empty(healer.AbilityResults());
        RunUntil(friendly, () => healer.AbilityResults().Count == 1, "the answer to the friendly use");
        AssertUsed(healer);
        Assert.Equal(100 - 10, friendly.CombatantOf(enemy).Health);
    }

    // A waiting use is checked anew in every phase, so it is refused as soon as something else is
    // in its way: here a step, a target that died, and the caster's own death.
    [Fact]
    public void AWaitingUseIsRefusedForWhatComesInItsWay()
    {
        AssertRefusedWhileItWaits((_, caster, _) => Step(caster, 1f), RealtimeAbilityErrorCodes.Moving);
        AssertRefusedWhileItWaits((fixture, caster, target) => Kill(fixture, target, caster), RealtimeCombatErrorCodes.TargetDead);
        AssertRefusedWhileItWaits((fixture, caster, target) => Kill(fixture, caster, target), RealtimeCombatErrorCodes.CharacterDead);
    }

    // A use that fails for another reason during the global cooldown is refused at once.
    [Fact]
    public void AUseThatCannotWorkDoesNotWait()
    {
        using var fixture = Fixture(rules: AttackCooldownRules());
        var (caster, target, _) = AfterAnAttack(fixture);

        AssertRefused(fixture, caster, HeavyStrike, 0, RealtimeAbilityErrorCodes.TargetRequired);
        fixture.Teleport(target, 0f, 8f, 0f);
        Use(fixture, caster, HeavyStrike, target.EntityId);

        Assert.Equal(RealtimeAbilityErrorCodes.OutOfRange, caster.AbilityResults()[^1].Error?.Code);
    }

    private static void AssertRefusedWhileItWaits(Action<CombatTickFixture, CombatTickPlayer, CombatTickPlayer> happens, string code)
    {
        using var fixture = Fixture(rules: AttackCooldownRules());
        var (caster, target, _) = AfterAnAttack(fixture);
        Use(fixture, caster, HeavyStrike, target.EntityId);
        Assert.Empty(caster.AbilityResults());

        happens(fixture, caster, target);
        fixture.RunTick();

        Assert.Equal([(HeavyStrike, code)], Refusals(caster));
    }

    // The victim is dead when the next phase looks at the abilities.
    private static void Kill(CombatTickFixture fixture, CombatTickPlayer victim, CombatTickPlayer killer)
    {
        fixture.CombatantOf(victim).Health = 0;
        fixture.CombatantOf(victim).LifeState = RealtimeCombatLifeState.Dead;
        fixture.CombatantOf(victim).LastAttackerEntityId = killer.EntityId;
    }

    // A swordsman whose attack on the target released in the last tick, which it returns.
    private static (CombatTickPlayer Caster, CombatTickPlayer Target, uint Released) AfterAnAttack(CombatTickFixture fixture)
    {
        var (caster, target) = Pair(fixture, Wielded(Sword));
        Attack(fixture, caster, target);
        RunUntil(fixture, () => Released(caster).Length == 1, "the attack's release");
        return (caster, target, fixture.ServerTick);
    }

    private static void Attack(CombatTickFixture fixture, CombatTickPlayer caster, CombatTickPlayer target)
    {
        fixture.SendCombatIntent(caster, RealtimeCombatIntent.CreateAttackTarget(Guid.NewGuid(), target.EntityId));
    }

    private static RealtimeCombatEvent[] Released(CombatTickPlayer caster)
    {
        return Events(caster).Where(value => value.Kind == RealtimeCombatEventKind.AttackReleased).ToArray();
    }

    private static (string AbilityId, string? Code)[] Refusals(CombatTickPlayer caster)
    {
        return caster.AbilityResults()
            .Where(value => !value.Succeeded)
            .Select(value => (value.AbilityId, value.Error?.Code))
            .ToArray();
    }

    private static CombatRules AttackCooldownRules()
    {
        return TestRules(attackGlobalCooldownSeconds: 0.8f);
    }
}
