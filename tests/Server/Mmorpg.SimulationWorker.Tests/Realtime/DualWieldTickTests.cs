using Mmorpg.GameProtocol;
using Mmorpg.GameSimulation;
using Mmorpg.SimulationWorker.Combat;
using Mmorpg.SimulationWorker.GameServiceApi;
using Mmorpg.SimulationWorker.Items;
using Mmorpg.SimulationWorker.Realtime;
using Mmorpg.WorldData.Combat;
using Mmorpg.WorldData.Items;
using static Mmorpg.SimulationWorker.Tests.Realtime.LingeringBodyReconnectOrderTests;
using static Mmorpg.SimulationWorker.Tests.Realtime.RealtimeCombatTests;

namespace Mmorpg.SimulationWorker.Tests.Realtime;

// A dual wielder's fight tick by tick: each hand attacks on its own weapon's interval and one attack
// is in its windup at a time. When the attacking begins, or begins again after anything interrupted
// it, the main hand starts and the off hand falls in half its interval behind it. In a running
// rhythm the main hand goes first, unless the off hand has waited for longer. Every attack event
// names its hand, and a hit of the off hand deals half. At 30 ticks per second a sword winds up for
// 6 ticks, the quick sword attacks every 30 ticks and the slow sword every 36; the flicker blade
// winds up for 14 ticks and attacks every 15, one tick more than its windup.
public sealed class DualWieldTickTests
{
    private const string QuickSword = "test.quick_sword";
    private const string SlowSword = "test.slow_sword";
    private const string FlickerBlade = "test.flicker_blade";
    private const uint Windup = 6;
    private const uint FlickerWindup = 14;
    private const uint QuickInterval = 30;
    private const uint SlowInterval = 36;

    // Two swords of one speed alternate evenly: main, off half an interval later, main, off.
    // The hits of the off hand deal half and, as every hit, name the main hand.
    [Fact]
    public void TwoSwordsOfOneSpeedAlternateEvenly()
    {
        using var fixture = Fixture();
        var (attacker, target) = Fight(fixture, Wielded(QuickSword), Wielded(QuickSword, ItemEquipmentSlotIds.OffHand));

        RunUntil(fixture, () => Started(attacker).Count >= 4, "four attacks");

        var starts = Started(attacker);
        var first = starts[0].Start;
        Assert.Equal(
            new[]
            {
                (RealtimeCombatAttackHand.MainHand, 0u),
                (RealtimeCombatAttackHand.OffHand, QuickInterval / 2),
                (RealtimeCombatAttackHand.MainHand, QuickInterval),
                (RealtimeCombatAttackHand.OffHand, QuickInterval + (QuickInterval / 2))
            },
            starts.Take(4).Select(start => (start.Hand, start.Start - first)));
        Assert.All(starts, start => Assert.Equal(RealtimeCombatAttackStyle.Melee, start.Style));

        RunUntil(fixture, () => Hits(attacker, target).Count >= 3, "three hits");
        var released = Events(attacker, RealtimeCombatEventKind.AttackReleased).Take(3).Select(value => value.AttackHand);
        Assert.Equal([RealtimeCombatAttackHand.MainHand, RealtimeCombatAttackHand.OffHand, RealtimeCombatAttackHand.MainHand], released);
        var hits = Hits(attacker, target).Take(3).ToArray();
        Assert.Equal([4, 2, 4], hits.Select(hit => hit.Damage));
        Assert.All(hits, hit => Assert.Equal(RealtimeCombatAttackHand.MainHand, hit.AttackHand));
        Assert.Empty(Events(attacker, RealtimeCombatEventKind.AttackCancelled));
    }

    // A slow main hand and a quick off hand in an uninterrupted fight: the off hand that comes due
    // in the main hand's windup starts on the tick after the release, with no stagger, and its next
    // attack is one interval after that start.
    [Fact]
    public void AnOffHandDueInTheMainWindupStartsAfterTheReleaseWithoutAStagger()
    {
        using var fixture = Fixture();
        var (attacker, _) = Fight(fixture, Wielded(SlowSword), Wielded(QuickSword, ItemEquipmentSlotIds.OffHand));

        RunUntil(fixture, () => Started(attacker).Count(start => start.Hand == RealtimeCombatAttackHand.OffHand) >= 3, "three off-hand attacks");

        // Main 0, off 15, main 36, off 45, main 72; the off hand is due at 75, in the main windup
        // of 72 to 78, so it starts at 79 and is due next at 109.
        var starts = Started(attacker);
        var first = starts[0].Start;
        Assert.Equal(
            new[]
            {
                (RealtimeCombatAttackHand.MainHand, 0u),
                (RealtimeCombatAttackHand.OffHand, 15u),
                (RealtimeCombatAttackHand.MainHand, SlowInterval),
                (RealtimeCombatAttackHand.OffHand, 15u + QuickInterval),
                (RealtimeCombatAttackHand.MainHand, 2 * SlowInterval),
                (RealtimeCombatAttackHand.OffHand, (2 * SlowInterval) + Windup + 1)
            },
            starts.Take(6).Select(start => (start.Hand, start.Start - first)));
        Assert.Equal(first + (2 * SlowInterval) + Windup + 1 + QuickInterval, fixture.CombatantOf(attacker).OffHandNextAttackTick);
    }

    // Both hands came due while the target was out of reach, the off hand 5 ticks ago: when the
    // target is back the main hand starts, and the off hand falls in half an interval behind it
    // instead of following right after the release.
    [Fact]
    public void WhenTheTargetIsBackTheOffHandFallsInHalfAnIntervalBehind()
    {
        using var fixture = Fixture();
        var (attacker, target) = Fight(fixture, Wielded(QuickSword), Wielded(QuickSword, ItemEquipmentSlotIds.OffHand));
        RunUntil(fixture, () => Events(attacker, RealtimeCombatEventKind.AttackReleased).Count >= 2, "both hands released");
        var first = Started(attacker)[0].Start;
        var offHandDue = fixture.CombatantOf(attacker).OffHandNextAttackTick;
        Assert.Equal(first + QuickInterval + (QuickInterval / 2), offHandDue);

        // The target steps out of reach until 5 ticks after the off hand came due.
        fixture.Teleport(target, 0f, 7f, 0f);
        RunToTick(fixture, offHandDue + 5);

        Assert.Equal(2, Started(attacker).Count);
        fixture.Teleport(target, 0f, -1f, 0f);
        RunUntil(fixture, () => Started(attacker).Count >= 4, "both hands again");

        var main = Started(attacker)[2];
        var offHand = Started(attacker)[3];
        Assert.Equal(RealtimeCombatAttackHand.MainHand, main.Hand);
        Assert.True(main.Start > offHandDue);
        Assert.Equal((RealtimeCombatAttackHand.OffHand, main.Start + (QuickInterval / 2)), (offHand.Hand, offHand.Start));
    }

    // A step in the off hand's windup cancels that attack and names the off hand. Its timer goes
    // back to the attack's start; the main hand's timer stays as it was.
    [Fact]
    public void AStepInTheOffHandWindupCancelsOnlyTheOffHand()
    {
        using var fixture = Fixture();
        var (attacker, _) = Fight(fixture, Wielded(QuickSword), Wielded(QuickSword, ItemEquipmentSlotIds.OffHand));
        RunUntil(fixture, () => Started(attacker).Count >= 2, "the off hand's attack");
        var offHandStart = Started(attacker)[1].Start;
        Assert.Equal(RealtimeCombatAttackHand.OffHand, Started(attacker)[1].Hand);
        var combatant = fixture.CombatantOf(attacker);
        var mainHandDue = combatant.NextAttackTick;

        var position = attacker.Entity.Movement.State;
        Assert.Equal(
            MovementInputAcceptance.Accepted,
            attacker.Entity.Movement.AcceptInputs(new RealtimeMovementInputBatch(
                [new RealtimeMovementInput(1, 1, 1)],
                new RealtimeMovementPath(1, [new RealtimeMovementPathWaypoint(position.PositionX + 1f, 0f, position.PositionZ)]))));
        RunUntil(fixture, () => Events(attacker, RealtimeCombatEventKind.AttackCancelled).Count > 0, "the cancel", maximumTicks: (int)Windup);

        var cancelled = Assert.Single(Events(attacker, RealtimeCombatEventKind.AttackCancelled));
        Assert.Equal(
            (RealtimeCombatAttackHand.OffHand, RealtimeCombatAttackStyle.Melee, 0u),
            (cancelled.AttackHand, cancelled.AttackStyle, cancelled.Tick));
        Assert.Equal(mainHandDue, combatant.NextAttackTick);
        Assert.Equal(offHandStart, combatant.OffHandNextAttackTick);
        Assert.Single(Events(attacker, RealtimeCombatEventKind.AttackReleased));
    }

    // An equipment change holds both hands for the lockout: the main hand's windup ends, neither
    // hand starts while it lasts, and the main hand goes first after it. The off hand came due
    // within the lockout, and it falls in half an interval behind the main hand's new start.
    [Fact]
    public void AfterTheEquipmentLockoutTheOffHandFallsInHalfAnIntervalBehind()
    {
        using var fixture = Fixture();
        var mainHand = Wielded(QuickSword);
        var (attacker, _) = Fight(fixture, mainHand, Wielded(QuickSword, ItemEquipmentSlotIds.OffHand));
        RunUntil(fixture, () => Started(attacker).Count >= 1, "the main hand's attack");

        // Another sword goes into the off hand in the main hand's windup.
        Commit(fixture, attacker, 2, mainHand, Wielded(QuickSword, ItemEquipmentSlotIds.OffHand));
        fixture.RunTick();
        var lockoutEnd = fixture.CombatantOf(attacker).LockoutEndTick!.Value;
        var cancelled = Assert.Single(Events(attacker, RealtimeCombatEventKind.AttackCancelled));
        Assert.Equal(RealtimeCombatAttackHand.MainHand, cancelled.AttackHand);
        RunToTick(fixture, lockoutEnd - 1);

        Assert.Single(Started(attacker));
        RunUntil(fixture, () => Started(attacker).Count >= 3, "both hands after the lockout");
        var main = Started(attacker)[1];
        var offHand = Started(attacker)[2];
        Assert.Equal(RealtimeCombatAttackHand.MainHand, main.Hand);
        Assert.Equal(lockoutEnd, main.Start);
        Assert.Equal((RealtimeCombatAttackHand.OffHand, main.Start + (QuickInterval / 2)), (offHand.Hand, offHand.Start));
    }

    // A step in the main hand's windup cancels it, and the player walks until both hands are due.
    // When the player stands again the main hand starts at once, the off hand falls in half an
    // interval behind it instead of following the release, and the even rhythm holds.
    [Fact]
    public void AfterAStepInTheMainWindupTheHandsAlternateEvenlyAgain()
    {
        using var fixture = Fixture();
        var (attacker, _) = Fight(fixture, Wielded(QuickSword), Wielded(QuickSword, ItemEquipmentSlotIds.OffHand));
        RunUntil(fixture, () => Started(attacker).Count >= 3, "the second main-hand attack");
        var first = Started(attacker)[0].Start;

        WalkUntil(fixture, attacker, first + 50);
        RunUntil(fixture, () => Started(attacker).Count >= 9, "six attacks after the walk");

        var cancelled = Assert.Single(Events(attacker, RealtimeCombatEventKind.AttackCancelled));
        Assert.Equal(RealtimeCombatAttackHand.MainHand, cancelled.AttackHand);
        Assert.Equal(
            "M0 O15 M30 M51 O66 M81 O96 M111 O126",
            Trace(Started(attacker), first));
    }

    // A step in the off hand's windup cancels it, and the player stands again before the main
    // hand is due: the off hand starts at once, and the main hand falls in half its interval
    // behind it, so the hands alternate evenly again.
    [Fact]
    public void AfterAStepInTheOffHandWindupTheOffHandStartsAtOnceAndTheHandsAlternate()
    {
        using var fixture = Fixture();
        var (attacker, _) = Fight(fixture, Wielded(QuickSword), Wielded(QuickSword, ItemEquipmentSlotIds.OffHand));
        RunUntil(fixture, () => Started(attacker).Count >= 2, "the off hand's attack");
        var first = Started(attacker)[0].Start;

        WalkUntil(fixture, attacker, first + 20);
        RunUntil(fixture, () => Started(attacker).Count >= 9, "seven attacks after the walk");

        var cancelled = Assert.Single(Events(attacker, RealtimeCombatEventKind.AttackCancelled));
        Assert.Equal(RealtimeCombatAttackHand.OffHand, cancelled.AttackHand);
        Assert.Equal(
            "M0 O15 O21 M36 O51 M66 O81 M96 O111",
            Trace(Started(attacker), first));
        AssertHandsAlternate(Started(attacker).Skip(2));
    }

    // The same, but the walk lasts past the main hand's timer: when the player stands again both
    // hands are due, the main hand goes first, and the off hand falls in half an interval behind
    // it, although it was due for longer.
    [Fact]
    public void AfterALongWalkInTheOffHandWindupTheMainHandGoesFirst()
    {
        using var fixture = Fixture();
        var (attacker, _) = Fight(fixture, Wielded(QuickSword), Wielded(QuickSword, ItemEquipmentSlotIds.OffHand));
        RunUntil(fixture, () => Started(attacker).Count >= 2, "the off hand's attack");
        var first = Started(attacker)[0].Start;

        WalkUntil(fixture, attacker, first + 40);
        RunUntil(fixture, () => Started(attacker).Count >= 6, "four attacks after the walk");

        Assert.Equal(RealtimeCombatAttackHand.OffHand, Assert.Single(Events(attacker, RealtimeCombatEventKind.AttackCancelled)).AttackHand);
        Assert.Equal("M0 O15 M41 O56 M71 O86", Trace(Started(attacker), first));
    }

    // A main hand whose interval is one tick more than its windup is due again on the tick after
    // each release. The off hand that waited for it goes before the main hand attacks again, so it
    // keeps attacking.
    [Fact]
    public void AQuickMainHandNeverStarvesTheOffHand()
    {
        using var fixture = Fixture();
        var (attacker, _) = Fight(fixture, Wielded(FlickerBlade), Wielded(QuickSword, ItemEquipmentSlotIds.OffHand));

        RunTicks(fixture, 4 * fixture.TickRateHz);

        var starts = Started(attacker, FlickerWindup);
        Assert.Equal(
            "M0 M15 O30 M37 M52 O67 M74 M89 O104 M111",
            Trace(starts.Take(10), starts[0].Start));
        Assert.True(starts.Count(start => start.Hand == RealtimeCombatAttackHand.OffHand) >= 3);
    }

    // A new target in the main hand's windup cancels it. The main hand starts at once on the new
    // target, and the off hand falls in half an interval behind it instead of striking at its
    // own timer right after the release.
    [Fact]
    public void ANewTargetStaggersTheOffHandAgain()
    {
        using var fixture = Fixture();
        var (attacker, target) = Fight(fixture, Wielded(QuickSword), Wielded(QuickSword, ItemEquipmentSlotIds.OffHand));
        var second = fixture.Join(3, "Second Target");
        fixture.ShowEveryoneToEveryone();
        RunUntil(fixture, () => Started(attacker).Count >= 3, "the second main-hand attack");
        RunTicks(fixture, (int)Windup - 1);
        Assert.Equal(3, Started(attacker).Count);

        fixture.SendCombatIntent(attacker, RealtimeCombatIntent.CreateAttackTarget(Guid.NewGuid(), second.EntityId));
        RunUntil(fixture, () => Started(attacker).Count >= 7, "four attacks on the new target");

        var first = Started(attacker)[0].Start;
        Assert.Equal("M0 O15 M30 M36 O51 M66 O81", Trace(Started(attacker), first));
        var cancelled = Assert.Single(Events(attacker, RealtimeCombatEventKind.AttackCancelled));
        Assert.Equal((RealtimeCombatAttackHand.MainHand, target.EntityId), (cancelled.AttackHand, cancelled.TargetEntityId));
        Assert.All(
            Events(attacker, RealtimeCombatEventKind.AttackStarted).Skip(3),
            started => Assert.Equal(second.EntityId, started.TargetEntityId));
    }

    // Once the off-hand sword is unequipped only the main hand attacks, at its own interval.
    [Fact]
    public void RemovingTheOffHandSwordStopsItsAttacks()
    {
        using var fixture = Fixture();
        var mainHand = Wielded(QuickSword);
        var (attacker, target) = Fight(fixture, mainHand, Wielded(QuickSword, ItemEquipmentSlotIds.OffHand));
        RunUntil(fixture, () => Events(attacker, RealtimeCombatEventKind.AttackReleased).Count >= 2, "both hands released");

        Commit(fixture, attacker, 2, mainHand);
        var before = Started(attacker).Count;
        RunUntil(fixture, () => Started(attacker).Count >= before + 3, "three more attacks");

        var after = Started(attacker).Skip(before).ToArray();
        Assert.All(after, start => Assert.Equal(RealtimeCombatAttackHand.MainHand, start.Hand));
        Assert.Equal([QuickInterval, QuickInterval], after.Zip(after.Skip(1), (a, b) => b.Start - a.Start));
        Assert.All(Hits(attacker, target).Skip(2), hit => Assert.Equal(4, hit.Damage));
    }

    // A single sword attacks with the main hand alone, every interval, for its full damage.
    [Fact]
    public void ASingleSwordAttacksAsBefore()
    {
        using var fixture = Fixture();
        var (attacker, target) = Fight(fixture, Wielded(QuickSword));

        RunUntil(fixture, () => Hits(attacker, target).Count >= 3, "three hits");

        var starts = Started(attacker);
        Assert.All(starts, start => Assert.Equal(RealtimeCombatAttackHand.MainHand, start.Hand));
        Assert.Equal([QuickInterval, QuickInterval], starts.Take(3).Zip(starts.Skip(1).Take(2), (a, b) => b.Start - a.Start));
        Assert.All(Hits(attacker, target), hit => Assert.Equal(4, hit.Damage));
        Assert.All(
            Events(attacker, RealtimeCombatEventKind.AttackReleased),
            released => Assert.Equal(RealtimeCombatAttackHand.MainHand, released.AttackHand));
        // The off hand's timer stays where the join a second into the World put it.
        Assert.Equal((uint)fixture.TickRateHz, fixture.CombatantOf(attacker).OffHandNextAttackTick);
    }

    // TestCatalog with a Melee family that winds up for 0.2 s and two one-handed swords of 4
    // damage that fit both hands, one every 1.2 s and one every second, and a Melee family that
    // winds up for 0.46 s with a blade at the shortest interval the compiler accepts, 0.5 s.
    private static CombatTickFixture Fixture()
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
                Id = "flicker",
                CombatStyle = CombatStyleIds.Melee,
                AmmunitionFamily = string.Empty,
                ProjectileSpeed = 0f,
                WindupSeconds = 0.46f
            }
        ];
        catalog.Definitions =
        [
            .. catalog.Definitions,
            Sword(QuickSword, 1f),
            Sword(SlowSword, 1.2f),
            Sword(FlickerBlade, CombatContentRules.MinimumAttackIntervalSeconds, "flicker")
        ];
        var fixture = new CombatTickFixture(TestRules(), catalog, random: new LowestRoll());
        Assert.Equal(30, fixture.TickRateHz);
        return fixture;
    }

    private static ItemDefinition Sword(string id, float attackIntervalSeconds, string family = "sword")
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
                MinimumDamage = 4,
                MaximumDamage = 4,
                AttackIntervalSeconds = attackIntervalSeconds,
                Range = 2f,
                ManaCost = 0
            }
        };
    }

    // The attacker with the given weapons and a bare target at the same spot. The loop runs for a
    // second first, so the tick counts are those of a World that already ran.
    private static (CombatTickPlayer Attacker, CombatTickPlayer Target) Fight(CombatTickFixture fixture, params SimulationEquippedItem[] weapons)
    {
        RunTicks(fixture, fixture.TickRateHz);
        var attacker = fixture.Join(1, "Dual Wielder", weapons);
        var target = fixture.Join(2, "Training Target");
        fixture.ShowEveryoneToEveryone();
        fixture.SendCombatIntent(attacker, RealtimeCombatIntent.CreateAttackTarget(Guid.NewGuid(), target.EntityId));
        return (attacker, target);
    }

    private static void RunToTick(CombatTickFixture fixture, uint tick)
    {
        Assert.True(CombatTicks.IsReached(tick, fixture.ServerTick));
        RunTicks(fixture, (int)(tick - fixture.ServerTick));
        Assert.Equal(tick, fixture.ServerTick);
    }

    private static SimulationEquippedItem Wielded(string definitionId, string slot = ItemEquipmentSlotIds.MainHand)
    {
        return new SimulationEquippedItem(slot, Guid.NewGuid(), definitionId, 1, 1);
    }

    // The attacker's starts in order, each with its hand and the tick its windup began. The off
    // hand always holds a sword.
    private static IReadOnlyList<(RealtimeCombatAttackHand Hand, uint Start, RealtimeCombatAttackStyle Style)> Started(
        CombatTickPlayer attacker,
        uint mainHandWindup = Windup)
    {
        return Events(attacker, RealtimeCombatEventKind.AttackStarted)
            .Select(value => (
                value.AttackHand,
                value.Tick - (value.AttackHand == RealtimeCombatAttackHand.OffHand ? Windup : mainHandWindup),
                value.AttackStyle))
            .ToArray();
    }

    // The starts as "M0 O15 M30": the hand and the tick after the given one.
    private static string Trace(IEnumerable<(RealtimeCombatAttackHand Hand, uint Start, RealtimeCombatAttackStyle Style)> starts, uint from)
    {
        return string.Join(
            " ",
            starts.Select(start => (start.Hand == RealtimeCombatAttackHand.OffHand ? "O" : "M") + (start.Start - from).ToString(System.Globalization.CultureInfo.InvariantCulture)));
    }

    private static void AssertHandsAlternate(IEnumerable<(RealtimeCombatAttackHand Hand, uint Start, RealtimeCombatAttackStyle Style)> starts)
    {
        var hands = starts.Select(start => start.Hand).ToArray();
        Assert.All(hands.Zip(hands.Skip(1)), pair => Assert.NotEqual(pair.First, pair.Second));
    }

    // The attacker starts a step at once and stands still again at its spot on the given tick,
    // so the next tick finds it ready.
    private static void WalkUntil(CombatTickFixture fixture, CombatTickPlayer attacker, uint standingTick)
    {
        var position = attacker.Entity.Movement.State;
        Assert.Equal(
            MovementInputAcceptance.Accepted,
            attacker.Entity.Movement.AcceptInputs(new RealtimeMovementInputBatch(
                [new RealtimeMovementInput(1, 1, 1)],
                new RealtimeMovementPath(1, [new RealtimeMovementPathWaypoint(position.PositionX + 1f, 0f, position.PositionZ)]))));
        RunToTick(fixture, standingTick);
        fixture.Teleport(attacker, position.PositionX, position.PositionZ, 0f);
    }

    private static IReadOnlyList<RealtimeCombatEvent> Hits(CombatTickPlayer attacker, CombatTickPlayer target)
    {
        return Events(attacker, RealtimeCombatEventKind.Hit).Where(value => value.TargetEntityId == target.EntityId).ToArray();
    }

    // The attacker's own events of the kind, as its peer received them.
    private static IReadOnlyList<RealtimeCombatEvent> Events(CombatTickPlayer attacker, RealtimeCombatEventKind kind)
    {
        return attacker.Received<RealtimeCombatEventBatch>(RealtimeMessageType.CombatEventBatch, RealtimeProtocol.TryDecodeCombatEventBatch)
            .SelectMany(batch => batch.Events)
            .Where(value => value.Kind == kind && value.SourceEntityId == attacker.EntityId)
            .ToArray();
    }

    // GameService commits a new item state for the player, as an equip or unequip answer does.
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
}
