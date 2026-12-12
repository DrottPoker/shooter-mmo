using Mmorpg.GameProtocol;
using Mmorpg.GameSimulation;
using Mmorpg.SimulationWorker.Combat;
using Mmorpg.SimulationWorker.GameServiceApi;
using Mmorpg.SimulationWorker.Items;
using Mmorpg.SimulationWorker.Realtime;
using Mmorpg.Testing.Content;
using Mmorpg.WorldData.Abilities;
using Mmorpg.WorldData.Combat;
using Mmorpg.WorldData.Items;
using static Mmorpg.SimulationWorker.Tests.Realtime.LingeringBodyReconnectOrderTests;
using static Mmorpg.SimulationWorker.Tests.Realtime.RealtimeCombatTests;

namespace Mmorpg.SimulationWorker.Tests.Realtime;

// Abilities tick by tick: the worker checks an ability intent in its fixed order and answers it,
// and a used Heavy Strike deals its damage at once, starts its cooldowns, and leaves an attack in
// its windup on the same target as it was. The abilities are the real catalog's, compiled, with
// test abilities of other shapes beside them. At 30 ticks per second the global cooldown is 45
// ticks and Heavy Strike's own 360; a sword deals 10 to 20 every second with a reach of 2 m.
public sealed class AbilityTickTests
{
    private const string HeavyStrike = "ability.heavy_strike";
    private const string FireBolt = "ability.fire_bolt";
    private const string Mend = "ability.mend";
    private const string AimedShot = "ability.test_aimed_shot";
    private const string Jab = "ability.test_jab";
    private const string Drain = "ability.test_drain";
    private const string Cleave = "ability.test_cleave";
    private const string Sword = "test.sword";
    private const string Mail = "test.mail";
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
        var used = fixture.ServerTick;

        Use(fixture, caster, HeavyStrike, target.EntityId);
        Assert.Equal([(weaponRoll, 10, 20), (criticalRoll, 1, 100)], random.Rolls);
        fixture.RunTick();

        var result = Assert.Single(caster.AbilityResults());
        Assert.True(result.Succeeded);
        Assert.Equal(HeavyStrike, result.AbilityId);
        var events = caster.Received<RealtimeCombatEventBatch>(RealtimeMessageType.CombatEventBatch, RealtimeProtocol.TryDecodeCombatEventBatch)
            .SelectMany(batch => batch.Events)
            .Where(value => value.SourceEntityId == caster.EntityId)
            .ToArray();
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

    // Every check refuses with its own code, and a refused ability spends nothing.
    [Fact]
    public void AnUnknownAbilityIsRefused()
    {
        using var fixture = Fixture();
        var (caster, target) = Pair(fixture, Wielded(Sword));

        AssertRefused(fixture, caster, "ability.nothing", target.EntityId, RealtimeAbilityErrorCodes.Unknown);
    }

    // Fire Bolt has a cast time and Mend heals, which this slice does not use yet.
    [Theory]
    [InlineData(FireBolt)]
    [InlineData(Mend)]
    public void AbilitiesOfLaterSlicesAreNotAvailable(string abilityId)
    {
        using var fixture = Fixture();
        var (caster, target) = Pair(fixture, Wielded(Sword));

        AssertRefused(fixture, caster, abilityId, target.EntityId, RealtimeAbilityErrorCodes.NotAvailable);
    }

    [Fact]
    public void AnEquipmentChangeHoldsAbilitiesForTheLockout()
    {
        using var fixture = Fixture();
        var sword = Wielded(Sword);
        var (caster, target) = Pair(fixture, sword);
        Commit(fixture, caster, 2, sword, Wielded(Mail, BodySlot));
        fixture.RunTick();
        var lockoutEnd = fixture.CombatantOf(caster).LockoutEndTick;

        AssertRefused(fixture, caster, HeavyStrike, target.EntityId, RealtimeAbilityErrorCodes.EquipmentLockout);
        RunTicks(fixture, (int)(lockoutEnd - fixture.ServerTick));
        Use(fixture, caster, HeavyStrike, target.EntityId);
        AssertUsed(caster);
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
    // the bow's 10 to 18 and the arrow's 0 to 0.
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
        Use(stocked, archer, AimedShot, archerTarget.EntityId);

        // The ability's arrow is the only one so far: the bow's own shots begin in the next tick.
        AssertUsed(archer);
        Assert.True(stocked.PlayerCombat.TryGet(archer.Context.Session!.SimulationSessionId, out var session));
        Assert.Equal(1, session.PendingShots);
        Assert.Equal(90, stocked.CombatantOf(archerTarget).Health);
    }

    // The own cooldown ends at its exact tick; the global one ended long before.
    [Fact]
    public void AnAbilityWaitsForItsOwnCooldownToTheTick()
    {
        using var fixture = Fixture();
        var (caster, target) = Pair(fixture, Wielded(Sword));
        var used = fixture.ServerTick;
        Use(fixture, caster, HeavyStrike, target.EntityId);
        AssertUsed(caster);
        StopAttacking(fixture, caster);

        RunTicks(fixture, (int)HeavyStrikeCooldown - 1);
        AssertRefused(fixture, caster, HeavyStrike, target.EntityId, RealtimeAbilityErrorCodes.OnCooldown);
        fixture.RunTick();
        Assert.Equal(used + HeavyStrikeCooldown, fixture.ServerTick);
        Use(fixture, caster, HeavyStrike, target.EntityId);
        AssertUsed(caster);
    }

    // Jab has no cooldown of its own and obeys the global one, which ends at its exact tick.
    [Fact]
    public void AnAbilityWaitsForTheGlobalCooldownToTheTick()
    {
        using var fixture = Fixture();
        var (caster, target) = Pair(fixture, Wielded(Sword));
        Use(fixture, caster, HeavyStrike, target.EntityId);
        AssertUsed(caster);

        RunTicks(fixture, (int)GlobalCooldown - 1);
        AssertRefused(fixture, caster, Jab, target.EntityId, RealtimeAbilityErrorCodes.GlobalCooldown);
        fixture.RunTick();
        Use(fixture, caster, Jab, target.EntityId);
        AssertUsed(caster);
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

        // Tick 0 stands for "no lockout" and lies ahead of a tick this close to the wrap, so the
        // test puts the lockout's end where a long-past equipment change would have left it.
        fixture.CombatantOf(caster).LockoutEndTick = fixture.ServerTick;
        var used = fixture.ServerTick;
        Use(fixture, caster, HeavyStrike, target.EntityId);
        AssertUsed(caster);
        StopAttacking(fixture, caster);
        fixture.RunTick();

        var state = caster.AbilityStates()[^1];
        Assert.Equal(unchecked(used + GlobalCooldown), state.GlobalCooldownEndTick);
        Assert.Equal(
            [(HeavyStrike, unchecked(used + HeavyStrikeCooldown))],
            state.Cooldowns.Select(cooldown => (cooldown.AbilityId, cooldown.EndTick)));
        Assert.True(state.GlobalCooldownEndTick < used);

        RunTicks(fixture, (int)GlobalCooldown - 2);
        AssertRefused(fixture, caster, Jab, target.EntityId, RealtimeAbilityErrorCodes.GlobalCooldown);
        fixture.RunTick();
        Assert.Equal(unchecked(used + GlobalCooldown), fixture.ServerTick);
        Use(fixture, caster, Jab, target.EntityId);
        AssertUsed(caster);
        StopAttacking(fixture, caster);
        fixture.RunTick();

        RunTicks(fixture, (int)(HeavyStrikeCooldown - GlobalCooldown - 2));
        AssertRefused(fixture, caster, HeavyStrike, target.EntityId, RealtimeAbilityErrorCodes.OnCooldown);
        fixture.RunTick();
        Assert.Equal(unchecked(used + HeavyStrikeCooldown), fixture.ServerTick);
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
                new RealtimeMovementPath(1, [new RealtimeMovementPathWaypoint(position.PositionX + 1f, 0f, position.PositionZ)]))));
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

    // Heavy Strike on the target of an attack in its windup: the attack releases at its tick and
    // the swing timer stays, so the ability lands between the start and the release.
    [Fact]
    public void AnAbilityLeavesTheAttackInItsWindupOnTheSameTarget()
    {
        using var fixture = Fixture();
        var (caster, target) = Pair(fixture, Wielded(Sword));
        fixture.SendCombatIntent(caster, RealtimeCombatIntent.CreateAttackTarget(Guid.NewGuid(), target.EntityId));
        RunUntil(fixture, () => Events(caster).Any(value => value.Kind == RealtimeCombatEventKind.AttackStarted), "the attack's start");
        var start = fixture.ServerTick;
        var nextAttack = fixture.CombatantOf(caster).NextAttackTick;
        fixture.RunTick();

        Use(fixture, caster, HeavyStrike, target.EntityId);
        RunUntil(fixture, () => Events(caster).Any(value => value.Kind == RealtimeCombatEventKind.AttackReleased), "the attack's release");

        Assert.Equal(
            $"AttackStarted@{start + Windup} AbilityReleased@{start + 1} Hit AttackReleased@{start + Windup} Hit",
            Trace(Events(caster)));
        Assert.Equal(nextAttack, fixture.CombatantOf(caster).NextAttackTick);
    }

    // Heavy Strike on a new target takes it as the attack target, and the attacks on it begin.
    [Fact]
    public void AnAbilityOnANewTargetStartsTheAttacks()
    {
        using var fixture = Fixture();
        var (caster, target) = Pair(fixture, Wielded(Sword));

        Use(fixture, caster, HeavyStrike, target.EntityId);
        Assert.Equal(target.EntityId, fixture.CombatantOf(caster).TargetEntityId);
        fixture.RunTick();

        var started = Assert.Single(Events(caster), value => value.Kind == RealtimeCombatEventKind.AttackStarted);
        Assert.Equal(target.EntityId, started.TargetEntityId);
    }

    // The owner gets its ability state after the join, with no cooldown and a global cooldown
    // that is over, again after each use and each reconnect; a cooldown that ends sends nothing.
    [Fact]
    public void TheOwnerGetsItsAbilityStateOnJoinAndAfterEachChange()
    {
        using var fixture = Fixture();
        var (caster, target) = Pair(fixture, Wielded(Sword));
        var joined = Assert.Single(caster.AbilityStates());
        Assert.Equal((joined.ServerTick, 0), (joined.GlobalCooldownEndTick, joined.Cooldowns.Length));
        Assert.DoesNotContain(target.AbilityStates(), state => state.Cooldowns.Length > 0);

        var used = fixture.ServerTick;
        Use(fixture, caster, HeavyStrike, target.EntityId);
        AssertUsed(caster);
        StopAttacking(fixture, caster);
        fixture.RunTick();
        var afterUse = caster.AbilityStates()[^1];
        Assert.Equal(2, caster.AbilityStates().Count);
        Assert.Equal((used + 1, used + GlobalCooldown), (afterUse.ServerTick, afterUse.GlobalCooldownEndTick));
        Assert.Equal(
            [(HeavyStrike, used + HeavyStrikeCooldown)],
            afterUse.Cooldowns.Select(cooldown => (cooldown.AbilityId, cooldown.EndTick)));
        Assert.Single(target.AbilityStates());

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

    private static CombatTickFixture Fixture(ICombatRandom? random = null, uint startTick = 0)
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
            new ItemDefinition
            {
                Id = Mail,
                Category = "armor",
                Stats =
                [
                    new ItemStatValueEntry { StatId = GearStatIds.MeleePower, Value = 50 },
                    new ItemStatValueEntry { StatId = GearStatIds.CriticalChance, Value = 25 }
                ]
            }
        ];
        var fixture = new CombatTickFixture(
            TestRules(),
            catalog,
            random: random ?? new LowestRoll(),
            abilities: Abilities(),
            startTick: startTick);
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
            Ability(Cleave, CombatStyleIds.Melee, Requirement(families: ["axe"]), WeaponRange(), 0, 0f, true, false, Damage(0, 100))
        ];
        return catalog;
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
        AbilityEffectDefinition effect)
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
            Effects = [effect]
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

    private static void Use(CombatTickFixture fixture, CombatTickPlayer caster, string abilityId, ulong targetEntityId)
    {
        fixture.SendAbilityIntent(caster, new RealtimeAbilityIntent(Guid.NewGuid(), abilityId, targetEntityId));
    }

    private static void AssertUsed(CombatTickPlayer caster)
    {
        var result = caster.AbilityResults()[^1];
        Assert.True(result.Succeeded, result.Error?.Code);
    }

    // The caster drops its target, so its attacks stop and the target outlives a long test.
    private static void StopAttacking(CombatTickFixture fixture, CombatTickPlayer caster)
    {
        fixture.SendCombatIntent(caster, RealtimeCombatIntent.CreateClearTarget(Guid.NewGuid()));
    }

    // The ability is refused with the code, and neither the cooldowns nor the mana changed.
    private static void AssertRefused(CombatTickFixture fixture, CombatTickPlayer caster, string abilityId, ulong targetEntityId, string code)
    {
        var combatant = fixture.CombatantOf(caster);
        var mana = combatant.Mana;
        var global = combatant.AbilityCooldowns!.GlobalEndTick;
        var cooldowns = combatant.AbilityCooldowns.EndTicks.ToArray();

        Use(fixture, caster, abilityId, targetEntityId);

        var result = caster.AbilityResults()[^1];
        Assert.Equal((abilityId, false, code), (result.AbilityId, result.Succeeded, result.Error?.Code));
        Assert.Equal(mana, combatant.Mana);
        Assert.Equal(global, combatant.AbilityCooldowns.GlobalEndTick);
        Assert.Equal(cooldowns, combatant.AbilityCooldowns.EndTicks.ToArray());
        Assert.False(combatant.AbilityStateChanged);
    }

    private static SimulationEquippedItem Wielded(string definitionId, string slot = ItemEquipmentSlotIds.MainHand)
    {
        return new SimulationEquippedItem(slot, Guid.NewGuid(), definitionId, 1, 1);
    }

    // The caster's own events, as its peer received them, in order.
    private static IReadOnlyList<RealtimeCombatEvent> Events(CombatTickPlayer caster)
    {
        return caster.Received<RealtimeCombatEventBatch>(RealtimeMessageType.CombatEventBatch, RealtimeProtocol.TryDecodeCombatEventBatch)
            .SelectMany(batch => batch.Events)
            .Where(value => value.SourceEntityId == caster.EntityId)
            .ToArray();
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
