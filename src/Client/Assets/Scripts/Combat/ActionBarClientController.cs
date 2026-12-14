using System;
using Mmorpg.Client.Networking;
using Mmorpg.GameProtocol;
using UnityEngine;

namespace Mmorpg.Client.Combat
{
    // Persistent adapter between the realtime client and the controlled character's action bar,
    // beside AbilityClientController, which keeps the ability bar the same way. It keeps the bar
    // that the worker sent last, asks the worker to change it one change at a time, and tells
    // what the worker answered. The worker owns the bar and checks every change: the client shows
    // the bar the worker sent last and never changes it itself. Using an item of the bar is an
    // item use, which InventoryClientController sends; the worker never reads the bar for it.
    [DisallowMultipleComponent]
    public sealed class ActionBarClientController : MonoBehaviour
    {
        private readonly StoredSlotBar<ActionBar> storedBar = new StoredSlotBar<ActionBar>("action bar", "An");
        private IRealtimeCombatChannel combatChannel;
        private IRealtimeSession realtimeSession;
        private bool initialized;

        // The bar changed: the worker sent one, or a new session emptied it.
        public event Action BarChanged;

        // The worker's answer to an action bar intent of this client.
        public event Action<RealtimeActionBarIntentResult> BarChangeCompleted;

        // The character's action bar as the worker sent it last, empty until the first of the
        // session.
        public ActionBar Bar
        {
            get { return storedBar.Bar; }
        }

        // Whether the worker sent the bar of this session yet.
        public bool HasBar
        {
            get { return storedBar.HasBar; }
        }

        // Whether a bar change of this client waits for the worker's answer. Another change is
        // refused until it comes, because it would start from a bar that the first may replace.
        public bool IsBarChangePending
        {
            get { return storedBar.IsChangePending; }
        }

        // The newest answer to an action bar intent, or null before the first of the session.
        public RealtimeActionBarIntentResult LastBarResult { get; private set; }

        public void Initialize(IRealtimeCombatChannel combat, IRealtimeSession session)
        {
            if (combat == null)
            {
                throw new ArgumentNullException(nameof(combat));
            }

            if (session == null)
            {
                throw new ArgumentNullException(nameof(session));
            }

            if (initialized)
            {
                Unsubscribe();
            }

            combatChannel = combat;
            realtimeSession = session;
            realtimeSession.SessionJoined += Clear;
            realtimeSession.SessionEnded += OnSessionEnded;
            combatChannel.OwnerActionBarReceived += OnActionBar;
            combatChannel.ActionBarIntentCompleted += OnBarChangeCompleted;
            initialized = true;
            Clear();
        }

        // Asks the worker to put the item definition in the slot at a zero-based index, or to
        // empty it for null, on the bar the worker sent last. The bar changes when the worker
        // sends the stored one, before its answer. While a change waits for its answer, another
        // is refused and sends nothing; IsBarChangePending tells that refusal apart.
        public bool TrySetBarSlot(int slotIndex, string definitionId, out Guid operationId, out string error)
        {
            return storedBar.TrySetSlot(slotIndex, definitionId, CanChangeBar, SendBar, out operationId, out error);
        }

        // Asks the worker to store a whole bar, such as the bar after a drag that swapped two
        // slots, so one change of the player is one intent, under the rules of TrySetBarSlot.
        public bool TrySetBar(ActionBar bar, out Guid operationId, out string error)
        {
            return storedBar.TrySet(bar, CanChangeBar, SendBar, out operationId, out error);
        }

        private bool CanChangeBar
        {
            get { return initialized && realtimeSession.IsJoined; }
        }

        private bool SendBar(Guid operationId, string[] slots)
        {
            return combatChannel.TrySendActionBarIntent(new RealtimeActionBarIntent(operationId, slots));
        }

        private void OnDestroy()
        {
            Unsubscribe();
        }

        private void OnActionBar(RealtimeOwnerActionBar bar)
        {
            storedBar.Receive(bar.Slots);
            BarChanged?.Invoke();
        }

        private void OnBarChangeCompleted(RealtimeActionBarIntentResult result)
        {
            if (result != null)
            {
                storedBar.Complete(result.OperationId);
            }

            LastBarResult = result;
            BarChangeCompleted?.Invoke(result);
        }

        private void OnSessionEnded(RealtimeClientError error)
        {
            Clear();
        }

        private void Clear()
        {
            LastBarResult = null;
            if (storedBar.Clear())
            {
                BarChanged?.Invoke();
            }
        }

        private void Unsubscribe()
        {
            if (!initialized || combatChannel == null)
            {
                return;
            }

            realtimeSession.SessionJoined -= Clear;
            realtimeSession.SessionEnded -= OnSessionEnded;
            combatChannel.OwnerActionBarReceived -= OnActionBar;
            combatChannel.ActionBarIntentCompleted -= OnBarChangeCompleted;
            initialized = false;
        }
    }
}
