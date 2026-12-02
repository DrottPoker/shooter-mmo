using System.Numerics;
using Mmorpg.Testing.Content;
using Mmorpg.WorldData.Actors;
using Mmorpg.WorldData.Combat;
using Mmorpg.WorldData.Items;

namespace Mmorpg.Shared.Tests;

// Mob Power with the checked-in stat catalog and stat rules: ((P + W) / P) x sqrt(D x O) - B in
// tenths, where a point of Health is worth 1, a point of Power 2, ten Power give one damage per
// second, so P is 20, a weapon's own damage per second is worth W = 6, so the factor is 1.3, and
// a character's base health is 50.
public sealed class MobPowerTests
{
    private static readonly ItemCatalogRuntimeDocument Items = ItemCatalogTestData.Compile();

    // The Mobs of today: the Feral Alpha with 240 health and 7-12 every 2.4 s has the sides 240
    // and 79.17, so 1.3 x 137.84 - 50 = 129.2. The Feral Wolf with 50 health and 4-9 every 1.8 s
    // has the sides 50 and 72.22, so 1.3 x 60.09 - 50 = 28.1.
    [Theory]
    [InlineData("mob.feral_alpha", 1292)]
    [InlineData("mob.feral_wolf", 281)]
    public void TheMobsOfTodayHaveTheirPower(string profileId, long expectedTenths)
    {
        var profile = WorldActorTestData.CompileCatalog().CombatProfiles.Single(value => value.Id == profileId);

        Assert.Equal(expectedTenths, PowerOf(profile));
    }

    // With W equal to P the factor is 2 again, and the Power is the one of 2 x sqrt(D x O) - B:
    // 225.7 for the Feral Alpha and 70.2 for the Feral Wolf.
    [Theory]
    [InlineData("mob.feral_alpha", 2257)]
    [InlineData("mob.feral_wolf", 702)]
    public void AWeaponDamageValueEqualToThePowerGivesTheFactorTwo(string profileId, long expectedTenths)
    {
        var profile = WorldActorTestData.CompileCatalog().CombatProfiles.Single(value => value.Id == profileId);
        var rules = RulesWithWeaponValue(2000);

        Assert.Equal(expectedTenths, MobPower.OfProfile(profile, Items.Stats, rules));
    }

    // With the same damage per second, more health raises the Power, and much health with little
    // damage stays below what a plain sum would say.
    [Theory]
    [InlineData(240, 8, 2f, 1301)]
    [InlineData(150, 17, 2f, 1576)]
    [InlineData(240, 7, 2.4f, 1038)]
    public void HealthAndDamageMeetInTheMiddle(int health, int damage, float intervalSeconds, long expectedTenths)
    {
        Assert.Equal(expectedTenths, PowerOf(Profile(health, damage, damage, intervalSeconds)));
    }

    [Fact]
    public void MoreHealthAtTheSameDamageRaisesThePower()
    {
        Assert.True(PowerOf(Profile(240, 4, 9, 1.8f)) > PowerOf(Profile(50, 4, 9, 1.8f)));
    }

    // The stat multiplier 250 makes the Feral Wolf an elite of 125 health and 10-23 damage:
    // 1.3 x sqrt(125 x 183.33) - 50 = 146.8.
    [Fact]
    public void AStatMultiplierRaisesThePower()
    {
        var actors = WorldActorTestData.LoadActors();
        actors.CombatProfiles.Single(value => value.Id == "mob.feral_wolf").StatMultiplierPercent = 250;
        var elite = WorldActorCompiler.CompileCatalog(actors, WorldActorTestData.ItemCatalog).CombatProfiles.Single(value => value.Id == "mob.feral_wolf");

        Assert.Equal((125, 10, 23), (elite.MaximumHealth, elite.MinimumDamage, elite.MaximumDamage));
        Assert.Equal(1468, PowerOf(elite));
        Assert.True(PowerOf(elite) > PowerOf(Profile(50, 4, 9, 1.8f)));
    }

    // Every stat that a Mob may carry adds to its side of the fight, here on the Feral Alpha's
    // values, whose Power is above 0.
    [Theory]
    [InlineData(GearStatIds.CriticalChance)]
    [InlineData(GearStatIds.Armor)]
    [InlineData(GearStatIds.MagicDefense)]
    [InlineData(GearStatIds.Penetration)]
    [InlineData(GearStatIds.BlockChance)]
    [InlineData(GearStatIds.DodgeChance)]
    public void EveryMobStatRaisesThePower(string statId)
    {
        var plain = Profile(240, 7, 12, 2.4f);
        var withStat = Profile(240, 7, 12, 2.4f, (statId, 5));

        Assert.True(PowerOf(withStat) > PowerOf(plain), statId + " raises the Power.");
    }

    // Armor 10 is worth 20 Gear Power on the defensive side, Penetration 10 the same on the
    // offensive side.
    [Fact]
    public void TheSidesCountTheStatsWithTheirValues()
    {
        var profile = Profile(50, 4, 9, 1.8f, (GearStatIds.Armor, 10), (GearStatIds.Penetration, 10));

        Assert.Equal(700, MobPower.DefensiveTenths(profile, Items.Stats, Items.StatRules));
        Assert.Equal(922, MobPower.OffensiveTenths(profile, Items.Stats, Items.StatRules));
    }

    // A Mob weaker than a character without gear has no Power.
    [Theory]
    [InlineData(10, 0, 1, 60f)]
    [InlineData(1, 0, 1, 0.5f)]
    [InlineData(100, 0, 0, 2f)]
    public void AMobWeakerThanTheBaseHasNoPower(int health, int minimumDamage, int maximumDamage, float intervalSeconds)
    {
        Assert.Equal(0, PowerOf(Profile(health, minimumDamage, maximumDamage, intervalSeconds)));
    }

    // The offensive side counts a Mob's damage as the Power that would give it: as a weapon's
    // own damage counts in Gear Power when its value W equals that Power's P of 20.
    [Theory]
    [InlineData(CombatStyleIds.Melee, 4, 9, 1.8f)]
    [InlineData(CombatStyleIds.Melee, 11, 19, 2.4f)]
    [InlineData(CombatStyleIds.Ranged, 7, 13, 2f)]
    [InlineData(CombatStyleIds.Magic, 1, 3, 0.5f)]
    [InlineData(CombatStyleIds.Melee, 100_000, 100_000, 0.5f)]
    [InlineData(CombatStyleIds.Magic, 0, 1, 60f)]
    public void TheOffensiveSideCountsTheDamageAsThePowerThatWouldGiveIt(
        string combatStyle,
        int minimumDamage,
        int maximumDamage,
        float intervalSeconds)
    {
        var weapon = new ItemDefinition
        {
            Id = "test.weapon",
            Category = ItemCategoryIds.Weapon,
            Stats = [],
            Weapon = new ItemWeaponEntry
            {
                WeaponFamily = Items.WeaponFamilies.First(family => family.CombatStyle == combatStyle).Id,
                MinimumDamage = minimumDamage,
                MaximumDamage = maximumDamage,
                AttackIntervalSeconds = intervalSeconds
            }
        };
        var profile = Profile(100, minimumDamage, maximumDamage, intervalSeconds);
        profile.AttackStyle = combatStyle;

        Assert.Equal(
            GearPower.OfDefinition(weapon, Items.Stats, RulesWithWeaponValue(2000)),
            MobPower.OffensiveTenths(profile, Items.Stats, Items.StatRules));
    }

    // A Mob's offensive side follows the value of its attack style's Power stat, unlike a weapon's
    // Gear Power: with Ranged Power worth 3 and Magic Power 4, 10-18 every 2.4 s, 5.83 damage per
    // second, is 116.7 in melee, 175 ranged, and 233.3 with magic.
    [Theory]
    [InlineData(CombatStyleIds.Melee, 1167)]
    [InlineData(CombatStyleIds.Ranged, 1750)]
    [InlineData(CombatStyleIds.Magic, 2333)]
    public void TheOffensiveSideFollowsThePowerStatOfTheAttackStyle(string combatStyle, long expectedTenths)
    {
        var stats = ItemCatalogTestData.Compile().Stats;
        stats.Single(stat => stat.Id == GearStatIds.RangedPower).GearPowerValueHundredths = 300;
        stats.Single(stat => stat.Id == GearStatIds.MagicPower).GearPowerValueHundredths = 400;
        var profile = Profile(100, 10, 18, 2.4f);
        profile.AttackStyle = combatStyle;

        Assert.Equal(expectedTenths, MobPower.OffensiveTenths(profile, stats, Items.StatRules));
    }

    // Without a value of the attack style's Power stat, P is 0 and so is the Power.
    [Fact]
    public void APowerStatWithoutAValueGivesNoPower()
    {
        var stats = ItemCatalogTestData.Compile().Stats;
        stats.Single(stat => stat.Id == GearStatIds.MeleePower).GearPowerValueHundredths = 0;
        var profile = Profile(240, 7, 12, 2.4f, (GearStatIds.CriticalChance, 10), (GearStatIds.Penetration, 10));

        Assert.Equal(0, MobPower.OfProfile(profile, stats, Items.StatRules));
        Assert.True(PowerOf(profile) > 0);
    }

    [Theory]
    [InlineData(0L, 0L)]
    [InlineData(1L, 1L)]
    [InlineData(2L, 1L)]
    [InlineData(3L, 1L)]
    [InlineData(4L, 2L)]
    [InlineData(8L, 2L)]
    [InlineData(9L, 3L)]
    [InlineData(10L, 3L)]
    [InlineData(99L, 9L)]
    [InlineData(100L, 10L)]
    [InlineData(101L, 10L)]
    [InlineData(759_994_624L, 27_568L)]
    [InlineData(760_000_000L, 27_568L)]
    [InlineData(760_049_760L, 27_568L)]
    [InlineData(760_049_761L, 27_569L)]
    [InlineData(4_611_686_014_132_420_608L, 2_147_483_646L)]
    [InlineData(4_611_686_014_132_420_609L, 2_147_483_647L)]
    [InlineData(4_611_686_018_427_387_904L, 2_147_483_648L)]
    [InlineData(9_223_372_030_926_249_000L, 3_037_000_498L)]
    [InlineData(9_223_372_030_926_249_001L, 3_037_000_499L)]
    [InlineData(long.MaxValue, 3_037_000_499L)]
    public void TheIntegerSquareRootIsTheLargestRootWhoseSquareFits(long value, long expected)
    {
        Assert.Equal(expected, MobPower.IntegerSquareRoot(value));
    }

    [Fact]
    public void TheIntegerSquareRootHoldsAroundEverySquare()
    {
        var roots = new long[] { 2, 3, 7, 1000, 46_341, 1_000_003, 2_147_483_647, 3_037_000_498 };
        foreach (var root in roots)
        {
            var square = root * root;
            Assert.Equal(root - 1, MobPower.IntegerSquareRoot(square - 1));
            Assert.Equal(root, MobPower.IntegerSquareRoot(square));
            Assert.Equal(root, MobPower.IntegerSquareRoot(square + 1));
        }

        Assert.Throws<ArgumentOutOfRangeException>(() => MobPower.IntegerSquareRoot(-1));
    }

    // The largest Mobs that content allows need more than 64 bits for D x O; the Power still
    // matches the formula computed with exact big integers.
    [Theory]
    [InlineData(1_000_000, 100_000, 100_000, 0.5f, 1_000_000)]
    [InlineData(1_000_000, 100_000, 100_000, 60f, 1_000_000)]
    [InlineData(1_000_000, 50_000, 100_000, 0.5f, 0)]
    [InlineData(500_000, 1, 2, 0.5f, 1_000_000)]
    [InlineData(3_000, 40, 60, 1.7f, 77)]
    public void ExtremeMobsMatchTheExactFormula(
        int health,
        int minimumDamage,
        int maximumDamage,
        float intervalSeconds,
        int statValue)
    {
        var profile = statValue == 0
            ? Profile(health, minimumDamage, maximumDamage, intervalSeconds)
            : Profile(
                health,
                minimumDamage,
                maximumDamage,
                intervalSeconds,
                (GearStatIds.CriticalChance, Math.Min(statValue, 100)),
                (GearStatIds.Armor, statValue),
                (GearStatIds.MagicDefense, statValue),
                (GearStatIds.Penetration, statValue),
                (GearStatIds.BlockChance, Math.Min(statValue, 100)),
                (GearStatIds.DodgeChance, Math.Min(statValue, 100)));

        Assert.Equal(ExactPower(profile), PowerOf(profile));
    }

    private static long PowerOf(WorldActorCombatProfileDefinition profile)
    {
        return MobPower.OfProfile(profile, Items.Stats, Items.StatRules);
    }

    // The checked-in stat rules with another weapon damage value.
    private static GearStatRulesEntry RulesWithWeaponValue(int weaponValueHundredths)
    {
        var rules = ItemCatalogTestData.Compile().StatRules;
        rules.WeaponDamageGearPowerValueHundredths = weaponValueHundredths;
        return rules;
    }

    private static WorldActorCombatProfileDefinition Profile(
        int health,
        int minimumDamage,
        int maximumDamage,
        float intervalSeconds,
        params (string StatId, int Value)[] stats)
    {
        return new WorldActorCombatProfileDefinition
        {
            Id = "mob.test",
            MaximumHealth = health,
            AttackStyle = CombatStyleIds.Melee,
            AttackDamageType = DamageTypeIds.Normal,
            MinimumDamage = minimumDamage,
            MaximumDamage = maximumDamage,
            AttackIntervalSeconds = intervalSeconds,
            AttackRange = 1.5f,
            Stats = stats.Select(stat => new ItemStatValueEntry { StatId = stat.StatId, Value = stat.Value }).ToArray()
        };
    }

    // The formula with exact big integers: root = floor(2 x sqrt(D x O)), scaled = round(root x
    // (P + W) / (2 x P)), and round((scaled - B) / 10), at least 0, where O is the offensive side
    // as a fraction over 2 x interval ms.
    private static long ExactPower(WorldActorCombatProfileDefinition profile)
    {
        long Value(string statId) => Items.Stats.Single(stat => stat.Id == statId).GearPowerValueHundredths;
        long Stat(string statId) => profile.Stats.SingleOrDefault(stat => stat.StatId == statId)?.Value ?? 0;
        var milliseconds = (long)Math.Round((double)profile.AttackIntervalSeconds * 1000d, MidpointRounding.AwayFromZero);
        var defensive = new BigInteger(profile.MaximumHealth) * Value(GearStatIds.Health)
            + (Stat(GearStatIds.Armor) * Value(GearStatIds.Armor))
            + (Stat(GearStatIds.MagicDefense) * Value(GearStatIds.MagicDefense))
            + (Stat(GearStatIds.BlockChance) * Value(GearStatIds.BlockChance))
            + (Stat(GearStatIds.DodgeChance) * Value(GearStatIds.DodgeChance));
        var power = Items.StatRules.PowerPerDamagePerSecond * Value(GearPower.PowerStatOf(profile.AttackStyle));
        var offensiveNumerator = (new BigInteger(profile.MinimumDamage) + profile.MaximumDamage)
            * power
            * 1000
            + (((Stat(GearStatIds.CriticalChance) * Value(GearStatIds.CriticalChance))
                + (Stat(GearStatIds.Penetration) * Value(GearStatIds.Penetration))) * 2 * milliseconds);
        var square = 2 * defensive * offensiveNumerator / milliseconds;
        var root = BigSquareRoot(square);
        var factorNumerator = root * (power + Items.StatRules.WeaponDamageGearPowerValueHundredths);
        var scaled = BigInteger.DivRem(factorNumerator, 2 * power, out var rest);
        if (2 * rest >= 2 * power)
        {
            scaled += 1;
        }

        var health = Items.Stats.Single(stat => stat.Id == GearStatIds.Health);
        var above = scaled - ((long)health.BaseValue * health.GearPowerValueHundredths);
        return above <= 0 ? 0 : (long)((above + 5) / 10);
    }

    private static BigInteger BigSquareRoot(BigInteger value)
    {
        if (value < 2)
        {
            return value;
        }

        var root = value;
        var next = (root + 1) / 2;
        while (next < root)
        {
            root = next;
            next = (root + (value / root)) / 2;
        }

        return root;
    }
}
