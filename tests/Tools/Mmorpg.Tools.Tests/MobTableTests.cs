using Mmorpg.Testing.Content;
using Mmorpg.Tools.MobTable;
using Mmorpg.WorldData.Actors;
using Mmorpg.WorldData.Items;

namespace Mmorpg.Tools.Tests;

// The Mob table lists every Mob of the checked-in actor catalog with its level and Mob Power,
// sorted by Power, from the authored actors and the compiled item catalog.
public sealed class MobTableTests
{
    [Fact]
    public void TheTableListsEveryMobOfTodaySortedByPower()
    {
        var rows = MobTableRows.Build(WorldActorTestData.LoadActors(), ItemCatalogTestData.Compile());

        Assert.Equal(
            [
                ["mob.rabbit", "1", "mob.rabbit", "24", "1-1", "1.8 s", "0.56", "-", "100 %", "values", "0.0"],
                ["mob.feral_wolf", "2", "mob.feral_wolf", "50", "4-9", "1.8 s", "3.61", "-", "100 %", "values", "28.1"],
                ["mob.grey_wolf", "1", "mob.feral_wolf", "50", "4-9", "1.8 s", "3.61", "-", "100 %", "values", "28.1"],
                ["mob.reef_crab", "2", "mob.reef_crab", "50", "4-9", "1.8 s", "3.61", "-", "100 %", "values", "28.1"],
                ["mob.scorpion", "2", "mob.scorpion", "50", "4-9", "1.8 s", "3.61", "-", "100 %", "values", "28.1"],
                ["mob.feral_alpha", "5", "mob.feral_alpha", "240", "7-12", "2.4 s", "3.96", "-", "100 %", "values", "129.2"]
            ],
            rows.Select(row => row.Cells()));
    }

    // An elite wolf shows its final values, its stats in the order of the stat catalog, its
    // multiplier, and a Power that sorts it above the Feral Alpha.
    [Fact]
    public void AnEliteShowsItsFinalValuesItsStatsAndItsMultiplier()
    {
        var actors = WorldActorTestData.LoadActors();
        var wolf = actors.CombatProfiles.Single(value => value.Id == "mob.feral_wolf");
        wolf.StatMultiplierPercent = 250;
        wolf.Stats =
        [
            new ItemStatValueEntry { StatId = GearStatIds.DodgeChance, Value = 5 },
            new ItemStatValueEntry { StatId = GearStatIds.Armor, Value = 30 }
        ];

        var rows = MobTableRows.Build(actors, ItemCatalogTestData.Compile());

        Assert.Equal(["mob.rabbit", "mob.reef_crab", "mob.scorpion", "mob.feral_alpha", "mob.feral_wolf", "mob.grey_wolf"], rows.Select(row => row.ActorId));
        var elite = rows.Single(row => row.ActorId == "mob.feral_wolf");
        Assert.Equal(
            ["mob.feral_wolf", "2", "mob.feral_wolf", "125", "10-23", "1.8 s", "9.17", "armor 75, dodge_chance 5", "250 %", "values", "249.8"],
            elite.Cells());
    }

    // A Mob written from a Power says so beside the Power of its values: Power 180 split evenly
    // gives the wolves 177 health and 10-22 every 1.8 s, whose Power is 180.6 after the rounding.
    [Fact]
    public void AMobWrittenFromAPowerShowsThePowerItIsWrittenFrom()
    {
        var actors = WorldActorTestData.LoadActors();
        var wolf = actors.CombatProfiles.Single(value => value.Id == "mob.feral_wolf");
        (wolf.MaximumHealth, wolf.MinimumDamage, wolf.MaximumDamage) = (0, 0, 0);
        wolf.Power = new WorldActorCombatPowerAuthoringEntry
        {
            Value = 180,
            DamageSpreadPercent = 40,
            Weights =
            [
                new WorldActorCombatPowerWeightAuthoringEntry { Part = WorldActorPowerPartIds.Health, Weight = 50 },
                new WorldActorCombatPowerWeightAuthoringEntry { Part = WorldActorPowerPartIds.Damage, Weight = 50 }
            ]
        };

        var rows = MobTableRows.Build(actors, ItemCatalogTestData.Compile());

        Assert.Equal(
            [
                ["mob.rabbit", "1", "mob.rabbit", "24", "1-1", "1.8 s", "0.56", "-", "100 %", "values", "0.0"],
                ["mob.reef_crab", "2", "mob.reef_crab", "50", "4-9", "1.8 s", "3.61", "-", "100 %", "values", "28.1"],
                ["mob.scorpion", "2", "mob.scorpion", "50", "4-9", "1.8 s", "3.61", "-", "100 %", "values", "28.1"],
                ["mob.feral_alpha", "5", "mob.feral_alpha", "240", "7-12", "2.4 s", "3.96", "-", "100 %", "values", "129.2"],
                ["mob.feral_wolf", "2", "mob.feral_wolf", "177", "10-22", "1.8 s", "8.89", "-", "100 %", "power 180", "180.6"],
                ["mob.grey_wolf", "1", "mob.feral_wolf", "177", "10-22", "1.8 s", "8.89", "-", "100 %", "power 180", "180.6"]
            ],
            rows.Select(row => row.Cells()));
    }

    // The table checks the actors against the item catalog as the actor compiler does.
    [Fact]
    public void AMobAboveAHighestValueOfTheStatCatalogFailsTheTable()
    {
        var actors = WorldActorTestData.LoadActors();
        actors.CombatProfiles.Single(value => value.Id == "mob.feral_wolf").Stats =
            [new ItemStatValueEntry { StatId = GearStatIds.DodgeChance, Value = 11 }];

        Assert.Throws<WorldActorValidationException>(
            () => MobTableRows.Build(actors, ItemCatalogTestData.Compile()));
    }
}
