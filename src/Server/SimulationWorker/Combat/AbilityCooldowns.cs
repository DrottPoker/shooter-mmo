namespace Mmorpg.SimulationWorker.Combat;

// The ability cooldowns of one character: the end tick of the global cooldown, of every
// ability's own cooldown, and of every consumable cooldown group that may still run, by ability
// id and by group in ordinal order. A cooldown is over
// once the server tick reached its end tick. Ended cooldowns are pruned every tick, so no end
// tick lies far enough behind for the wrap of the server tick to make it look ahead again.
// Death, respawn, a place change, and an equipment change leave them as they are. Loop-confined.
public sealed class AbilityCooldowns
{
    private readonly SortedDictionary<string, uint> endTicks = new(StringComparer.Ordinal);
    private readonly SortedDictionary<string, uint> groupEndTicks = new(StringComparer.Ordinal);
    private readonly List<string> ended = [];

    // The end tick of the global cooldown, or null when none runs.
    public uint? GlobalEndTick { get; private set; }

    // The abilities whose own cooldown may still run, with their end ticks, in ordinal order.
    public IReadOnlyDictionary<string, uint> EndTicks => endTicks;

    // The consumable cooldown groups that may still run, with their end ticks, in ordinal order.
    public IReadOnlyDictionary<string, uint> GroupEndTicks => groupEndTicks;

    public bool IsEmpty => GlobalEndTick is null && endTicks.Count == 0 && groupEndTicks.Count == 0;

    public bool IsGlobalCooldownRunning(uint serverTick)
    {
        return GlobalEndTick is { } end && !CombatTicks.IsReached(serverTick, end);
    }

    public bool IsRunning(string abilityId, uint serverTick)
    {
        ArgumentNullException.ThrowIfNull(abilityId);
        return endTicks.TryGetValue(abilityId, out var end) && !CombatTicks.IsReached(serverTick, end);
    }

    public bool IsGroupRunning(string group, uint serverTick)
    {
        ArgumentNullException.ThrowIfNull(group);
        return groupEndTicks.TryGetValue(group, out var end) && !CombatTicks.IsReached(serverTick, end);
    }

    // A consumable of the group was used at the server tick: the group's cooldown starts, at least
    // one tick long. A consumable never starts or obeys the global cooldown.
    public void StartGroup(string group, uint cooldownTicks, uint serverTick)
    {
        ArgumentNullException.ThrowIfNull(group);
        groupEndTicks[group] = unchecked(serverTick + Math.Max(1u, cooldownTicks));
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

    // An auto attack released at the server tick: a global cooldown of its length runs, unless one
    // that ends later already does. A cooldown of 0 ticks starts nothing. True when it changed.
    public bool StartAttackGlobal(uint cooldownTicks, uint serverTick)
    {
        var end = unchecked(serverTick + cooldownTicks);
        if (cooldownTicks == 0 || (GlobalEndTick is { } running && CombatTicks.IsReached(running, end)))
        {
            return false;
        }

        GlobalEndTick = end;
        return true;
    }

    // Drops every cooldown that is over at the server tick.
    public void Prune(uint serverTick)
    {
        if (GlobalEndTick is { } global && CombatTicks.IsReached(serverTick, global))
        {
            GlobalEndTick = null;
        }

        PruneEnded(endTicks, serverTick);
        PruneEnded(groupEndTicks, serverTick);
    }

    private void PruneEnded(SortedDictionary<string, uint> ends, uint serverTick)
    {
        if (ends.Count == 0)
        {
            return;
        }

        ended.Clear();
        foreach (var (key, end) in ends)
        {
            if (CombatTicks.IsReached(serverTick, end))
            {
                ended.Add(key);
            }
        }

        foreach (var key in ended)
        {
            ends.Remove(key);
        }
    }
}
