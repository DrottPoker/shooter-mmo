using Mmorpg.SimulationWorker.Sessions;

namespace Mmorpg.SimulationWorker.Combat;

// A stored bar of slots for each active character, keyed by character and fenced by its
// simulation session: each bar's slots in order, each a definition id of the bar's catalog or null
// for an empty slot. The ability bar and the action bar share it, each with its own catalog and its
// own bar for a character that never stored one. Beside the bar the worker runs, it keeps the bar
// as GameService stores it, so a change never erases an id that this worker's catalog lacks. A
// reconnect keeps the session but brings a new session token and registers the bar GameService
// stores then, so a change answered for the token before the reconnect never overwrites it. Join
// and bar changes write from any thread; the loop reads.
public abstract class CharacterSlotBarStore : ICharacterSessionStore
{
    private readonly object syncRoot = new();
    private readonly Dictionary<Guid, Entry> barsByCharacterId = [];
    private readonly HashSet<string> catalogIds;
    private readonly string?[] unstoredBar;
    private readonly int slotCount;

    // catalogIds are the ids a slot may hold; unstoredBar is the bar of a character without a
    // stored one, slotCount slots long.
    protected CharacterSlotBarStore(int slotCount, IEnumerable<string> catalogIds, string?[] unstoredBar)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(slotCount);
        ArgumentNullException.ThrowIfNull(catalogIds);
        ArgumentNullException.ThrowIfNull(unstoredBar);
        if (unstoredBar.Length != slotCount)
        {
            throw new ArgumentException("The bar of a character without a stored one must have every slot.", nameof(unstoredBar));
        }

        this.slotCount = slotCount;
        this.catalogIds = new HashSet<string>(catalogIds, StringComparer.Ordinal);
        this.unstoredBar = unstoredBar;
    }

    // Whether the id exists in the bar's catalog, the check of every stored bar.
    public bool IsInCatalog(string id)
    {
        return catalogIds.Contains(id);
    }

    // Registers the bar of a join: the stored bar, or the bar of a character without a stored
    // one. A stored id that left the catalog leaves an empty slot and stays in the stored bar.
    public void Register(Guid characterId, Guid simulationSessionId, string sessionToken, IReadOnlyList<string?>? storedBar)
    {
        ArgumentNullException.ThrowIfNull(sessionToken);
        var bar = storedBar is null ? (string?[])unstoredBar.Clone() : FromCatalog(storedBar);
        var stored = storedBar is null ? new string?[slotCount] : WithSlotCount(storedBar);
        lock (syncRoot)
        {
            barsByCharacterId[characterId] = new Entry(simulationSessionId, sessionToken, bar, stored);
        }
    }

    // Stores the bar GameService returned after a change asked with the session token; false when
    // the session no longer holds the character or reconnected since.
    public bool TryApply(Guid characterId, Guid simulationSessionId, string sessionToken, IReadOnlyList<string?> bar)
    {
        ArgumentNullException.ThrowIfNull(bar);
        var applied = FromCatalog(bar);
        var stored = WithSlotCount(bar);
        lock (syncRoot)
        {
            if (!barsByCharacterId.TryGetValue(characterId, out var entry)
                || entry.SimulationSessionId != simulationSessionId
                || !string.Equals(entry.SessionToken, sessionToken, StringComparison.Ordinal))
            {
                return false;
            }

            barsByCharacterId[characterId] = entry with { Slots = applied, StoredSlots = stored };
            return true;
        }
    }

    // The bar to store for a change of the session: the requested slots, where an empty slot whose
    // stored slot holds an id outside the catalog keeps that id, so a worker with an older catalog
    // never erases it. A requested id replaces whatever the slot stored. A session that the store
    // does not hold stores the requested slots as they are.
    public string?[] ToStore(Guid characterId, Guid simulationSessionId, IReadOnlyList<string?> requested)
    {
        ArgumentNullException.ThrowIfNull(requested);
        var bar = requested.ToArray();
        lock (syncRoot)
        {
            if (!barsByCharacterId.TryGetValue(characterId, out var entry)
                || entry.SimulationSessionId != simulationSessionId)
            {
                return bar;
            }

            for (var index = 0; index < Math.Min(bar.Length, slotCount); index++)
            {
                if (bar[index] is null
                    && entry.StoredSlots[index] is { } stored
                    && !catalogIds.Contains(stored))
                {
                    bar[index] = stored;
                }
            }
        }

        return bar;
    }

    // A copy of the session's bar, or false when the store holds none for it.
    public bool TryGet(Guid characterId, Guid simulationSessionId, out string?[] bar)
    {
        lock (syncRoot)
        {
            if (barsByCharacterId.TryGetValue(characterId, out var entry)
                && entry.SimulationSessionId == simulationSessionId)
            {
                bar = (string?[])entry.Slots.Clone();
                return true;
            }
        }

        bar = [];
        return false;
    }

    public void Remove(Guid characterId, Guid simulationSessionId)
    {
        lock (syncRoot)
        {
            if (barsByCharacterId.TryGetValue(characterId, out var entry)
                && entry.SimulationSessionId == simulationSessionId)
            {
                barsByCharacterId.Remove(characterId);
            }
        }
    }

    public void Clear()
    {
        lock (syncRoot)
        {
            barsByCharacterId.Clear();
        }
    }

    // Whether the id stands in a slot of the session's bar.
    protected bool Holds(Guid characterId, Guid simulationSessionId, string id)
    {
        lock (syncRoot)
        {
            return barsByCharacterId.TryGetValue(characterId, out var entry)
                && entry.SimulationSessionId == simulationSessionId
                && Array.IndexOf(entry.Slots, id) >= 0;
        }
    }

    // The bar's slots with every id that the catalog does not hold, and every slot beyond the
    // bar's, left out.
    private string?[] FromCatalog(IReadOnlyList<string?> bar)
    {
        var slots = new string?[slotCount];
        for (var index = 0; index < Math.Min(bar.Count, slotCount); index++)
        {
            var id = bar[index];
            slots[index] = id is not null && catalogIds.Contains(id) ? id : null;
        }

        return slots;
    }

    // The bar's slots as GameService stores them, every slot beyond the bar's left out.
    private string?[] WithSlotCount(IReadOnlyList<string?> bar)
    {
        var slots = new string?[slotCount];
        for (var index = 0; index < Math.Min(bar.Count, slotCount); index++)
        {
            slots[index] = bar[index];
        }

        return slots;
    }

    // Slots is the bar the worker runs and sends; StoredSlots the bar as GameService stores it.
    private sealed record Entry(Guid SimulationSessionId, string SessionToken, string?[] Slots, string?[] StoredSlots);
}
