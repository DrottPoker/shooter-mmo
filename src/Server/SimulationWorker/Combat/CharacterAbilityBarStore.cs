using Mmorpg.GameProtocol;
using Mmorpg.SimulationWorker.Sessions;
using Mmorpg.WorldData.Abilities;

namespace Mmorpg.SimulationWorker.Combat;

// The ability bars of the active characters, keyed by character and fenced by its simulation
// session: each bar's slots in order, each an ability id or null for an empty slot. A character
// can use only an ability on its bar. A reconnect keeps the session but brings a new session token
// and registers the bar GameService stores then, so a change answered for the token before the
// reconnect never overwrites it. Join and bar changes write from any thread; the loop reads.
public sealed class CharacterAbilityBarStore : ICharacterSessionStore
{
    public const int SlotCount = RealtimeProtocolLimits.AbilityBarSlotCount;

    private readonly object syncRoot = new();
    private readonly Dictionary<Guid, Entry> barsByCharacterId = [];
    private readonly HashSet<string> catalogAbilityIds;
    private readonly string?[] defaultBar;

    public CharacterAbilityBarStore(AbilityCatalogRuntimeDocument? abilityCatalog = null)
    {
        var abilityIds = (abilityCatalog?.Abilities ?? [])
            .Select(ability => ability.Id)
            .ToArray();
        catalogAbilityIds = new HashSet<string>(abilityIds, StringComparer.Ordinal);
        defaultBar = DefaultBar(abilityIds);
    }

    // The bar of a character that never stored one, and of every development bot: the abilities
    // of the catalog in the ordinal order of their ids from the first slot, the rest empty. The
    // rule holds until ability progression decides which abilities a character knows.
    public static string?[] DefaultBar(IEnumerable<string> abilityIds)
    {
        ArgumentNullException.ThrowIfNull(abilityIds);
        var bar = new string?[SlotCount];
        var index = 0;
        foreach (var abilityId in abilityIds.Distinct(StringComparer.Ordinal).Order(StringComparer.Ordinal))
        {
            if (index == SlotCount)
            {
                break;
            }

            bar[index++] = abilityId;
        }

        return bar;
    }

    // Whether the ability exists in the worker's ability catalog, the check of every stored bar.
    public bool IsInCatalog(string abilityId)
    {
        return catalogAbilityIds.Contains(abilityId);
    }

    // Registers the bar of a join: the stored bar, or the default bar when the character has
    // none. A stored ability that left the catalog leaves an empty slot.
    public void Register(Guid characterId, Guid simulationSessionId, string sessionToken, IReadOnlyList<string?>? storedBar)
    {
        ArgumentNullException.ThrowIfNull(sessionToken);
        var bar = storedBar is null ? (string?[])defaultBar.Clone() : FromCatalog(storedBar);
        lock (syncRoot)
        {
            barsByCharacterId[characterId] = new Entry(simulationSessionId, sessionToken, bar);
        }
    }

    // Stores the bar GameService returned after a change asked with the session token; false when
    // the session no longer holds the character or reconnected since.
    public bool TryApply(Guid characterId, Guid simulationSessionId, string sessionToken, IReadOnlyList<string?> bar)
    {
        ArgumentNullException.ThrowIfNull(bar);
        var applied = FromCatalog(bar);
        lock (syncRoot)
        {
            if (!barsByCharacterId.TryGetValue(characterId, out var entry)
                || entry.SimulationSessionId != simulationSessionId
                || !string.Equals(entry.SessionToken, sessionToken, StringComparison.Ordinal))
            {
                return false;
            }

            barsByCharacterId[characterId] = entry with { Slots = applied };
            return true;
        }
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

    // Whether the ability stands in a slot of the session's bar.
    public bool IsOnBar(Guid characterId, Guid simulationSessionId, string abilityId)
    {
        lock (syncRoot)
        {
            return barsByCharacterId.TryGetValue(characterId, out var entry)
                && entry.SimulationSessionId == simulationSessionId
                && Array.IndexOf(entry.Slots, abilityId) >= 0;
        }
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

    // The bar's slots with every ability that the catalog does not hold, and every slot beyond
    // the bar's, left out.
    private string?[] FromCatalog(IReadOnlyList<string?> bar)
    {
        var slots = new string?[SlotCount];
        for (var index = 0; index < Math.Min(bar.Count, SlotCount); index++)
        {
            var abilityId = bar[index];
            slots[index] = abilityId is not null && catalogAbilityIds.Contains(abilityId) ? abilityId : null;
        }

        return slots;
    }

    private sealed record Entry(Guid SimulationSessionId, string SessionToken, string?[] Slots);
}
