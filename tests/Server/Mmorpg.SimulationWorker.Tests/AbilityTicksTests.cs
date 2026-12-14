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
    [InlineData(1.5f, 45u)]
    [InlineData(30f, 900u)]
    public void ADurationRoundsLikeEveryOtherCombatDuration(float seconds, uint expected)
    {
        var ability = new AbilityDefinition { CastTimeSeconds = seconds, CooldownSeconds = seconds };

        Assert.Equal(CombatTicks.FromSeconds(seconds, 30), AbilityTicks.Cast(ability, 30));
        Assert.Equal(expected, AbilityTicks.Cast(ability, 30));
        Assert.Equal(expected, AbilityTicks.Cooldown(ability, 30));
        Assert.Equal(expected, AbilityTicks.GlobalCooldown(new AbilityCatalogRuntimeDocument { GlobalCooldownSeconds = seconds }, 30));
    }

    // A cooldown and a global cooldown below half a tick last one tick, where the rounding alone
    // gives 0 and would start nothing. The cast keeps the rounding; the combat system casts it for
    // one tick.
    [Fact]
    public void ACooldownShorterThanHalfATickLastsOneTick()
    {
        var ability = new AbilityDefinition { CastTimeSeconds = 0.01f, CooldownSeconds = 0.01f };

        Assert.Equal(0u, CombatTicks.FromSeconds(0.01f, 30));
        Assert.Equal(0u, AbilityTicks.Cast(ability, 30));
        Assert.Equal(1u, AbilityTicks.Cooldown(ability, 30));
        Assert.Equal(1u, AbilityTicks.GlobalCooldown(new AbilityCatalogRuntimeDocument { GlobalCooldownSeconds = 0.01f }, 30));
    }

    // An ability without a cooldown of its own starts none.
    [Fact]
    public void ACooldownOfZeroSecondsIsZeroTicks()
    {
        Assert.Equal(0u, AbilityTicks.Cooldown(new AbilityDefinition { CooldownSeconds = 0f }, 30));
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
