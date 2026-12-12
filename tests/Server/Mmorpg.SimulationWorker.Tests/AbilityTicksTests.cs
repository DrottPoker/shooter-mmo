using Mmorpg.SimulationWorker.Combat;
using Mmorpg.Testing.Content;
using Mmorpg.WorldData.Abilities;

namespace Mmorpg.SimulationWorker.Tests;

// An ability's durations become whole ticks by the rounding of every combat duration.
public sealed class AbilityTicksTests
{
    private static readonly Lazy<AbilityCatalogRuntimeDocument> Catalog = new(AbilityCatalogTestData.Compile);

    [Fact]
    public void TheCheckedInDurationsBecomeWholeTicksAtThirtyHertz()
    {
        var strike = Ability("ability.heavy_strike");
        var bolt = Ability("ability.fire_bolt");

        Assert.Equal(0u, AbilityTicks.Cast(strike, 30));
        Assert.Equal(360u, AbilityTicks.Cooldown(strike, 30));
        Assert.Equal(60u, AbilityTicks.Cast(bolt, 30));
        Assert.Equal(240u, AbilityTicks.Cooldown(bolt, 30));
        Assert.Equal(45u, AbilityTicks.GlobalCooldown(Catalog.Value, 30));
    }

    [Theory]
    [InlineData(0.05f, 2u)]
    [InlineData(0.01f, 0u)]
    [InlineData(1.5f, 45u)]
    [InlineData(30f, 900u)]
    public void ADurationRoundsLikeEveryOtherCombatDuration(float seconds, uint expected)
    {
        var ability = new AbilityDefinition { CastTimeSeconds = seconds, CooldownSeconds = seconds };

        Assert.Equal(CombatTicks.FromSeconds(seconds, 30), AbilityTicks.Cast(ability, 30));
        Assert.Equal(expected, AbilityTicks.Cast(ability, 30));
        Assert.Equal(expected, AbilityTicks.Cooldown(ability, 30));
    }

    [Fact]
    public void NothingToConvertIsRefused()
    {
        Assert.Throws<ArgumentNullException>(() => AbilityTicks.Cast(null!, 30));
        Assert.Throws<ArgumentNullException>(() => AbilityTicks.Cooldown(null!, 30));
        Assert.Throws<ArgumentNullException>(() => AbilityTicks.GlobalCooldown(null!, 30));
    }

    private static AbilityDefinition Ability(string id)
    {
        return Catalog.Value.Abilities.Single(ability => ability.Id == id);
    }
}
