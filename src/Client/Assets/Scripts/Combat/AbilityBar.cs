namespace Mmorpg.Client.Combat
{
    // The ten slots of the ability bar, each empty or holding one ability by its catalog id. The
    // keys 1 to 9 and 0 use slots 1 to 10.
    public sealed class AbilityBar : SlotBar<AbilityBar>
    {
        private static readonly string[] KeyLabels = { "1", "2", "3", "4", "5", "6", "7", "8", "9", "0" };

        public override SlotBarKind Kind
        {
            get { return SlotBarKind.Ability; }
        }

        // The key label of the slot at a zero-based index: 1 to 9, then 0.
        public static string KeyLabel(int slotIndex)
        {
            return KeyLabels[slotIndex];
        }
    }
}
