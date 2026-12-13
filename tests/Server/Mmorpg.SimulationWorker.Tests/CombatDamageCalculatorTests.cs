using Mmorpg.SimulationWorker.Combat;
using Mmorpg.WorldData.Combat;

namespace Mmorpg.SimulationWorker.Tests;

// The damage order with the stats, in whole numbers: the strike at the release (the weapon's roll,
// the ammunition's roll, the attacker's Power, a critical hit) and its resolution at the impact (a
// dodge, a block, Armor or Magic Defense less Penetration, at least 1). Every roll comes from a
// scripted sequence that the test consumes exactly, so a roll that is made or skipped shows.
public sealed class CombatDamageCalculatorTests
{
    private const int TickRateHz = 30;
    private static readonly CombatStatRules Rules = new(10, 100, 75, 4, 50);
    private static readonly AmmunitionDamage BronzeArrow = new(1, 3);

    // Armor is measured against the hit: a strike of 100 against these Armor values.
    [Theory]
    [InlineData(0, 100)]
    [InlineData(50, 89)]
    [InlineData(100, 80)]
    [InlineData(200, 67)]
    [InlineData(400, 50)]
    [InlineData(800, 33)]
    public void ArmorRemovesItsShareOfTheHit(int armor, int expected)
    {
        var random = new ScriptedRoll();

        var hit = CombatDamageCalculator.Resolve(Physical(100), Target(armor: armor), Rules, random);

        Assert.Equal(new CombatHit(expected, CombatHitOutcome.None), hit);
        random.AssertConsumed();
    }

    // 20 Melee Power adds 2 damage per second, 5 per hit of an Iron Sword that hits every 72 ticks,
    // so its 11 to 19 become 16 to 24. The sword's roll is the only roll.
    [Theory]
    [InlineData(11, 16)]
    [InlineData(15, 20)]
    [InlineData(19, 24)]
    public void PowerAddsDamagePerSecondOverTheInterval(int roll, int expected)
    {
        var random = new ScriptedRoll(roll);

        var strike = CombatDamageCalculator.Strike(IronSword(), null, Attacker(meleePower: 20), Rules, TickRateHz, random);

        Assert.Equal(expected, strike.Amount);
        Assert.False(strike.Critical);
        Assert.False(strike.Magic);
        random.AssertConsumed();
        Assert.Equal(new[] { (11, 19) }, random.Calls);
    }

    // An off-hand Iron Sword deals half of the whole strike, its Power included, rounded half away
    // from zero: 20 Melee Power adds 5 per hit, so a roll of 11 is 16 and half 8, and a roll of 12
    // is 17 and half 8.5, which is 9. A roll of 11 without Power is 5.5, which is 6.
    [Theory]
    [InlineData(11, 20, 8)]
    [InlineData(12, 20, 9)]
    [InlineData(19, 20, 12)]
    [InlineData(11, 0, 6)]
    [InlineData(13, 0, 7)]
    public void AnOffHandAttackDealsItsShareOfTheWholeStrike(int roll, int meleePower, int expected)
    {
        var random = new ScriptedRoll(roll);

        var strike = CombatDamageCalculator.Strike(OffHandIronSword(), null, Attacker(meleePower: meleePower), Rules, TickRateHz, random);

        Assert.Equal((expected, false), (strike.Amount, strike.Critical));
        random.AssertConsumed();
    }

    // The critical hit comes after the share: 17 halves to 9, which doubles to 18, where doubling
    // first would give 17.
    [Fact]
    public void AnOffHandCriticalHitDoublesTheShare()
    {
        var random = new ScriptedRoll(12, 5);

        var strike = CombatDamageCalculator.Strike(
            OffHandIronSword(),
            null,
            Attacker(meleePower: 20, criticalChance: 5),
            Rules,
            TickRateHz,
            random);

        Assert.Equal((18, true), (strike.Amount, strike.Critical));
        Assert.Equal(new[] { (11, 19), (1, 100) }, random.Calls);
        random.AssertConsumed();
    }

    // Armor and a dodge meet an off-hand hit as any hit, and a hit that is not dodged deals at
    // least 1 also when its share rounds to 0.
    [Fact]
    public void AnOffHandHitMeetsTheTargetAsAnyHit()
    {
        var zero = CombatDamageCalculator.Strike(
            OffHandIronSword() with { MinimumDamage = 0, MaximumDamage = 1 },
            null,
            Attacker(),
            Rules,
            TickRateHz,
            new ScriptedRoll(0));
        Assert.Equal(0, zero.Amount);
        Assert.Equal(new CombatHit(1, CombatHitOutcome.None), CombatDamageCalculator.Resolve(zero, Target(), Rules, new ScriptedRoll()));
        Assert.Equal(
            new CombatHit(0, CombatHitOutcome.Dodged),
            CombatDamageCalculator.Resolve(zero, Target(dodgeChance: 10), Rules, new ScriptedRoll(10)));

        // A share of 50 against Armor 50 keeps 200 / 250 of it, 40.
        Assert.Equal(new CombatHit(40, CombatHitOutcome.None), CombatDamageCalculator.Resolve(Physical(50), Target(armor: 50), Rules, new ScriptedRoll()));
    }

    // Only the Power of the attack's own style counts.
    [Fact]
    public void OnlyThePowerOfTheAttacksStyleCounts()
    {
        var strike = CombatDamageCalculator.Strike(
            IronSword(),
            null,
            Attacker(rangedPower: 1000, magicPower: 1000),
            Rules,
            TickRateHz,
            new ScriptedRoll(11));

        Assert.Equal(11, strike.Amount);
    }

    // The arrow's roll adds to the weapon's roll, and the Power comes after both: a weapon roll of
    // 10 and an arrow roll of 2 with 20 Ranged Power over 60 ticks (2 s, +4) is 10 + 2 + 4 = 16.
    [Fact]
    public void TheArrowRollAddsToTheWeaponRollBeforeThePower()
    {
        var random = new ScriptedRoll(10, 2);

        var strike = CombatDamageCalculator.Strike(Shortbow(), BronzeArrow, Attacker(rangedPower: 20), Rules, TickRateHz, random);

        Assert.Equal(16, strike.Amount);
        Assert.Equal(new[] { (10, 18), (1, 3) }, random.Calls);
        random.AssertConsumed();
    }

    // The arrow's roll comes after the weapon's roll and before the critical roll, and a critical
    // hit doubles both: (10 + 3) x 2 = 26.
    [Fact]
    public void TheArrowRollComesBetweenTheWeaponRollAndTheCriticalRoll()
    {
        var random = new ScriptedRoll(10, 3, 5);

        var strike = CombatDamageCalculator.Strike(Shortbow(), BronzeArrow, Attacker(criticalChance: 5), Rules, TickRateHz, random);

        Assert.Equal((26, true), (strike.Amount, strike.Critical));
        Assert.Equal(new[] { (10, 18), (1, 3), (1, 100) }, random.Calls);
        random.AssertConsumed();
    }

    // Ammunition that adds nothing still makes its roll, so the roll order never depends on the
    // ammunition's numbers.
    [Fact]
    public void AZeroToZeroArrowStillMakesItsRoll()
    {
        var random = new ScriptedRoll(10, 0);

        var strike = CombatDamageCalculator.Strike(Shortbow(), new AmmunitionDamage(0, 0), Attacker(), Rules, TickRateHz, random);

        Assert.Equal(10, strike.Amount);
        Assert.Equal(new[] { (10, 18), (0, 0) }, random.Calls);
        random.AssertConsumed();
    }

    // An attack that spends no ammunition makes no ammunition roll.
    [Fact]
    public void AnAttackWithoutAmmunitionMakesNoAmmunitionRoll()
    {
        var random = new ScriptedRoll(10);

        var strike = CombatDamageCalculator.Strike(Shortbow(), null, Attacker(), Rules, TickRateHz, random);

        Assert.Equal(10, strike.Amount);
        Assert.Equal(new[] { (10, 18) }, random.Calls);
        random.AssertConsumed();
    }

    // An invalid ammunition range is invalid damage data, as an invalid weapon range is.
    [Theory]
    [InlineData(-1, 3)]
    [InlineData(3, 1)]
    [InlineData(0, CombatContentRules.MaximumDamage + 1)]
    public void AnInvalidAmmunitionRangeThrows(int minimum, int maximum)
    {
        Assert.Throws<ArgumentException>(() => CombatDamageCalculator.Strike(
            Shortbow(),
            new AmmunitionDamage(minimum, maximum),
            Attacker(),
            Rules,
            TickRateHz,
            new ScriptedRoll(10, 1)));
    }

    // The Power rounds half away from zero: 10 Ranged Power over 15 ticks adds 0.5, which is 1.
    [Fact]
    public void ThePowerRoundsHalfAwayFromZero()
    {
        var bow = Attack(CombatStyleIds.Ranged, 10, 10, intervalTicks: 15);

        var strike = CombatDamageCalculator.Strike(bow, new AmmunitionDamage(1, 1), Attacker(rangedPower: 10), Rules, TickRateHz, new ScriptedRoll(10, 1));

        Assert.Equal(12, strike.Amount);
    }

    // A critical hit doubles the strike: the critical roll follows the damage roll and hits at or
    // below the chance.
    [Theory]
    [InlineData(5, true, 30)]
    [InlineData(6, false, 15)]
    public void ACriticalHitDoublesTheStrike(int criticalRoll, bool critical, int expected)
    {
        var random = new ScriptedRoll(15, criticalRoll);

        var strike = CombatDamageCalculator.Strike(
            Attack(CombatStyleIds.Melee, 15, 15),
            null,
            Attacker(criticalChance: 5),
            Rules,
            TickRateHz,
            random);

        Assert.Equal((expected, critical), (strike.Amount, strike.Critical));
        Assert.Equal(new[] { (15, 15), (1, 100) }, random.Calls);
        random.AssertConsumed();
    }

    // Without a Critical Chance the strike makes no critical roll at all.
    [Fact]
    public void AnAttackerWithoutCriticalChanceMakesOnlyTheDamageRoll()
    {
        var random = new ScriptedRoll(15);

        var strike = CombatDamageCalculator.Strike(Attack(CombatStyleIds.Melee, 15, 15), null, Attacker(), Rules, TickRateHz, random);

        Assert.Equal((15, false), (strike.Amount, strike.Critical));
        random.AssertConsumed();
    }

    // A blocked strike of 100 loses 75 %, and the Armor share is measured against the hit before
    // the block: 25 without Armor and 20 against Armor 100.
    [Theory]
    [InlineData(0, 10, 25, CombatHitOutcome.Blocked)]
    [InlineData(100, 10, 20, CombatHitOutcome.Blocked)]
    [InlineData(0, 11, 100, CombatHitOutcome.None)]
    [InlineData(100, 11, 80, CombatHitOutcome.None)]
    public void ABlockTakesThreeQuartersOff(int armor, int blockRoll, int expected, CombatHitOutcome outcome)
    {
        var random = new ScriptedRoll(blockRoll);

        var hit = CombatDamageCalculator.Resolve(Physical(100), Target(armor: armor, blockChance: 10), Rules, random);

        Assert.Equal(new CombatHit(expected, outcome), hit);
        Assert.Equal(new[] { (1, 100) }, random.Calls);
        random.AssertConsumed();
    }

    // The dodge roll comes first; a dodged attack deals nothing, is only dodged even when it was a
    // critical hit, and makes no block roll.
    [Fact]
    public void ADodgedAttackDealsNothingAndMakesNoBlockRoll()
    {
        var random = new ScriptedRoll(10);

        var hit = CombatDamageCalculator.Resolve(
            Physical(100) with { Critical = true },
            Target(dodgeChance: 10, blockChance: 30),
            Rules,
            random);

        Assert.Equal(new CombatHit(0, CombatHitOutcome.Dodged), hit);
        Assert.Equal(new[] { (1, 100) }, random.Calls);
        random.AssertConsumed();
    }

    // An attack that is not dodged rolls the block next, and a critical hit stays critical.
    [Fact]
    public void AnAttackThatIsNotDodgedRollsTheBlockNext()
    {
        var random = new ScriptedRoll(11, 30);

        var hit = CombatDamageCalculator.Resolve(
            Physical(100) with { Critical = true },
            Target(dodgeChance: 10, blockChance: 30),
            Rules,
            random);

        Assert.Equal(new CombatHit(25, CombatHitOutcome.Critical | CombatHitOutcome.Blocked), hit);
        Assert.Equal(new[] { (1, 100), (1, 100) }, random.Calls);
        random.AssertConsumed();
    }

    // A target with a Block Chance but no Dodge Chance makes only the block roll.
    [Fact]
    public void ATargetWithoutDodgeChanceMakesOnlyTheBlockRoll()
    {
        var random = new ScriptedRoll(31);

        var hit = CombatDamageCalculator.Resolve(Physical(100), Target(blockChance: 30), Rules, random);

        Assert.Equal(new CombatHit(100, CombatHitOutcome.None), hit);
        random.AssertConsumed();
    }

    // An attack between combatants without chances makes exactly one roll: the damage roll.
    [Fact]
    public void AnAttackWithoutChancesMakesExactlyOneRoll()
    {
        var random = new ScriptedRoll(14);

        var strike = CombatDamageCalculator.Strike(IronSword(), null, Attacker(), Rules, TickRateHz, random);
        var hit = CombatDamageCalculator.Resolve(strike, Target(), Rules, random);

        Assert.Equal(new CombatHit(14, CombatHitOutcome.None), hit);
        Assert.Equal(new[] { (11, 19) }, random.Calls);
        random.AssertConsumed();
    }

    // Penetration takes the defense off point for point and never below zero.
    [Theory]
    [InlineData(30, 100, 85)]
    [InlineData(0, 70, 85)]
    [InlineData(300, 100, 100)]
    [InlineData(100, 100, 100)]
    public void PenetrationLowersTheDefensePointForPoint(int penetration, int armor, int expected)
    {
        var hit = CombatDamageCalculator.Resolve(
            Physical(100) with { Penetration = penetration },
            Target(armor: armor),
            Rules,
            new ScriptedRoll());

        Assert.Equal(expected, hit.Damage);
    }

    // The attacker's Penetration travels with the strike, never below zero.
    [Fact]
    public void TheStrikeCarriesTheAttackersPenetration()
    {
        Assert.Equal(
            30,
            CombatDamageCalculator.Strike(IronSword(), null, Attacker(penetration: 30), Rules, TickRateHz, new ScriptedRoll(11)).Penetration);
        Assert.Equal(
            0,
            CombatDamageCalculator.Strike(IronSword(), null, Attacker(penetration: -30), Rules, TickRateHz, new ScriptedRoll(11)).Penetration);
    }

    // A Magic strike ignores Armor and meets Magic Defense, and a physical one the other way round.
    [Fact]
    public void AMagicStrikeMeetsMagicDefenseInsteadOfArmor()
    {
        var staff = CombatDamageCalculator.Strike(
            Attack(CombatStyleIds.Magic, 100, 100),
            null,
            Attacker(),
            Rules,
            TickRateHz,
            new ScriptedRoll(100));

        Assert.True(staff.Magic);
        Assert.Equal(100, CombatDamageCalculator.Resolve(staff, Target(armor: 800), Rules, new ScriptedRoll()).Damage);
        Assert.Equal(80, CombatDamageCalculator.Resolve(staff, Target(armor: 800, magicDefense: 100), Rules, new ScriptedRoll()).Damage);
        Assert.Equal(100, CombatDamageCalculator.Resolve(Physical(100), Target(magicDefense: 800), Rules, new ScriptedRoll()).Damage);
    }

    // A hit that is not dodged deals at least 1, whatever the defense, also a strike of 0.
    [Theory]
    [InlineData(0, 0)]
    [InlineData(0, 50)]
    [InlineData(1, 0)]
    [InlineData(1, 1_000_000)]
    [InlineData(1, int.MaxValue)]
    public void AHitThatIsNotDodgedDealsAtLeastOne(int amount, int armor)
    {
        var hit = CombatDamageCalculator.Resolve(Physical(amount), Target(armor: armor), Rules, new ScriptedRoll());

        Assert.Equal(new CombatHit(1, CombatHitOutcome.None), hit);
    }

    // A negative Power makes the hit weaker, and the strike never falls below 0.
    [Theory]
    [InlineData(-20, 6)]
    [InlineData(-1000, 0)]
    public void ANegativePowerWeakensTheStrikeDownToZero(int meleePower, int expected)
    {
        var strike = CombatDamageCalculator.Strike(IronSword(), null, Attacker(meleePower: meleePower), Rules, TickRateHz, new ScriptedRoll(11));

        Assert.Equal(expected, strike.Amount);
        Assert.Equal(Math.Max(1, expected), CombatDamageCalculator.Resolve(strike, Target(), Rules, new ScriptedRoll()).Damage);
    }

    // A negative Armor or Magic Defense counts as none.
    [Fact]
    public void ANegativeDefenseCountsAsNone()
    {
        Assert.Equal(100, CombatDamageCalculator.Resolve(Physical(100), Target(armor: -50), Rules, new ScriptedRoll()).Damage);
        Assert.Equal(
            100,
            CombatDamageCalculator.Resolve(Physical(100) with { Magic = true }, Target(magicDefense: -50), Rules, new ScriptedRoll()).Damage);
    }

    // No strike passes the largest one, also not a critical hit of it, and it resolves inside a
    // long.
    [Fact]
    public void AStrikeStopsAtItsLargestValue()
    {
        var random = new ScriptedRoll(19, 1);

        var strike = CombatDamageCalculator.Strike(
            IronSword(),
            null,
            Attacker(meleePower: int.MaxValue, criticalChance: 40),
            Rules,
            TickRateHz,
            random);
        var hit = CombatDamageCalculator.Resolve(strike, Target(armor: int.MaxValue), Rules, new ScriptedRoll());

        Assert.Equal((CombatDamageCalculator.MaximumStrike, true), (strike.Amount, strike.Critical));
        Assert.InRange(hit.Damage, 1, CombatDamageCalculator.MaximumStrike);
        Assert.Equal(
            CombatDamageCalculator.MaximumStrike,
            CombatDamageCalculator.Resolve(strike, Target(), Rules, new ScriptedRoll()).Damage);
        random.AssertConsumed();
    }

    // The tunables are content: a weaker Armor factor, a smaller block, and a smaller critical
    // bonus change the same hits.
    [Fact]
    public void TheStatRulesTuneEveryStep()
    {
        var rules = new CombatStatRules(20, 50, 50, 1, 50);

        var strike = CombatDamageCalculator.Strike(
            Attack(CombatStyleIds.Melee, 10, 10, intervalTicks: 30),
            null,
            Attacker(meleePower: 40, criticalChance: 1),
            rules,
            TickRateHz,
            new ScriptedRoll(10, 1));
        var hit = CombatDamageCalculator.Resolve(strike, Target(armor: 12, blockChance: 1), rules, new ScriptedRoll(1));

        // 10 + 40 / 20 = 12, critical +50 % = 18; Armor 12 against 1 x 18 keeps 18 / 30, and the
        // block keeps half: 18 x 50 x 18 / (100 x 30) = 5.4.
        Assert.Equal(18, strike.Amount);
        Assert.Equal(new CombatHit(5, CombatHitOutcome.Critical | CombatHitOutcome.Blocked), hit);
    }

    [Theory]
    [InlineData(5, 2, 3)]
    [InlineData(-5, 2, -3)]
    [InlineData(4, 2, 2)]
    [InlineData(1, 3, 0)]
    [InlineData(2, 3, 1)]
    [InlineData(-1, 3, 0)]
    [InlineData(-2, 3, -1)]
    [InlineData(149, 100, 1)]
    [InlineData(150, 100, 2)]
    [InlineData(-149, 100, -1)]
    [InlineData(-150, 100, -2)]
    [InlineData(0, 7, 0)]
    public void RoundedDivisionRoundsHalvesAwayFromZero(long numerator, long denominator, long expected)
    {
        Assert.Equal(expected, CombatDamageCalculator.RoundedDivide(numerator, denominator));
    }

    [Fact]
    public void RoundedDivisionNeedsAPositiveDenominator()
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => CombatDamageCalculator.RoundedDivide(1, 0));
        Assert.Throws<ArgumentOutOfRangeException>(() => CombatDamageCalculator.RoundedDivide(1, -2));
    }

    // Power follows the combat style of the attack.
    [Fact]
    public void PowerForNamesTheStatOfEachStyle()
    {
        var stats = Attacker(meleePower: 1, rangedPower: 2, magicPower: 3);

        Assert.Equal(
            (1, 2, 3, 0),
            (stats.PowerFor(CombatStyleIds.Melee), stats.PowerFor(CombatStyleIds.Ranged), stats.PowerFor(CombatStyleIds.Magic), stats.PowerFor("thrown")));
    }

    private static CombatAttackProfile IronSword()
    {
        return Attack(CombatStyleIds.Melee, 11, 19, intervalTicks: 72);
    }

    // An Iron Sword in the off hand, at the rules' share of 50 percent.
    private static CombatAttackProfile OffHandIronSword()
    {
        return IronSword() with { DamagePercent = Rules.OffHandDamagePercent };
    }

    // An ability's amount takes neither Power nor an off-hand share: without a Critical Chance it
    // makes no roll and stays as it is, with the style's defense and the attacker's Penetration.
    [Fact]
    public void AnAbilityAmountTakesNoPowerAndRollsNoCriticalWithoutAChance()
    {
        var random = new ScriptedRoll();

        var strike = CombatDamageCalculator.AbilityStrike(
            37,
            CombatStyleIds.Melee,
            DamageTypeIds.Normal,
            Attacker(meleePower: 500, penetration: 6),
            Rules,
            random);

        Assert.Equal(new CombatStrike(37, DamageTypeIds.Normal, false, false, 6), strike);
        random.AssertConsumed();
    }

    // A critical roll at or below the chance doubles the amount with these rules; one above it
    // leaves the amount. A Magic ability meets Magic Defense.
    [Theory]
    [InlineData(25, true, 74)]
    [InlineData(26, false, 37)]
    public void AnAbilityAmountRollsItsCriticalHit(int roll, bool critical, int expected)
    {
        var random = new ScriptedRoll(roll);

        var strike = CombatDamageCalculator.AbilityStrike(
            37,
            CombatStyleIds.Magic,
            DamageTypeIds.Fire,
            Attacker(criticalChance: 25),
            Rules,
            random);

        Assert.Equal(new CombatStrike(expected, DamageTypeIds.Fire, critical, true, 0), strike);
        Assert.Equal([(1, 100)], random.Calls);
    }

    // The amount stays within 0 and the largest strike, also after a critical hit.
    [Theory]
    [InlineData(-5L, 0)]
    [InlineData(20_000_000L, CombatDamageCalculator.MaximumStrike)]
    public void AnAbilityAmountIsClampedLikeEveryStrike(long amount, int expected)
    {
        var strike = CombatDamageCalculator.AbilityStrike(
            amount,
            CombatStyleIds.Ranged,
            DamageTypeIds.Normal,
            Attacker(criticalChance: 40),
            Rules,
            new ScriptedRoll(1));

        Assert.Equal(expected, strike.Amount);
        Assert.True(strike.Critical);
    }

    [Fact]
    public void AnAbilityAmountNeedsAKnownDamageType()
    {
        Assert.Throws<ArgumentException>(() => CombatDamageCalculator.AbilityStrike(
            1,
            CombatStyleIds.Melee,
            "acid",
            Attacker(),
            Rules,
            new ScriptedRoll()));
    }

    // A bow of 10 to 18 every 2 seconds.
    private static CombatAttackProfile Shortbow()
    {
        return Attack(CombatStyleIds.Ranged, 10, 18, intervalTicks: 60);
    }

    private static CombatAttackProfile Attack(string combatStyle, int minimum, int maximum, uint intervalTicks = 72)
    {
        return new CombatAttackProfile("test.weapon", combatStyle, DamageTypeIds.Normal, minimum, maximum, intervalTicks, 2f, 0f, null, 0);
    }

    private static CombatStrike Physical(int amount)
    {
        return new CombatStrike(amount, DamageTypeIds.Normal, false, false, 0);
    }

    private static CombatStats Attacker(
        int meleePower = 0,
        int rangedPower = 0,
        int magicPower = 0,
        int criticalChance = 0,
        int penetration = 0)
    {
        return new CombatStats(100, 100, meleePower, rangedPower, magicPower, 0, criticalChance, 0, 0, penetration, 0, 0);
    }

    private static CombatStats Target(int armor = 0, int magicDefense = 0, int blockChance = 0, int dodgeChance = 0)
    {
        return new CombatStats(100, 100, 0, 0, 0, 0, 0, armor, magicDefense, 0, blockChance, dodgeChance);
    }

    // Returns the scripted values in order, each within the bounds asked for, and records the
    // bounds of every call.
    private sealed class ScriptedRoll(params int[] values) : ICombatRandom
    {
        private int index;

        public List<(int Minimum, int Maximum)> Calls { get; } = [];

        public int NextInclusive(int minimum, int maximum)
        {
            Assert.True(index < values.Length, $"An unexpected roll between {minimum} and {maximum}.");
            Calls.Add((minimum, maximum));
            var value = values[index++];
            Assert.InRange(value, minimum, maximum);
            return value;
        }

        public void AssertConsumed()
        {
            Assert.Equal(values.Length, index);
        }
    }
}
