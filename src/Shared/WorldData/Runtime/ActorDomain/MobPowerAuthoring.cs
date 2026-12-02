using System;
using System.Collections.Generic;
using System.Globalization;
using Mmorpg.WorldData.Combat;
using Mmorpg.WorldData.Items;

namespace Mmorpg.WorldData.Actors
{
    // Writing a Mob from a Power, as Mob Power in docs/GAME_DESIGN.md describes: the author sets
    // a Mob Power and weights that divide it between the Mob's parts, and this computes the values
    // whose Power it is. Whole-number math only, so every runtime computes the same values.
    public static class MobPowerAuthoring
    {
        // The square root of the product of the two sides' weights is taken at this fixed scale,
        // so it is exact to a millionth: R = floor(10^6 x sqrt(WD x WO)).
        private const ulong RootScale = 1_000_000UL;

        // A part's value is kept in hundred-thousandths of Gear Power before it becomes points,
        // a thousand times finer than the hundredths of the stat catalog.
        private const ulong ValueScale = 1000UL;

        // The profile written with the values that its Power and weights give, before the stat
        // multiplier, which the compiler applies to them as to any profile. With T = Power + B, B
        // a character's base health times its value, WD and WO the sums of the weights of the
        // defensive and the offensive parts, and F = (P + W) / P the factor of Mob Power, each
        // part gets the value T x weight / (F x sqrt(WD x WO)). The defensive side then is
        // D = (T / F) x sqrt(WD / WO), the offensive side O = (T / F) x sqrt(WO / WD), and
        // F x sqrt(D x O) - B is the Power whatever the split. A part's points are its value over
        // its stat's Gear Power value: health points, damage per second as the Power of the
        // attack style, and stat points. Each rounds to the nearest whole number, halves away from
        // zero, so the Power of the values differs a little from the wanted one.
        //
        // The profile's attack, its power, and the stat catalog and stat rules must be valid, as
        // the compilers check. Returns null and adds a problem per part that gives no valid value,
        // each named relative to the profile, such as "power.weights[1] (damage) gives ...". When
        // the attack style's Power stat has no value, F has none either, so only the damage part's
        // problem is added.
        public static WorldActorCombatProfileAuthoringEntry ToValues(
            WorldActorCombatProfileAuthoringEntry profile,
            IReadOnlyList<GearStatEntry> statCatalog,
            GearStatRulesEntry statRules,
            ICollection<string> problems)
        {
            if (profile?.Power?.Weights == null)
            {
                throw new ArgumentException("The combat profile is not written from a Power.", nameof(profile));
            }

            if (statCatalog == null)
            {
                throw new ArgumentNullException(nameof(statCatalog));
            }

            if (statRules == null)
            {
                throw new ArgumentNullException(nameof(statRules));
            }

            if (problems == null)
            {
                throw new ArgumentNullException(nameof(problems));
            }

            var power = profile.Power;
            var damagePower = MobPower.PowerPerDamagePerSecondHundredths(profile.AttackStyle, statCatalog, statRules);
            if (damagePower <= 0)
            {
                HasValue(Stat(statCatalog, GearPower.PowerStatOf(profile.AttackStyle)), DamagePath(power), problems);
                return null;
            }

            var factorDivisor = damagePower + statRules.WeaponDamageGearPowerValueHundredths;
            var health = Stat(statCatalog, GearStatIds.Health);
            var total = ((long)power.Value * 100L) + ((long)health.BaseValue * health.GearPowerValueHundredths);
            long defensiveWeight = 0;
            long offensiveWeight = 0;
            foreach (var weight in power.Weights)
            {
                if (WorldActorPowerPartIds.IsDefensive(weight.Part))
                {
                    defensiveWeight += weight.Weight;
                }
                else
                {
                    offensiveWeight += weight.Weight;
                }
            }

            MobPower.Multiply(
                (ulong)(defensiveWeight * offensiveWeight),
                RootScale * RootScale,
                out var squareHigh,
                out var squareLow);
            var root = (ulong)MobPower.SquareRoot(squareHigh, squareLow);
            var problemCount = problems.Count;
            var values = new WorldActorCombatProfileAuthoringEntry
            {
                Id = profile.Id,
                AttackStyle = profile.AttackStyle,
                AttackDamageType = profile.AttackDamageType,
                AttackIntervalSeconds = profile.AttackIntervalSeconds,
                AttackRange = profile.AttackRange,
                StatMultiplierPercent = profile.StatMultiplierPercent
            };
            var stats = new List<ItemStatValueEntry>();
            for (var index = 0; index < power.Weights.Length; index++)
            {
                var part = power.Weights[index].Part;
                var path = PartPath(power, index);

                // The part's value in hundred-thousandths of Gear Power:
                // T x weight x P / ((P + W) x sqrt(WD x WO)), rounded down once.
                var value = PartValue(
                    (ulong)total * (ulong)damagePower,
                    (ulong)power.Weights[index].Weight * RootScale * ValueScale,
                    (uint)factorDivisor,
                    root);
                if (string.Equals(part, WorldActorPowerPartIds.Health, StringComparison.Ordinal))
                {
                    values.MaximumHealth = HealthOf(value, health, path, problems);
                }
                else if (string.Equals(part, WorldActorPowerPartIds.Damage, StringComparison.Ordinal))
                {
                    SetDamage(values, value, power.DamageSpreadPercent, statCatalog, statRules, path, problems);
                }
                else
                {
                    var points = StatOf(value, Stat(statCatalog, part), path, problems);
                    if (points > 0)
                    {
                        stats.Add(new ItemStatValueEntry { StatId = part, Value = points });
                    }
                }
            }

            values.Stats = stats.ToArray();
            return problems.Count == problemCount ? values : null;
        }

        // Where the damage part is written, for its problem when the attack style's Power stat
        // has no value.
        private static string DamagePath(WorldActorCombatPowerAuthoringEntry power)
        {
            for (var index = 0; index < power.Weights.Length; index++)
            {
                if (string.Equals(power.Weights[index]?.Part, WorldActorPowerPartIds.Damage, StringComparison.Ordinal))
                {
                    return PartPath(power, index);
                }
            }

            return "power.weights";
        }

        // "power.weights[1] (damage)": where a part is written, for the problems that name it.
        public static string PartPath(WorldActorCombatPowerAuthoringEntry power, int index)
        {
            return "power.weights[" + index.ToString(CultureInfo.InvariantCulture) + "] ("
                + power.Weights[index].Part + ")";
        }

        // Health points: the value includes the base health that B takes off again, at least 1.
        private static int HealthOf(
            long value,
            GearStatEntry health,
            string path,
            ICollection<string> problems)
        {
            if (!HasValue(health, path, problems))
            {
                return 0;
            }

            var points = Math.Max(1L, GearPower.RoundedDivide(value, health.GearPowerValueHundredths * (long)ValueScale));
            if (points > CombatContentRules.MaximumHealth)
            {
                problems.Add(path + " gives " + Number(points) + " health; it must be at most "
                    + Number(CombatContentRules.MaximumHealth) + ".");
                return 0;
            }

            return (int)points;
        }

        // The damage per second is the value over powerPerDamagePerSecond times the value of the
        // attack style's Power stat, as the offensive side of Mob Power counts it. The average hit is
        // the damage per second times the interval, and the range is the average minus and plus
        // the spread percent of it.
        private static void SetDamage(
            WorldActorCombatProfileAuthoringEntry values,
            long value,
            int spreadPercent,
            IReadOnlyList<GearStatEntry> statCatalog,
            GearStatRulesEntry statRules,
            string path,
            ICollection<string> problems)
        {
            var powerStat = Stat(statCatalog, GearPower.PowerStatOf(values.AttackStyle));
            if (!HasValue(powerStat, path, problems))
            {
                return;
            }

            // A hit is value / ValueScale / (ppd x stat value) damage per second times interval ms
            // / 1000, and the range takes (100 -/+ spread) / 100 of it.
            var intervalMilliseconds = GearPower.IntervalMilliseconds(values.AttackIntervalSeconds);
            var divisor = (ulong)statRules.PowerPerDamagePerSecond
                * (ulong)powerStat.GearPowerValueHundredths
                * ValueScale
                * 1000UL
                * 100UL;
            var minimum = MultiplyDivide(
                (ulong)value,
                (ulong)intervalMilliseconds * (ulong)(100 - spreadPercent),
                divisor,
                true);
            var maximum = MultiplyDivide(
                (ulong)value,
                (ulong)intervalMilliseconds * (ulong)(100 + spreadPercent),
                divisor,
                true);
            if (maximum < 1 || maximum > CombatContentRules.MaximumDamage)
            {
                problems.Add(path + " gives a maximum damage of " + Number(maximum)
                    + "; it must be between 1 and " + Number(CombatContentRules.MaximumDamage) + ".");
                return;
            }

            values.MinimumDamage = (int)minimum;
            values.MaximumDamage = (int)maximum;
        }

        // Stat points. A listed stat gives at least 1, and a chance stays within the highest
        // value of the stat catalog, which no character passes either.
        private static int StatOf(
            long value,
            GearStatEntry stat,
            string path,
            ICollection<string> problems)
        {
            if (!HasValue(stat, path, problems))
            {
                return 0;
            }

            var points = GearPower.RoundedDivide(value, stat.GearPowerValueHundredths * (long)ValueScale);
            if (GearStatIds.IsChance(stat.Id) && stat.HighestValue > 0 && points > stat.HighestValue)
            {
                problems.Add(path + " gives " + Number(points) + ", above the highest value "
                    + Number(stat.HighestValue) + " of the stat catalog.");
                return 0;
            }

            var largest = GearStatIds.IsChance(stat.Id)
                ? ItemCatalogFormat.MaximumChancePercent
                : ItemCatalogFormat.MaximumStatValue;
            if (points < 1 || points > largest)
            {
                problems.Add(path + " gives " + Number(points) + "; a listed stat must give between 1 and "
                    + Number(largest) + ".");
                return 0;
            }

            return (int)points;
        }

        // A part's points are its value over its stat's value, so a stat without a value takes no share.
        private static bool HasValue(GearStatEntry stat, string path, ICollection<string> problems)
        {
            if (stat.GearPowerValueHundredths > 0)
            {
                return true;
            }

            problems.Add(path + " cannot take a share, because " + stat.Id
                + " has no Gear Power value in the stat catalog.");
            return false;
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

        // (left x right) / factorDivisor / root with the exact 128-bit product, rounded down. The
        // floor of a floor is the floor of the whole quotient, so the two divisions round once.
        private static long PartValue(ulong left, ulong right, uint factorDivisor, ulong root)
        {
            MobPower.Multiply(left, right, out var high, out var low);
            MobPower.Divide(ref high, ref low, factorDivisor);
            return DivideWide(high, low, root, false);
        }

        // (left x right) / divisor with the exact 128-bit product, rounded down or to the nearest
        // whole number with halves up. Valid content keeps the quotient far below 2^63.
        private static long MultiplyDivide(ulong left, ulong right, ulong divisor, bool roundToNearest)
        {
            MobPower.Multiply(left, right, out var high, out var low);
            return DivideWide(high, low, divisor, roundToNearest);
        }

        // A 128-bit number over a 64-bit divisor, rounded as MultiplyDivide says.
        private static long DivideWide(ulong high, ulong low, ulong divisor, bool roundToNearest)
        {
            if (divisor == 0 || high >= divisor)
            {
                throw new OverflowException("A Mob Power value does not fit 64 bits.");
            }

            // Long division one bit at a time; the rest stays below the divisor.
            ulong quotient = 0;
            var rest = high;
            for (var bit = 63; bit >= 0; bit--)
            {
                var carry = rest >> 63;
                rest = (rest << 1) | ((low >> bit) & 1UL);
                quotient <<= 1;
                if (carry != 0 || rest >= divisor)
                {
                    rest -= divisor;
                    quotient |= 1UL;
                }
            }

            if (roundToNearest && rest >= divisor - rest)
            {
                quotient++;
            }

            if (quotient > long.MaxValue)
            {
                throw new OverflowException("A Mob Power value does not fit 64 bits.");
            }

            return (long)quotient;
        }

        private static string Number(long value)
        {
            return value.ToString(CultureInfo.InvariantCulture);
        }
    }
}
