using Mmorpg.WorldData.Abilities;

namespace Mmorpg.Shared.Tests;

// amount = base + (weapon roll x weaponPercent + stat x statPercent) / 100, rounded once, half
// away from zero.
public sealed class AbilityAmountsTests
{
    [Fact]
    public void TheDesignExamplesComeOut()
    {
        // Heavy Strike: 150 % of a roll of 20 and 40 % of 25 Melee Power.
        Assert.Equal(40L, AbilityAmounts.Roll(Amount(0, 150, 40), 20, 25));
        // Fire Bolt: 30 + 80 % of 50 Magic Power.
        Assert.Equal(70L, AbilityAmounts.Roll(Amount(30, 0, 80), 0, 50));
        // Mend: 25 + 100 % of 12 Healing Power.
        Assert.Equal(37L, AbilityAmounts.Roll(Amount(25, 0, 100), 0, 12));
    }

    // Both shares are added before the one rounding, so two halves make a whole.
    [Theory]
    [InlineData(1, 50, 0, 0, 1L)]
    [InlineData(1, 49, 0, 0, 0L)]
    [InlineData(3, 50, 0, 0, 2L)]
    [InlineData(1, 25, 1, 25, 1L)]
    [InlineData(1, 24, 1, 25, 0L)]
    [InlineData(7, 150, 0, 0, 11L)]
    [InlineData(0, 150, 3, 40, 1L)]
    public void TheSharesAreRoundedOnceHalfAwayFromZero(
        int weaponRoll,
        int weaponPercent,
        int statValue,
        int statPercent,
        long expected)
    {
        Assert.Equal(expected, AbilityAmounts.Roll(Amount(0, weaponPercent, statPercent), weaponRoll, statValue));
    }

    [Fact]
    public void ANegativeStatRoundsAwayFromZeroAndNeverTakesTheAmountBelowZero()
    {
        // 10 - 0.5 rounds to 10 - 1.
        Assert.Equal(9L, AbilityAmounts.Roll(Amount(10, 0, 50), 0, -1));
        Assert.Equal(0L, AbilityAmounts.Roll(Amount(10, 0, 100), 0, -50));
    }

    [Fact]
    public void AZeroPartAddsNothing()
    {
        Assert.Equal(30L, AbilityAmounts.Roll(Amount(30, 0, 0), 1000, 1000));
        Assert.Equal(20L, AbilityAmounts.Roll(Amount(0, 100, 0), 20, 1000));
        Assert.Equal(10L, AbilityAmounts.Roll(Amount(0, 0, 100), 1000, 10));
        Assert.Equal(0L, AbilityAmounts.Roll(Amount(0, 150, 40), 0, 0));
    }

    [Fact]
    public void TheHighestPartsDoNotOverflow()
    {
        var highest = Amount(AbilityContentRules.MaximumBaseAmount, AbilityContentRules.MaximumPercent, AbilityContentRules.MaximumPercent);

        Assert.Equal(
            100_000L + (10L * int.MaxValue) + (10L * int.MaxValue),
            AbilityAmounts.Roll(highest, int.MaxValue, int.MaxValue));
        Assert.Equal(0L, AbilityAmounts.Roll(highest, 0, int.MinValue));
    }

    [Fact]
    public void TheRangeRollsBothEndsOfTheWeapon()
    {
        var range = AbilityAmounts.Range(Amount(0, 150, 40), 11, 21, 25);

        Assert.Equal(27L, range.Minimum);
        Assert.Equal(42L, range.Maximum);
        var fixedAmount = AbilityAmounts.Range(Amount(30, 0, 80), 0, 0, 50);
        Assert.Equal(70L, fixedAmount.Minimum);
        Assert.Equal(70L, fixedAmount.Maximum);
    }

    [Fact]
    public void AnInvalidAmountOrRollIsRefused()
    {
        Assert.Throws<ArgumentNullException>(() => AbilityAmounts.Roll(null!, 0, 0));
        Assert.Throws<ArgumentException>(() => AbilityAmounts.Roll(Amount(-1, 0, 0), 0, 0));
        Assert.Throws<ArgumentException>(() => AbilityAmounts.Roll(Amount(AbilityContentRules.MaximumBaseAmount + 1, 0, 0), 0, 0));
        Assert.Throws<ArgumentException>(() => AbilityAmounts.Roll(Amount(0, AbilityContentRules.MaximumPercent + 1, 0), 0, 0));
        Assert.Throws<ArgumentException>(() => AbilityAmounts.Roll(Amount(0, 0, -1), 0, 0));
        Assert.Throws<ArgumentOutOfRangeException>(() => AbilityAmounts.Roll(Amount(0, 100, 0), -1, 0));
        Assert.Throws<ArgumentOutOfRangeException>(() => AbilityAmounts.Range(Amount(0, 100, 0), -1, 5, 0));
        Assert.Throws<ArgumentOutOfRangeException>(() => AbilityAmounts.Range(Amount(0, 100, 0), 6, 5, 0));
    }

    private static AbilityAmountDefinition Amount(int @base, int weaponPercent, int statPercent)
    {
        return new AbilityAmountDefinition
        {
            Base = @base,
            WeaponPercent = weaponPercent,
            Stat = statPercent > 0 ? "melee_power" : string.Empty,
            StatPercent = statPercent
        };
    }
}
