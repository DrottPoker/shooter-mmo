using Mmorpg.WorldData.Combat;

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
    // A Mob has its health and nothing else until its author sets more.
    public static CombatStats ForMob(int maximumHealth) => new(maximumHealth, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0);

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
