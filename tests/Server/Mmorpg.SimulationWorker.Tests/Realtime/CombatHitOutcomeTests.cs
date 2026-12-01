using Mmorpg.GameProtocol;
using Mmorpg.GameSimulation;
using Mmorpg.SimulationWorker.Combat;
using Mmorpg.SimulationWorker.GameServiceApi;
using Mmorpg.SimulationWorker.Items;
using Mmorpg.SimulationWorker.WorldActors;
using Mmorpg.WorldData.Actors;
using Mmorpg.WorldData.Combat;
using Mmorpg.WorldData.Items;
using static Mmorpg.SimulationWorker.Tests.Realtime.LingeringBodyReconnectOrderTests;
using static Mmorpg.SimulationWorker.Tests.Realtime.RealtimeCombatTests;

namespace Mmorpg.SimulationWorker.Tests.Realtime;

// The stats of attacker and target in a real fight, tick by tick: Armor reduces a hit, a critical
// hit doubles it, a block takes three quarters off, and a dodge deals nothing; the Hit event
// carries the outcome with the damage and the health afterwards. An arrow keeps the strike it
// left with and meets the target's stats at the impact, and a Mob's bite meets the player's Armor.
// The chance rolls come from a script; every other roll takes its lowest value.
public sealed class CombatHitOutcomeTests
{
    private const string Plate = "test.plate";
    private const string ThinPlate = "test.thin_plate";
    private const string LightPlate = "test.light_plate";
    private const string Shield = "test.shield";
    private const string Boots = "test.boots";
    private const string Gloves = "test.gloves";
    private const string Bracer = "test.bracer";
    private const string Sword = "test.sword";

    // A bow arrow of 100 against Armor 100 hits for 80.
    [Fact]
    public void ArmorOnTheTargetReducesTheHit()
    {
        using var fixture = Fixture(new ScriptedChances(), damage: 100);
        var archer = fixture.Join(1, "Armor Archer", [.. ArcherEquipment(50)]);
        var target = fixture.Join(2, "Armored Target", Worn("body", Plate));
        fixture.ShowEveryoneToEveryone();

        var hit = FirstHit(fixture, archer, target);

        Assert.Equal((80, 20, false, false, false), Outcome(hit));
        Assert.Equal(20, fixture.CombatantOf(target).Health);
        Assert.Equal(archer.EntityId, fixture.CombatantOf(target).LastAttackerEntityId);
    }

    // Critical Chance 40 and a critical roll of 40: the arrow of 30 hits for 60.
    [Fact]
    public void ACriticalHitDoublesTheArrowAndSaysSo()
    {
        var chances = new ScriptedChances(40);
        using var fixture = Fixture(chances, damage: 30);
        var archer = fixture.Join(1, "Lucky Archer", [.. ArcherEquipment(50), Worn("hands", Gloves)]);
        var target = fixture.Join(2, "Unlucky Target");
        fixture.ShowEveryoneToEveryone();

        var hit = FirstHit(fixture, archer, target);

        Assert.Equal((60, 40, true, false, false), Outcome(hit));
        Assert.Equal(40, fixture.CombatantOf(target).Health);
        chances.AssertConsumed();
    }

    // Arrows of 2 to 4 roll after the bow and before the critical roll, which misses on 41: the
    // bow's 30 plus the arrow's lowest roll of 2 hits for 32.
    [Fact]
    public void AnArrowRollsItsOwnDamageBetweenTheBowAndTheCriticalRoll()
    {
        var chances = new ScriptedChances(41);
        using var fixture = Fixture(chances, damage: 30, arrowMinimum: 2, arrowMaximum: 4);
        var archer = fixture.Join(1, "Arrow Archer", [.. ArcherEquipment(50), Worn("hands", Gloves)]);
        var target = fixture.Join(2, "Arrow Target");
        fixture.ShowEveryoneToEveryone();

        var hit = FirstHit(fixture, archer, target);

        Assert.Equal((32, 68, false, false, false), Outcome(hit));
        Assert.Equal(new[] { (30, 30), (2, 4), (1, 100) }, chances.Calls);
        chances.AssertConsumed();
    }

    // A sword or a staff spends no arrow, so it makes no ammunition roll even with arrows of 2 to 4
    // equipped: every roll is the weapon's own.
    [Theory]
    [InlineData(CombatStyleIds.Melee)]
    [InlineData(CombatStyleIds.Magic)]
    public void AMeleeOrMagicAttackMakesNoAmmunitionRoll(string combatStyle)
    {
        var chances = new ScriptedChances();
        using var fixture = Fixture(chances, damage: 30, arrowMinimum: 2, arrowMaximum: 4);
        var arrows = ArcherEquipment(50)[1];
        SimulationEquippedItem[] equipment = combatStyle == CombatStyleIds.Melee
            ? [new SimulationEquippedItem("main_hand", Guid.NewGuid(), Sword, 1, 1), arrows]
            : [.. CasterEquipment(), arrows];
        var attacker = fixture.Join(1, "Arrowless Attacker", equipment);
        var target = fixture.Join(2, "Plain Target");
        fixture.ShowEveryoneToEveryone();

        var hit = FirstHit(fixture, attacker, target);

        Assert.Equal((30, 70, false, false, false), Outcome(hit));
        Assert.NotEmpty(chances.Calls);
        Assert.All(chances.Calls, call => Assert.Equal((30, 30), call));
    }

    // A Mob's bite spends no ammunition and makes no ammunition roll, also against a player who
    // carries arrows.
    [Fact]
    public void AMobsBiteMakesNoAmmunitionRoll()
    {
        var chances = new ScriptedChances();
        using var fixture = Fixture(chances, damage: 30, worldActors: WolfThatBites(20), arrowMinimum: 2, arrowMaximum: 4);
        var player = fixture.Join(1, "Quiver Hiker", [.. ArcherEquipment(50)]);
        fixture.ShowEveryoneToEveryone();
        var wolf = Wolf(fixture);

        RunUntil(
            fixture,
            () => Events(player, RealtimeCombatEventKind.Hit).Any(value => value.SourceEntityId == wolf.NetworkEntityId),
            "the wolf's bite",
            maximumTicks: 20 * fixture.TickRateHz);

        var bite = Events(player, RealtimeCombatEventKind.Hit).First(value => value.SourceEntityId == wolf.NetworkEntityId);
        Assert.Equal((20, 80, false, false, false), Outcome(bite));
        Assert.Contains((20, 20), chances.Calls);
        Assert.DoesNotContain((2, 4), chances.Calls);
    }

    // Block Chance 30 and a block roll of 30: the arrow of 100 loses three quarters.
    [Fact]
    public void ABlockedHitLosesThreeQuartersAndSaysSo()
    {
        var chances = new ScriptedChances(30);
        using var fixture = Fixture(chances, damage: 100);
        var archer = fixture.Join(1, "Blocked Archer", [.. ArcherEquipment(50)]);
        var target = fixture.Join(2, "Shield Bearer", Worn("off_hand", Shield));
        fixture.ShowEveryoneToEveryone();

        var hit = FirstHit(fixture, archer, target);

        Assert.Equal((25, 75, false, true, false), Outcome(hit));
        Assert.Equal(75, fixture.CombatantOf(target).Health);
        chances.AssertConsumed();
    }

    // Dodge Chance 10 and a dodge roll of 10: the arrow deals nothing and the target keeps its
    // health and names no attacker, while both sides enter combat. No block roll follows.
    [Fact]
    public void ADodgedHitDealsNothingButStartsTheFight()
    {
        var chances = new ScriptedChances(10);
        using var fixture = Fixture(chances, damage: 100);
        var archer = fixture.Join(1, "Missing Archer", [.. ArcherEquipment(50)]);
        var target = fixture.Join(2, "Nimble Target", Worn("feet", Boots), Worn("off_hand", Shield));
        fixture.ShowEveryoneToEveryone();

        var hit = FirstHit(fixture, archer, target);

        Assert.Equal((0, 100, false, false, true), Outcome(hit));
        var combatant = fixture.CombatantOf(target);
        Assert.Equal((100, 0ul), (combatant.Health, combatant.LastAttackerEntityId));
        Assert.True(combatant.InCombat);
        Assert.True(fixture.CombatantOf(archer).InCombat);
        Assert.Equal(new[] { (1, 100) }, chances.ChanceCalls);
        chances.AssertConsumed();
    }

    // The arrow leaves with the archer's Ranged Power and keeps it when the archer takes the bracer
    // off in flight; the target puts on Armor in flight and meets the arrow with it. 30 + 10 = 40
    // against Armor 40 is 32; without the bracer it would be 23, and without the Armor 40.
    [Fact]
    public void AnArrowKeepsItsStrikeInFlightAndMeetsTheTargetsStatsAtTheImpact()
    {
        using var fixture = Fixture(new ScriptedChances(), damage: 30);
        var archer = fixture.Join(1, "Changing Archer", [.. ArcherEquipment(50), Worn("hands", Bracer)]);
        var target = fixture.Join(2, "Changing Target");
        fixture.Teleport(target, 0f, 8f, 0f);
        fixture.ShowEveryoneToEveryone();
        fixture.SendCombatIntent(archer, RealtimeCombatIntent.CreateAttackTarget(Guid.NewGuid(), target.EntityId));
        RunUntil(fixture, () => Events(archer, RealtimeCombatEventKind.AttackReleased).Count > 0, "the arrow to leave");
        var released = Events(archer, RealtimeCombatEventKind.AttackReleased)[0];
        Assert.True(released.Tick > fixture.ServerTick + 1, "The arrow flies for more than one tick.");

        Commit(fixture, archer, 2, [.. ArcherEquipment(50)]);
        Commit(fixture, target, 2, Worn("body", ThinPlate));
        fixture.RunTick();
        Assert.Equal((0, 40), (fixture.CombatantOf(archer).Stats.RangedPower, fixture.CombatantOf(target).Stats.Armor));
        Assert.Empty(Events(target, RealtimeCombatEventKind.Hit));
        RunUntil(fixture, () => Events(target, RealtimeCombatEventKind.Hit).Count > 0, "the arrow to land");
        fixture.SendCombatIntent(archer, RealtimeCombatIntent.CreateClearTarget(Guid.NewGuid()));

        var hit = Events(target, RealtimeCombatEventKind.Hit)[0];
        Assert.Equal((32, 68, false, false, false), Outcome(hit));
        Assert.Equal(
            released.Tick,
            Batches(target).First(batch => batch.Events.Any(value => value.Kind == RealtimeCombatEventKind.Hit)).ServerTick);
    }

    // A wolf's bite of 20 against Armor 20 hits for 16.
    [Fact]
    public void AMobsBiteAgainstAnArmoredPlayerIsReduced()
    {
        using var fixture = Fixture(new ScriptedChances(), damage: 100, worldActors: WolfThatBites(20));
        var player = fixture.Join(1, "Armored Hiker", Worn("body", LightPlate));
        fixture.ShowEveryoneToEveryone();
        var wolf = Wolf(fixture);

        RunUntil(
            fixture,
            () => Events(player, RealtimeCombatEventKind.Hit).Any(value => value.SourceEntityId == wolf.NetworkEntityId),
            "the wolf's bite",
            maximumTicks: 20 * fixture.TickRateHz);

        var bite = Events(player, RealtimeCombatEventKind.Hit).First(value => value.SourceEntityId == wolf.NetworkEntityId);
        Assert.Equal((16, 84, false, false, false), Outcome(bite));
    }

    // A dodged attack deals, tags, and credits nothing, but it is an attack: an idle defensive wolf
    // that dodges the first arrow takes the archer as its target and fights back, untagged. The
    // next arrow that lands tags the wolf, and a dodge after it changes nothing. No Mob has a Dodge
    // Chance in content yet, so the test gives the wolf one.
    [Fact]
    public void ADodgedAttackStartsAFightWithADefensiveMob()
    {
        var chances = new ScriptedChances(10, 11, 10);
        using var fixture = Fixture(
            chances,
            damage: 1,
            worldActors: RealtimeMobAiTests.WolvesAt([6f], damage: 1, aggression: WorldActorAggressionIds.Defensive));
        var archer = fixture.Join(1, "Wolf Archer", [.. ArcherEquipment(50)]);
        fixture.ShowEveryoneToEveryone();
        var wolf = Wolf(fixture);
        Assert.True(fixture.Combat.TryGetCombatant(wolf.NetworkEntityId, out var mob));
        mob.ApplyStats(mob.Stats with { DodgeChance = 10 });

        // Long enough for the defensive wolf to think many times without picking a target.
        RunTicks(fixture, 3 * fixture.TickRateHz);
        Assert.Equal(0ul, mob.TargetEntityId);

        fixture.SendCombatIntent(archer, RealtimeCombatIntent.CreateAttackTarget(Guid.NewGuid(), wolf.NetworkEntityId));
        RunUntil(fixture, () => WolfHits(archer, wolf.NetworkEntityId).Count >= 1, "the first arrow on the wolf");

        Assert.Equal((0, mob.MaximumHealth, false, false, true), Outcome(WolfHits(archer, wolf.NetworkEntityId)[0]));
        Assert.Equal(mob.MaximumHealth, mob.Health);
        Assert.Equal(new[] { new KeyValuePair<ulong, long>(archer.EntityId, 0) }, mob.DamageLedger);
        Assert.Empty(mob.Contributors);
        Assert.Equal((0ul, 0ul), (mob.TagEntityId, mob.LastAttackerEntityId));
        Assert.True(mob.InCombat);
        Assert.True(fixture.CombatantOf(archer).InCombat);

        // The wolf fights back before the next arrow lands, with no damage taken and no tag.
        RunUntil(fixture, () => mob.TargetEntityId == archer.EntityId, "the wolf to fight back after its dodge");
        Assert.Single(WolfHits(archer, wolf.NetworkEntityId));
        Assert.Equal(0ul, mob.TagEntityId);
        Assert.Equal(0ul, archer.StatesOf(wolf.NetworkEntityId)[^1].TaggedByEntityId);

        RunUntil(fixture, () => WolfHits(archer, wolf.NetworkEntityId).Count >= 2, "the second arrow on the wolf");
        RunUntil(
            fixture,
            () => WolfHits(archer, wolf.NetworkEntityId).Count >= 3,
            "the third arrow on the wolf",
            maximumTicks: 10 * fixture.TickRateHz);
        fixture.SendCombatIntent(archer, RealtimeCombatIntent.CreateClearTarget(Guid.NewGuid()));
        var hits = WolfHits(archer, wolf.NetworkEntityId);
        Assert.Equal((1, mob.MaximumHealth - 1, false, false, false), Outcome(hits[1]));
        Assert.Equal((0, mob.MaximumHealth - 1, false, false, true), Outcome(hits[2]));
        Assert.Equal(new[] { new KeyValuePair<ulong, long>(archer.EntityId, 1) }, mob.DamageLedger);
        Assert.Equal((archer.EntityId, archer.EntityId), (mob.TagEntityId, mob.LastAttackerEntityId));
        chances.AssertConsumed();
    }

    // The stats of a Mob's combat profile reach its combatant: an arrow of 20 against the wolf's
    // Armor 20 hits for 16.
    [Fact]
    public void AMobWithArmorFromItsProfileTakesLessFromAHit()
    {
        using var fixture = Fixture(
            new ScriptedChances(),
            damage: 20,
            worldActors: WithWolfStats(
                RealtimeMobAiTests.WolvesAt([6f], damage: 1, aggression: WorldActorAggressionIds.Defensive),
                (GearStatIds.Armor, 20)));
        var archer = fixture.Join(1, "Armor Piercer", [.. ArcherEquipment(50)]);
        fixture.ShowEveryoneToEveryone();
        var wolf = Wolf(fixture);
        Assert.True(fixture.Combat.TryGetCombatant(wolf.NetworkEntityId, out var mob));
        Assert.Equal(CombatStats.ForMob(50) with { Armor = 20 }, mob.Stats);

        fixture.SendCombatIntent(archer, RealtimeCombatIntent.CreateAttackTarget(Guid.NewGuid(), wolf.NetworkEntityId));
        RunUntil(fixture, () => WolfHits(archer, wolf.NetworkEntityId).Count >= 1, "the arrow on the wolf");
        fixture.SendCombatIntent(archer, RealtimeCombatIntent.CreateClearTarget(Guid.NewGuid()));

        Assert.Equal((16, 34, false, false, false), Outcome(WolfHits(archer, wolf.NetworkEntityId)[0]));
        Assert.Equal(34, mob.Health);
    }

    // A wolf with Dodge Chance 10 from its profile dodges the arrow on a roll of 10. The dodge
    // deals, tags, and credits nothing, and the idle defensive wolf takes the archer as its target.
    [Fact]
    public void AMobWithDodgeChanceFromItsProfileDodges()
    {
        var chances = new ScriptedChances(10);
        using var fixture = Fixture(
            chances,
            damage: 20,
            worldActors: WithWolfStats(
                RealtimeMobAiTests.WolvesAt([6f], damage: 1, aggression: WorldActorAggressionIds.Defensive),
                (GearStatIds.DodgeChance, 10)));
        var archer = fixture.Join(1, "Dodged Archer", [.. ArcherEquipment(50)]);
        fixture.ShowEveryoneToEveryone();
        var wolf = Wolf(fixture);
        Assert.True(fixture.Combat.TryGetCombatant(wolf.NetworkEntityId, out var mob));
        Assert.Equal(10, mob.Stats.DodgeChance);

        fixture.SendCombatIntent(archer, RealtimeCombatIntent.CreateAttackTarget(Guid.NewGuid(), wolf.NetworkEntityId));
        RunUntil(fixture, () => WolfHits(archer, wolf.NetworkEntityId).Count >= 1, "the arrow on the wolf");
        fixture.SendCombatIntent(archer, RealtimeCombatIntent.CreateClearTarget(Guid.NewGuid()));
        RunUntil(fixture, () => mob.TargetEntityId == archer.EntityId, "the wolf to fight back after its dodge");

        Assert.Equal((0, 50, false, false, true), Outcome(WolfHits(archer, wolf.NetworkEntityId)[0]));
        Assert.Equal(50, mob.Health);
        Assert.Equal(new[] { new KeyValuePair<ulong, long>(archer.EntityId, 0) }, mob.DamageLedger);
        Assert.Equal((0ul, 0ul, archer.EntityId), (mob.TagEntityId, mob.LastAttackerEntityId, mob.TargetEntityId));
        chances.AssertConsumed();
    }

    // A wolf with Critical Chance 40 from its profile bites critically on a roll of 40: 20 becomes 40.
    [Fact]
    public void AMobWithCriticalChanceFromItsProfileBitesCritically()
    {
        var chances = new ScriptedChances(40);
        using var fixture = Fixture(
            chances,
            damage: 100,
            worldActors: WithWolfStats(WolfThatBites(20), (GearStatIds.CriticalChance, 40)));
        var player = fixture.Join(1, "Bitten Hiker");
        fixture.ShowEveryoneToEveryone();
        var wolf = Wolf(fixture);

        RunUntil(
            fixture,
            () => Events(player, RealtimeCombatEventKind.Hit).Any(value => value.SourceEntityId == wolf.NetworkEntityId),
            "the wolf's bite",
            maximumTicks: 20 * fixture.TickRateHz);

        var bite = Events(player, RealtimeCombatEventKind.Hit).First(value => value.SourceEntityId == wolf.NetworkEntityId);
        Assert.Equal((40, 60, true, false, false), Outcome(bite));
        chances.AssertConsumed();
    }

    // A wolf with Penetration 20 from its profile ignores the player's Armor 20: the bite of 20
    // hits for 20, where it would hit for 16 without.
    [Fact]
    public void AMobWithPenetrationFromItsProfileIgnoresThatMuchArmor()
    {
        using var fixture = Fixture(
            new ScriptedChances(),
            damage: 100,
            worldActors: WithWolfStats(WolfThatBites(20), (GearStatIds.Penetration, 20)));
        var player = fixture.Join(1, "Pierced Hiker", Worn("body", LightPlate));
        fixture.ShowEveryoneToEveryone();
        var wolf = Wolf(fixture);

        RunUntil(
            fixture,
            () => Events(player, RealtimeCombatEventKind.Hit).Any(value => value.SourceEntityId == wolf.NetworkEntityId),
            "the wolf's bite",
            maximumTicks: 20 * fixture.TickRateHz);

        var bite = Events(player, RealtimeCombatEventKind.Hit).First(value => value.SourceEntityId == wolf.NetworkEntityId);
        Assert.Equal((20, 80, false, false, false), Outcome(bite));
    }

    // The wolf's combat profile with these stats, as the compiler writes them.
    private static WorldActorRuntime WithWolfStats(WorldActorRuntime document, params (string StatId, int Value)[] stats)
    {
        var definition = document.Catalog.Actors.Single(actor => actor.Id == "mob.feral_wolf");
        var profile = document.Catalog.CombatProfiles.Single(value => value.Id == definition.CombatProfileId);
        profile.Stats = stats.Select(stat => new ItemStatValueEntry { StatId = stat.StatId, Value = stat.Value }).ToArray();
        return document;
    }

    private static IReadOnlyList<RealtimeCombatEvent> WolfHits(CombatTickPlayer archer, ulong wolfEntityId)
    {
        return Events(archer, RealtimeCombatEventKind.Hit).Where(value => value.TargetEntityId == wolfEntityId).ToArray();
    }

    // The bow, the staff, and the sword hit for the damage, and the arrows add 0 to 0 unless the
    // test gives them a range.
    private static CombatTickFixture Fixture(
        ScriptedChances chances,
        int damage,
        WorldActorRuntime? worldActors = null,
        int arrowMinimum = 0,
        int arrowMaximum = 0)
    {
        var catalog = TestCatalog(minimumDamage: damage, maximumDamage: damage, attackIntervalSeconds: 2f);
        var arrow = catalog.Definitions.Single(definition => definition.Category == ItemCategoryIds.Ammunition).Ammunition;
        (arrow.MinimumDamage, arrow.MaximumDamage) = (arrowMinimum, arrowMaximum);
        catalog.WeaponFamilies =
        [
            .. catalog.WeaponFamilies,
            new ItemWeaponFamilyEntry
            {
                Id = "sword",
                CombatStyle = CombatStyleIds.Melee,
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
                Weapon = new ItemWeaponEntry
                {
                    WeaponFamily = "sword",
                    DamageType = DamageTypeIds.Normal,
                    MinimumDamage = damage,
                    MaximumDamage = damage,
                    AttackIntervalSeconds = 2f,
                    Range = 2f,
                    ManaCost = 0
                }
            },
            Armor(Plate, (GearStatIds.Armor, 100)),
            Armor(ThinPlate, (GearStatIds.Armor, 40)),
            Armor(LightPlate, (GearStatIds.Armor, 20)),
            Armor(Shield, (GearStatIds.BlockChance, 30)),
            Armor(Boots, (GearStatIds.DodgeChance, 10)),
            Armor(Gloves, (GearStatIds.CriticalChance, 40)),
            // 50 Ranged Power over the bow's 60 ticks adds 10 to an arrow.
            Armor(Bracer, (GearStatIds.RangedPower, 50))
        ];
        return new CombatTickFixture(TestRules(), catalog, worldActors: worldActors, random: chances);
    }

    // The wolf next to the spawn bites for exactly the given damage.
    private static WorldActorRuntime WolfThatBites(int damage)
    {
        var document = WolfNextToTheSpawn(respawnSeconds: 30f);
        var definition = document.Catalog.Actors.Single(actor => actor.Id == "mob.feral_wolf");
        var profile = document.Catalog.CombatProfiles.Single(value => value.Id == definition.CombatProfileId);
        profile.MinimumDamage = damage;
        profile.MaximumDamage = damage;
        return document;
    }

    private static WorldActorRuntimeState Wolf(CombatTickFixture fixture)
    {
        return fixture.WorldActors!.ListActors().First(actor => actor.Definition.Id == "mob.feral_wolf");
    }

    private static ItemDefinition Armor(string id, params (string StatId, int Value)[] stats)
    {
        return new ItemDefinition
        {
            Id = id,
            Category = "armor",
            Stats = stats.Select(stat => new ItemStatValueEntry { StatId = stat.StatId, Value = stat.Value }).ToArray()
        };
    }

    private static SimulationEquippedItem Worn(string slot, string definitionId)
    {
        return new SimulationEquippedItem(slot, Guid.NewGuid(), definitionId, 1, 1);
    }

    // The attacker shoots once at the target; the first hit that the target's peer received.
    private static RealtimeCombatEvent FirstHit(CombatTickFixture fixture, CombatTickPlayer attacker, CombatTickPlayer target)
    {
        fixture.SendCombatIntent(attacker, RealtimeCombatIntent.CreateAttackTarget(Guid.NewGuid(), target.EntityId));
        RunUntil(fixture, () => Events(target, RealtimeCombatEventKind.Hit).Count > 0, "the first hit");
        fixture.SendCombatIntent(attacker, RealtimeCombatIntent.CreateClearTarget(Guid.NewGuid()));
        return Events(target, RealtimeCombatEventKind.Hit)[0];
    }

    private static (int Damage, int HealthAfter, bool Critical, bool Blocked, bool Dodged) Outcome(RealtimeCombatEvent hit)
    {
        return (hit.Damage, hit.HealthAfter, hit.Critical, hit.Blocked, hit.Dodged);
    }

    private static IReadOnlyList<RealtimeCombatEventBatch> Batches(CombatTickPlayer player)
    {
        return player.Received<RealtimeCombatEventBatch>(RealtimeMessageType.CombatEventBatch, RealtimeProtocol.TryDecodeCombatEventBatch);
    }

    private static IReadOnlyList<RealtimeCombatEvent> Events(CombatTickPlayer player, RealtimeCombatEventKind kind)
    {
        return Batches(player).SelectMany(batch => batch.Events).Where(value => value.Kind == kind).ToArray();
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

    // The chance rolls, 1 to 100, take the scripted values in order; every other roll, such as a
    // damage roll, takes its lowest value. Calls records the bounds of every roll in order.
    private sealed class ScriptedChances(params int[] chances) : ICombatRandom
    {
        private int index;

        public List<(int Minimum, int Maximum)> ChanceCalls { get; } = [];

        public List<(int Minimum, int Maximum)> Calls { get; } = [];

        public int NextInclusive(int minimum, int maximum)
        {
            Calls.Add((minimum, maximum));
            if (minimum != 1 || maximum != 100)
            {
                return minimum;
            }

            Assert.True(index < chances.Length, "An unexpected chance roll.");
            ChanceCalls.Add((minimum, maximum));
            return chances[index++];
        }

        public void AssertConsumed()
        {
            Assert.Equal(chances.Length, index);
        }
    }
}
