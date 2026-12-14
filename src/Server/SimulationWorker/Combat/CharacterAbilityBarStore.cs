using Mmorpg.GameProtocol;
using Mmorpg.WorldData.Abilities;

namespace Mmorpg.SimulationWorker.Combat;

// The ability bars of the active characters, as CharacterSlotBarStore keeps them, with the
// abilities of the ability catalog in the slots. A character can use only an ability on its bar.
// A character that never stored a bar, and every development bot, has the default bar.
public sealed class CharacterAbilityBarStore : CharacterSlotBarStore
{
    public const int SlotCount = RealtimeProtocolLimits.AbilityBarSlotCount;

    public CharacterAbilityBarStore(AbilityCatalogRuntimeDocument? abilityCatalog = null)
        : this((abilityCatalog?.Abilities ?? []).Select(ability => ability.Id).ToArray())
    {
    }

    private CharacterAbilityBarStore(string[] abilityIds)
        : base(SlotCount, abilityIds, DefaultBar(abilityIds))
    {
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

    // Whether the ability stands in a slot of the session's bar.
    public bool IsOnBar(Guid characterId, Guid simulationSessionId, string abilityId)
    {
        return Holds(characterId, simulationSessionId, abilityId);
    }
}
