using Mmorpg.GameProtocol;
using Mmorpg.WorldData.Abilities;

namespace Mmorpg.SimulationWorker.Combat;

// The action bars of the active characters, as CharacterSlotBarStore keeps them, with the
// consumable items of the ability catalog in the slots. A character that never stored a bar, and
// every development bot, has an empty bar. The use of a consumable never reads the bar.
public sealed class CharacterActionBarStore : CharacterSlotBarStore
{
    public const int SlotCount = RealtimeProtocolLimits.ActionBarSlotCount;

    public CharacterActionBarStore(AbilityCatalogRuntimeDocument? abilityCatalog = null)
        : base(
            SlotCount,
            (abilityCatalog?.Consumables ?? []).Select(consumable => consumable.ItemId),
            new string?[SlotCount])
    {
    }
}
