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

            var intervalMilliseconds = IntervalMilliseconds(weapon.AttackIntervalSeconds);
            if (intervalMilliseconds <= 0)
            {
                throw new ArgumentException("A weapon needs a positive attack interval.", nameof(definition));
            }

            var weaponNumerator = DamageValueNumerator(
                weapon.MinimumDamage,
                weapon.MaximumDamage,
                CombatStyleOf(weaponFamilies, weapon.WeaponFamily),
                statCatalog,
                statRules);

            // Both parts in tenths over the common denominator 20 x interval ms.
            var denominator = 20L * intervalMilliseconds;
            return RoundedDivide((statsHundredths * 2L * intervalMilliseconds) + weaponNumerator, denominator);
        }

        // Ammunition's Gear Power in tenths with the weapon that fires it: its damage range as
        // damage per second at the weapon's speed, valued like the weapon's own damage, so 1-3
        // on a bow of speed 2.4 is 16.7. It depends on the weapon, so no item carries it and the
        // character's Gear Power adds it for the equipped pair. Anything invalid gives 0.
        public static long OfAmmunition(
            ItemAmmunitionEntry ammunition,
            ItemWeaponEntry weapon,
            string combatStyle,
            IReadOnlyList<GearStatEntry> statCatalog,
            GearStatRulesEntry statRules)
        {
            if (statCatalog == null)
            {
                throw new ArgumentNullException(nameof(statCatalog));
            }

            if (statRules == null)
            {
                throw new ArgumentNullException(nameof(statRules));
            }

            if (ammunition == null
                || weapon == null
                || ammunition.MinimumDamage < 0
                || ammunition.MaximumDamage < ammunition.MinimumDamage)
            {
                return 0;
            }

            var intervalMilliseconds = IntervalMilliseconds(weapon.AttackIntervalSeconds);
            if (intervalMilliseconds <= 0)
            {
                return 0;
            }

            return RoundedDivide(
                DamageValueNumerator(
                    ammunition.MinimumDamage,
                    ammunition.MaximumDamage,
                    combatStyle,
                    statCatalog,
                    statRules),
                20L * intervalMilliseconds);
        }

        // Equipped ammunition's Gear Power in tenths with the item in the main hand: OfAmmunition
        // when that item is a Ranged weapon whose family fires the ammunition's family, and 0
        // with any other item or none. The worker's sum for the character and the client's
        // tooltip share this rule.
        public static long OfEquippedAmmunition(
            ItemDefinition ammunition,
            ItemDefinition mainHand,
            IReadOnlyList<ItemWeaponFamilyEntry> weaponFamilies,
            IReadOnlyList<GearStatEntry> statCatalog,
            GearStatRulesEntry statRules)
        {
            if (ammunition?.Ammunition == null
                || mainHand?.Weapon == null
                || weaponFamilies == null
                || statCatalog == null
                || statRules == null)
            {
                return 0;
            }

            foreach (var family in weaponFamilies)
            {
                if (family == null || !string.Equals(family.Id, mainHand.Weapon.WeaponFamily, StringComparison.Ordinal))
                {
                    continue;
                }

                return string.Equals(family.CombatStyle, CombatStyleIds.Ranged, StringComparison.Ordinal)
                    && !string.IsNullOrEmpty(family.AmmunitionFamily)
                    && string.Equals(family.AmmunitionFamily, ammunition.Ammunition.AmmunitionFamily, StringComparison.Ordinal)
                    ? OfAmmunition(ammunition.Ammunition, mainHand.Weapon, family.CombatStyle, statCatalog, statRules)
                    : 0;
            }

            return 0;
        }

        // An attack interval in whole milliseconds. The one conversion of the stored float is a
        // single double multiplication, so Mono and .NET agree.
        internal static long IntervalMilliseconds(float attackIntervalSeconds)
        {
            return (long)Math.Round(
                (double)attackIntervalSeconds * 1000d,
                MidpointRounding.AwayFromZero);
        }

        // A damage range as the Power of its combat style that would give its damage per second,
        // in hundredths of Gear Power times 2 x interval ms. Damage per second is the middle of
        // the range over the interval, so the value in hundredths is
        // (minimum + maximum) x powerPerDamagePerSecond x value x 1000 / (2 x interval ms).
        // A weapon's part of its Gear Power and a Mob's offensive side of its Power share it.
        internal static long DamageValueNumerator(
            int minimumDamage,
            int maximumDamage,
            string combatStyle,
            IReadOnlyList<GearStatEntry> statCatalog,
            GearStatRulesEntry statRules)
        {
            return ((long)minimumDamage + maximumDamage)
                * statRules.PowerPerDamagePerSecond
                * ValueHundredths(statCatalog, PowerStatOf(combatStyle))
                * 1000L;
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

        // Gear Power in tenths as an author reads it in the content tools: whole without a
        // decimal, otherwise with its one decimal, such as 150 or 163.3.
        public static string Format(long tenths)
        {
            return (tenths / 10m).ToString("0.#", System.Globalization.CultureInfo.InvariantCulture);
        }

        // Gear Power in tenths as the whole number a player sees: half rounds away from zero,
        // so 1167 is 117 and 1433 is 143.
        public static long Whole(long tenths)
        {
            return RoundedDivide(tenths, 10);
        }

        // The whole number a player sees, as text.
        public static string FormatWhole(long tenths)
        {
            return Whole(tenths).ToString(System.Globalization.CultureInfo.InvariantCulture);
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

        internal static long ValueHundredths(IReadOnlyList<GearStatEntry> statCatalog, string statId)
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
        internal static long RoundedDivide(long numerator, long denominator)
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
