using System;
using System.Collections.Generic;

namespace Mmorpg.Client.Combat
{
    // A bar of the character as the worker stored it, and the one change of this client that
    // waits for the worker's answer, which the ability bar and the action bar share. The bar is
    // empty until the worker sends the first of the session, and is then exactly what the worker
    // sent last: a change asks for a whole new bar, and the bar shows it only when the worker
    // sends the stored one. While a change waits for its answer, another is refused and sends
    // nothing, because it would start from a bar that the first may replace.
    public sealed class StoredSlotBar<TBar>
        where TBar : SlotBar<TBar>, new()
    {
        private readonly string name;
        private readonly string article;
        private Guid pendingOperationId;

        // name names the bar in the errors, such as "ability bar".
        public StoredSlotBar(string barName, string barArticle)
        {
            name = barName ?? throw new ArgumentNullException(nameof(barName));
            article = barArticle ?? throw new ArgumentNullException(nameof(barArticle));
        }

        public TBar Bar { get; private set; } = new TBar();

        // Whether the worker sent the bar of this session yet.
        public bool HasBar { get; private set; }

        public bool IsChangePending
        {
            get { return pendingOperationId != Guid.Empty; }
        }

        // The bar the worker sent.
        public void Receive(IReadOnlyList<string> slots)
        {
            Bar = SlotBar<TBar>.FromSlots(slots);
            HasBar = true;
        }

        // Asks for the bar with the slot at a zero-based index naming the id, or empty for null.
        public bool TrySetSlot(
            int slotIndex,
            string id,
            bool canSend,
            Func<Guid, string[], bool> send,
            out Guid operationId,
            out string error)
        {
            if (slotIndex < 0 || slotIndex >= SlotBar<TBar>.SlotCount)
            {
                operationId = Guid.Empty;
                error = "The " + name + " has no such slot.";
                return false;
            }

            return TrySet(Bar.With(slotIndex, id), canSend, send, out operationId, out error);
        }

        // Asks for a whole bar, such as the bar after a drag that swapped two slots, so one
        // change of the player is one intent. canSend tells whether a session is joined; send
        // sends the intent with its operation and slots and tells whether it went.
        public bool TrySet(
            TBar bar,
            bool canSend,
            Func<Guid, string[], bool> send,
            out Guid operationId,
            out string error)
        {
            operationId = Guid.Empty;
            if (bar == null)
            {
                error = article + " " + name + " is required.";
                return false;
            }

            if (!canSend || !HasBar || send == null)
            {
                error = "The " + name + " requires an active simulation connection.";
                return false;
            }

            if (IsChangePending)
            {
                error = "The last " + name + " change still waits for the worker's answer.";
                return false;
            }

            var sentOperationId = Guid.NewGuid();
            if (!send(sentOperationId, bar.ToWireSlots()))
            {
                error = "The " + name + " change could not be sent.";
                return false;
            }

            pendingOperationId = sentOperationId;
            operationId = sentOperationId;
            error = string.Empty;
            return true;
        }

        // The worker answered a change: the answer to the waiting one ends the wait.
        public void Complete(Guid operationId)
        {
            if (operationId == pendingOperationId)
            {
                pendingOperationId = Guid.Empty;
            }
        }

        // A new or ended session empties the bar and forgets the waiting change. Tells whether
        // the bar changed, which it did when the worker had sent one.
        public bool Clear()
        {
            pendingOperationId = Guid.Empty;
            var hadBar = HasBar;
            Bar = new TBar();
            HasBar = false;
            return hadBar;
        }
    }
}
