using System;
using System.Collections.Generic;

namespace Mmorpg.Client.Combat
{
    // Which bar of the HUD a slot list is.
    public enum SlotBarKind
    {
        Ability = 0,
        Action = 1
    }

    // The ten slots of a bar of the HUD, each empty or naming one id: an ability on the ability
    // bar, an item definition on the action bar. The worker owns the character's bars and sends
    // each after the join and after every stored change; the client only shows them and asks for
    // changes. A change makes a copy, so a bar the worker sent never changes.
    public abstract class SlotBar<TBar>
        where TBar : SlotBar<TBar>, new()
    {
        public const int SlotCount = 10;

        private readonly string[] slots = new string[SlotCount];

        public int Count
        {
            get { return SlotCount; }
        }

        public abstract SlotBarKind Kind { get; }

        // The id of the slot at a zero-based index, or null for an empty slot.
        public string this[int slotIndex]
        {
            get { return slots[slotIndex]; }
        }

        public void Set(int slotIndex, string id)
        {
            slots[slotIndex] = string.IsNullOrEmpty(id) ? null : id;
        }

        // The bar of the slots the worker sent, where an empty string is an empty slot. Slots past
        // the tenth are ignored and missing ones stay empty.
        public static TBar FromSlots(IReadOnlyList<string> slotIds)
        {
            var bar = new TBar();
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

        // A copy of this bar with the slot at a zero-based index naming the id, or empty for null.
        public TBar With(int slotIndex, string id)
        {
            var changed = FromSlots(slots);
            changed.Set(slotIndex, id);
            return changed;
        }

        // A copy of this bar with the ids of two slots at zero-based indexes trading places.
        public TBar Swapped(int firstIndex, int secondIndex)
        {
            var changed = FromSlots(slots);
            changed.Set(firstIndex, slots[secondIndex]);
            changed.Set(secondIndex, slots[firstIndex]);
            return changed;
        }

        // Whether the other bar names the same id, or none, in every slot.
        public bool HasSameSlots(TBar other)
        {
            if (other == null)
            {
                return false;
            }

            for (var index = 0; index < SlotCount; index++)
            {
                if (!string.Equals(slots[index], other[index], StringComparison.Ordinal))
                {
                    return false;
                }
            }

            return true;
        }

        // The slots as the wire carries them: an id, or an empty string for an empty slot.
        public string[] ToWireSlots()
        {
            var wire = new string[SlotCount];
            for (var index = 0; index < SlotCount; index++)
            {
                wire[index] = slots[index] ?? string.Empty;
            }

            return wire;
        }
    }
}
