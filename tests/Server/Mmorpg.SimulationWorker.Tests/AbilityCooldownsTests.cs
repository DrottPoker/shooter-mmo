using Mmorpg.SimulationWorker.Combat;

namespace Mmorpg.SimulationWorker.Tests;

// A character's ability cooldowns: each ends at the tick its end tick names, also across the wrap
// of the server tick, and pruning drops exactly the ended ones.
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
}
