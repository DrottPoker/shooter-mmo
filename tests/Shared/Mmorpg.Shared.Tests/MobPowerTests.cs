using System.Numerics;
using Mmorpg.Testing.Content;
using Mmorpg.WorldData.Actors;
using Mmorpg.WorldData.Combat;
using Mmorpg.WorldData.Items;

namespace Mmorpg.Shared.Tests;

// Mob Power with the checked-in stat catalog and stat rules: 2 x sqrt(D x O) - B in tenths, where
// a point of Health is worth 1, a point of Power 2, ten Power give one damage per second, and a
// character's base health is 100.
public sealed class MobPowerTests
{
    private static readonly ItemCatalogRuntimeDocument Items = ItemCatalogTestData.Compile();

    // The Mobs of today: the Feral Alpha with 240 health and 7-12 every 2.4 s, and the Feral Wolf
    // with 50 health and 4-9 every 1.8 s.
    [Theory]
    [InlineData("mob.feral_alpha", 1757)]
    [InlineData("mob.feral_wolf", 202)]
    public void TheMobsOfTodayHaveTheirPower(string profileId, long expectedTenths)
    {
        var profile = WorldActorTestData.CompileCatalog().CombatProfiles.Single(value => value.Id == profileId);

        Assert.Equal(expectedTenths, PowerOf(profile));
    }

    // With the same damage per second, more health raises the Power, and much health with little
    // damage stays below what a plain sum would say.
    [Theory]
    [InlineData(240, 8, 2f, 1771)]
    [InlineData(150, 17, 2f, 2194)]
    [InlineData(240, 7, 2.4f, 1366)]
    public void HealthAndDamageMeetInTheMiddle(int health, int damage, float intervalSeconds, long expectedTenths)
    {
        Assert.Equal(expectedTenths, PowerOf(Profile(health, damage, damage, intervalSeconds)));
    }

    [Fact]
    public void MoreHealthAtTheSameDamageRaisesThePower()
    {
        Assert.True(PowerOf(Profile(240, 4, 9, 1.8f)) > PowerOf(Profile(50, 4, 9, 1.8f)));
    }

    // The stat multiplier 250 makes the Feral Wolf an elite of 125 health and 10-23 damage.
    [Fact]
    public void AStatMultiplierRaisesThePower()
    {
        var actors = WorldActorTestData.LoadActors();
        actors.CombatProfiles.Single(value => value.Id == "mob.feral_wolf").StatMultiplierPercent = 250;
        var elite = WorldActorCompiler.CompileCatalog(actors, WorldActorTestData.ItemCatalog).CombatProfiles.Single(value => value.Id == "mob.feral_wolf");

        Assert.Equal((125, 10, 23), (elite.MaximumHealth, elite.MinimumDamage, elite.MaximumDamage));
        Assert.Equal(2028, PowerOf(elite));
        Assert.True(PowerOf(elite) > PowerOf(Profile(50, 4, 9, 1.8f)));
    }

    // Every stat that a Mob may carry adds to its side of the fight.
    [Theory]
    [InlineData(GearStatIds.CriticalChance)]
    [InlineData(GearStatIds.Armor)]
    [InlineData(GearStatIds.MagicDefense)]
    [InlineData(GearStatIds.Penetration)]
    [InlineData(GearStatIds.BlockChance)]
    [InlineData(GearStatIds.DodgeChance)]
    public void EveryMobStatRaisesThePower(string statId)
    {
        var plain = Profile(50, 4, 9, 1.8f);
        var withStat = Profile(50, 4, 9, 1.8f, (statId, 5));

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

    // The offensive side counts a Mob's damage exactly as a weapon's damage counts in its Gear
    // Power.
    [Theory]
    [InlineData(CombatStyleIds.Melee, 4, 9, 1.8f)]
    [InlineData(CombatStyleIds.Melee, 11, 19, 2.4f)]
    [InlineData(CombatStyleIds.Ranged, 7, 13, 2f)]
    [InlineData(CombatStyleIds.Magic, 1, 3, 0.5f)]
    [InlineData(CombatStyleIds.Melee, 100_000, 100_000, 0.5f)]
    [InlineData(CombatStyleIds.Magic, 0, 1, 60f)]
    public void TheOffensiveSideAgreesWithTheGearPowerOfAnEqualWeapon(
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
            GearPower.OfDefinition(weapon, Items.Stats, Items.WeaponFamilies, Items.StatRules),
            MobPower.OffensiveTenths(profile, Items.Stats, Items.StatRules));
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

    // The formula with exact big integers: round((2 x sqrt(D x O) - B) / 10), at least 0, where
    // O is the offensive side as a fraction over 2 x interval ms.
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
        var offensiveNumerator = (new BigInteger(profile.MinimumDamage) + profile.MaximumDamage)
            * Items.StatRules.PowerPerDamagePerSecond
            * Value(GearPower.PowerStatOf(profile.AttackStyle))
            * 1000
            + (((Stat(GearStatIds.CriticalChance) * Value(GearStatIds.CriticalChance))
                + (Stat(GearStatIds.Penetration) * Value(GearStatIds.Penetration))) * 2 * milliseconds);
        var square = 2 * defensive * offensiveNumerator / milliseconds;
        var root = BigSquareRoot(square);
        var health = Items.Stats.Single(stat => stat.Id == GearStatIds.Health);
        var above = root - ((long)health.BaseValue * health.GearPowerValueHundredths);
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
