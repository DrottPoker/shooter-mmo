using System;

namespace Mmorpg.WorldData.Combat
{
    // The stat formulas that the server's damage and the client's character window share, in
    // whole numbers only, so every runtime computes the same number.
    public static class GearStatFormulas
    {
        // The rounded percent that Armor or Magic Defense takes off a hit of the given size:
        // defense x 100 / (defense + armorHitFactor x hit), halves away from zero, as the damage
        // calculator applies it. 0 for a defense or a hit of 0 or less, and never above 100.
        public static int DefenseSharePercent(long defense, long hit, int armorHitFactor)
        {
            if (armorHitFactor <= 0)
            {
                throw new ArgumentOutOfRangeException(nameof(armorHitFactor));
            }

            if (defense <= 0 || hit <= 0)
            {
                return 0;
            }

            return (int)RoundedDivide(defense * 100L, defense + (armorHitFactor * hit));
        }

        // Rounds to the nearest whole number, halves away from zero. Both are positive here.
        private static long RoundedDivide(long numerator, long denominator)
        {
            var quotient = numerator / denominator;
            var rest = numerator % denominator;
            if (2 * rest >= denominator)
            {
                quotient++;
            }

            return quotient;
        }
    }
}
