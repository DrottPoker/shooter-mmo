using Mmorpg.SimulationWorker.Combat;
using Mmorpg.WorldData.Items;

namespace Mmorpg.SimulationWorker.Tests;

// The stat catalog and the stat rules of item catalogs that tests build by hand, with neutral
// numbers of their own: 100 health and mana, 0 for everything else, the chances capped at 40,
// 30, and 10 percent, and 10 Power per damage per second, a critical hit that doubles, a block
// that takes off 75 percent, the Armor hit factor 4, a weapon's damage per second worth 6 Gear
// Power, and an off hand that deals half.
internal static class GearStatTestData
{
    // The stat rules as the combat calculator takes them.
    public static CombatStatRules CombatRules { get; } = new(10, 100, 75, 4, 50);

    public static GearStatEntry[] Stats(int health = 100, int mana = 100)
    {
        return
        [
            Stat(GearStatIds.Health, health, 0, 100),
            Stat(GearStatIds.Mana, mana, 0, 50),
            Stat(GearStatIds.MeleePower, 0, 0, 200),
            Stat(GearStatIds.RangedPower, 0, 0, 200),
            Stat(GearStatIds.MagicPower, 0, 0, 200),
            Stat(GearStatIds.HealingPower, 0, 0, 200),
            Stat(GearStatIds.CriticalChance, 0, 40, 300),
            Stat(GearStatIds.Armor, 0, 0, 200),
            Stat(GearStatIds.MagicDefense, 0, 0, 200),
            Stat(GearStatIds.Penetration, 0, 0, 200),
            Stat(GearStatIds.BlockChance, 0, 30, 200),
            Stat(GearStatIds.DodgeChance, 0, 10, 300)
        ];
    }

    public static GearStatRulesEntry StatRules()
    {
        return new GearStatRulesEntry
        {
            PowerPerDamagePerSecond = CombatRules.PowerPerDamagePerSecond,
            CriticalDamageBonusPercent = CombatRules.CriticalDamageBonusPercent,
            BlockReductionPercent = CombatRules.BlockReductionPercent,
            ArmorHitFactor = CombatRules.ArmorHitFactor,
            WeaponDamageGearPowerValueHundredths = 600,
            OffHandDamagePercent = CombatRules.OffHandDamagePercent
        };
    }

    // An item catalog with nothing but its stat catalog and stat rules.
    public static ItemCatalogRuntimeDocument EmptyCatalog(int health = 100, int mana = 100)
    {
        return new ItemCatalogRuntimeDocument { Stats = Stats(health, mana), StatRules = StatRules() };
    }

    private static GearStatEntry Stat(string id, int baseValue, int highestValue, int gearPowerValueHundredths)
    {
        return new GearStatEntry
        {
            Id = id,
            BaseValue = baseValue,
            HighestValue = highestValue,
            GearPowerValueHundredths = gearPowerValueHundredths
        };
    }
}
