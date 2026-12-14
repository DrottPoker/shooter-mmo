namespace Mmorpg.Client.Combat
{
    // The ten slots of the action bar, each empty or naming one consumable by its item definition
    // id, not a stack: a slot uses whichever carried stack of that item the worker picks. The keys
    // Shift+1 to Shift+9 and Shift+0 use slots 1 to 10. An item the character does not carry stays
    // on the bar.
    public sealed class ActionBar : SlotBar<ActionBar>
    {
        // S for Shift; the HUD's font has no Shift glyph.
        private static readonly string[] KeyLabels = { "S1", "S2", "S3", "S4", "S5", "S6", "S7", "S8", "S9", "S0" };

        public override SlotBarKind Kind
        {
            get { return SlotBarKind.Action; }
        }

        // The key label of the slot at a zero-based index: S1 to S9, then S0.
        public static string KeyLabel(int slotIndex)
        {
            return KeyLabels[slotIndex];
        }
    }
}
