using System;
using Mmorpg.WorldData.Items;

namespace Mmorpg.WorldData.Abilities
{
    // The lowest and the highest amount over a weapon's damage range.
    public readonly struct AbilityAmountRange
    {
        public AbilityAmountRange(long minimum, long maximum)
        {
            Minimum = minimum;
            Maximum = maximum;
        }

        public long Minimum { get; }

        public long Maximum { get; }
    }

    // The amount of a Damage or Heal effect, which the server's effects and the client's tooltip
    // share. Whole numbers only, rounded once, so every runtime computes the same number:
    // base + (weapon roll x weaponPercent + stat x statPercent) / 100, half away from zero.
    public static class AbilityAmounts
    {
        // One amount. weaponRoll is one roll of the main hand's damage range, with the roll of the
        // spent ammunition added for a Ranged ability, and 0 for an amount without a weapon share.
        // statValue is the character's value of the amount's stat, and is ignored without a stat
        // share. A negative stat lowers the amount, never below 0.
        public static long Roll(AbilityAmountDefinition amount, int weaponRoll, int statValue)
        {
            RequireValid(amount);
            if (weaponRoll < 0)
            {
                throw new ArgumentOutOfRangeException(nameof(weaponRoll));
            }

            var shares = checked(((long)weaponRoll * amount.WeaponPercent) + ((long)statValue * amount.StatPercent));
            return Math.Max(0L, checked(amount.Base + GearPower.RoundedDivide(shares, 100L)));
        }

        // The lowest and the highest amount over a damage range, both ends included, as a tooltip
        // shows it. For a Ranged ability the range is the weapon's and the ammunition's together.
        public static AbilityAmountRange Range(
            AbilityAmountDefinition amount,
            int minimumWeaponDamage,
            int maximumWeaponDamage,
            int statValue)
        {
            if (minimumWeaponDamage < 0 || maximumWeaponDamage < minimumWeaponDamage)
            {
                throw new ArgumentOutOfRangeException(nameof(maximumWeaponDamage));
            }

            // The amount never falls as the roll grows, since no percent is negative.
            return new AbilityAmountRange(
                Roll(amount, minimumWeaponDamage, statValue),
                Roll(amount, maximumWeaponDamage, statValue));
        }

        private static void RequireValid(AbilityAmountDefinition amount)
        {
            if (amount == null)
            {
                throw new ArgumentNullException(nameof(amount));
            }

            if (amount.Base < 0
                || amount.Base > AbilityContentRules.MaximumBaseAmount
                || amount.WeaponPercent < 0
                || amount.WeaponPercent > AbilityContentRules.MaximumPercent
                || amount.StatPercent < 0
                || amount.StatPercent > AbilityContentRules.MaximumPercent)
            {
                throw new ArgumentException("The amount is outside the ability content rules.", nameof(amount));
            }
        }
    }
}
