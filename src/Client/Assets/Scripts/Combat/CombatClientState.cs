using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using Mmorpg.GameProtocol;

namespace Mmorpg.Client.Combat
{
    // Mirrors the worker's combat state: one state per visible combatant, the owner's own
    // combat state, and the combat intents that wait for a result. The worker owns health,
    // targets, attacks, and death; nothing here is predicted or decided by the client, which
    // only follows the health regeneration that a combatant state names.
    public sealed class CombatClientState
    {
        // The worker answers every intent, so this only bounds a client that sends faster
        // than results return.
        public const int MaximumPendingIntents = 8;

        private readonly Dictionary<ulong, RealtimeCombatantState> combatants =
            new Dictionary<ulong, RealtimeCombatantState>();

        // The same states in the order of their entity ids, kept as they change, so a read
        // neither sorts nor allocates.
        private readonly List<RealtimeCombatantState> ordered = new List<RealtimeCombatantState>();
        private readonly ReadOnlyCollection<RealtimeCombatantState> orderedView;
        private readonly Dictionary<ulong, int> shownRegeneratedHealth = new Dictionary<ulong, int>();
        private readonly Dictionary<Guid, RealtimeCombatIntent> pendingIntents =
            new Dictionary<Guid, RealtimeCombatIntent>();

        public event Action Changed;

        // Combat events in their simulation order, for presentation only.
        public event Action<RealtimeCombatEventBatch> EventsReceived;

        public event Action<RealtimeCombatIntentResult> IntentCompleted;

        // Raised when the owner dies. The worker has stopped its movement and cleared its
        // target; it respawns at the respawn tick.
        public event Action<RealtimeOwnerCombatState> Died;

        // Raised when the owner lives again after a death. The worker has moved the
        // character to the World spawn with full health.
        public event Action<RealtimeOwnerCombatState> Respawned;

        public RealtimeOwnerCombatState Owner { get; private set; }

        public RealtimeCombatIntentResult LastIntentResult { get; private set; }

        public int PendingIntentCount
        {
            get { return pendingIntents.Count; }
        }

        public CombatClientState()
        {
            orderedView = ordered.AsReadOnly();
        }

        // Every combatant state in the order of its entity id. The list is the state's own and
        // changes with it, so a reader that keeps it across a change copies what it needs.
        public IReadOnlyList<RealtimeCombatantState> Combatants
        {
            get { return orderedView; }
        }

        public bool TryGetCombatant(ulong entityId, out RealtimeCombatantState state)
        {
            return combatants.TryGetValue(entityId, out state);
        }

        // The health to show for a combatant now: its state's health plus the regeneration the
        // state names, by RealtimeCombatHealth at the clock's estimate of the server tick, so a
        // regenerating combatant rises without a new message. The estimate can step back when a
        // late owner snapshot arrives, so the health shown for one state never falls back; a
        // newer state, such as a hit, shows at once. Without a known clock it is the state's own
        // health.
        public int HealthAt(RealtimeCombatantState state, CombatServerClock clock)
        {
            if (state == null)
            {
                throw new ArgumentNullException(nameof(state));
            }

            var health = clock.IsKnown
                ? RealtimeCombatHealth.At(state, clock.EstimatedTick, clock.TickRateHz)
                : state.Health;
            if (!combatants.TryGetValue(state.EntityId, out var current) || !ReferenceEquals(current, state))
            {
                return health;
            }

            if (shownRegeneratedHealth.TryGetValue(state.EntityId, out var shown) && shown > health)
            {
                return shown;
            }

            if (health > state.Health)
            {
                shownRegeneratedHealth[state.EntityId] = health;
            }

            return health;
        }

        public bool IsIntentPending(Guid operationId)
        {
            return pendingIntents.ContainsKey(operationId);
        }

        // Applies a newer combatant state and ignores an older one. Equal revisions must
        // carry equal values, except the health and the tick of a regeneration, which a state
        // sent later describes further on.
        public bool TryApplyCombatant(RealtimeCombatantState state, out string error)
        {
            error = string.Empty;
            if (state == null)
            {
                error = "Combatant state is required.";
                return false;
            }

            if (combatants.TryGetValue(state.EntityId, out var current))
            {
                if (state.StateRevision < current.StateRevision)
                {
                    return true;
                }

                if (state.StateRevision == current.StateRevision)
                {
                    if (!HasSameValues(current, state))
                    {
                        error = "Combatant state conflicts with the current revision.";
                        return false;
                    }

                    return true;
                }
            }

            combatants[state.EntityId] = state;
            var index = OrderedIndexOf(state.EntityId);
            if (index >= 0)
            {
                ordered[index] = state;
            }
            else
            {
                ordered.Insert(~index, state);
            }

            shownRegeneratedHealth.Remove(state.EntityId);
            Changed?.Invoke();
            return true;
        }

        // Applies a newer owner state and ignores an older one. Equal revisions must carry
        // equal values; only the server tick of a repeated state may differ.
        public bool TryApplyOwner(RealtimeOwnerCombatState state, out string error)
        {
            error = string.Empty;
            if (state == null)
            {
                error = "Owner combat state is required.";
                return false;
            }

            var previous = Owner;
            if (previous != null)
            {
                if (state.StateRevision < previous.StateRevision)
                {
                    return true;
                }

                if (state.StateRevision == previous.StateRevision)
                {
                    if (!HasSameValues(previous, state))
                    {
                        error = "Owner combat state conflicts with the current revision.";
                        return false;
                    }

                    return true;
                }
            }

            Owner = state;
            Changed?.Invoke();
            if (state.LifeState == RealtimeCombatLifeState.Dead
                && (previous == null
                    || previous.LifeState != RealtimeCombatLifeState.Dead
                    || previous.LifeSequence != state.LifeSequence))
            {
                Died?.Invoke(state);
            }
            else if (previous != null
                && state.LifeSequence > previous.LifeSequence
                && state.LifeState == RealtimeCombatLifeState.Alive)
            {
                Respawned?.Invoke(state);
            }

            return true;
        }

        // A combatant that left the recipient's interest has no state until it spawns again.
        public void RemoveCombatant(ulong entityId)
        {
            shownRegeneratedHealth.Remove(entityId);
            if (combatants.Remove(entityId))
            {
                ordered.RemoveAt(OrderedIndexOf(entityId));
                Changed?.Invoke();
            }
        }

        public void ApplyEvents(RealtimeCombatEventBatch batch)
        {
            if (batch != null)
            {
                EventsReceived?.Invoke(batch);
            }
        }

        public bool TryBeginIntent(RealtimeCombatIntent intent, out string error)
        {
            error = string.Empty;
            if (intent == null || intent.OperationId == Guid.Empty)
            {
                error = "A combat intent with an operation id is required.";
                return false;
            }

            if (pendingIntents.Count >= MaximumPendingIntents)
            {
                error = "Too many combat requests are waiting for the server.";
                return false;
            }

            if (pendingIntents.ContainsKey(intent.OperationId))
            {
                error = "The combat intent is already pending.";
                return false;
            }

            pendingIntents.Add(intent.OperationId, intent);
            Changed?.Invoke();
            return true;
        }

        // Forgets an intent that could not be sent.
        public void CancelIntent(Guid operationId)
        {
            if (pendingIntents.Remove(operationId))
            {
                Changed?.Invoke();
            }
        }

        public bool TryCompleteIntent(RealtimeCombatIntentResult result, out string error)
        {
            error = string.Empty;
            if (result == null
                || !pendingIntents.TryGetValue(result.OperationId, out var intent))
            {
                error = "Combat intent result does not match a pending intent.";
                return false;
            }

            if (intent.Kind != result.Kind)
            {
                error = "Combat intent result kind does not match the pending intent.";
                return false;
            }

            pendingIntents.Remove(result.OperationId);
            LastIntentResult = result;
            Changed?.Invoke();
            IntentCompleted?.Invoke(result);
            return true;
        }

        // Drops all session state. Revisions start again in every session.
        public void Clear()
        {
            if (combatants.Count == 0
                && pendingIntents.Count == 0
                && Owner == null
                && LastIntentResult == null)
            {
                return;
            }

            combatants.Clear();
            ordered.Clear();
            shownRegeneratedHealth.Clear();
            pendingIntents.Clear();
            Owner = null;
            LastIntentResult = null;
            Changed?.Invoke();
        }

        // The index of the combatant in the ordered list, or the bitwise complement of the index
        // it would take.
        private int OrderedIndexOf(ulong entityId)
        {
            var low = 0;
            var high = ordered.Count - 1;
            while (low <= high)
            {
                var middle = low + ((high - low) / 2);
                var current = ordered[middle].EntityId;
                if (current == entityId)
                {
                    return middle;
                }

                if (current < entityId)
                {
                    low = middle + 1;
                }
                else
                {
                    high = middle - 1;
                }
            }

            return ~low;
        }

        // A state without regeneration repeats its health exactly; a regenerating one may carry
        // the health and the next step that the regeneration reached by the time it was sent.
        private static bool HasSameValues(
            RealtimeCombatantState first,
            RealtimeCombatantState second)
        {
            return first.MaximumHealth == second.MaximumHealth
                && first.LifeState == second.LifeState
                && first.FallsForward == second.FallsForward
                && first.InCombat == second.InCombat
                && first.TargetEntityId == second.TargetEntityId
                && first.TaggedByEntityId == second.TaggedByEntityId
                && first.TagIncludesViewer == second.TagIncludesViewer
                && first.HealthRegenerationAmount == second.HealthRegenerationAmount
                && (first.HealthRegenerationAmount > 0
                    || (first.Health == second.Health
                        && first.HealthRegenerationTick == second.HealthRegenerationTick));
        }

        private static bool HasSameValues(
            RealtimeOwnerCombatState first,
            RealtimeOwnerCombatState second)
        {
            return first.Health == second.Health
                && first.MaximumHealth == second.MaximumHealth
                && first.LifeState == second.LifeState
                && first.FallsForward == second.FallsForward
                && first.LifeSequence == second.LifeSequence
                && first.RespawnTick == second.RespawnTick
                && first.InCombat == second.InCombat
                && first.TargetEntityId == second.TargetEntityId
                && first.AttackStatus == second.AttackStatus
                && first.NextAttackTick == second.NextAttackTick
                && first.LockoutEndTick == second.LockoutEndTick
                && first.AmmunitionItemInstanceId == second.AmmunitionItemInstanceId
                && first.AmmunitionQuantity == second.AmmunitionQuantity;
        }
    }
}
