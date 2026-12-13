using System;
using System.Collections.Generic;

namespace Mmorpg.Client.Combat
{
    // The ten slots of the ability bar, each empty or holding one ability by its catalog id. The
    // keys 1 to 9 and 0 use slots 1 to 10. The worker owns the character's bar and sends it after
    // the join and after every stored change; the client only shows it and asks for changes.
    public sealed class AbilityBar
    {
        public const int SlotCount = 10;

        private static readonly string[] KeyLabels = { "1", "2", "3", "4", "5", "6", "7", "8", "9", "0" };

        private readonly string[] slots = new string[SlotCount];

        public int Count
        {
            get { return SlotCount; }
        }

        // The ability of the slot at a zero-based index, or null for an empty slot.
        public string this[int slotIndex]
        {
            get { return slots[slotIndex]; }
        }

        public void Set(int slotIndex, string abilityId)
        {
            slots[slotIndex] = string.IsNullOrEmpty(abilityId) ? null : abilityId;
        }

        // The bar of the slots the worker sent, where an empty string is an empty slot. Slots past
        // the tenth are ignored and missing ones stay empty.
        public static AbilityBar FromSlots(IReadOnlyList<string> slotIds)
        {
            var bar = new AbilityBar();
            if (slotIds == null)
            {
                return bar;
            }

            var filled = Math.Min(SlotCount, slotIds.Count);
            for (var index = 0; index < filled; index++)
            {
                bar.Set(index, slotIds[index]);
            }

            return bar;
        }

        // A copy of this bar with the slot at a zero-based index holding the ability, or empty
        // for null.
        public AbilityBar With(int slotIndex, string abilityId)
        {
            var changed = FromSlots(slots);
            changed.Set(slotIndex, abilityId);
            return changed;
        }

        // A copy of this bar with the abilities of two slots at zero-based indexes trading places.
        public AbilityBar Swapped(int firstIndex, int secondIndex)
        {
            var changed = FromSlots(slots);
            changed.Set(firstIndex, slots[secondIndex]);
            changed.Set(secondIndex, slots[firstIndex]);
            return changed;
        }

        // Whether the other bar holds the same ability, or none, in every slot.
        public bool HasSameSlots(AbilityBar other)
        {
            if (other == null)
            {
                return false;
            }

            for (var index = 0; index < SlotCount; index++)
            {
                if (!string.Equals(slots[index], other.slots[index], StringComparison.Ordinal))
                {
                    return false;
                }
            }

            return true;
        }

        // The slots as the wire carries them: an ability id, or an empty string for an empty slot.
        public string[] ToWireSlots()
        {
            var wire = new string[SlotCount];
            for (var index = 0; index < SlotCount; index++)
            {
                wire[index] = slots[index] ?? string.Empty;
            }

            return wire;
        }

        // The key label of the slot at a zero-based index: 1 to 9, then 0.
        public static string KeyLabel(int slotIndex)
        {
            return KeyLabels[slotIndex];
        }
    }
}
