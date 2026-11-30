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
        Assert.Equal(5f, content.AmmunitionBatchIntervalSeconds);
        Assert.Equal(100f, content.KillCreditRangeMeters);
        Assert.Equal(content.KillCreditRangeMeters, output.KillCreditRangeMeters);
        Assert.Equal(new CombatStatRules(10, 100, 75, 4), content.Stats);
        Assert.Equal(content.Stats, output.Stats);
        Assert.Equal(CombatRules.Default.Stats, content.Stats);
        Assert.True(content.TryGetRuleSet("mvp-open-risk", out var openRisk));
        Assert.True(openRisk.PlayerVersusPlayer);
        Assert.Equal(content.RuleSets, output.RuleSets);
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
    [InlineData("""{"formatVersion":3,"player":{"maximumHealth":100,"maximumMana":100,"respawnDelaySeconds":5,"combatTimeoutSeconds":5,"healthRegenerationPerSecond":1,"manaRegenerationPerSecond":1,"equipmentLockoutSeconds":1},"ammunition":{"batchIntervalSeconds":5},"mobs":{"killCreditRangeMeters":100},"ruleSets":[{"id":"a","playerVersusPlayer":true}]}""")]
    [InlineData("""{"formatVersion":3,"player":{"respawnDelaySeconds":5,"combatTimeoutSeconds":5,"healthRegenerationPerSecond":1,"manaRegenerationPerSecond":1,"equipmentLockoutSeconds":1},"ammunition":{"batchIntervalSeconds":5},"mobs":{"killCreditRangeMeters":100},"ruleSets":[{"id":"a","playerVersusPlayer":true}]}""")]
    [InlineData("""{"formatVersion":6,"player":{"respawnDelaySeconds":5,"combatTimeoutSeconds":5,"healthRegenerationPerSecond":1,"manaRegenerationPerSecond":1,"equipmentLockoutSeconds":1},"ammunition":{"batchIntervalSeconds":5},"mobs":{"killCreditRangeMeters":100},"stats":{"powerPerDamagePerSecond":10,"criticalDamageBonusPercent":100,"blockReductionPercent":75,"armorHitFactor":4},"ruleSets":[{"id":"a","playerVersusPlayer":true}]}""")]
    [InlineData("""{"formatVersion":5,"player":{"maximumHealth":100,"respawnDelaySeconds":5,"combatTimeoutSeconds":5,"healthRegenerationPerSecond":1,"manaRegenerationPerSecond":1,"equipmentLockoutSeconds":1},"ammunition":{"batchIntervalSeconds":5},"mobs":{"killCreditRangeMeters":100},"stats":{"powerPerDamagePerSecond":10,"criticalDamageBonusPercent":100,"blockReductionPercent":75,"armorHitFactor":4},"ruleSets":[{"id":"a","playerVersusPlayer":true}]}""")]
    [InlineData("""{"formatVersion":5,"player":{"maximumMana":100,"respawnDelaySeconds":5,"combatTimeoutSeconds":5,"healthRegenerationPerSecond":1,"manaRegenerationPerSecond":1,"equipmentLockoutSeconds":1},"ammunition":{"batchIntervalSeconds":5},"mobs":{"killCreditRangeMeters":100},"stats":{"powerPerDamagePerSecond":10,"criticalDamageBonusPercent":100,"blockReductionPercent":75,"armorHitFactor":4},"ruleSets":[{"id":"a","playerVersusPlayer":true}]}""")]
    [InlineData("""{"formatVersion":5,"player":{"respawnDelaySeconds":-1,"combatTimeoutSeconds":5,"healthRegenerationPerSecond":1,"manaRegenerationPerSecond":1,"equipmentLockoutSeconds":1},"ammunition":{"batchIntervalSeconds":5},"mobs":{"killCreditRangeMeters":100},"stats":{"powerPerDamagePerSecond":10,"criticalDamageBonusPercent":100,"blockReductionPercent":75,"armorHitFactor":4},"ruleSets":[{"id":"a","playerVersusPlayer":true}]}""")]
    [InlineData("""{"formatVersion":5,"player":{"respawnDelaySeconds":5,"combatTimeoutSeconds":5,"healthRegenerationPerSecond":1000001,"manaRegenerationPerSecond":1,"equipmentLockoutSeconds":1},"ammunition":{"batchIntervalSeconds":5},"mobs":{"killCreditRangeMeters":100},"stats":{"powerPerDamagePerSecond":10,"criticalDamageBonusPercent":100,"blockReductionPercent":75,"armorHitFactor":4},"ruleSets":[{"id":"a","playerVersusPlayer":true}]}""")]
    [InlineData("""{"formatVersion":5,"player":{"respawnDelaySeconds":5,"combatTimeoutSeconds":5,"healthRegenerationPerSecond":-1,"manaRegenerationPerSecond":1,"equipmentLockoutSeconds":1},"ammunition":{"batchIntervalSeconds":5},"mobs":{"killCreditRangeMeters":100},"stats":{"powerPerDamagePerSecond":10,"criticalDamageBonusPercent":100,"blockReductionPercent":75,"armorHitFactor":4},"ruleSets":[{"id":"a","playerVersusPlayer":true}]}""")]
    [InlineData("""{"formatVersion":5,"player":{"respawnDelaySeconds":5,"combatTimeoutSeconds":5,"healthRegenerationPerSecond":1,"manaRegenerationPerSecond":1000001,"equipmentLockoutSeconds":1},"ammunition":{"batchIntervalSeconds":5},"mobs":{"killCreditRangeMeters":100},"stats":{"powerPerDamagePerSecond":10,"criticalDamageBonusPercent":100,"blockReductionPercent":75,"armorHitFactor":4},"ruleSets":[{"id":"a","playerVersusPlayer":true}]}""")]
    [InlineData("""{"formatVersion":5,"player":{"respawnDelaySeconds":5,"combatTimeoutSeconds":5,"healthRegenerationPerSecond":1,"manaRegenerationPerSecond":-1,"equipmentLockoutSeconds":1},"ammunition":{"batchIntervalSeconds":5},"mobs":{"killCreditRangeMeters":100},"stats":{"powerPerDamagePerSecond":10,"criticalDamageBonusPercent":100,"blockReductionPercent":75,"armorHitFactor":4},"ruleSets":[{"id":"a","playerVersusPlayer":true}]}""")]
    [InlineData("""{"formatVersion":5,"player":{"respawnDelaySeconds":5,"combatTimeoutSeconds":5,"healthRegenerationPerSecond":1,"manaRegenerationPerSecond":1,"equipmentLockoutSeconds":1,"regenerationPercentPerSecond":2},"ammunition":{"batchIntervalSeconds":5},"mobs":{"killCreditRangeMeters":100},"stats":{"powerPerDamagePerSecond":10,"criticalDamageBonusPercent":100,"blockReductionPercent":75,"armorHitFactor":4},"ruleSets":[{"id":"a","playerVersusPlayer":true}]}""")]
    [InlineData("""{"formatVersion":5,"player":{"respawnDelaySeconds":5,"combatTimeoutSeconds":5,"healthRegenerationPerSecond":1,"manaRegenerationPerSecond":1,"equipmentLockoutSeconds":1},"ammunition":{"batchIntervalSeconds":0.1},"mobs":{"killCreditRangeMeters":100},"stats":{"powerPerDamagePerSecond":10,"criticalDamageBonusPercent":100,"blockReductionPercent":75,"armorHitFactor":4},"ruleSets":[{"id":"a","playerVersusPlayer":true}]}""")]
    [InlineData("""{"formatVersion":5,"player":{"respawnDelaySeconds":5,"combatTimeoutSeconds":5,"healthRegenerationPerSecond":1,"manaRegenerationPerSecond":1,"equipmentLockoutSeconds":1},"ammunition":{"batchIntervalSeconds":5},"mobs":{"killCreditRangeMeters":100},"stats":{"powerPerDamagePerSecond":10,"criticalDamageBonusPercent":100,"blockReductionPercent":75,"armorHitFactor":4},"ruleSets":[]}""")]
    [InlineData("""{"formatVersion":5,"player":{"respawnDelaySeconds":5,"combatTimeoutSeconds":5,"healthRegenerationPerSecond":1,"manaRegenerationPerSecond":1,"equipmentLockoutSeconds":1},"ammunition":{"batchIntervalSeconds":5},"mobs":{"killCreditRangeMeters":100},"stats":{"powerPerDamagePerSecond":10,"criticalDamageBonusPercent":100,"blockReductionPercent":75,"armorHitFactor":4},"ruleSets":[{"id":"b","playerVersusPlayer":true},{"id":"a","playerVersusPlayer":false}]}""")]
    [InlineData("""{"formatVersion":5,"player":{"respawnDelaySeconds":5,"combatTimeoutSeconds":5,"healthRegenerationPerSecond":1,"manaRegenerationPerSecond":1,"equipmentLockoutSeconds":1},"ammunition":{"batchIntervalSeconds":5},"mobs":{"killCreditRangeMeters":100},"stats":{"powerPerDamagePerSecond":10,"criticalDamageBonusPercent":100,"blockReductionPercent":75,"armorHitFactor":4},"ruleSets":[{"id":"a","playerVersusPlayer":true},{"id":"a","playerVersusPlayer":false}]}""")]
    [InlineData("""{"formatVersion":5,"player":{"respawnDelaySeconds":5,"combatTimeoutSeconds":5,"healthRegenerationPerSecond":1,"manaRegenerationPerSecond":1,"equipmentLockoutSeconds":1},"ammunition":{"batchIntervalSeconds":5},"mobs":{"killCreditRangeMeters":100},"stats":{"powerPerDamagePerSecond":10,"criticalDamageBonusPercent":100,"blockReductionPercent":75,"armorHitFactor":4},"ruleSets":[{"id":"Open Risk","playerVersusPlayer":true}]}""")]
    [InlineData("""{"formatVersion":5,"player":{"respawnDelaySeconds":5,"combatTimeoutSeconds":5,"healthRegenerationPerSecond":1,"manaRegenerationPerSecond":1,"equipmentLockoutSeconds":1},"ammunition":{"batchIntervalSeconds":5},"mobs":{"killCreditRangeMeters":100},"stats":{"powerPerDamagePerSecond":10,"criticalDamageBonusPercent":100,"blockReductionPercent":75,"armorHitFactor":4},"ruleSets":[{"id":"a","playerVersusPlayer":true}],"extra":1}""")]
    [InlineData("""{"formatVersion":5,"formatVersion":5,"player":{"respawnDelaySeconds":5,"combatTimeoutSeconds":5,"healthRegenerationPerSecond":1,"manaRegenerationPerSecond":1,"equipmentLockoutSeconds":1},"ammunition":{"batchIntervalSeconds":5},"mobs":{"killCreditRangeMeters":100},"stats":{"powerPerDamagePerSecond":10,"criticalDamageBonusPercent":100,"blockReductionPercent":75,"armorHitFactor":4},"ruleSets":[{"id":"a","playerVersusPlayer":true}]}""")]
    [InlineData("""{"formatVersion":5,"player":{"respawnDelaySeconds":5,"combatTimeoutSeconds":5,"healthRegenerationPerSecond":1,"manaRegenerationPerSecond":1,"equipmentLockoutSeconds":1,},"ammunition":{"batchIntervalSeconds":5},"mobs":{"killCreditRangeMeters":100},"stats":{"powerPerDamagePerSecond":10,"criticalDamageBonusPercent":100,"blockReductionPercent":75,"armorHitFactor":4},"ruleSets":[{"id":"a","playerVersusPlayer":true}]}""")]
    [InlineData("""{"formatVersion":5,"player":{"respawnDelaySeconds":5,"combatTimeoutSeconds":5,"healthRegenerationPerSecond":1,"manaRegenerationPerSecond":1,"equipmentLockoutSeconds":1},"ammunition":{"batchIntervalSeconds":5},"stats":{"powerPerDamagePerSecond":10,"criticalDamageBonusPercent":100,"blockReductionPercent":75,"armorHitFactor":4},"ruleSets":[{"id":"a","playerVersusPlayer":true}]}""")]
    [InlineData("""{"formatVersion":5,"player":{"respawnDelaySeconds":5,"combatTimeoutSeconds":5,"healthRegenerationPerSecond":1,"manaRegenerationPerSecond":1,"equipmentLockoutSeconds":1},"ammunition":{"batchIntervalSeconds":5},"mobs":{"killCreditRangeMeters":0},"stats":{"powerPerDamagePerSecond":10,"criticalDamageBonusPercent":100,"blockReductionPercent":75,"armorHitFactor":4},"ruleSets":[{"id":"a","playerVersusPlayer":true}]}""")]
    [InlineData("""{"formatVersion":5,"player":{"respawnDelaySeconds":5,"combatTimeoutSeconds":5,"healthRegenerationPerSecond":1,"manaRegenerationPerSecond":1,"equipmentLockoutSeconds":1},"ammunition":{"batchIntervalSeconds":5},"mobs":{"killCreditRangeMeters":1001},"stats":{"powerPerDamagePerSecond":10,"criticalDamageBonusPercent":100,"blockReductionPercent":75,"armorHitFactor":4},"ruleSets":[{"id":"a","playerVersusPlayer":true}]}""")]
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
            """{"formatVersion":5,"player":{"maximumHealth":100,"respawnDelaySeconds":5,"combatTimeoutSeconds":5,"healthRegenerationPerSecond":1,"manaRegenerationPerSecond":1,"equipmentLockoutSeconds":1},"ammunition":{"batchIntervalSeconds":5},"mobs":{"killCreditRangeMeters":100},"stats":{"powerPerDamagePerSecond":10,"criticalDamageBonusPercent":100,"blockReductionPercent":75,"armorHitFactor":4},"ruleSets":[{"id":"a","playerVersusPlayer":true}]}"""));

        Assert.Contains("maximumHealth", exception.Message, StringComparison.Ordinal);
    }

    // Format 5 adds the stat rules; a file without them, also one of format 4, is refused, never
    // read with stats that count for nothing.
    [Fact]
    public void AFileWithoutTheStatRulesIsRefused()
    {
        var withoutStats = Assert.Throws<InvalidDataException>(() => CombatRulesLoader.Parse(RulesJson(stats: null)));
        var formatFour = Assert.Throws<InvalidDataException>(() => CombatRulesLoader.Parse(
            RulesJson(stats: null).Replace("\"formatVersion\":5", "\"formatVersion\":4", StringComparison.Ordinal)));

        Assert.Contains("Stat rules are required", withoutStats.Message, StringComparison.Ordinal);
        Assert.Contains("format version", formatFour.Message, StringComparison.Ordinal);
    }

    // Every stat rule is accepted at both of its bounds.
    [Theory]
    [InlineData(1, 0, 0, 1)]
    [InlineData(1000, 1000, 100, 100)]
    public void TheStatRulesMayReachTheirBounds(int power, int critical, int block, int armor)
    {
        var rules = CombatRulesLoader.Parse(RulesJson(StatsJson(power, critical, block, armor)));

        Assert.Equal(new CombatStatRules(power, critical, block, armor), rules.Stats);
    }

    // Each stat rule just outside its bounds is refused with its name.
    [Theory]
    [InlineData(0, 100, 75, 4, "Stats.PowerPerDamagePerSecond")]
    [InlineData(1001, 100, 75, 4, "Stats.PowerPerDamagePerSecond")]
    [InlineData(10, -1, 75, 4, "Stats.CriticalDamageBonusPercent")]
    [InlineData(10, 1001, 75, 4, "Stats.CriticalDamageBonusPercent")]
    [InlineData(10, 100, -1, 4, "Stats.BlockReductionPercent")]
    [InlineData(10, 100, 101, 4, "Stats.BlockReductionPercent")]
    [InlineData(10, 100, 75, 0, "Stats.ArmorHitFactor")]
    [InlineData(10, 100, 75, 101, "Stats.ArmorHitFactor")]
    public void AStatRuleOutsideItsBoundsIsRefused(int power, int critical, int block, int armor, string name)
    {
        var exception = Assert.Throws<InvalidDataException>(() => CombatRulesLoader.Parse(
            RulesJson(StatsJson(power, critical, block, armor))));

        Assert.Contains(name, exception.Message, StringComparison.Ordinal);
    }

    // A stat rule that the file leaves out is refused with its name, never read as 0, which the
    // critical bonus and the block reduction would accept.
    [Theory]
    [InlineData("powerPerDamagePerSecond", "Stats.PowerPerDamagePerSecond")]
    [InlineData("criticalDamageBonusPercent", "Stats.CriticalDamageBonusPercent")]
    [InlineData("blockReductionPercent", "Stats.BlockReductionPercent")]
    [InlineData("armorHitFactor", "Stats.ArmorHitFactor")]
    public void AMissingStatRuleIsRefused(string field, string name)
    {
        var fields = new[]
            {
                "\"powerPerDamagePerSecond\":10",
                "\"criticalDamageBonusPercent\":100",
                "\"blockReductionPercent\":75",
                "\"armorHitFactor\":4"
            }
            .Where(value => !value.StartsWith("\"" + field + "\"", StringComparison.Ordinal));

        var exception = Assert.Throws<InvalidDataException>(() => CombatRulesLoader.Parse(
            RulesJson("{" + string.Join(",", fields) + "}")));

        Assert.Contains(name, exception.Message, StringComparison.Ordinal);
    }

    // A player rule that the file leaves out is refused, also one for which 0 is a valid value.
    [Fact]
    public void AMissingRespawnDelayIsRefused()
    {
        var json = RulesJson(StatsJson(10, 100, 75, 4)).Replace("\"respawnDelaySeconds\":5,", string.Empty, StringComparison.Ordinal);
        Assert.DoesNotContain("respawnDelaySeconds", json, StringComparison.Ordinal);

        var exception = Assert.Throws<InvalidDataException>(() => CombatRulesLoader.Parse(json));

        Assert.Contains("Player.RespawnDelaySeconds", exception.Message, StringComparison.Ordinal);
    }

    // An unknown property in the stat rules is a typo, never a default.
    [Fact]
    public void AnUnknownStatRuleIsRefused()
    {
        var exception = Assert.Throws<InvalidDataException>(() => CombatRulesLoader.Parse(RulesJson(
            """{"powerPerDamagePerSecond":10,"criticalDamageBonusPercent":100,"blockReductionPercent":75,"armorHitFactor":4,"dodgeReductionPercent":100}""")));

        Assert.Contains("dodgeReductionPercent", exception.Message, StringComparison.Ordinal);
    }

    // Nothing regenerates when the rates are 0.
    [Fact]
    public void RegenerationMayBeZero()
    {
        var rules = CombatRulesLoader.Parse("""{"formatVersion":5,"player":{"respawnDelaySeconds":5,"combatTimeoutSeconds":5,"healthRegenerationPerSecond":0,"manaRegenerationPerSecond":0,"equipmentLockoutSeconds":1},"ammunition":{"batchIntervalSeconds":5},"mobs":{"killCreditRangeMeters":100},"stats":{"powerPerDamagePerSecond":10,"criticalDamageBonusPercent":100,"blockReductionPercent":75,"armorHitFactor":4},"ruleSets":[{"id":"a","playerVersusPlayer":true}]}""");

        Assert.Equal(0, rules.HealthRegenerationPerSecond);
        Assert.Equal(0, rules.ManaRegenerationPerSecond);
    }

    // The maximums follow the gear, so a step of regeneration may be as large as the largest
    // maximum that content allows.
    [Fact]
    public void RegenerationMayReachTheLargestMaximumOfContent()
    {
        var rules = CombatRulesLoader.Parse("""{"formatVersion":5,"player":{"respawnDelaySeconds":5,"combatTimeoutSeconds":5,"healthRegenerationPerSecond":1000000,"manaRegenerationPerSecond":1000000,"equipmentLockoutSeconds":1},"ammunition":{"batchIntervalSeconds":5},"mobs":{"killCreditRangeMeters":100},"stats":{"powerPerDamagePerSecond":10,"criticalDamageBonusPercent":100,"blockReductionPercent":75,"armorHitFactor":4},"ruleSets":[{"id":"a","playerVersusPlayer":true}]}""");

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

    // A valid file of format 5 with the given stat rules, or without them when null.
    private static string RulesJson(string? stats)
    {
        var statsSection = stats is null ? string.Empty : "\"stats\":" + stats + ",";
        return "{\"formatVersion\":5,\"player\":{\"respawnDelaySeconds\":5,\"combatTimeoutSeconds\":5,"
            + "\"healthRegenerationPerSecond\":1,\"manaRegenerationPerSecond\":1,\"equipmentLockoutSeconds\":1},"
            + "\"ammunition\":{\"batchIntervalSeconds\":5},\"mobs\":{\"killCreditRangeMeters\":100},"
            + statsSection
            + "\"ruleSets\":[{\"id\":\"a\",\"playerVersusPlayer\":true}]}";
    }

    private static string StatsJson(int power, int critical, int block, int armor)
    {
        return "{\"powerPerDamagePerSecond\":" + power
            + ",\"criticalDamageBonusPercent\":" + critical
            + ",\"blockReductionPercent\":" + block
            + ",\"armorHitFactor\":" + armor + "}";
    }
}

public sealed class CombatMathTests
{
    [Theory]
    [InlineData(10, 0, 10)]
    [InlineData(10, 5, 11)]
    [InlineData(18, 5, 19)]
    [InlineData(9, 5, 9)]
    [InlineData(30, 5, 32)]
    [InlineData(100, 1000, 1100)]
    public void AmmunitionAddsItsBonusRoundedHalfUp(int roll, int bonusPercent, int expected)
    {
        var strike = CombatDamageCalculator.Strike(
            Attack(roll, roll, "normal"),
            bonusPercent,
            CombatStats.ForMob(100),
            CombatRules.Default.Stats,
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
                0,
                CombatStats.ForMob(100),
                CombatRules.Default.Stats,
                30,
                random).Amount)
            .ToArray();

        Assert.Equal(10, rolls.Min());
        Assert.Equal(18, rolls.Max());
    }

    [Theory]
    [InlineData(-1, 5, "normal", 0)]
    [InlineData(10, 5, "normal", 0)]
    [InlineData(1, 5, "poison", 0)]
    [InlineData(1, 5, "normal", -1)]
    [InlineData(1, 5, "normal", 1001)]
    public void InvalidDamageDataIsRejected(int minimum, int maximum, string damageType, int bonus)
    {
        Assert.Throws<ArgumentException>(() => CombatDamageCalculator.Strike(
            Attack(minimum, maximum, damageType),
            bonus,
            CombatStats.ForMob(100),
            CombatRules.Default.Stats,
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
        Assert.Equal(5, loadout.Ammunition.DamageBonusPercent);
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
                Ammunition = new ItemAmmunitionEntry { AmmunitionFamily = "bolt", DamageBonusPercent = 0 }
            }
        ];

        var loadout = new CombatItemCatalog(catalog, 30).Resolve(State(
            Equipped("main_hand", "weapon.training_shortbow", 1),
            Equipped("ammunition", "ammunition.test_bolt", 10)));

        Assert.Equal(CombatLoadoutStatus.AmmunitionIncompatible, loadout.Status);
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
            new ItemCatalogRuntimeDocument { Stats = stats, Definitions = Definitions() },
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
            Stats = GearStatTestData.Stats().Where(stat => stat.Id != GearStatIds.DodgeChance).ToArray()
        };

        var exception = Assert.Throws<ArgumentException>(() => new CombatItemCatalog(document, 30));

        Assert.Contains(GearStatIds.DodgeChance, exception.Message, StringComparison.Ordinal);
        Assert.Throws<ArgumentException>(() => new CombatItemCatalog(new ItemCatalogRuntimeDocument(), 30));
    }

    // The checked-in content: 100 health and mana without gear, and 110 health in the Leather
    // Jerkin.
    [Fact]
    public void TheLeatherJerkinOfTheContentGivesOneHundredAndTenHealth()
    {
        var catalog = new CombatItemCatalog(ItemCatalogTestData.Compile(), 30);

        var stats = catalog.ResolveStats(State(Equipped("body", "armor.leather_jerkin")));

        Assert.Equal((100, 100), (catalog.BaseStats.MaximumHealth, catalog.BaseStats.MaximumMana));
        Assert.Equal((110, 100, 4), (stats.MaximumHealth, stats.MaximumMana, stats.Armor));
    }

    private static CombatItemCatalog Catalog(params ItemDefinition[] extra)
    {
        return new CombatItemCatalog(
            new ItemCatalogRuntimeDocument { Stats = GearStatTestData.Stats(), Definitions = [.. Definitions(), .. extra] },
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
