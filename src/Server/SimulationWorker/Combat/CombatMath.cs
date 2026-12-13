using Mmorpg.WorldData.Combat;

namespace Mmorpg.SimulationWorker.Combat;

// The one random source of combat. A worker runtime owns one, and tests inject a fixed
// sequence, so every roll is reproducible.
public interface ICombatRandom
{
    // A uniformly distributed integer between both bounds, inclusive.
    int NextInclusive(int minimum, int maximum);
}

public sealed class SeededCombatRandom(int seed) : ICombatRandom
{
    private readonly Random random = new(seed);

    public int NextInclusive(int minimum, int maximum)
    {
        if (maximum < minimum)
        {
            throw new ArgumentOutOfRangeException(nameof(maximum));
        }

        return minimum == maximum
            ? minimum
            : (int)random.NextInt64(minimum, (long)maximum + 1);
    }
}

// The tunables of the stats in combat, from the item catalog's stat rules: how much Power gives
// one damage per second, how much a critical hit adds, how much a block takes off, and how
// strongly the size of a hit counts against Armor and Magic Defense.
public sealed record CombatStatRules(
    int PowerPerDamagePerSecond,
    int CriticalDamageBonusPercent,
    int BlockReductionPercent,
    int ArmorHitFactor,
    int OffHandDamagePercent);

// How an attack went, as the Hit event carries it.
[Flags]
public enum CombatHitOutcome
{
    None = 0,
    Critical = 1,
    Blocked = 2,
    Dodged = 4
}

// The damage range of the ammunition an attack spends, rolled and added to the weapon's roll.
public readonly record struct AmmunitionDamage(int Minimum, int Maximum);

// A hit as it leaves the attacker: the weapon's roll, the ammunition's roll, the Power of the
// attack's style, and a critical hit. A projectile carries it to the impact, so gear the attacker
// changes in flight does not change it.
public readonly record struct CombatStrike(int Amount, string DamageType, bool Critical, bool Magic, int Penetration);

// The damage a strike deals to its target, and how it went.
public readonly record struct CombatHit(int Damage, CombatHitOutcome Outcome);

// Damage in the combat design's order, in whole numbers only. Strike takes the first three steps
// when the attack releases: the base roll of the weapon or Mob attack plus the roll of the
// ammunition it spends, the attacker's Power, the share an off-hand attack keeps, and a critical
// hit. Resolve takes steps 4 and 5 at the impact: a dodge, a block, and Armor or Magic Defense
// less the attacker's Penetration.
// Elemental modifiers add their step to Resolve without touching timing or replication.
public static class CombatDamageCalculator
{
    // No strike is larger, which keeps every product of Resolve inside a long.
    public const int MaximumStrike = 10_000_000;

    // Steps 1 to 3 of the damage order, at the release of the attack. The weapon's damage roll
    // comes first, then the ammunition's roll for an attack that spends ammunition, also for a
    // 0-0 range, then the critical roll, which only an attacker with a Critical Chance makes.
    public static CombatStrike Strike(
        CombatAttackProfile attack,
        AmmunitionDamage? ammunition,
        CombatStats attacker,
        CombatStatRules rules,
        int tickRateHz,
        ICombatRandom random)
    {
        ArgumentNullException.ThrowIfNull(attack);
        ArgumentNullException.ThrowIfNull(attacker);
        ArgumentNullException.ThrowIfNull(rules);
        ArgumentNullException.ThrowIfNull(random);
        if (!CombatContentRules.IsValidDamageRange(attack.MinimumDamage, attack.MaximumDamage)
            || (ammunition is { } range && !CombatContentRules.IsValidDamageRange(range.Minimum, range.Maximum))
            || !DamageTypeIds.IsKnown(attack.DamageType))
        {
            throw new ArgumentException("The attack has invalid damage data.");
        }

        if (tickRateHz <= 0)
        {
            throw new ArgumentOutOfRangeException(nameof(tickRateHz));
        }

        if (rules.PowerPerDamagePerSecond <= 0)
        {
            throw new ArgumentException("Power per damage per second must be positive.", nameof(rules));
        }

        long amount = random.NextInclusive(attack.MinimumDamage, attack.MaximumDamage);
        if (ammunition is { } spent)
        {
            amount += random.NextInclusive(spent.Minimum, spent.Maximum);
        }

        // Power is damage per second, spread over the attack's interval: Power x interval ticks /
        // (Power per damage per second x ticks per second).
        amount += RoundedDivide(
            (long)attacker.PowerFor(attack.CombatStyle) * attack.IntervalTicks,
            (long)rules.PowerPerDamagePerSecond * tickRateHz);
        amount = Math.Clamp(amount, 0, MaximumStrike);

        // An off-hand attack deals a share of the whole strike, its Power included.
        if (attack.DamagePercent != 100)
        {
            amount = RoundedDivide(amount * attack.DamagePercent, 100);
        }

        var critical = attacker.CriticalChance > 0
            && random.NextInclusive(1, 100) <= attacker.CriticalChance;
        if (critical)
        {
            amount = Math.Min(MaximumStrike, amount + RoundedDivide(amount * rules.CriticalDamageBonusPercent, 100));
        }

        return new CombatStrike(
            (int)amount,
            attack.DamageType,
            critical,
            string.Equals(attack.CombatStyle, CombatStyleIds.Magic, StringComparison.Ordinal),
            Math.Max(0, attacker.Penetration));
    }

    // Step 3 alone for the amount of an ability's Damage effect, which AbilityAmounts already
    // rolled with its weapon and stat shares: no Power and no off-hand share, the clamp of every
    // strike, and the critical roll, which only an attacker with a Critical Chance makes. The
    // ability's combat style decides whether Magic Defense or Armor counts at the impact.
    public static CombatStrike AbilityStrike(
        long amount,
        string combatStyle,
        string damageType,
        CombatStats attacker,
        CombatStatRules rules,
        ICombatRandom random)
    {
        ArgumentNullException.ThrowIfNull(combatStyle);
        ArgumentNullException.ThrowIfNull(attacker);
        ArgumentNullException.ThrowIfNull(rules);
        ArgumentNullException.ThrowIfNull(random);
        if (!DamageTypeIds.IsKnown(damageType))
        {
            throw new ArgumentException("The damage type is unknown.", nameof(damageType));
        }

        amount = Math.Clamp(amount, 0, MaximumStrike);
        var critical = attacker.CriticalChance > 0
            && random.NextInclusive(1, 100) <= attacker.CriticalChance;
        if (critical)
        {
            amount = Math.Min(MaximumStrike, amount + RoundedDivide(amount * rules.CriticalDamageBonusPercent, 100));
        }

        return new CombatStrike(
            (int)amount,
            damageType,
            critical,
            string.Equals(combatStyle, CombatStyleIds.Magic, StringComparison.Ordinal),
            Math.Max(0, attacker.Penetration));
    }

    // Steps 4 and 5 of the damage order, at the impact. The dodge roll comes first and only a
    // target with a Dodge Chance makes it; the block roll follows only for a target with a Block
    // Chance and an attack it did not dodge. A hit that is not dodged deals at least 1.
    public static CombatHit Resolve(CombatStrike strike, CombatStats target, CombatStatRules rules, ICombatRandom random)
    {
        ArgumentNullException.ThrowIfNull(target);
        ArgumentNullException.ThrowIfNull(rules);
        ArgumentNullException.ThrowIfNull(random);
        if (target.DodgeChance > 0 && random.NextInclusive(1, 100) <= target.DodgeChance)
        {
            return new CombatHit(0, CombatHitOutcome.Dodged);
        }

        var blocked = target.BlockChance > 0 && random.NextInclusive(1, 100) <= target.BlockChance;

        // Penetration takes the defense off point for point, never below zero. A negative
        // defense counts as none.
        var defense = Math.Max(0L, (long)(strike.Magic ? target.MagicDefense : target.Armor) - strike.Penetration);
        long hit = Math.Clamp(strike.Amount, 0, MaximumStrike);
        long keepPercent = blocked ? 100 - rules.BlockReductionPercent : 100;
        long weighted = rules.ArmorHitFactor * hit;

        // The share defense / (defense + factor x hit) is measured against the hit before the
        // block, and the block and the share are applied in one rounded division.
        long denominator = 100 * (defense + weighted);
        long damage = denominator == 0 ? 0 : RoundedDivide(hit * keepPercent * weighted, denominator);
        var outcome = (strike.Critical ? CombatHitOutcome.Critical : CombatHitOutcome.None)
            | (blocked ? CombatHitOutcome.Blocked : CombatHitOutcome.None);
        return new CombatHit((int)Math.Max(1, damage), outcome);
    }

    // Rounds to the nearest whole number, halves away from zero. The denominator is positive.
    internal static long RoundedDivide(long numerator, long denominator)
    {
        if (denominator <= 0)
        {
            throw new ArgumentOutOfRangeException(nameof(denominator));
        }

        // Division truncates toward zero and the rest keeps the numerator's sign, so a rest of at
        // least half the denominator moves the quotient one step away from zero.
        var quotient = Math.DivRem(numerator, denominator, out var rest);
        if (2 * Math.Abs(rest) >= denominator)
        {
            quotient += numerator < 0 ? -1 : 1;
        }

        return quotient;
    }
}

// Converts content seconds to whole simulation ticks once.
public static class CombatTicks
{
    // An interval such as 2.4 s is 72 ticks at 30 Hz; rounding hides float error.
    public static uint FromSeconds(float seconds, int tickRateHz)
    {
        if (!CombatContentRules.IsFinite(seconds) || seconds < 0f || tickRateHz <= 0)
        {
            throw new ArgumentOutOfRangeException(nameof(seconds));
        }

        return (uint)Math.Round((double)seconds * tickRateHz, MidpointRounding.AwayFromZero);
    }

    // A projectile always needs at least one tick, so it never hits in its release tick.
    public static uint FlightTicks(float distance, float projectileSpeed, int tickRateHz)
    {
        if (projectileSpeed <= 0f || tickRateHz <= 0)
        {
            return 0;
        }

        var ticks = Math.Ceiling(Math.Max(0d, distance) / projectileSpeed * tickRateHz);
        return (uint)Math.Max(1d, Math.Min(ticks, tickRateHz * 60d));
    }

    // Tick comparisons stay correct across the wrap of the 32-bit server tick.
    public static bool IsReached(uint now, uint due)
    {
        return unchecked((int)(now - due)) >= 0;
    }
}
