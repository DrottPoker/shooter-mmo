namespace Mmorpg.GameService.Placement.Tests;

// The bounds of a character state that a worker sends are the combat content bounds, never the
// base maximums of the stat catalog: gear raises the maximum health and mana above them.
public sealed class SimulationCharacterStateRulesTests
{
    [Theory]
    [InlineData(110, 105)]
    [InlineData(1, 0)]
    [InlineData(1_000_000, 1_000_000)]
    public void VitalsWithinTheCombatContentBoundsAreAccepted(int health, int mana)
    {
        Assert.Null(SimulationCharacterStateRules.Validate(State(health, mana), "The state"));
    }

    [Theory]
    [InlineData(0, 0)]
    [InlineData(1_000_001, 0)]
    [InlineData(100, -1)]
    [InlineData(100, 1_000_001)]
    public void VitalsOutsideTheCombatContentBoundsAreRefused(int health, int mana)
    {
        Assert.NotNull(SimulationCharacterStateRules.Validate(State(health, mana), "The state"));
    }

    private static SimulationCharacterStateRequest State(int health, int mana)
    {
        return new SimulationCharacterStateRequest(1, 0f, 0f, 0f, 0f, health, mana);
    }
}
