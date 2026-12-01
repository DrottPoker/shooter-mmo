using System;
using System.Collections.Generic;
using Mmorpg.WorldData.Combat;

namespace Mmorpg.WorldData.Items
{
    // Gear Power: the value of the stats on gear, as Gear Power in docs/GAME_DESIGN.md describes.
    // Whole-number math only, rounded once at the end, so every runtime computes the same number.
    public static class GearPower
    {
        // An item's Gear Power in tenths: the sum of its stats times their Gear Power values and,
        // for a weapon, its own damage as the Power of its combat style that would give it. Half a
        // tenth rounds away from zero. The definition, the stat catalog, and the weapon families
        // must be valid, as the compiler checks.
        public static long OfDefinition(
            ItemDefinition definition,
            IReadOnlyList<GearStatEntry> statCatalog,
            IReadOnlyList<ItemWeaponFamilyEntry> weaponFamilies,
            GearStatRulesEntry statRules)
        {
            if (definition == null)
            {
                throw new ArgumentNullException(nameof(definition));
            }

            if (statCatalog == null)
            {
                throw new ArgumentNullException(nameof(statCatalog));
            }

            if (statRules == null)
            {
                throw new ArgumentNullException(nameof(statRules));
            }

            // The stats, in hundredths.
            long statsHundredths = 0;
            foreach (var stat in definition.Stats ?? Array.Empty<ItemStatValueEntry>())
            {
                if (stat != null)
                {
                    statsHundredths += (long)stat.Value * ValueHundredths(statCatalog, stat.StatId);
                }
            }

            var weapon = definition.Weapon;
            if (weapon == null || string.IsNullOrEmpty(weapon.WeaponFamily))
            {
                return RoundedDivide(statsHundredths, 10);
            }

            // Damage per second is the middle of the damage range over the attack interval. The one
            // conversion of the stored float to milliseconds is a single double multiplication, so
            // Mono and .NET agree.
            var intervalMilliseconds = (long)Math.Round(
                (double)weapon.AttackIntervalSeconds * 1000d,
                MidpointRounding.AwayFromZero);
            if (intervalMilliseconds <= 0)
            {
                throw new ArgumentException("A weapon needs a positive attack interval.", nameof(definition));
            }

            var powerValueHundredths = ValueHundredths(
                statCatalog,
                PowerStatOf(CombatStyleOf(weaponFamilies, weapon.WeaponFamily)));

            // The weapon's part in hundredths is
            // (minimum + maximum) x powerPerDamagePerSecond x value x 1000 / (2 x interval ms),
            // so both parts in tenths over the common denominator 20 x interval ms are:
            long weaponNumerator = ((long)weapon.MinimumDamage + weapon.MaximumDamage)
                * statRules.PowerPerDamagePerSecond
                * powerValueHundredths
                * 1000L;
            var denominator = 20L * intervalMilliseconds;
            return RoundedDivide((statsHundredths * 2L * intervalMilliseconds) + weaponNumerator, denominator);
        }

        // The Gear Power ceiling of a required level in tenths: AtLevelOne at level 1 and PerLevel
        // more for every level above it. A level below 1 counts as 1. The content tools warn about
        // an item above the ceiling of its required level; nothing at run time reads it.
        public static long CeilingTenths(int requiredCharacterLevel, GearPowerCeilingEntry ceiling)
        {
            if (ceiling == null)
            {
                throw new ArgumentNullException(nameof(ceiling));
            }

            var levelsAboveOne = Math.Max(requiredCharacterLevel, 1) - 1L;
            return ((long)ceiling.AtLevelOne + ((long)ceiling.PerLevel * levelsAboveOne)) * 10L;
        }

        // Gear Power in tenths as a person reads it: whole without a decimal, otherwise with
        // its one decimal, such as 150 or 163.3.
        public static string Format(long tenths)
        {
            return (tenths / 10m).ToString("0.#", System.Globalization.CultureInfo.InvariantCulture);
        }

        // The Power stat that adds damage to attacks of a combat style.
        public static string PowerStatOf(string combatStyle)
        {
            switch (combatStyle)
            {
                case CombatStyleIds.Melee:
                    return GearStatIds.MeleePower;
                case CombatStyleIds.Ranged:
                    return GearStatIds.RangedPower;
                case CombatStyleIds.Magic:
                    return GearStatIds.MagicPower;
                default:
                    throw new ArgumentException("Unknown combat style '" + combatStyle + "'.", nameof(combatStyle));
            }
        }

        private static string CombatStyleOf(IReadOnlyList<ItemWeaponFamilyEntry> weaponFamilies, string familyId)
        {
            if (weaponFamilies != null)
            {
                foreach (var family in weaponFamilies)
                {
                    if (family != null && string.Equals(family.Id, familyId, StringComparison.Ordinal))
                    {
                        return family.CombatStyle;
                    }
                }
            }

            throw new ArgumentException("Unknown weapon family '" + familyId + "'.", nameof(weaponFamilies));
        }

        private static long ValueHundredths(IReadOnlyList<GearStatEntry> statCatalog, string statId)
        {
            foreach (var stat in statCatalog)
            {
                if (stat != null && string.Equals(stat.Id, statId, StringComparison.Ordinal))
                {
                    return stat.GearPowerValueHundredths;
                }
            }

            throw new ArgumentException("The stat catalog has no stat '" + statId + "'.", nameof(statCatalog));
        }

        // Rounds to the nearest whole number, halves away from zero. The denominator is positive.
        private static long RoundedDivide(long numerator, long denominator)
        {
            var quotient = numerator / denominator;
            var rest = numerator % denominator;
            if (2 * Math.Abs(rest) >= denominator)
            {
                quotient += numerator < 0 ? -1 : 1;
            }

            return quotient;
        }
    }
}
