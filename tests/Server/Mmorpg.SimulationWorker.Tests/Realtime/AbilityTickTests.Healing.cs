using Mmorpg.GameProtocol;
using Mmorpg.GameSimulation;
using Mmorpg.SimulationWorker.Combat;
using Mmorpg.SimulationWorker.Config;
using Mmorpg.SimulationWorker.Realtime;
using Mmorpg.WorldData.Actors;
using static Mmorpg.SimulationWorker.Tests.Realtime.LingeringBodyReconnectOrderTests;
using static Mmorpg.SimulationWorker.Tests.Realtime.RealtimeCombatTests;

namespace Mmorpg.SimulationWorker.Tests.Realtime;

// Mend tick by tick: the friendly target rule with the caster as the fallback, a fixed range of
// 10 m, 15 mana, a cast of 60 ticks, an own cooldown of 300 ticks, and a heal of 25 + 100 % of
// Healing Power. A robe gives 20 Healing Power. Every character has 100 health and 100 mana, and
// the test rules keep a combatant in combat for 300 ticks.
public sealed partial class AbilityTickTests
{
    private const uint MendCast = 60;
    private const uint MendCooldown = 300;
    private const int MendCost = 15;
    private const uint CombatTimeout = 300;

    // With no target, Mend casts on the caster: the global cooldown starts, nothing is spent, and
    // AbilityStarted names the caster. At the release tick it spends its mana, starts its own
    // cooldown, and heals at once; Healed names the health restored and the health afterwards,
    // which the owner and every viewer get.
    [Fact]
    public void MendWithoutATargetHealsTheCaster()
    {
        using var fixture = Fixture();
        var (caster, viewer) = Pair(fixture);
        var combatant = fixture.CombatantOf(caster);
        combatant.Health = 40;

        var used = Use(fixture, caster, Mend, 0);

        AssertUsed(caster);
        Assert.Equal(
            (100, (uint?)(used + GlobalCooldown), caster.EntityId, used + MendCast),
            (combatant.Mana, combatant.AbilityCooldowns!.GlobalEndTick, combatant.Cast!.Value.TargetEntityId, combatant.Cast.Value.ReleaseTick));
        var started = Assert.Single(EventsOfTick(caster, used));
        Assert.Equal(
            (RealtimeCombatEventKind.AbilityStarted, caster.EntityId, used + MendCast, RealtimeCombatAttackStyle.Melee, Mend),
            (started.Kind, started.TargetEntityId, started.Tick, started.AttackStyle, started.AbilityId));

        RunTicks(fixture, (int)MendCast);
        var release = used + MendCast;
        Assert.Equal(release, fixture.ServerTick);

        Assert.Null(combatant.Cast);
        Assert.Equal((100 - MendCost, 65), (combatant.Mana, combatant.Health));
        Assert.Equal([(Mend, release + MendCooldown)], combatant.AbilityCooldowns.EndTicks.Select(value => (value.Key, value.Value)));
        var released = EventsOfTick(caster, release).ToArray();
        Assert.Equal($"AbilityReleased@{release} Healed@0", Trace(released));
        Assert.Equal((caster.EntityId, Mend), (released[0].TargetEntityId, released[0].AbilityId));
        AssertHealed(released[1], caster, caster.EntityId, restored: 25, healthAfter: 65);
        Assert.Equal((65, 100 - MendCost), (caster.OwnerStates()[^1].Health, caster.OwnerStates()[^1].Mana));
        Assert.Equal(65, viewer.StatesOf(caster.EntityId)[^1].Health);
        Assert.Contains(AllEvents(viewer), value => value.Kind == RealtimeCombatEventKind.Healed && value.TargetEntityId == caster.EntityId);
    }

    // The heal adds 100 % of the caster's Healing Power to its base of 25.
    [Fact]
    public void MendAddsTheCastersHealingPower()
    {
        using var fixture = Fixture();
        var (caster, _) = Pair(fixture, Wielded(Robe, BodySlot));
        fixture.CombatantOf(caster).Health = 20;

        var used = Use(fixture, caster, Mend, 0);
        RunTicks(fixture, (int)MendCast);

        var healed = Assert.Single(EventsOfTick(caster, used + MendCast), value => value.Kind == RealtimeCombatEventKind.Healed);
        AssertHealed(healed, caster, caster.EntityId, restored: 45, healthAfter: 65);
    }

    // The heal stops at the maximum health, and the event says what it restored: the rest up to
    // the maximum, or 0 on full health, which changes nothing but still spends the mana.
    [Theory]
    [InlineData(90, 10)]
    [InlineData(100, 0)]
    public void MendRestoresNoMoreThanTheMissingHealth(int health, int restored)
    {
        using var fixture = Fixture();
        var (caster, _) = Pair(fixture);
        var combatant = fixture.CombatantOf(caster);
        combatant.Health = health;

        var used = Use(fixture, caster, Mend, 0);
        RunTicks(fixture, (int)MendCast);

        var healed = Assert.Single(EventsOfTick(caster, used + MendCast), value => value.Kind == RealtimeCombatEventKind.Healed);
        AssertHealed(healed, caster, caster.EntityId, restored, healthAfter: 100);
        Assert.Equal((100, 100 - MendCost), (combatant.Health, combatant.Mana));
    }

    // The recipient is the named target only when it is another living character in the caster's
    // view that may not be attacked; it is the caster for no target, the caster itself, an unknown
    // id, a Mob, a character that may be attacked, a dead one, and an unseen one. None of them
    // refuses the heal.
    [Fact]
    public void TheRecipientIsAFriendOrElseTheCaster()
    {
        // A character that may be attacked, on a Shard with player versus player.
        Assert.Equal(1ul, RecipientOf(fixture => fixture.Target.EntityId, peaceful: false));

        Assert.Equal(1ul, RecipientOf(_ => 0ul, peaceful: true));
        Assert.Equal(1ul, RecipientOf(fixture => fixture.Caster.EntityId, peaceful: true));
        Assert.Equal(1ul, RecipientOf(_ => 987_654ul, peaceful: true));
        Assert.Equal(2ul, RecipientOf(fixture => fixture.Target.EntityId, peaceful: true));
        Assert.Equal(1ul, RecipientOf(
            fixture =>
            {
                fixture.Fixture.CombatantOf(fixture.Target).LifeState = RealtimeCombatLifeState.Dead;
                fixture.Fixture.CombatantOf(fixture.Target).Health = 0;
                return fixture.Target.EntityId;
            },
            peaceful: true));
        Assert.Equal(1ul, RecipientOf(
            fixture =>
            {
                LeaveTheView(fixture.Fixture, fixture.Caster, fixture.Target);
                return fixture.Target.EntityId;
            },
            peaceful: true));

        // A Mob may always be attacked.
        using var mobFixture = Fixture(worldActors: RealtimeMobAiTests.WolvesAt([6f], damage: 1, aggression: WorldActorAggressionIds.Defensive));
        RunTicks(mobFixture, mobFixture.TickRateHz);
        var mobCaster = mobFixture.Join(1, "Caster");
        var wolf = mobFixture.WorldActors!.ListActors().First(actor => actor.Definition.Id == "mob.feral_wolf");
        mobFixture.Teleport(mobCaster, wolf.PositionX, wolf.PositionZ + 1f, 180f);
        mobFixture.ShowEveryoneToEveryone();
        mobFixture.RunTick();
        Use(mobFixture, mobCaster, Mend, wolf.NetworkEntityId);
        AssertUsed(mobCaster);
        Assert.Equal(mobCaster.EntityId, mobFixture.CombatantOf(mobCaster).Cast!.Value.TargetEntityId);
    }

    // Range and sight hold only toward another character: a friend 12 m away is out of range and
    // one behind a wall out of sight, while the caster heals itself past both.
    [Fact]
    public void RangeAndSightHoldOnlyTowardAnotherCharacter()
    {
        using var fixture = Fixture();
        var (caster, friend) = Pair(fixture);
        MakePeaceful(fixture);
        fixture.Teleport(caster, 0f, 0f, 0f);
        fixture.Teleport(friend, 0f, 12f, 180f);
        fixture.RunTick();
        AssertRefused(fixture, caster, Mend, friend.EntityId, RealtimeAbilityErrorCodes.OutOfRange);

        fixture.Teleport(friend, 0f, 1.8f, 180f);
        fixture.DynamicCollision.Upsert(new CollisionBox(
            999,
            CollisionLayers.CombatQueries,
            new SimulationVector3(0f, 1.3f, 0.9f),
            new SimulationVector3(2f, 1.3f, 0.05f),
            SimulationQuaternion.Identity));
        fixture.RunTick();
        AssertRefused(fixture, caster, Mend, friend.EntityId, RealtimeAbilityErrorCodes.LineOfSightBlocked);

        // An attackable character beyond the range makes the caster the recipient, which needs
        // neither range nor sight.
        using var selfFixture = Fixture();
        var (selfCaster, enemy) = Pair(selfFixture);
        selfFixture.Teleport(selfCaster, 0f, 0f, 0f);
        selfFixture.Teleport(enemy, 0f, 50f, 180f);
        selfFixture.ShowEveryoneToEveryone();
        selfFixture.RunTick();
        Use(selfFixture, selfCaster, Mend, enemy.EntityId);
        AssertUsed(selfCaster);
        Assert.Equal(selfCaster.EntityId, selfFixture.CombatantOf(selfCaster).Cast!.Value.TargetEntityId);
    }

    // Mend shares the checks of every ability: the global cooldown, the mana, and standing still.
    [Fact]
    public void MendIsRefusedLikeEveryAbility()
    {
        using var fixture = Fixture();
        var (caster, target) = Pair(fixture, Wielded(Sword));
        Use(fixture, caster, Jab, target.EntityId);
        AssertRefused(fixture, caster, Mend, 0, RealtimeAbilityErrorCodes.GlobalCooldown);

        using var manaFixture = Fixture();
        var (poor, _) = Pair(manaFixture);
        manaFixture.CombatantOf(poor).Mana = MendCost - 1;
        AssertRefused(manaFixture, poor, Mend, 0, RealtimeAbilityErrorCodes.NotEnoughMana);

        using var movingFixture = Fixture();
        var (mover, _) = Pair(movingFixture);
        Step(mover);
        movingFixture.RunTick();
        Assert.False(mover.Entity.Movement.IsStandingStill);
        AssertRefused(movingFixture, mover, Mend, 0, RealtimeAbilityErrorCodes.Moving);

        // Its own cooldown holds after the release.
        using var cooldownFixture = Fixture();
        var (healer, _) = Pair(cooldownFixture);
        Use(cooldownFixture, healer, Mend, 0);
        RunTicks(cooldownFixture, (int)MendCast);
        AssertRefused(cooldownFixture, healer, Mend, 0, RealtimeAbilityErrorCodes.OnCooldown);
    }

    // A caster that attacks a hostile target heals itself: the heal's cast ends the attack in its
    // windup at no cost and holds the attacks, the attack target stays, and the attacks on it
    // begin again in the phase of the release, after the heal.
    [Fact]
    public void TheAttackOnAHostileTargetResumesAfterTheHeal()
    {
        using var fixture = Fixture();
        var (caster, target) = Pair(fixture, Wielded(Sword));
        fixture.SendCombatIntent(caster, RealtimeCombatIntent.CreateAttackTarget(Guid.NewGuid(), target.EntityId));
        RunUntil(fixture, () => Events(caster).Any(value => value.Kind == RealtimeCombatEventKind.AttackStarted), "the attack's start");
        var combatant = fixture.CombatantOf(caster);
        combatant.Health = 50;

        var used = Use(fixture, caster, Mend, target.EntityId);

        AssertUsed(caster);
        Assert.Equal((target.EntityId, (PendingAttack?)null), (combatant.TargetEntityId, combatant.Pending));
        Assert.Equal($"AttackCancelled@0 AbilityStarted@{used + MendCast}", Trace(EventsOfTick(caster, used)));
        Assert.Equal(caster.EntityId, EventsOfTick(caster, used).Last().TargetEntityId);
        var before = Events(caster).Count;
        RunTicks(fixture, (int)MendCast - 1);
        Assert.Equal(before, Events(caster).Count);

        fixture.RunTick();
        var release = used + MendCast;
        Assert.Equal(
            $"AbilityReleased@{release} Healed@0 AttackStarted@{release + Windup}",
            Trace(EventsOfTick(caster, release)));
        Assert.Equal((target.EntityId, 75), (combatant.TargetEntityId, combatant.Health));
    }

    // A heal never engages: it changes neither attack target, starts no attack, and puts neither
    // character in combat when the recipient is out of combat. A heal on a recipient in combat
    // puts the caster in combat, from the tick it lands; the recipient's own combat stays as it was,
    // also when the recipient is the caster itself.
    [Fact]
    public void TheCasterJoinsTheFightOfARecipientInCombatOnly()
    {
        using var fixture = Fixture();
        var (caster, friend) = Pair(fixture);
        MakePeaceful(fixture);
        var healer = fixture.CombatantOf(caster);
        var recipient = fixture.CombatantOf(friend);
        recipient.Health = 50;
        var healerCombat = healer.InCombatUntilTick;
        var recipientCombat = recipient.InCombatUntilTick;

        var used = Use(fixture, caster, Mend, friend.EntityId);
        RunTicks(fixture, (int)MendCast);

        Assert.Equal(75, recipient.Health);
        Assert.Equal((healerCombat, false, 0ul), (healer.InCombatUntilTick, healer.InCombat, healer.TargetEntityId));
        Assert.Equal((recipientCombat, false, 0ul), (recipient.InCombatUntilTick, recipient.InCombat, recipient.TargetEntityId));
        Assert.DoesNotContain(Events(caster), value => value.Kind is RealtimeCombatEventKind.AttackStarted or RealtimeCombatEventKind.AttackReleased);
        var released = EventsOfTick(caster, used + MendCast).ToArray();
        Assert.Equal(friend.EntityId, released[0].TargetEntityId);
        AssertHealed(released[1], caster, friend.EntityId, restored: 25, healthAfter: 75);
        Assert.Contains(AllEvents(friend), value => value.Kind == RealtimeCombatEventKind.Healed && value.TargetEntityId == friend.EntityId);

        // The friend is in combat when the second heal lands.
        RunTicks(fixture, (int)MendCooldown);
        var fightEnds = fixture.ServerTick + 1000;
        recipient.InCombatUntilTick = fightEnds;
        var second = Use(fixture, caster, Mend, friend.EntityId);
        RunTicks(fixture, (int)MendCast);
        var landed = second + MendCast;

        Assert.Equal((landed + CombatTimeout, true), (healer.InCombatUntilTick, healer.InCombat));
        Assert.Equal(fightEnds, recipient.InCombatUntilTick);
        Assert.Equal((0ul, 0ul), (healer.TargetEntityId, recipient.TargetEntityId));

        // A heal on the caster itself in combat leaves its combat as it was: no refresh.
        RunTicks(fixture, (int)MendCooldown);
        var ownFightEnds = fixture.ServerTick + 1000;
        healer.InCombatUntilTick = ownFightEnds;
        healer.Health = 50;
        var own = Use(fixture, caster, Mend, 0);
        RunTicks(fixture, (int)MendCast);

        Assert.Contains(EventsOfTick(caster, own + MendCast), value => value.Kind == RealtimeCombatEventKind.Healed && value.TargetEntityId == caster.EntityId);
        Assert.Equal(75, healer.Health);
        Assert.Equal((ownFightEnds, true), (healer.InCombatUntilTick, healer.InCombat));
    }

    // The cast keeps its recipient: an attack target the caster takes during the cast changes
    // nothing, and the heal lands on the caster it started on.
    [Fact]
    public void TheCastKeepsItsRecipientWhateverTheTargetBecomes()
    {
        using var fixture = Fixture();
        var (caster, target) = Pair(fixture);
        var combatant = fixture.CombatantOf(caster);
        combatant.Health = 50;

        var used = Use(fixture, caster, Mend, 0);
        fixture.SendCombatIntent(caster, RealtimeCombatIntent.CreateAttackTarget(Guid.NewGuid(), target.EntityId));
        fixture.RunTick();
        Assert.Equal(target.EntityId, combatant.TargetEntityId);
        RunTicks(fixture, (int)(used + MendCast - fixture.ServerTick));

        Assert.Equal(75, combatant.Health);
        Assert.Equal(100, fixture.CombatantOf(target).Health);
        Assert.Contains(EventsOfTick(caster, used + MendCast), value => value.Kind == RealtimeCombatEventKind.AbilityReleased && value.TargetEntityId == caster.EntityId);
    }

    // The cast on a friend ends when the friend dies, leaves the caster's view, leaves the
    // simulation, or may be attacked once the Shard allows player versus player.
    [Fact]
    public void TheCastEndsWhenItsFriendIsLost()
    {
        AssertFriendLost((fixture, _, friend) =>
        {
            fixture.CombatantOf(friend).LifeState = RealtimeCombatLifeState.Dead;
            fixture.CombatantOf(friend).Health = 0;
        });
        AssertFriendLost(LeaveTheView);
        AssertFriendLost((fixture, caster, friend) =>
        {
            fixture.Core.Registries.Hooks.RaisePlayerRemoved(friend.Context, friend.Context.Session!, friend.EntityId);
            Assert.False(fixture.Combat.TryGetCombatant(friend.EntityId, out _));
        });
        AssertFriendLost((fixture, _, _) => fixture.ShardRules.Set(new ShardRuleSet("test", PlayerVersusPlayer: true)));
    }

    // A step cancels the heal as every cast; a cast on the caster has no recipient to lose.
    [Fact]
    public void AStepCancelsTheHeal()
    {
        using var fixture = Fixture();
        var (caster, _) = Pair(fixture);
        var used = Use(fixture, caster, Mend, 0);
        RunTicks(fixture, 10);

        Step(caster);
        fixture.RunTick();

        AssertHealCancelled(fixture, caster, caster.EntityId, used, fixture.ServerTick);
    }

    // The same session joins again on a new client, which never got the cast's start. The join
    // cancels the heal at once, as any cancel: AbilityCancelled reaches the new client with the
    // next phase, nothing is spent, the global cooldown stays, and no heal lands. The new client's
    // next ability is refused for the global cooldown, not for a cast it cannot see, and once the
    // global cooldown ended its Mend casts.
    [Fact]
    public async Task AReconnectCancelsTheCast()
    {
        using var fixture = Fixture(sessions: true);
        var (caster, _) = Pair(fixture);
        var combatant = fixture.CombatantOf(caster);
        combatant.Health = 40;
        var session = caster.Context.Session!;
        var used = Use(fixture, caster, Mend, 0);
        AssertUsed(caster);
        RunTicks(fixture, 10);
        Assert.NotNull(combatant.Cast);

        var position = caster.Entity.Movement.State;
        fixture.GameService.OnConsume = (_, _) => Task.FromResult(
            Reconnect(fixture, session, position.PositionX, position.PositionZ, health: 40, mana: 100, itemStateRevision: 0));
        var (context, peer) = fixture.Connect(3);
        fixture.RequestJoin(context, peer, ReconnectTicket);
        await WaitUntilAsync(() => fixture.Core.Completions.Count == 1, "the reconnect's join");
        fixture.ProcessCompletions();
        Assert.Equal(caster.EntityId, JoinAccepted(peer).ControlledEntityId);
        Assert.Null(combatant.Cast);

        var rejoined = new CombatTickPlayer(context, peer, caster.Entity);
        fixture.SendAbilityIntent(rejoined, new RealtimeAbilityIntent(Guid.NewGuid(), Mend, 0));
        fixture.RunTick();

        var refused = rejoined.AbilityResults()[^1];
        Assert.Equal((false, RealtimeAbilityErrorCodes.GlobalCooldown), (refused.Succeeded, refused.Error?.Code));
        AssertHealCancelled(fixture, rejoined, caster.EntityId, used, fixture.ServerTick);
        Assert.Equal((uint?)(used + GlobalCooldown), combatant.AbilityCooldowns!.GlobalEndTick);
        RunTicks(fixture, (int)MendCast);
        Assert.Equal(40, combatant.Health);
        Assert.DoesNotContain(AllEvents(rejoined), value => value.Kind == RealtimeCombatEventKind.Healed);

        Use(fixture, rejoined, Mend, 0);
        AssertUsed(rejoined);
        Assert.NotNull(combatant.Cast);
    }

    // A heal makes no roll, so the random sequence of the damage after it is the one without it.
    [Fact]
    public void AHealDrawsNoRandomNumber()
    {
        var healing = new SequenceRoll(17, 26);
        int healedHealth;
        using (var fixture = Fixture(healing))
        {
            var (caster, target) = Pair(fixture, Wielded(Sword));
            fixture.CombatantOf(caster).Health = 50;
            Use(fixture, caster, Mend, 0);
            RunTicks(fixture, (int)MendCast);
            Assert.Empty(healing.Rolls);

            Use(fixture, caster, HeavyStrike, target.EntityId);
            AssertUsed(caster);
            healedHealth = fixture.CombatantOf(target).Health;
        }

        var striking = new SequenceRoll(17, 26);
        using (var fixture = Fixture(striking))
        {
            var (caster, target) = Pair(fixture, Wielded(Sword));
            Use(fixture, caster, HeavyStrike, target.EntityId);
            AssertUsed(caster);
            Assert.Equal(healedHealth, fixture.CombatantOf(target).Health);
        }

        Assert.NotEmpty(striking.Rolls);
        Assert.Equal(striking.Rolls, healing.Rolls);
    }

    // The caster of the pair is entity 1 and its target entity 2; returns who the Mend cast that
    // started lands on, after the setup named its target.
    private static ulong RecipientOf(Func<(CombatTickFixture Fixture, CombatTickPlayer Caster, CombatTickPlayer Target), ulong> setUp, bool peaceful)
    {
        using var fixture = Fixture(interestManager: NarrowInterest());
        var (caster, target) = Pair(fixture);
        if (peaceful)
        {
            MakePeaceful(fixture);
        }

        var targetEntityId = setUp((fixture, caster, target));
        var used = Use(fixture, caster, Mend, targetEntityId);
        AssertUsed(caster);
        var recipient = fixture.CombatantOf(caster).Cast!.Value.TargetEntityId;
        Assert.Equal(recipient, Assert.Single(EventsOfTick(caster, used), value => value.Kind == RealtimeCombatEventKind.AbilityStarted).TargetEntityId);
        return recipient == caster.EntityId ? 1ul : recipient == target.EntityId ? 2ul : recipient;
    }

    // On a peaceful Shard the caster heals its friend, whom the change then takes from the cast.
    private static void AssertFriendLost(Action<CombatTickFixture, CombatTickPlayer, CombatTickPlayer> lose)
    {
        using var fixture = Fixture(interestManager: NarrowInterest());
        var (caster, friend) = Pair(fixture);
        MakePeaceful(fixture);
        fixture.CombatantOf(friend).Health = 50;
        var used = Use(fixture, caster, Mend, friend.EntityId);
        RunTicks(fixture, 10);

        lose(fixture, caster, friend);
        fixture.RunTick();

        AssertHealCancelled(fixture, caster, friend.EntityId, used, cancelled: null);
        RunTicks(fixture, (int)MendCast);
        Assert.DoesNotContain(AllEvents(caster), value => value.Kind == RealtimeCombatEventKind.Healed);
    }

    // The friend moves to the far corner of the small test World, beyond the caster's narrow
    // interest. The interest index takes both new places, as a snapshot phase does, and the
    // caster's refresh then drops the friend.
    private static void LeaveTheView(CombatTickFixture fixture, CombatTickPlayer caster, CombatTickPlayer friend)
    {
        fixture.Teleport(caster, 0f, 0f, 0f);
        fixture.Teleport(friend, 12f, 12f, 0f);
        fixture.Core.Presence.TrackJoiningEntity(caster.Entity, isNewEntity: false);
        fixture.Core.Presence.TrackJoiningEntity(friend.Entity, isNewEntity: false);
        fixture.ShowWorldTo(caster);
        Assert.False(fixture.Core.Presence.IsVisibleTo(caster.Context.PeerId, friend.EntityId));
    }

    // An interest of 8 m, so a friend can leave the view inside the test World.
    private static SimulationInterestManager NarrowInterest()
    {
        return new SimulationInterestManager(new InterestManagementConfig(4f, 8f, 9f, 1, 4f, 5f, 6f, 7f));
    }

    private static void MakePeaceful(CombatTickFixture fixture)
    {
        fixture.ShardRules.Set(new ShardRuleSet("test", PlayerVersusPlayer: false));
    }

    // The heal's cast was cancelled, at the tick when one is given, naming its recipient: nothing was spent, no own
    // cooldown started, and nobody was healed.
    private static void AssertHealCancelled(CombatTickFixture fixture, CombatTickPlayer caster, ulong recipientEntityId, uint used, uint? cancelled)
    {
        var combatant = fixture.CombatantOf(caster);
        Assert.Null(combatant.Cast);
        var cancel = Assert.Single(Events(caster), value => value.Kind == RealtimeCombatEventKind.AbilityCancelled);
        Assert.Equal((0u, recipientEntityId, Mend), (cancel.Tick, cancel.TargetEntityId, cancel.AbilityId));
        if (cancelled is { } tick)
        {
            Assert.Contains(EventsOfTick(caster, tick), value => value.Kind == RealtimeCombatEventKind.AbilityCancelled);
        }

        Assert.DoesNotContain(Events(caster), value => value.Kind is RealtimeCombatEventKind.AbilityReleased or RealtimeCombatEventKind.Healed);
        Assert.Equal(100, combatant.Mana);
        Assert.False(combatant.AbilityCooldowns!.IsRunning(Mend, fixture.ServerTick));
        Assert.Empty(combatant.AbilityCooldowns.EndTicks);
        Assert.True(combatant.AbilityCooldowns.GlobalEndTick is null or 0 || combatant.AbilityCooldowns.GlobalEndTick == used + GlobalCooldown);
    }

    private static void AssertHealed(RealtimeCombatEvent healed, CombatTickPlayer caster, ulong recipientEntityId, int restored, int healthAfter)
    {
        Assert.Equal(
            (RealtimeCombatEventKind.Healed, caster.EntityId, recipientEntityId, 0u, restored, RealtimeCombatDamageType.Normal, healthAfter),
            (healed.Kind, healed.SourceEntityId, healed.TargetEntityId, healed.Tick, healed.Damage, healed.DamageType, healed.HealthAfter));
        Assert.Equal(
            (RealtimeCombatAttackStyle.Melee, RealtimeCombatAttackHand.MainHand, false, false, false, string.Empty),
            (healed.AttackStyle, healed.AttackHand, healed.Critical, healed.Blocked, healed.Dodged, healed.AbilityId));
    }
}
