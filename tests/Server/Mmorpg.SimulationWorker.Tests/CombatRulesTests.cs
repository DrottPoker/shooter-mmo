using System.Text.Json;
using Mmorpg.GameSimulation;
using Mmorpg.SimulationWorker.Combat;
using Mmorpg.SimulationWorker.Config;
using Mmorpg.SimulationWorker.GameServiceApi;
using Mmorpg.SimulationWorker.Items;
using Mmorpg.Testing;
using Mmorpg.Testing.Content;
using Mmorpg.WorldData.Actors;
using Mmorpg.WorldData.Combat;
using Mmorpg.WorldData.Items;

namespace Mmorpg.SimulationWorker.Tests;

public sealed class CombatRulesTests
{
    private static string ContentRulesPath => Path.Combine(RepositoryPaths.Content, "combat", "combat-rules.json");

    [Fact]
    public void TheCheckedInRulesLoadAndReachTheWorkerOutput()
    {
        var content = CombatRulesLoader.Load(ContentRulesPath);
        var output = CombatRulesLoader.Load(Path.Combine(AppContext.BaseDirectory, SimulationWorkerConfig.DefaultCombatRulesPath));

        Assert.Equal(5f, content.RespawnDelaySeconds);
        Assert.Equal(5f, content.CombatTimeoutSeconds);
        Assert.Equal(1, content.HealthRegenerationPerSecond);
        Assert.Equal(1, content.ManaRegenerationPerSecond);
        Assert.Equal(1f, content.EquipmentLockoutSeconds);
        Assert.Equal(0.8f, content.AttackGlobalCooldownSeconds);
        Assert.Equal(5f, content.AmmunitionBatchIntervalSeconds);
        Assert.Equal(100f, content.KillCreditRangeMeters);
        Assert.Equal(content.KillCreditRangeMeters, output.KillCreditRangeMeters);
        Assert.True(content.TryGetRuleSet("mvp-open-risk", out var openRisk));
        Assert.True(openRisk.PlayerVersusPlayer);
        Assert.Equal(content.RuleSets, output.RuleSets);
    }

    // The blows of a dual wielder come half an interval apart, and each holds the abilities for the
    // global cooldown of an attack, so one as long as that would leave no room for an ability.
    [Fact]
    public void EveryPairOfWeaponsLeavesRoomForAnAbilityBetweenTwoBlows()
    {
        var cooldown = CombatRulesLoader.Load(ContentRulesPath).AttackGlobalCooldownSeconds;
        var weapons = ItemCatalogTestData.Compile().Definitions
            .Where(definition => definition.Weapon is not null
                && definition.EquipmentSlots.Contains(ItemEquipmentSlotIds.OffHand))
            .ToArray();

        Assert.NotEmpty(weapons);
        Assert.All(weapons, weapon => Assert.True(cooldown < weapon.Weapon.AttackIntervalSeconds / 2f, weapon.Id));
    }

    // GameService names each Shard's rule set, and the worker stops on one it cannot enforce.
    [Fact]
    public void EveryConfiguredShardRuleSetIsDefined()
    {
        var rules = CombatRulesLoader.Load(ContentRulesPath);
        using var settings = JsonDocument.Parse(File.ReadAllText(Path.Combine(
            RepositoryPaths.Root,
            "src",
            "Server",
            "GameService",
            "Config",
            "appsettings.json")));
        var shards = settings.RootElement
            .GetProperty("Simulation")
            .GetProperty("Topology")
            .GetProperty("Shards")
            .EnumerateArray()
            .Select(shard => shard.GetProperty("RuleSet").GetString()!)
            .ToArray();

        Assert.NotEmpty(shards);
        Assert.All(shards, ruleSet => Assert.True(rules.TryGetRuleSet(ruleSet, out _), ruleSet));
    }

    [Theory]
    [InlineData("""{"formatVersion":3,"player":{"maximumHealth":100,"maximumMana":100,"respawnDelaySeconds":5,"combatTimeoutSeconds":5,"healthRegenerationPerSecond":1,"manaRegenerationPerSecond":1,"equipmentLockoutSeconds":1,"attackGlobalCooldownSeconds":0.8},"ammunition":{"batchIntervalSeconds":5},"mobs":{"killCreditRangeMeters":100},"ruleSets":[{"id":"a","playerVersusPlayer":true}]}""")]
    [InlineData("""{"formatVersion":3,"player":{"respawnDelaySeconds":5,"combatTimeoutSeconds":5,"healthRegenerationPerSecond":1,"manaRegenerationPerSecond":1,"equipmentLockoutSeconds":1,"attackGlobalCooldownSeconds":0.8},"ammunition":{"batchIntervalSeconds":5},"mobs":{"killCreditRangeMeters":100},"ruleSets":[{"id":"a","playerVersusPlayer":true}]}""")]
    [InlineData("""{"formatVersion":8,"player":{"respawnDelaySeconds":5,"combatTimeoutSeconds":5,"healthRegenerationPerSecond":1,"manaRegenerationPerSecond":1,"equipmentLockoutSeconds":1,"attackGlobalCooldownSeconds":0.8},"ammunition":{"batchIntervalSeconds":5},"mobs":{"killCreditRangeMeters":100},"ruleSets":[{"id":"a","playerVersusPlayer":true}]}""")]
    [InlineData("""{"formatVersion":7,"player":{"maximumHealth":100,"respawnDelaySeconds":5,"combatTimeoutSeconds":5,"healthRegenerationPerSecond":1,"manaRegenerationPerSecond":1,"equipmentLockoutSeconds":1,"attackGlobalCooldownSeconds":0.8},"ammunition":{"batchIntervalSeconds":5},"mobs":{"killCreditRangeMeters":100},"ruleSets":[{"id":"a","playerVersusPlayer":true}]}""")]
    [InlineData("""{"formatVersion":7,"player":{"maximumMana":100,"respawnDelaySeconds":5,"combatTimeoutSeconds":5,"healthRegenerationPerSecond":1,"manaRegenerationPerSecond":1,"equipmentLockoutSeconds":1,"attackGlobalCooldownSeconds":0.8},"ammunition":{"batchIntervalSeconds":5},"mobs":{"killCreditRangeMeters":100},"ruleSets":[{"id":"a","playerVersusPlayer":true}]}""")]
    [InlineData("""{"formatVersion":7,"player":{"respawnDelaySeconds":-1,"combatTimeoutSeconds":5,"healthRegenerationPerSecond":1,"manaRegenerationPerSecond":1,"equipmentLockoutSeconds":1,"attackGlobalCooldownSeconds":0.8},"ammunition":{"batchIntervalSeconds":5},"mobs":{"killCreditRangeMeters":100},"ruleSets":[{"id":"a","playerVersusPlayer":true}]}""")]
    [InlineData("""{"formatVersion":7,"player":{"respawnDelaySeconds":5,"combatTimeoutSeconds":5,"healthRegenerationPerSecond":1000001,"manaRegenerationPerSecond":1,"equipmentLockoutSeconds":1,"attackGlobalCooldownSeconds":0.8},"ammunition":{"batchIntervalSeconds":5},"mobs":{"killCreditRangeMeters":100},"ruleSets":[{"id":"a","playerVersusPlayer":true}]}""")]
    [InlineData("""{"formatVersion":7,"player":{"respawnDelaySeconds":5,"combatTimeoutSeconds":5,"healthRegenerationPerSecond":-1,"manaRegenerationPerSecond":1,"equipmentLockoutSeconds":1,"attackGlobalCooldownSeconds":0.8},"ammunition":{"batchIntervalSeconds":5},"mobs":{"killCreditRangeMeters":100},"ruleSets":[{"id":"a","playerVersusPlayer":true}]}""")]
    [InlineData("""{"formatVersion":7,"player":{"respawnDelaySeconds":5,"combatTimeoutSeconds":5,"healthRegenerationPerSecond":1,"manaRegenerationPerSecond":1000001,"equipmentLockoutSeconds":1,"attackGlobalCooldownSeconds":0.8},"ammunition":{"batchIntervalSeconds":5},"mobs":{"killCreditRangeMeters":100},"ruleSets":[{"id":"a","playerVersusPlayer":true}]}""")]
    [InlineData("""{"formatVersion":7,"player":{"respawnDelaySeconds":5,"combatTimeoutSeconds":5,"healthRegenerationPerSecond":1,"manaRegenerationPerSecond":-1,"equipmentLockoutSeconds":1,"attackGlobalCooldownSeconds":0.8},"ammunition":{"batchIntervalSeconds":5},"mobs":{"killCreditRangeMeters":100},"ruleSets":[{"id":"a","playerVersusPlayer":true}]}""")]
    [InlineData("""{"formatVersion":7,"player":{"respawnDelaySeconds":5,"combatTimeoutSeconds":5,"healthRegenerationPerSecond":1,"manaRegenerationPerSecond":1,"equipmentLockoutSeconds":1,"attackGlobalCooldownSeconds":0.8,"regenerationPercentPerSecond":2},"ammunition":{"batchIntervalSeconds":5},"mobs":{"killCreditRangeMeters":100},"ruleSets":[{"id":"a","playerVersusPlayer":true}]}""")]
    [InlineData("""{"formatVersion":7,"player":{"respawnDelaySeconds":5,"combatTimeoutSeconds":5,"healthRegenerationPerSecond":1,"manaRegenerationPerSecond":1,"equipmentLockoutSeconds":1,"attackGlobalCooldownSeconds":0.8},"ammunition":{"batchIntervalSeconds":0.1},"mobs":{"killCreditRangeMeters":100},"ruleSets":[{"id":"a","playerVersusPlayer":true}]}""")]
    [InlineData("""{"formatVersion":7,"player":{"respawnDelaySeconds":5,"combatTimeoutSeconds":5,"healthRegenerationPerSecond":1,"manaRegenerationPerSecond":1,"equipmentLockoutSeconds":1,"attackGlobalCooldownSeconds":0.8},"ammunition":{"batchIntervalSeconds":5},"mobs":{"killCreditRangeMeters":100},"ruleSets":[]}""")]
    [InlineData("""{"formatVersion":7,"player":{"respawnDelaySeconds":5,"combatTimeoutSeconds":5,"healthRegenerationPerSecond":1,"manaRegenerationPerSecond":1,"equipmentLockoutSeconds":1,"attackGlobalCooldownSeconds":0.8},"ammunition":{"batchIntervalSeconds":5},"mobs":{"killCreditRangeMeters":100},"ruleSets":[{"id":"b","playerVersusPlayer":true},{"id":"a","playerVersusPlayer":false}]}""")]
    [InlineData("""{"formatVersion":7,"player":{"respawnDelaySeconds":5,"combatTimeoutSeconds":5,"healthRegenerationPerSecond":1,"manaRegenerationPerSecond":1,"equipmentLockoutSeconds":1,"attackGlobalCooldownSeconds":0.8},"ammunition":{"batchIntervalSeconds":5},"mobs":{"killCreditRangeMeters":100},"ruleSets":[{"id":"a","playerVersusPlayer":true},{"id":"a","playerVersusPlayer":false}]}""")]
    [InlineData("""{"formatVersion":7,"player":{"respawnDelaySeconds":5,"combatTimeoutSeconds":5,"healthRegenerationPerSecond":1,"manaRegenerationPerSecond":1,"equipmentLockoutSeconds":1,"attackGlobalCooldownSeconds":0.8},"ammunition":{"batchIntervalSeconds":5},"mobs":{"killCreditRangeMeters":100},"ruleSets":[{"id":"Open Risk","playerVersusPlayer":true}]}""")]
    [InlineData("""{"formatVersion":7,"player":{"respawnDelaySeconds":5,"combatTimeoutSeconds":5,"healthRegenerationPerSecond":1,"manaRegenerationPerSecond":1,"equipmentLockoutSeconds":1,"attackGlobalCooldownSeconds":0.8},"ammunition":{"batchIntervalSeconds":5},"mobs":{"killCreditRangeMeters":100},"ruleSets":[{"id":"a","playerVersusPlayer":true}],"extra":1}""")]
    [InlineData("""{"formatVersion":7,"formatVersion":7,"player":{"respawnDelaySeconds":5,"combatTimeoutSeconds":5,"healthRegenerationPerSecond":1,"manaRegenerationPerSecond":1,"equipmentLockoutSeconds":1,"attackGlobalCooldownSeconds":0.8},"ammunition":{"batchIntervalSeconds":5},"mobs":{"killCreditRangeMeters":100},"ruleSets":[{"id":"a","playerVersusPlayer":true}]}""")]
    [InlineData("""{"formatVersion":7,"player":{"respawnDelaySeconds":5,"combatTimeoutSeconds":5,"healthRegenerationPerSecond":1,"manaRegenerationPerSecond":1,"equipmentLockoutSeconds":1,"attackGlobalCooldownSeconds":0.8,},"ammunition":{"batchIntervalSeconds":5},"mobs":{"killCreditRangeMeters":100},"ruleSets":[{"id":"a","playerVersusPlayer":true}]}""")]
    [InlineData("""{"formatVersion":7,"player":{"respawnDelaySeconds":5,"combatTimeoutSeconds":5,"healthRegenerationPerSecond":1,"manaRegenerationPerSecond":1,"equipmentLockoutSeconds":1,"attackGlobalCooldownSeconds":-0.1},"ammunition":{"batchIntervalSeconds":5},"mobs":{"killCreditRangeMeters":100},"ruleSets":[{"id":"a","playerVersusPlayer":true}]}""")]
    [InlineData("""{"formatVersion":7,"player":{"respawnDelaySeconds":5,"combatTimeoutSeconds":5,"healthRegenerationPerSecond":1,"manaRegenerationPerSecond":1,"equipmentLockoutSeconds":1,"attackGlobalCooldownSeconds":10.1},"ammunition":{"batchIntervalSeconds":5},"mobs":{"killCreditRangeMeters":100},"ruleSets":[{"id":"a","playerVersusPlayer":true}]}""")]
    [InlineData("""{"formatVersion":7,"player":{"respawnDelaySeconds":5,"combatTimeoutSeconds":5,"healthRegenerationPerSecond":1,"manaRegenerationPerSecond":1,"equipmentLockoutSeconds":1,"attackGlobalCooldownSeconds":0.8},"ammunition":{"batchIntervalSeconds":5},"ruleSets":[{"id":"a","playerVersusPlayer":true}]}""")]
    [InlineData("""{"formatVersion":7,"player":{"respawnDelaySeconds":5,"combatTimeoutSeconds":5,"healthRegenerationPerSecond":1,"manaRegenerationPerSecond":1,"equipmentLockoutSeconds":1,"attackGlobalCooldownSeconds":0.8},"ammunition":{"batchIntervalSeconds":5},"mobs":{"killCreditRangeMeters":0},"ruleSets":[{"id":"a","playerVersusPlayer":true}]}""")]
    [InlineData("""{"formatVersion":7,"player":{"respawnDelaySeconds":5,"combatTimeoutSeconds":5,"healthRegenerationPerSecond":1,"manaRegenerationPerSecond":1,"equipmentLockoutSeconds":1,"attackGlobalCooldownSeconds":0.8},"ammunition":{"batchIntervalSeconds":5},"mobs":{"killCreditRangeMeters":1001},"ruleSets":[{"id":"a","playerVersusPlayer":true}]}""")]
    public void InvalidRulesAreRejected(string json)
    {
        Assert.Throws<InvalidDataException>(() => CombatRulesLoader.Parse(json));
    }

    // The maximum health and mana are stats of the stat catalog since format 4, so a file that
    // still names one is refused for the unknown property, never read as a base value.
    [Fact]
    public void AFileThatStillHasTheMaximumHealthIsRefusedForTheUnknownProperty()
    {
        var exception = Assert.Throws<InvalidDataException>(() => CombatRulesLoader.Parse(
            """{"formatVersion":7,"player":{"maximumHealth":100,"respawnDelaySeconds":5,"combatTimeoutSeconds":5,"healthRegenerationPerSecond":1,"manaRegenerationPerSecond":1,"equipmentLockoutSeconds":1,"attackGlobalCooldownSeconds":0.8},"ammunition":{"batchIntervalSeconds":5},"mobs":{"killCreditRangeMeters":100},"ruleSets":[{"id":"a","playerVersusPlayer":true}]}"""));

        Assert.Contains("maximumHealth", exception.Message, StringComparison.Ordinal);
    }

    // The stat rules are in the item catalog since format 6, so a file that still has them is
    // refused for the unknown property, never read as a second source of the numbers. A file of
    // format 5 is refused for its version as well.
    [Fact]
    public void AFileThatStillHasTheStatRulesIsRefusedForTheUnknownProperty()
    {
        const string stats = """{"powerPerDamagePerSecond":10,"criticalDamageBonusPercent":100,"blockReductionPercent":75,"armorHitFactor":4}""";
        var withStats = Assert.Throws<InvalidDataException>(() => CombatRulesLoader.Parse(RulesJson(stats)));
        var formatFive = Assert.Throws<InvalidDataException>(() => CombatRulesLoader.Parse(
            RulesJson().Replace("\"formatVersion\":7", "\"formatVersion\":5", StringComparison.Ordinal)));

        Assert.Contains("stats", withStats.Message, StringComparison.Ordinal);
        Assert.Contains("format version", formatFive.Message, StringComparison.Ordinal);
        Assert.Equal(7, CombatRulesFormat.Version);
        Assert.Equal(1f, CombatRulesLoader.Parse(RulesJson()).EquipmentLockoutSeconds);
    }

    // A player rule that the file leaves out is refused, also one for which 0 is a valid value.
    [Fact]
    public void AMissingRespawnDelayIsRefused()
    {
        var json = RulesJson().Replace("\"respawnDelaySeconds\":5,", string.Empty, StringComparison.Ordinal);
        Assert.DoesNotContain("respawnDelaySeconds", json, StringComparison.Ordinal);

        var exception = Assert.Throws<InvalidDataException>(() => CombatRulesLoader.Parse(json));

        Assert.Contains("Player.RespawnDelaySeconds", exception.Message, StringComparison.Ordinal);
    }

    // Nothing regenerates when the rates are 0.
    [Fact]
    public void RegenerationMayBeZero()
    {
        var rules = CombatRulesLoader.Parse("""{"formatVersion":7,"player":{"respawnDelaySeconds":5,"combatTimeoutSeconds":5,"healthRegenerationPerSecond":0,"manaRegenerationPerSecond":0,"equipmentLockoutSeconds":1,"attackGlobalCooldownSeconds":0.8},"ammunition":{"batchIntervalSeconds":5},"mobs":{"killCreditRangeMeters":100},"ruleSets":[{"id":"a","playerVersusPlayer":true}]}""");

        Assert.Equal(0, rules.HealthRegenerationPerSecond);
        Assert.Equal(0, rules.ManaRegenerationPerSecond);
    }

    // The maximums follow the gear, so a step of regeneration may be as large as the largest
    // maximum that content allows.
    [Fact]
    public void RegenerationMayReachTheLargestMaximumOfContent()
    {
        var rules = CombatRulesLoader.Parse("""{"formatVersion":7,"player":{"respawnDelaySeconds":5,"combatTimeoutSeconds":5,"healthRegenerationPerSecond":1000000,"manaRegenerationPerSecond":1000000,"equipmentLockoutSeconds":1,"attackGlobalCooldownSeconds":0.8},"ammunition":{"batchIntervalSeconds":5},"mobs":{"killCreditRangeMeters":100},"ruleSets":[{"id":"a","playerVersusPlayer":true}]}""");

        Assert.Equal(CombatContentRules.MaximumHealth, rules.HealthRegenerationPerSecond);
        Assert.Equal(CombatContentRules.MaximumMana, rules.ManaRegenerationPerSecond);
    }

    [Fact]
    public void ShardRulesAreUnknownUntilTheRegistrySetsThem()
    {
        var shardRules = new SimulationShardRules();

        Assert.False(shardRules.IsKnown);
        Assert.False(shardRules.Current.PlayerVersusPlayer);
        shardRules.Set(new ShardRuleSet("mvp-open-risk", true));
        Assert.True(shardRules.IsKnown);
        Assert.True(shardRules.Current.PlayerVersusPlayer);
    }

    // A valid file of the current format, or one with the given stats section that format 6 no
    // longer has.
    private static string RulesJson(string? stats = null)
    {
        var statsSection = stats is null ? string.Empty : "\"stats\":" + stats + ",";
        return "{\"formatVersion\":7,\"player\":{\"respawnDelaySeconds\":5,\"combatTimeoutSeconds\":5,"
            + "\"healthRegenerationPerSecond\":1,\"manaRegenerationPerSecond\":1,\"equipmentLockoutSeconds\":1,\"attackGlobalCooldownSeconds\":0.8},"
            + "\"ammunition\":{\"batchIntervalSeconds\":5},\"mobs\":{\"killCreditRangeMeters\":100},"
            + statsSection
            + "\"ruleSets\":[{\"id\":\"a\",\"playerVersusPlayer\":true}]}";
    }
}

public sealed class CombatMathTests
{
    // The roll returns the lowest value, so the ammunition adds its minimum to the weapon's roll.
    [Theory]
    [InlineData(10, 0, 0, 10)]
    [InlineData(10, 1, 3, 11)]
    [InlineData(18, 3, 3, 21)]
    [InlineData(9, 0, 5, 9)]
    [InlineData(30, 2, 5, 32)]
    [InlineData(100, 1000, 1000, 1100)]
    public void AmmunitionAddsItsRollToTheWeaponRoll(int roll, int ammunitionMinimum, int ammunitionMaximum, int expected)
    {
        var strike = CombatDamageCalculator.Strike(
            Attack(roll, roll, "normal"),
            new AmmunitionDamage(ammunitionMinimum, ammunitionMaximum),
            CombatStats.ForMob(100),
            GearStatTestData.CombatRules,
            30,
            new FixedRoll());

        Assert.Equal(expected, strike.Amount);
        Assert.Equal("normal", strike.DamageType);
    }

    [Fact]
    public void TheRollStaysWithinTheAttacksBounds()
    {
        var random = new SeededCombatRandom(42);
        var rolls = Enumerable.Range(0, 2000)
            .Select(_ => CombatDamageCalculator.Strike(
                Attack(10, 18, "fire"),
                null,
                CombatStats.ForMob(100),
                GearStatTestData.CombatRules,
                30,
                random).Amount)
            .ToArray();

        Assert.Equal(10, rolls.Min());
        Assert.Equal(18, rolls.Max());
    }

    [Theory]
    [InlineData(-1, 5, "normal", 0, 0)]
    [InlineData(10, 5, "normal", 0, 0)]
    [InlineData(1, 5, "poison", 0, 0)]
    [InlineData(1, 5, "normal", -1, 0)]
    [InlineData(1, 5, "normal", 3, 1)]
    [InlineData(1, 5, "normal", 0, 100_001)]
    public void InvalidDamageDataIsRejected(int minimum, int maximum, string damageType, int ammunitionMinimum, int ammunitionMaximum)
    {
        Assert.Throws<ArgumentException>(() => CombatDamageCalculator.Strike(
            Attack(minimum, maximum, damageType),
            new AmmunitionDamage(ammunitionMinimum, ammunitionMaximum),
            CombatStats.ForMob(100),
            GearStatTestData.CombatRules,
            30,
            new FixedRoll()));
    }

    private static CombatAttackProfile Attack(int minimum, int maximum, string damageType)
    {
        return new CombatAttackProfile("test.bow", "ranged", damageType, minimum, maximum, 15, 10f, 30f, "arrow", 0);
    }

    [Theory]
    [InlineData(2.4f, 72u)]
    [InlineData(1.8f, 54u)]
    [InlineData(0.5f, 15u)]
    [InlineData(5f, 150u)]
    [InlineData(0f, 0u)]
    public void SecondsBecomeWholeTicks(float seconds, uint ticks)
    {
        Assert.Equal(ticks, CombatTicks.FromSeconds(seconds, 30));
    }

    [Theory]
    [InlineData(10f, 30f, 10u)]
    [InlineData(0.1f, 30f, 1u)]
    [InlineData(0f, 30f, 1u)]
    [InlineData(10f, 0f, 0u)]
    public void ArrowsNeedAtLeastOneTickOfFlight(float distance, float speed, uint ticks)
    {
        Assert.Equal(ticks, CombatTicks.FlightTicks(distance, speed, 30));
    }

    [Fact]
    public void TickComparisonsSurviveTheWrap()
    {
        Assert.True(CombatTicks.IsReached(5, 5));
        Assert.True(CombatTicks.IsReached(6, 5));
        Assert.False(CombatTicks.IsReached(4, 5));
        Assert.True(CombatTicks.IsReached(2, uint.MaxValue - 1));
        Assert.False(CombatTicks.IsReached(uint.MaxValue - 1, 2));
    }

    private sealed class FixedRoll : ICombatRandom
    {
        public int NextInclusive(int minimum, int maximum)
        {
            return minimum;
        }
    }
}

public sealed class CombatLoadoutTests
{
    private static readonly CombatItemCatalog Catalog = new(ItemCatalogTestData.Compile(), 30);

    [Fact]
    public void TheTrainingShortbowFiresBronzeArrows()
    {
        var arrows = Equipped("ammunition", "ammunition.bronze_arrow", 120);
        var loadout = Catalog.Resolve(State(Equipped("main_hand", "weapon.training_shortbow", 1), arrows));

        Assert.Equal(CombatLoadoutStatus.Ready, loadout.Status);
        var attack = loadout.Attack!;
        Assert.Equal("ranged", attack.CombatStyle);
        Assert.Equal(10, attack.MinimumDamage);
        Assert.Equal(18, attack.MaximumDamage);
        Assert.Equal(72u, attack.IntervalTicks);
        Assert.Equal(10f, attack.Range);
        Assert.Equal(30f, attack.ProjectileSpeed);
        Assert.Equal("arrow", attack.AmmunitionFamily);
        // The arrow looses 0.8 s after the shot starts, when BowShot looses it.
        Assert.Equal(24u, attack.WindupTicks);
        Assert.Equal(arrows.ItemInstanceId, loadout.Ammunition!.ItemInstanceId);
        Assert.Equal((1, 3), (loadout.Ammunition.MinimumDamage, loadout.Ammunition.MaximumDamage));
        Assert.Equal(120, loadout.Ammunition.Quantity);
    }

    // Every weapon family releases when its attack clip strikes or looses.
    [Theory]
    [InlineData("weapon.iron_sword", 10u)]
    [InlineData("weapon.iron_greataxe", 18u)]
    [InlineData("weapon.oak_staff", 5u)]
    public void EachWeaponReleasesWhenItsWindupEnds(string definitionId, uint windupTicks)
    {
        var loadout = Catalog.Resolve(State(Equipped("main_hand", definitionId, 1)));

        Assert.Equal(CombatLoadoutStatus.Ready, loadout.Status);
        Assert.Equal(windupTicks, loadout.Attack!.WindupTicks);
        Assert.True(loadout.Attack.WindupTicks < loadout.Attack.IntervalTicks);
    }

    [Fact]
    public void AMissingWeaponOrArrowsReportsWhy()
    {
        Assert.Equal(CombatLoadoutStatus.WeaponMissing, Catalog.Resolve(State()).Status);
        Assert.Equal(
            CombatLoadoutStatus.WeaponMissing,
            Catalog.Resolve(State(Equipped("main_hand", "tool.starter_pickaxe", 1))).Status);
        Assert.Equal(
            CombatLoadoutStatus.AmmunitionMissing,
            Catalog.Resolve(State(Equipped("main_hand", "weapon.training_shortbow", 1))).Status);
    }

    [Fact]
    public void ArrowsOfAnotherFamilyDoNotFit()
    {
        var catalog = ItemCatalogTestData.Compile();
        catalog.AmmunitionFamilies = [.. catalog.AmmunitionFamilies, new ItemCatalogIdentityEntry { Id = "bolt", DisplayName = "Bolt" }];
        catalog.Definitions =
        [
            .. catalog.Definitions,
            new ItemDefinition
            {
                Id = "ammunition.test_bolt",
                Category = ItemCategoryIds.Ammunition,
                Ammunition = new ItemAmmunitionEntry { AmmunitionFamily = "bolt", MinimumDamage = 0, MaximumDamage = 0 }
            }
        ];

        var loadout = new CombatItemCatalog(catalog, 30).Resolve(State(
            Equipped("main_hand", "weapon.training_shortbow", 1),
            Equipped("ammunition", "ammunition.test_bolt", 10)));

        Assert.Equal(CombatLoadoutStatus.AmmunitionIncompatible, loadout.Status);
    }

    // Two Iron Swords give a dual wielder two attacks, each on its own interval; the off hand
    // deals half.
    [Fact]
    public void TwoIronSwordsGiveTwoAttacks()
    {
        var loadout = Catalog.Resolve(State(
            Equipped("main_hand", "weapon.iron_sword", 1),
            Equipped("off_hand", "weapon.iron_sword", 1)));

        Assert.Equal(CombatLoadoutStatus.Ready, loadout.Status);
        var main = loadout.Attack!;
        var offHand = loadout.OffHandAttack!;
        Assert.Equal(
            (CombatStyleIds.Melee, 72u, 2.5f, 10u, 100),
            (main.CombatStyle, main.IntervalTicks, main.Range, main.WindupTicks, main.DamagePercent));
        Assert.Equal(
            ("weapon.iron_sword", CombatStyleIds.Melee, 11, 19, 72u, 2.5f, 10u, 50),
            (offHand.SourceId, offHand.CombatStyle, offHand.MinimumDamage, offHand.MaximumDamage, offHand.IntervalTicks,
                offHand.Range, offHand.WindupTicks, offHand.DamagePercent));
    }

    // Both attacks of a dual wielder reach only as far as the shorter weapon, whichever hand
    // holds it.
    [Fact]
    public void BothAttacksShareTheShorterRange()
    {
        var catalog = new CombatItemCatalog(WithDagger(), 30);

        var daggerInTheOffHand = catalog.Resolve(State(
            Equipped("main_hand", "weapon.iron_sword", 1),
            Equipped("off_hand", "weapon.test_dagger", 1)));
        var daggerInTheMainHand = catalog.Resolve(State(
            Equipped("main_hand", "weapon.test_dagger", 1),
            Equipped("off_hand", "weapon.iron_sword", 1)));

        Assert.Equal((1.5f, 1.5f), (daggerInTheOffHand.Attack!.Range, daggerInTheOffHand.OffHandAttack!.Range));
        Assert.Equal((72u, 54u), (daggerInTheOffHand.Attack.IntervalTicks, daggerInTheOffHand.OffHandAttack.IntervalTicks));
        Assert.Equal((1.5f, 1.5f), (daggerInTheMainHand.Attack!.Range, daggerInTheMainHand.OffHandAttack!.Range));
        Assert.Equal((54u, 72u), (daggerInTheMainHand.Attack.IntervalTicks, daggerInTheMainHand.OffHandAttack.IntervalTicks));
        Assert.Equal(2.5f, catalog.Resolve(State(Equipped("main_hand", "weapon.iron_sword", 1))).Attack!.Range);
    }

    // A shield in the off hand attacks nothing and leaves the sword as it is.
    [Fact]
    public void AShieldInTheOffHandMakesNoAttack()
    {
        var loadout = Catalog.Resolve(State(
            Equipped("main_hand", "weapon.iron_sword", 1),
            Equipped("off_hand", "armor.heater_shield", 1)));

        Assert.Equal(CombatLoadoutStatus.Ready, loadout.Status);
        Assert.Null(loadout.OffHandAttack);
        Assert.Equal((2.5f, 100), (loadout.Attack!.Range, loadout.Attack.DamagePercent));
    }

    // A sword in the off hand alone attacks nothing: the empty main hand is a missing weapon.
    [Fact]
    public void AnOffHandSwordWithAnEmptyMainHandIsAMissingWeapon()
    {
        var loadout = Catalog.Resolve(State(Equipped("off_hand", "weapon.iron_sword", 1)));

        Assert.Equal(CombatLoadoutStatus.WeaponMissing, loadout.Status);
        Assert.Null(loadout.Attack);
        Assert.Null(loadout.OffHandAttack);
    }

    // Only a Melee weapon in the main hand pairs with an off-hand weapon. Content blocks the off
    // hand for the bow and the staff, and the loadout ignores an off-hand sword beside them too.
    [Fact]
    public void ARangedOrMagicMainHandMakesNoOffHandAttack()
    {
        var bow = Catalog.Resolve(State(
            Equipped("main_hand", "weapon.training_shortbow", 1),
            Equipped("ammunition", "ammunition.bronze_arrow", 120),
            Equipped("off_hand", "weapon.iron_sword", 1)));
        var staff = Catalog.Resolve(State(
            Equipped("main_hand", "weapon.oak_staff", 1),
            Equipped("off_hand", "weapon.iron_sword", 1)));

        Assert.Equal((CombatLoadoutStatus.Ready, 10f), (bow.Status, bow.Attack!.Range));
        Assert.Null(bow.OffHandAttack);
        Assert.Equal((CombatLoadoutStatus.Ready, 10f), (staff.Status, staff.Attack!.Range));
        Assert.Null(staff.OffHandAttack);
    }

    // A Ranged weapon in the off hand of a sword attacks nothing either.
    [Fact]
    public void ARangedWeaponInTheOffHandMakesNoAttack()
    {
        var loadout = Catalog.Resolve(State(
            Equipped("main_hand", "weapon.iron_sword", 1),
            Equipped("off_hand", "weapon.training_shortbow", 1)));

        Assert.Equal((CombatLoadoutStatus.Ready, 2.5f), (loadout.Status, loadout.Attack!.Range));
        Assert.Null(loadout.OffHandAttack);
    }

    // The checked-in content with a one-handed dagger of the sword family: 1.5 m, every 1.8 s.
    private static ItemCatalogRuntimeDocument WithDagger()
    {
        var catalog = ItemCatalogTestData.Compile();
        catalog.Definitions =
        [
            .. catalog.Definitions,
            new ItemDefinition
            {
                Id = "weapon.test_dagger",
                Category = ItemCategoryIds.Weapon,
                EquipmentSlots = ["main_hand", "off_hand"],
                Weapon = new ItemWeaponEntry
                {
                    WeaponFamily = "sword",
                    DamageType = DamageTypeIds.Normal,
                    MinimumDamage = 4,
                    MaximumDamage = 8,
                    AttackIntervalSeconds = 1.8f,
                    Range = 1.5f,
                    ManaCost = 0
                }
            }
        ];
        return catalog;
    }

    private static CharacterItemState State(params SimulationEquippedItem[] equipment)
    {
        return CharacterItemState.Create(new PlayerCarryState(1, 0, 200), equipment);
    }

    private static SimulationEquippedItem Equipped(string slot, string definitionId, int quantity)
    {
        return new SimulationEquippedItem(slot, Guid.NewGuid(), definitionId, quantity, 1);
    }
}

// A character's stats are the base values of the stat catalog plus the stats of the items it has
// equipped. The worker knows only the equipped items, so an item in the inventory never counts.
public sealed class CombatStatsTests
{
    private const string Jerkin = "test.jerkin";
    private const string Helm = "test.helm";
    private const string Arrows = "test.arrows";
    private const string Cursed = "test.cursed";

    [Fact]
    public void WithoutGearACharacterHasTheBaseValues()
    {
        var catalog = Catalog();

        var stats = catalog.ResolveStats(State());

        Assert.Equal(new CombatStats(100, 100, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0), stats);
        Assert.Equal(stats, catalog.BaseStats);
    }

    [Fact]
    public void TheStatsOfEveryEquippedItemAddUp()
    {
        var stats = Catalog().ResolveStats(State(Equipped("body", Jerkin), Equipped("head", Helm)));

        Assert.Equal(new CombatStats(115, 100, 0, 0, 0, 0, 1, 7, 0, 0, 0, 0), stats);
    }

    // Taken off, the jerkin lies in the inventory and adds weight but no stat.
    [Fact]
    public void AnItemThatIsNotEquippedAddsNothing()
    {
        var catalog = Catalog();

        var carried = catalog.ResolveStats(CharacterItemState.Create(new PlayerCarryState(2, 150, 200), []));

        Assert.Equal(catalog.BaseStats, carried);
    }

    [Fact]
    public void AnArrowStackCountsOnceWhateverItsQuantity()
    {
        var stats = Catalog().ResolveStats(State(Equipped("ammunition", Arrows, quantity: 50)));

        Assert.Equal(3, stats.RangedPower);
    }

    // Dodge Chance stops at its highest value of 10 and Critical Chance at 40, however much gear
    // carries them.
    [Fact]
    public void AChanceNeverPassesItsHighestValue()
    {
        var catalog = Catalog(
            Definition("test.boots", (GearStatIds.DodgeChance, 7), (GearStatIds.CriticalChance, 30)),
            Definition("test.gloves", (GearStatIds.DodgeChance, 7), (GearStatIds.CriticalChance, 30)));

        var stats = catalog.ResolveStats(State(Equipped("feet", "test.boots"), Equipped("hands", "test.gloves")));

        Assert.Equal((10, 40), (stats.DodgeChance, stats.CriticalChance));
    }

    // Any stat with a highest value stops there, not only a chance.
    [Fact]
    public void AnyStatWithAHighestValueNeverPassesIt()
    {
        var stats = GearStatTestData.Stats();
        stats.Single(stat => stat.Id == GearStatIds.Armor).HighestValue = 5;
        var catalog = new CombatItemCatalog(
            new ItemCatalogRuntimeDocument { Stats = stats, StatRules = GearStatTestData.StatRules(), Definitions = Definitions() },
            30);

        var resolved = catalog.ResolveStats(State(Equipped("body", Jerkin), Equipped("head", Helm)));

        Assert.Equal(5, resolved.Armor);
    }

    // A negative stat lowers the sum, also below 0, but a chance never falls below 0.
    [Fact]
    public void ANegativeStatLowersTheSumAndAChanceStopsAtZero()
    {
        var stats = Catalog().ResolveStats(State(Equipped("body", Jerkin), Equipped("neck", Cursed)));

        Assert.Equal((90, 95, -6, 0), (stats.MaximumHealth, stats.MaximumMana, stats.Armor, stats.BlockChance));
    }

    // However much gear takes away, a character keeps at least 1 health and 0 mana.
    [Fact]
    public void TheMaximumHealthNeverFallsBelowOneAndTheManaBelowZero()
    {
        var catalog = Catalog(Definition("test.doom", (GearStatIds.Health, -5000), (GearStatIds.Mana, -5000)));

        var stats = catalog.ResolveStats(State(Equipped("neck", "test.doom")));

        Assert.Equal((1, 0), (stats.MaximumHealth, stats.MaximumMana));
    }

    // An equipped item whose definition the worker does not know adds nothing, as its attack does.
    [Fact]
    public void AnUnknownDefinitionAddsNothing()
    {
        var catalog = Catalog();

        Assert.Equal(catalog.BaseStats, catalog.ResolveStats(State(Equipped("body", "test.unknown"))));
    }

    [Fact]
    public void ACatalogWithoutAStatIsRefusedWithTheStatsName()
    {
        var document = new ItemCatalogRuntimeDocument
        {
            Stats = GearStatTestData.Stats().Where(stat => stat.Id != GearStatIds.DodgeChance).ToArray(),
            StatRules = GearStatTestData.StatRules()
        };

        var exception = Assert.Throws<ArgumentException>(() => new CombatItemCatalog(document, 30));

        Assert.Contains(GearStatIds.DodgeChance, exception.Message, StringComparison.Ordinal);
        Assert.Throws<ArgumentException>(() => new CombatItemCatalog(new ItemCatalogRuntimeDocument(), 30));
    }

    // The five numbers of a hit come from the item catalog's stat rules, as they are.
    [Fact]
    public void TheStatRulesComeFromTheItemCatalog()
    {
        var document = GearStatTestData.EmptyCatalog();
        document.StatRules = new GearStatRulesEntry
        {
            PowerPerDamagePerSecond = 20,
            CriticalDamageBonusPercent = 50,
            BlockReductionPercent = 40,
            ArmorHitFactor = 2,
            OffHandDamagePercent = 40
        };

        Assert.Equal(new CombatStatRules(20, 50, 40, 2, 40), new CombatItemCatalog(document, 30).StatRules);
        Assert.Equal(
            new CombatStatRules(10, 100, 75, 4, 50),
            new CombatItemCatalog(ItemCatalogTestData.Compile(), 30).StatRules);
    }

    // A catalog without its stat rules is broken, never a reason to guess how a hit counts.
    [Fact]
    public void ACatalogWithoutStatRulesIsRefused()
    {
        var document = GearStatTestData.EmptyCatalog();
        document.StatRules = null;

        var exception = Assert.Throws<ArgumentException>(() => new CombatItemCatalog(document, 30));

        Assert.Contains("stat rules", exception.Message, StringComparison.Ordinal);
    }

    // The checked-in content: 50 health and 100 mana without gear, and 60 health in the Leather
    // Jerkin.
    [Fact]
    public void TheLeatherJerkinOfTheContentGivesSixtyHealth()
    {
        var catalog = new CombatItemCatalog(ItemCatalogTestData.Compile(), 30);

        var stats = catalog.ResolveStats(State(Equipped("body", "armor.leather_jerkin")));

        Assert.Equal((50, 100), (catalog.BaseStats.MaximumHealth, catalog.BaseStats.MaximumMana));
        Assert.Equal((60, 100, 4), (stats.MaximumHealth, stats.MaximumMana, stats.Armor));
    }

    // A character without gear has Gear Power 0.
    [Fact]
    public void WithoutGearTheGearPowerIsZero()
    {
        Assert.Equal(0, PoweredCatalog().ResolveGearPowerTenths(State()));
    }

    // The Gear Power of every equipped item adds up, a negative one too.
    [Fact]
    public void TheGearPowerOfTwoEquippedItemsAddsUp()
    {
        var catalog = PoweredCatalog();

        Assert.Equal(253, catalog.ResolveGearPowerTenths(State(Equipped("body", Jerkin), Equipped("head", Helm))));
        Assert.Equal(-27, catalog.ResolveGearPowerTenths(State(Equipped("body", Jerkin), Equipped("neck", Cursed))));
    }

    [Fact]
    public void AnArrowStackCountsItsGearPowerOnceWhateverItsQuantity()
    {
        Assert.Equal(60, PoweredCatalog().ResolveGearPowerTenths(State(Equipped("ammunition", Arrows, quantity: 50))));
    }

    [Fact]
    public void AnUnknownDefinitionAddsNoGearPower()
    {
        Assert.Equal(180, PoweredCatalog().ResolveGearPowerTenths(State(Equipped("body", Jerkin), Equipped("head", "test.unknown"))));
    }

    // The sum stays within an int, however much gear carries.
    [Fact]
    public void TheGearPowerStaysWithinAnInt()
    {
        var catalog = Catalog(
            PoweredDefinition("test.mighty_one", int.MaxValue),
            PoweredDefinition("test.mighty_two", int.MaxValue));

        Assert.Equal(
            int.MaxValue,
            catalog.ResolveGearPowerTenths(State(Equipped("neck", "test.mighty_one"), Equipped("ring_1", "test.mighty_two"))));
    }

    // The checked-in content: the Leather Jerkin gives Gear Power 18 and the Heater Shield 26.
    [Fact]
    public void TheJerkinAndTheShieldOfTheContentGiveGearPowerFortyFour()
    {
        var catalog = new CombatItemCatalog(ItemCatalogTestData.Compile(), 30);

        Assert.Equal(
            440,
            catalog.ResolveGearPowerTenths(State(Equipped("body", "armor.leather_jerkin"), Equipped("off_hand", "armor.heater_shield"))));
    }

    // The checked-in content: the Training Shortbow has 35, and its Bronze Arrows, 1 to 3 at
    // the bow's speed of 2.4 s, add 5. The arrows count only with a weapon that fires them:
    // alone, or beside the Iron Sword with its 37.5, they add nothing.
    [Fact]
    public void ArrowsCountInTheGearPowerOnlyWithTheBowThatFiresThem()
    {
        var catalog = new CombatItemCatalog(ItemCatalogTestData.Compile(), 30);
        var arrows = Equipped("ammunition", "ammunition.bronze_arrow", 120);

        Assert.Equal(350, catalog.ResolveGearPowerTenths(State(Equipped("main_hand", "weapon.training_shortbow", 1))));
        Assert.Equal(350 + 50, catalog.ResolveGearPowerTenths(State(Equipped("main_hand", "weapon.training_shortbow", 1), arrows)));
        Assert.Equal(0, catalog.ResolveGearPowerTenths(State(arrows)));
        Assert.Equal(375, catalog.ResolveGearPowerTenths(State(Equipped("main_hand", "weapon.iron_sword", 1), arrows)));
    }

    // The checked-in content: an Iron Sword has 37.5 in the main hand, and in the off hand its
    // damage counts at half, 18.75, which rounds once to 18.8. A dual wielder has 56.3.
    [Fact]
    public void ADualWieldersOffHandSwordCountsItsDamageAtTheOffHandShare()
    {
        var catalog = new CombatItemCatalog(ItemCatalogTestData.Compile(), 30);

        Assert.Equal(375, catalog.ResolveGearPowerTenths(State(Equipped("main_hand", "weapon.iron_sword"))));
        Assert.Equal(
            375 + 188,
            catalog.ResolveGearPowerTenths(State(Equipped("main_hand", "weapon.iron_sword"), Equipped("off_hand", "weapon.iron_sword"))));

        // A shield in the off hand is no weapon and counts in full.
        var shield = catalog.ResolveGearPowerTenths(State(Equipped("off_hand", "armor.heater_shield")));
        Assert.True(shield > 0);
        Assert.Equal(
            375 + shield,
            catalog.ResolveGearPowerTenths(State(Equipped("main_hand", "weapon.iron_sword"), Equipped("off_hand", "armor.heater_shield"))));
    }

    // The test definitions with the Gear Power the compiler would store.
    private static CombatItemCatalog PoweredCatalog()
    {
        var definitions = Definitions();
        foreach (var definition in definitions)
        {
            definition.GearPowerTenths = definition.Id switch
            {
                Jerkin => 180,
                Helm => 73,
                Arrows => 60,
                Cursed => -207,
                _ => 0
            };
        }

        return new CombatItemCatalog(
            new ItemCatalogRuntimeDocument
            {
                Stats = GearStatTestData.Stats(),
                StatRules = GearStatTestData.StatRules(),
                Definitions = definitions
            },
            30);
    }

    private static ItemDefinition PoweredDefinition(string id, int gearPowerTenths)
    {
        var definition = Definition(id);
        definition.GearPowerTenths = gearPowerTenths;
        return definition;
    }

    private static CombatItemCatalog Catalog(params ItemDefinition[] extra)
    {
        return new CombatItemCatalog(
            new ItemCatalogRuntimeDocument
            {
                Stats = GearStatTestData.Stats(),
                StatRules = GearStatTestData.StatRules(),
                Definitions = [.. Definitions(), .. extra]
            },
            30);
    }

    private static ItemDefinition[] Definitions()
    {
        return
        [
            Definition(Jerkin, (GearStatIds.Health, 10), (GearStatIds.Armor, 4)),
            Definition(Helm, (GearStatIds.Health, 5), (GearStatIds.Armor, 3), (GearStatIds.CriticalChance, 1)),
            Definition(Arrows, (GearStatIds.RangedPower, 3)),
            Definition(Cursed, (GearStatIds.Health, -20), (GearStatIds.Mana, -5), (GearStatIds.Armor, -10), (GearStatIds.BlockChance, -5))
        ];
    }

    private static ItemDefinition Definition(string id, params (string StatId, int Value)[] stats)
    {
        return new ItemDefinition
        {
            Id = id,
            Category = "armor",
            Stats = stats.Select(stat => new ItemStatValueEntry { StatId = stat.StatId, Value = stat.Value }).ToArray()
        };
    }

    private static CharacterItemState State(params SimulationEquippedItem[] equipment)
    {
        return CharacterItemState.Create(new PlayerCarryState(1, 0, 200), equipment);
    }

    private static SimulationEquippedItem Equipped(string slot, string definitionId, int quantity = 1)
    {
        return new SimulationEquippedItem(slot, Guid.NewGuid(), definitionId, quantity, 1);
    }
}

// The share of a hit that Armor or Magic Defense takes off, which the character window shows, is
// the share the damage calculator takes off.
public sealed class DefenseShareTests
{
    private static readonly CombatStatRules Rules = new(10, 100, 75, 4, 50);

    // The table of the game design: a strike of 100 against Armor 50, 100, 200, 400, and 800.
    [Theory]
    [InlineData(50, 89, 11)]
    [InlineData(100, 80, 20)]
    [InlineData(200, 67, 33)]
    [InlineData(400, 50, 50)]
    [InlineData(800, 33, 67)]
    public void TheShareIsWhatTheDamageCalculatorTakesOff(int armor, int damage, int share)
    {
        var target = CombatStats.ForMob(1000) with { Armor = armor, MagicDefense = armor };

        var physical = CombatDamageCalculator.Resolve(new CombatStrike(100, DamageTypeIds.Normal, false, false, 0), target, Rules, new NoRoll());
        var magic = CombatDamageCalculator.Resolve(new CombatStrike(100, DamageTypeIds.Normal, false, true, 0), target, Rules, new NoRoll());

        Assert.Equal((damage, damage), (physical.Damage, magic.Damage));
        Assert.Equal(share, GearStatFormulas.DefenseSharePercent(armor, 100, Rules.ArmorHitFactor));
        Assert.Equal(100, physical.Damage + GearStatFormulas.DefenseSharePercent(armor, 100, Rules.ArmorHitFactor));
    }

    // Seven Armor, the Leather Jerkin and the Heater Shield, against a hit of 10 takes 15 % off.
    [Fact]
    public void SevenArmorTakesFifteenPercentOffAHitOfTen()
    {
        Assert.Equal(15, GearStatFormulas.DefenseSharePercent(7, 10, 4));
    }

    [Theory]
    [InlineData(0, 10)]
    [InlineData(-5, 10)]
    [InlineData(7, 0)]
    [InlineData(7, -10)]
    public void NoDefenseOrNoHitTakesNothingOff(long defense, long hit)
    {
        Assert.Equal(0, GearStatFormulas.DefenseSharePercent(defense, hit, 4));
    }

    // Half a percent rounds away from zero: one point of defense against a hit of 199 at factor 1
    // is 1 / 200, half a percent, and against a hit of 201 a little less.
    [Fact]
    public void HalfAPercentRoundsUp()
    {
        Assert.Equal(1, GearStatFormulas.DefenseSharePercent(1, 199, 1));
        Assert.Equal(0, GearStatFormulas.DefenseSharePercent(1, 201, 1));
    }

    [Fact]
    public void AnArmorHitFactorBelowOneIsRefused()
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => GearStatFormulas.DefenseSharePercent(7, 10, 0));
    }

    private sealed class NoRoll : ICombatRandom
    {
        public int NextInclusive(int minimum, int maximum)
        {
            throw new InvalidOperationException("A target without chances rolls nothing.");
        }
    }
}

public sealed class CombatGeometryTests
{
    [Fact]
    public void RangeIsMeasuredToTheClosestPointOfTheCapsule()
    {
        var bounds = CombatBounds.Capsule(new SimulationVector3(10f, 0f, 0f), 0.35f, 2f);

        Assert.Equal(9.65f, bounds.DistanceFrom(new SimulationVector3(0f, 1f, 0f)), 3);
        Assert.Equal(0f, bounds.DistanceFrom(new SimulationVector3(10f, 1f, 0.2f)));
        Assert.Equal(new SimulationVector3(10f, 1f, 0f), bounds.Center);
    }

    [Fact]
    public void RangeIsMeasuredToTheClosestPointOfTheBox()
    {
        var bounds = CombatBounds.Box(
            new SimulationVector3(5f, 0f, 0f),
            new SimulationVector3(5f, 0.5f, 0f),
            new SimulationVector3(2f, 1f, 4f));

        Assert.Equal(4f, bounds.DistanceFrom(new SimulationVector3(0f, 0.5f, 0f)), 3);
        Assert.Equal(0f, bounds.DistanceFrom(new SimulationVector3(5f, 0.5f, 1f)));
    }

    [Fact]
    public void LineOfSightUsesTheCombatQueryLayerOnly()
    {
        var lineOfSight = new CombatLineOfSight(CollisionTestWorldFactory.Create());

        // The test ground only blocks movement, so it never blocks an arrow.
        Assert.True(lineOfSight.HasLineOfSight(
            CombatLineOfSight.EyeOf(new SimulationVector3(0f, 0f, 0f)),
            new SimulationVector3(10f, -1f, 0f)));
    }
}

public sealed class MobLootRollerTests
{
    [Fact]
    public void EveryEntryRollsItsChanceAndQuantityInOrder()
    {
        var profile = new WorldActorLootProfileDefinition
        {
            Id = "mob.test",
            Entries =
            [
                new WorldActorLootEntryDefinition { DefinitionId = "material.wolf_pelt", MinimumQuantity = 1, MaximumQuantity = 1, ChanceBasisPoints = 10_000 },
                new WorldActorLootEntryDefinition { DefinitionId = "ammunition.bronze_arrow", MinimumQuantity = 3, MaximumQuantity = 8, ChanceBasisPoints = 4_000 }
            ]
        };

        // A sure entry rolls no chance; the 40 percent entry hits on a roll below 4000.
        var hit = MobLootRoller.Roll(profile, new SequenceRoll(1, 3999, 6));
        var miss = MobLootRoller.Roll(profile, new SequenceRoll(1, 4000));

        Assert.Equal(
            new[] { ("material.wolf_pelt", 1), ("ammunition.bronze_arrow", 6) },
            hit.Select(seed => (seed.DefinitionId, seed.Quantity)));
        Assert.Equal(new[] { ("material.wolf_pelt", 1) }, miss.Select(seed => (seed.DefinitionId, seed.Quantity)));
        Assert.Empty(MobLootRoller.Roll(null, new SequenceRoll()));
    }

    private sealed class SequenceRoll(params int[] values) : ICombatRandom
    {
        private int index;

        public int NextInclusive(int minimum, int maximum)
        {
            var value = values[index++];
            Assert.InRange(value, minimum, maximum);
            return value;
        }
    }
}
