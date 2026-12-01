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
                ["mob.feral_wolf", "2", "mob.feral_wolf", "50", "4-9", "1.8 s", "3.61", "-", "100 %", "20.2"],
                ["mob.grey_wolf", "1", "mob.feral_wolf", "50", "4-9", "1.8 s", "3.61", "-", "100 %", "20.2"],
                ["mob.feral_alpha", "5", "mob.feral_alpha", "240", "7-12", "2.4 s", "3.96", "-", "100 %", "175.7"]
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

        Assert.Equal(["mob.feral_alpha", "mob.feral_wolf", "mob.grey_wolf"], rows.Select(row => row.ActorId));
        var elite = rows.Single(row => row.ActorId == "mob.feral_wolf");
        Assert.Equal(
            ["mob.feral_wolf", "2", "mob.feral_wolf", "125", "10-23", "1.8 s", "9.17", "armor 75, dodge_chance 5", "250 %", "361.2"],
            elite.Cells());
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
