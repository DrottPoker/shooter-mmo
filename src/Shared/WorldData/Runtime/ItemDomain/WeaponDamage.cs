using System.Globalization;

namespace Mmorpg.WorldData.Items
{
    // A weapon's own numbers as a player reads them: its speed, the seconds between two auto
    // attacks, and the damage per second that its damage range and its speed give. Whole-number
    // math, so every runtime shows the same text.
    public static class WeaponDamage
    {
        // The middle of the damage range over the attack interval, in tenths, half away from
        // zero: 11-19 every 2.4 s is 6.25 and gives 63. An interval that is not positive gives 0.
        public static long DamagePerSecondTenths(int minimumDamage, int maximumDamage, float attackIntervalSeconds)
        {
            var intervalMilliseconds = GearPower.IntervalMilliseconds(attackIntervalSeconds);
            if (intervalMilliseconds <= 0)
            {
                return 0;
            }

            // (minimum + maximum) / 2 per interval ms / 1000, in tenths.
            return GearPower.RoundedDivide(
                ((long)minimumDamage + maximumDamage) * 10_000L,
                2L * intervalMilliseconds);
        }

        // Damage per second in tenths with its one decimal, such as 6.3 or 5.0.
        public static string FormatDamagePerSecond(long tenths)
        {
            return (tenths / 10m).ToString("0.0", CultureInfo.InvariantCulture);
        }

        // The speed with two decimals, such as 2.40: a higher number is a slower weapon.
        public static string FormatSpeed(float attackIntervalSeconds)
        {
            return (GearPower.IntervalMilliseconds(attackIntervalSeconds) / 1000m)
                .ToString("0.00", CultureInfo.InvariantCulture);
        }
    }
}
