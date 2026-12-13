using System;

namespace Mmorpg.Client.Combat
{
    // The ten slots of the ability bar, each empty or holding one ability by its catalog id. The
    // keys 1 to 9 and 0 use slots 1 to 10.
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

        // The development bar: every ability of the catalog in ordinal id order from slot 1, as
        // far as the slots reach. The character's stored bar replaces this once bars are stored.
        public static AbilityBar CreateDevelopmentDefault(ClientAbilityCatalog catalog)
        {
            var bar = new AbilityBar();
            if (catalog == null)
            {
                return bar;
            }

            var definitions = catalog.Definitions;
            var filled = Math.Min(SlotCount, definitions.Count);
            for (var index = 0; index < filled; index++)
            {
                bar.Set(index, definitions[index].Id);
            }

            return bar;
        }

        // The key label of the slot at a zero-based index: 1 to 9, then 0.
        public static string KeyLabel(int slotIndex)
        {
            return KeyLabels[slotIndex];
        }
    }
}
