using Mmorpg.WorldData.Actors;
using Mmorpg.WorldData.Combat;
using Mmorpg.WorldData.Items;

namespace Mmorpg.SimulationWorker.Combat;

// The stats of one combatant. A player's are the base values of the stat catalog plus the
// stats of its equipped items; a Mob's are its profile's. Whole numbers only.
public sealed record CombatStats(
    int MaximumHealth,
    int MaximumMana,
    int MeleePower,
    int RangedPower,
    int MagicPower,
    int HealingPower,
    int CriticalChance,
    int Armor,
    int MagicDefense,
    int Penetration,
    int BlockChance,
    int DodgeChance)
{
    // A Mob's set from its compiled combat profile: its health and the stats it lists, whose
    // values already carry its stat multiplier. Mana, the Power stats, and every stat it does not
    // list are 0; its damage is its attack's own.
    public static CombatStats ForMob(WorldActorCombatProfileDefinition profile)
    {
        ArgumentNullException.ThrowIfNull(profile);
        var stats = ForMob(profile.MaximumHealth);
        foreach (var stat in profile.Stats ?? [])
        {
            stats = stat.StatId switch
            {
                GearStatIds.CriticalChance => stats with { CriticalChance = stat.Value },
                GearStatIds.Armor => stats with { Armor = stat.Value },
                GearStatIds.MagicDefense => stats with { MagicDefense = stat.Value },
                GearStatIds.Penetration => stats with { Penetration = stat.Value },
                GearStatIds.BlockChance => stats with { BlockChance = stat.Value },
                GearStatIds.DodgeChance => stats with { DodgeChance = stat.Value },
                _ => throw new ArgumentException($"A Mob cannot carry the stat '{stat.StatId}'.", nameof(profile))
            };
        }

        return stats;
    }

    // A Mob with its health and no other stat.
    public static CombatStats ForMob(int maximumHealth) => new(maximumHealth, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0);

    // The value of a stat of the stat catalog by its id, as the owner's stat sheet shows it:
    // the maximums for Health and Mana.
    public int ValueOf(string statId)
    {
        return statId switch
        {
            GearStatIds.Health => MaximumHealth,
            GearStatIds.Mana => MaximumMana,
            GearStatIds.MeleePower => MeleePower,
            GearStatIds.RangedPower => RangedPower,
            GearStatIds.MagicPower => MagicPower,
            GearStatIds.HealingPower => HealingPower,
            GearStatIds.CriticalChance => CriticalChance,
            GearStatIds.Armor => Armor,
            GearStatIds.MagicDefense => MagicDefense,
            GearStatIds.Penetration => Penetration,
            GearStatIds.BlockChance => BlockChance,
            GearStatIds.DodgeChance => DodgeChance,
            _ => throw new ArgumentException($"Unknown stat '{statId}'.", nameof(statId))
        };
    }

    // The Power stat of a combat style; 0 for a style without one.
    public int PowerFor(string combatStyle)
    {
        return combatStyle switch
        {
            CombatStyleIds.Melee => MeleePower,
            CombatStyleIds.Ranged => RangedPower,
            CombatStyleIds.Magic => MagicPower,
            _ => 0
        };
    }
}
