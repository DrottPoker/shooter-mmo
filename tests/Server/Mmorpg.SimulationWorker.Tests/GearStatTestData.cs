using Mmorpg.WorldData.Items;

namespace Mmorpg.SimulationWorker.Tests;

// The stat catalog of item catalogs that tests build by hand, with the base and highest values
// of the fixture catalog: 100 health and mana, 0 for everything else, and the chances capped at
// 40, 30, and 10 percent.
internal static class GearStatTestData
{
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

    // An item catalog with nothing but its stat catalog.
    public static ItemCatalogRuntimeDocument EmptyCatalog(int health = 100, int mana = 100)
    {
        return new ItemCatalogRuntimeDocument { Stats = Stats(health, mana) };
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
