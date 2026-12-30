using Mmorpg.SimulationWorker.Combat;

namespace Mmorpg.SimulationWorker.Tests;

// A character's ability cooldowns and consumable cooldown groups: each ends at the tick its end
// tick names, also across the wrap of the server tick, and pruning drops exactly the ended ones.
public sealed class AbilityCooldownsTests
{
    [Fact]
    public void ACooldownRunsUntilItsEndTickAndThenIsOver()
    {
        var cooldowns = new AbilityCooldowns();

        Assert.True(cooldowns.Start("ability.strike", 360, 45, 1000));

        Assert.True(cooldowns.IsRunning("ability.strike", 1359));
        Assert.False(cooldowns.IsRunning("ability.strike", 1360));
        Assert.False(cooldowns.IsRunning("ability.other", 1000));
        Assert.True(cooldowns.IsGlobalCooldownRunning(1044));
        Assert.False(cooldowns.IsGlobalCooldownRunning(1045));
    }

    [Fact]
    public void ACooldownEndsAtItsTickAcrossTheWrap()
    {
        var cooldowns = new AbilityCooldowns();
        const uint used = uint.MaxValue - 10;

        cooldowns.Start("ability.strike", 30, 15, used);

        Assert.Equal(4u, cooldowns.GlobalEndTick);
        Assert.Equal(19u, cooldowns.EndTicks["ability.strike"]);
        Assert.True(cooldowns.IsGlobalCooldownRunning(uint.MaxValue));
        Assert.True(cooldowns.IsGlobalCooldownRunning(3));
        Assert.False(cooldowns.IsGlobalCooldownRunning(4));
        Assert.True(cooldowns.IsRunning("ability.strike", 18));
        Assert.False(cooldowns.IsRunning("ability.strike", 19));
    }

    // The global cooldown of an attack ends at its tick, also across the wrap, and never shortens
    // a longer one that runs.
    [Theory]
    [InlineData(1000u)]
    [InlineData(uint.MaxValue - 10)]
    public void AnAttackStartsItsGlobalCooldownUnlessALongerOneRuns(uint tick)
    {
        var cooldowns = new AbilityCooldowns();

        Assert.True(cooldowns.StartAttackGlobal(24, tick));
        Assert.Equal(unchecked(tick + 24), cooldowns.GlobalEndTick);
        Assert.False(cooldowns.StartAttackGlobal(24, tick));

        cooldowns.Start("ability.strike", 360, 45, tick);
        Assert.False(cooldowns.StartAttackGlobal(24, unchecked(tick + 10)));
        Assert.Equal(unchecked(tick + 45), cooldowns.GlobalEndTick);
        Assert.True(cooldowns.StartAttackGlobal(24, unchecked(tick + 30)));
        Assert.Equal(unchecked(tick + 54), cooldowns.GlobalEndTick);
        Assert.False(new AbilityCooldowns().StartAttackGlobal(0, tick));
    }

    [Fact]
    public void NoCooldownStartsNothing()
    {
        var cooldowns = new AbilityCooldowns();

        Assert.False(cooldowns.Start("ability.jab", 0, 0, 7));
        Assert.True(cooldowns.IsEmpty);
    }

    [Fact]
    public void PruningDropsOnlyTheEndedCooldownsInOrdinalOrder()
    {
        var cooldowns = new AbilityCooldowns();
        cooldowns.Start("ability.b", 10, 5, 100);
        cooldowns.Start("ability.B", 30, 0, 100);
        cooldowns.Start("ability.a", 20, 0, 100);

        Assert.Equal(["ability.B", "ability.a", "ability.b"], cooldowns.EndTicks.Keys);
        cooldowns.Prune(110);

        Assert.Null(cooldowns.GlobalEndTick);
        Assert.Equal(["ability.B", "ability.a"], cooldowns.EndTicks.Keys);
        cooldowns.Prune(130);
        Assert.True(cooldowns.IsEmpty);
    }

    // A group runs for at least one tick, beside the ability cooldowns and without the global
    // cooldown, and pruning drops it once it ended.
    [Fact]
    public void AConsumableGroupRunsAtLeastOneTickAndIsPrunedInOrdinalOrder()
    {
        var cooldowns = new AbilityCooldowns();

        cooldowns.StartGroup("potion", 1800, 100);
        cooldowns.StartGroup("elixir", 0, 100);
        cooldowns.StartGroup("Potion", 10, uint.MaxValue);

        Assert.Null(cooldowns.GlobalEndTick);
        Assert.Empty(cooldowns.EndTicks);
        Assert.Equal(["Potion", "elixir", "potion"], cooldowns.GroupEndTicks.Keys);
        Assert.Equal(9u, cooldowns.GroupEndTicks["Potion"]);
        Assert.True(cooldowns.IsGroupRunning("elixir", 100));
        Assert.False(cooldowns.IsGroupRunning("elixir", 101));
        Assert.True(cooldowns.IsGroupRunning("potion", 1899));
        Assert.False(cooldowns.IsGroupRunning("potion", 1900));
        Assert.False(cooldowns.IsGroupRunning("other", 100));

        cooldowns.Prune(101);

        Assert.Equal(["potion"], cooldowns.GroupEndTicks.Keys);
        cooldowns.Prune(1900);
        Assert.True(cooldowns.IsEmpty);
    }
}
