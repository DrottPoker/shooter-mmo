using System;
using System.Collections.Generic;
using Mmorpg.WorldData.Items;

namespace Mmorpg.WorldData.Actors
{
    // Mob Power: the Gear Power that a balanced character would need for an even auto attack fight
    // against a Mob, as Mob Power in docs/GAME_DESIGN.md describes. It is a number for the content
    // tools only: computed on demand from a compiled combat profile, never stored in compiled data,
    // and never sent to a client. Whole-number math only, so every runtime computes the same number.
    public static class MobPower
    {
        // The Power of a compiled combat profile in tenths: ((P + W) / P) x sqrt(D x O) - B, and 0
        // when that is below 0. D, the defensive side, is the health and the defensive stats times
        // their Gear Power values. O, the offensive side, is the damage per second as the Power of
        // the attack style that would give it, plus the offensive stats times their values. P is
        // the Gear Power of one damage per second as that Power, W the Gear Power of one damage per
        // second of a weapon's own damage, and B a character's base health times its value. A
        // balanced character needs sqrt(D x O) once as defense and once as offense, which costs
        // W / P of it in Gear Power when a weapon gives it. With P = 0 the Power is 0. The
        // profile, the stat catalog, and the stat rules must be valid, as the compilers check.
        public static long OfProfile(
            WorldActorCombatProfileDefinition profile,
            IReadOnlyList<GearStatEntry> statCatalog,
            GearStatRulesEntry statRules)
        {
            var intervalMilliseconds = RequireIntervalMilliseconds(profile, statCatalog, statRules);
            var power = PowerPerDamagePerSecondHundredths(profile.AttackStyle, statCatalog, statRules);
            if (power <= 0)
            {
                return 0;
            }

            var defensive = DefensiveHundredths(profile, statCatalog);
            var offensive = OffensiveNumerator(profile, statCatalog, statRules, intervalMilliseconds);
            var health = Stat(statCatalog, GearStatIds.Health);
            var baseHundredths = (long)health.BaseValue * health.GearPowerValueHundredths;

            // With O = offensive / (2 x interval ms), (2 x sqrt(D x O))^2 = 2 x D x offensive / interval ms.
            // The floor of a square root is the square root of the floor, as for every Power
            // before this factor.
            long root = 0;
            if (defensive > 0 && offensive > 0)
            {
                Multiply((ulong)defensive, (ulong)offensive, out var high, out var low);
                high = (high << 1) | (low >> 63);
                low <<= 1;
                Divide(ref high, ref low, (uint)intervalMilliseconds);
                root = SquareRoot(high, low);
            }

            // The factor (P + W) / P on 2 x sqrt(D x O): root x (P + W) / (2 x P), rounded half
            // away from zero. With W = P it is the root itself.
            var scaled = ScaledRoot(root, power, statRules.WeaponDamageGearPowerValueHundredths);
            var above = scaled - baseHundredths;
            return above <= 0 ? 0 : (above + 5L) / 10L;
        }

        // The Gear Power in hundredths of one damage per second as the Power of an attack style:
        // powerPerDamagePerSecond times the Gear Power value of the style's Power stat.
        internal static long PowerPerDamagePerSecondHundredths(
            string attackStyle,
            IReadOnlyList<GearStatEntry> statCatalog,
            GearStatRulesEntry statRules)
        {
            return (long)statRules.PowerPerDamagePerSecond
                * GearPower.ValueHundredths(statCatalog, GearPower.PowerStatOf(attackStyle));
        }

        // The defensive side in tenths of Gear Power, rounded half away from zero.
        public static long DefensiveTenths(
            WorldActorCombatProfileDefinition profile,
            IReadOnlyList<GearStatEntry> statCatalog,
            GearStatRulesEntry statRules)
        {
            RequireIntervalMilliseconds(profile, statCatalog, statRules);
            return GearPower.RoundedDivide(DefensiveHundredths(profile, statCatalog), 10L);
        }

        // The offensive side in tenths of Gear Power, rounded half away from zero. Without
        // Critical Chance and Penetration it is the damage per second times P, the Gear Power of
        // one damage per second as the Power of the attack style.
        public static long OffensiveTenths(
            WorldActorCombatProfileDefinition profile,
            IReadOnlyList<GearStatEntry> statCatalog,
            GearStatRulesEntry statRules)
        {
            var intervalMilliseconds = RequireIntervalMilliseconds(profile, statCatalog, statRules);
            return GearPower.RoundedDivide(
                OffensiveNumerator(profile, statCatalog, statRules, intervalMilliseconds),
                20L * intervalMilliseconds);
        }

        // The largest whole number whose square is at most the value, by Newton's method from a
        // start above the root, so the iteration falls to it and never overflows.
        public static long IntegerSquareRoot(long value)
        {
            if (value < 0)
            {
                throw new ArgumentOutOfRangeException(nameof(value), "A square root needs a value of 0 or more.");
            }

            if (value < 2)
            {
                return value;
            }

            var bits = 0;
            for (var rest = value; rest > 0; rest >>= 1)
            {
                bits++;
            }

            var root = 1L << ((bits + 1) / 2);
            var next = (root + (value / root)) / 2;
            while (next < root)
            {
                root = next;
                next = (root + (value / root)) / 2;
            }

            return root;
        }

        private static long RequireIntervalMilliseconds(
            WorldActorCombatProfileDefinition profile,
            IReadOnlyList<GearStatEntry> statCatalog,
            GearStatRulesEntry statRules)
        {
            if (profile == null)
            {
                throw new ArgumentNullException(nameof(profile));
            }

            if (statCatalog == null)
            {
                throw new ArgumentNullException(nameof(statCatalog));
            }

            if (statRules == null)
            {
                throw new ArgumentNullException(nameof(statRules));
            }

            var intervalMilliseconds = GearPower.IntervalMilliseconds(profile.AttackIntervalSeconds);
            if (intervalMilliseconds <= 0 || intervalMilliseconds > uint.MaxValue)
            {
                throw new ArgumentException("A combat profile needs a valid attack interval.", nameof(profile));
            }

            return intervalMilliseconds;
        }

        // D in hundredths: the health and Armor, Magic Defense, Block Chance, and Dodge Chance,
        // each times its stat's value.
        private static long DefensiveHundredths(
            WorldActorCombatProfileDefinition profile,
            IReadOnlyList<GearStatEntry> statCatalog)
        {
            return ((long)profile.MaximumHealth * GearPower.ValueHundredths(statCatalog, GearStatIds.Health))
                + Value(profile, statCatalog, GearStatIds.Armor)
                + Value(profile, statCatalog, GearStatIds.MagicDefense)
                + Value(profile, statCatalog, GearStatIds.BlockChance)
                + Value(profile, statCatalog, GearStatIds.DodgeChance);
        }

        // O in hundredths times 2 x interval ms: the damage as Power of the attack style, plus
        // Critical Chance and Penetration, each times its stat's value.
        private static long OffensiveNumerator(
            WorldActorCombatProfileDefinition profile,
            IReadOnlyList<GearStatEntry> statCatalog,
            GearStatRulesEntry statRules,
            long intervalMilliseconds)
        {
            var stats = Value(profile, statCatalog, GearStatIds.CriticalChance)
                + Value(profile, statCatalog, GearStatIds.Penetration);
            return PowerDamageNumerator(
                    profile.MinimumDamage,
                    profile.MaximumDamage,
                    PowerPerDamagePerSecondHundredths(profile.AttackStyle, statCatalog, statRules))
                + (stats * 2L * intervalMilliseconds);
        }

        // A damage range as the Power that would give its damage per second, in hundredths of
        // Gear Power times 2 x interval ms. Damage per second is the middle of the range over the
        // interval, so the value in hundredths is (minimum + maximum) x P x 1000 / (2 x interval ms).
        private static long PowerDamageNumerator(int minimumDamage, int maximumDamage, long powerHundredths)
        {
            return ((long)minimumDamage + maximumDamage) * powerHundredths * 1000L;
        }

        // root x (P + W) / (2 x P) with the exact 128-bit product, rounded half away from zero.
        // P is positive and W at least 0.
        private static long ScaledRoot(long root, long power, long weaponValue)
        {
            Multiply((ulong)root, (ulong)(power + weaponValue), out var high, out var low);
            var rest = Divide(ref high, ref low, (uint)(2L * power));
            if (rest >= (2UL * (ulong)power) - rest)
            {
                low++;
                if (low == 0)
                {
                    high++;
                }
            }

            if (high != 0 || low > long.MaxValue)
            {
                throw new OverflowException("A Mob Power does not fit 64 bits.");
            }

            return (long)low;
        }

        // A stat of the profile times its value in hundredths; 0 for a stat it does not list.
        private static long Value(
            WorldActorCombatProfileDefinition profile,
            IReadOnlyList<GearStatEntry> statCatalog,
            string statId)
        {
            foreach (var stat in profile.Stats ?? Array.Empty<ItemStatValueEntry>())
            {
                if (stat != null && string.Equals(stat.StatId, statId, StringComparison.Ordinal))
                {
                    return stat.Value * GearPower.ValueHundredths(statCatalog, statId);
                }
            }

            return 0;
        }

        private static GearStatEntry Stat(IReadOnlyList<GearStatEntry> statCatalog, string statId)
        {
            foreach (var stat in statCatalog)
            {
                if (stat != null && string.Equals(stat.Id, statId, StringComparison.Ordinal))
                {
                    return stat;
                }
            }

            throw new ArgumentException("The stat catalog has no stat '" + statId + "'.", nameof(statCatalog));
        }

        // The full 128-bit product of two 64-bit numbers, from 32-bit halves.
        internal static void Multiply(ulong left, ulong right, out ulong high, out ulong low)
        {
            const ulong Mask = 0xFFFFFFFFUL;
            var lowLow = (left & Mask) * (right & Mask);
            var lowHigh = (left & Mask) * (right >> 32);
            var highLow = (left >> 32) * (right & Mask);
            var highHigh = (left >> 32) * (right >> 32);
            var middle = (lowLow >> 32) + (lowHigh & Mask) + (highLow & Mask);
            low = (middle << 32) | (lowLow & Mask);
            high = highHigh + (lowHigh >> 32) + (highLow >> 32) + (middle >> 32);
        }

        // Divides a 128-bit number by a 32-bit divisor in place, rounding down, one 32-bit part at
        // a time from the top, and returns the rest.
        internal static ulong Divide(ref ulong high, ref ulong low, uint divisor)
        {
            const ulong Mask = 0xFFFFFFFFUL;
            ulong rest = 0;
            var parts = new[] { high >> 32, high & Mask, low >> 32, low & Mask };
            for (var index = 0; index < parts.Length; index++)
            {
                var current = (rest << 32) | parts[index];
                parts[index] = current / divisor;
                rest = current % divisor;
            }

            high = (parts[0] << 32) | parts[1];
            low = (parts[2] << 32) | parts[3];
            return rest;
        }

        // The integer square root of a 128-bit number below 2^126. A number that fits a long takes
        // Newton's method; a larger one, which only extreme content reaches, is bisected with exact
        // 128-bit squares.
        internal static long SquareRoot(ulong high, ulong low)
        {
            if (high == 0 && low <= long.MaxValue)
            {
                return IntegerSquareRoot((long)low);
            }

            // The value is at least 2^63, so its root is at least 2^31.
            ulong below = 1UL << 31;
            ulong above = (ulong)long.MaxValue;
            while (below < above)
            {
                var middle = below + ((above - below + 1) / 2);
                Multiply(middle, middle, out var squareHigh, out var squareLow);
                if (squareHigh < high || (squareHigh == high && squareLow <= low))
                {
                    below = middle;
                }
                else
                {
                    above = middle - 1;
                }
            }

            return (long)below;
        }
    }
}
