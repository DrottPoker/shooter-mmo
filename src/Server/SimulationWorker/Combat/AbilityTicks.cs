using Mmorpg.WorldData.Abilities;

namespace Mmorpg.SimulationWorker.Combat;

// An ability's durations in whole simulation ticks, converted once with CombatTicks.FromSeconds,
// the rounding of every other combat duration, such as a weapon's attack interval.
public static class AbilityTicks
{
    // 0 for an instant ability.
    public static uint Cast(AbilityDefinition ability, int tickRateHz)
    {
        ArgumentNullException.ThrowIfNull(ability);
        return CombatTicks.FromSeconds(ability.CastTimeSeconds, tickRateHz);
    }

    public static uint Cooldown(AbilityDefinition ability, int tickRateHz)
    {
        ArgumentNullException.ThrowIfNull(ability);
        return CombatTicks.FromSeconds(ability.CooldownSeconds, tickRateHz);
    }

    // The one global cooldown of the catalog, which every ability that obeys it shares.
    public static uint GlobalCooldown(AbilityCatalogRuntimeDocument catalog, int tickRateHz)
    {
        ArgumentNullException.ThrowIfNull(catalog);
        return CombatTicks.FromSeconds(catalog.GlobalCooldownSeconds, tickRateHz);
    }
}
