namespace Mmorpg.SimulationWorker.Combat;

// The ability cooldowns of one character: the end tick of the global cooldown and of every
// ability's own cooldown that may still run, by ability id in ordinal order. A cooldown is over
// once the server tick reached its end tick. Ended cooldowns are pruned every tick, so no end
// tick lies far enough behind for the wrap of the server tick to make it look ahead again.
// Death, respawn, a place change, and an equipment change leave them as they are. Loop-confined.
public sealed class AbilityCooldowns
{
    private readonly SortedDictionary<string, uint> endTicks = new(StringComparer.Ordinal);
    private readonly List<string> ended = [];

    // The end tick of the global cooldown, or null when none runs.
    public uint? GlobalEndTick { get; private set; }

    // The abilities whose own cooldown may still run, with their end ticks, in ordinal order.
    public IReadOnlyDictionary<string, uint> EndTicks => endTicks;

    public bool IsEmpty => GlobalEndTick is null && endTicks.Count == 0;

    public bool IsGlobalCooldownRunning(uint serverTick)
    {
        return GlobalEndTick is { } end && !CombatTicks.IsReached(serverTick, end);
    }

    public bool IsRunning(string abilityId, uint serverTick)
    {
        ArgumentNullException.ThrowIfNull(abilityId);
        return endTicks.TryGetValue(abilityId, out var end) && !CombatTicks.IsReached(serverTick, end);
    }

    // The ability was used at the server tick: its own cooldown and, when it obeys it, the global
    // cooldown start. A cooldown of 0 ticks starts nothing. True when either changed.
    public bool Start(string abilityId, uint cooldownTicks, uint globalCooldownTicks, uint serverTick)
    {
        ArgumentNullException.ThrowIfNull(abilityId);
        var changed = false;
        if (cooldownTicks > 0)
        {
            endTicks[abilityId] = unchecked(serverTick + cooldownTicks);
            changed = true;
        }

        if (globalCooldownTicks > 0)
        {
            GlobalEndTick = unchecked(serverTick + globalCooldownTicks);
            changed = true;
        }

        return changed;
    }

    // Drops every cooldown that is over at the server tick.
    public void Prune(uint serverTick)
    {
        if (GlobalEndTick is { } global && CombatTicks.IsReached(serverTick, global))
        {
            GlobalEndTick = null;
        }

        if (endTicks.Count == 0)
        {
            return;
        }

        ended.Clear();
        foreach (var (abilityId, end) in endTicks)
        {
            if (CombatTicks.IsReached(serverTick, end))
            {
                ended.Add(abilityId);
            }
        }

        foreach (var abilityId in ended)
        {
            endTicks.Remove(abilityId);
        }
    }
}
