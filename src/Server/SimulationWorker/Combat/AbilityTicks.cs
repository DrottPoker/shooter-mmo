using Mmorpg.WorldData.Abilities;

namespace Mmorpg.SimulationWorker.Combat;

// An ability's durations in whole simulation ticks, converted once with CombatTicks.FromSeconds,
// the rounding of every other combat duration, such as a weapon's attack interval. A cooldown above
// 0 seconds lasts at least one tick, so one shorter than half a tick still starts.
public static class AbilityTicks
{
    // 0 for an instant ability.
    public static uint Cast(AbilityDefinition ability, int tickRateHz)
    {
        ArgumentNullException.ThrowIfNull(ability);
        return CombatTicks.FromSeconds(ability.CastTimeSeconds, tickRateHz);
    }

    // 0 for an ability without a cooldown of its own.
    public static uint Cooldown(AbilityDefinition ability, int tickRateHz)
    {
        ArgumentNullException.ThrowIfNull(ability);
        return AtLeastOneTick(ability.CooldownSeconds, tickRateHz);
    }

    // The one global cooldown of the catalog, which every ability that obeys it shares. A compiled
    // catalog always has one; only an empty catalog without abilities has 0.
    public static uint GlobalCooldown(AbilityCatalogRuntimeDocument catalog, int tickRateHz)
    {
        ArgumentNullException.ThrowIfNull(catalog);
        return AtLeastOneTick(catalog.GlobalCooldownSeconds, tickRateHz);
    }

    private static uint AtLeastOneTick(float seconds, int tickRateHz)
    {
        return seconds > 0f
            ? Math.Max(1u, CombatTicks.FromSeconds(seconds, tickRateHz))
            : 0u;
    }
}
