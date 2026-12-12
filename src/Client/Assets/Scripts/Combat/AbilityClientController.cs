using System;
using System.Collections.Generic;
using Mmorpg.Client.Networking;
using Mmorpg.GameProtocol;
using UnityEngine;

namespace Mmorpg.Client.Combat
{
    // Persistent adapter between the realtime client and the controlled character's abilities. It
    // sends an ability intent on the current combat target, keeps the newest ability state, and
    // tells what the worker answered. The worker checks every rule; there is no catalog here yet.
    [DisallowMultipleComponent]
    public sealed class AbilityClientController : MonoBehaviour
    {
        private IRealtimeCombatChannel combatChannel;
        private IRealtimeSession realtimeSession;
        private IRealtimeMovementChannel realtimeMovement;
        private CombatClientController combatController;
        private bool initialized;

        // The worker's answer to an ability intent of this client.
        public event Action<RealtimeAbilityIntentResult> AbilityCompleted;

        // The newest cooldowns of the controlled character, or null before the first.
        public RealtimeOwnerAbilityState State { get; private set; }

        // The newest answer, or null before the first of the session.
        public RealtimeAbilityIntentResult LastResult { get; private set; }

        public void Initialize(
            IRealtimeCombatChannel combat,
            IRealtimeSession session,
            IRealtimeMovementChannel movement,
            CombatClientController combatClient)
        {
            if (combat == null)
            {
                throw new ArgumentNullException(nameof(combat));
            }

            if (session == null)
            {
                throw new ArgumentNullException(nameof(session));
            }

            if (movement == null)
            {
                throw new ArgumentNullException(nameof(movement));
            }

            if (combatClient == null)
            {
                throw new ArgumentNullException(nameof(combatClient));
            }

            if (initialized)
            {
                Unsubscribe();
            }

            combatChannel = combat;
            realtimeSession = session;
            realtimeMovement = movement;
            combatController = combatClient;
            realtimeSession.SessionJoined += Clear;
            realtimeSession.SessionEnded += OnSessionEnded;
            combatChannel.AbilityIntentCompleted += OnAbilityCompleted;
            combatChannel.OwnerAbilityStateReceived += OnAbilityState;
            initialized = true;
            Clear();
        }

        // The character's current combat target, as the worker's newest owner state names it, or 0.
        public ulong TargetEntityId
        {
            get
            {
                var owner = combatController != null ? combatController.State.Owner : null;
                return owner != null ? owner.TargetEntityId : 0;
            }
        }

        // Uses the ability on the character's current combat target, or on no target.
        public bool TryUseAbility(string abilityId, out Guid operationId, out string error)
        {
            return TryUseAbility(abilityId, TargetEntityId, out operationId, out error);
        }

        public bool TryUseAbility(string abilityId, ulong targetEntityId, out Guid operationId, out string error)
        {
            operationId = Guid.Empty;
            if (!initialized
                || !realtimeSession.IsJoined
                || realtimeMovement.MovementSession == null)
            {
                error = "Abilities require an active simulation connection.";
                return false;
            }

            if (string.IsNullOrWhiteSpace(abilityId))
            {
                error = "An ability is required.";
                return false;
            }

            var intent = new RealtimeAbilityIntent(Guid.NewGuid(), abilityId, targetEntityId);
            if (!combatChannel.TrySendAbilityIntent(intent))
            {
                error = "The ability request could not be sent.";
                return false;
            }

            operationId = intent.OperationId;
            error = string.Empty;
            return true;
        }

        // The running cooldowns by the client's server clock, in the state's order, with the
        // seconds each has left; a cooldown whose end the clock has passed is left out. The global
        // cooldown comes first, named by globalName, while it runs.
        public static IReadOnlyList<KeyValuePair<string, float>> RemainingCooldowns(
            RealtimeOwnerAbilityState state,
            CombatServerClock clock,
            string globalName)
        {
            var remaining = new List<KeyValuePair<string, float>>();
            if (state == null || !clock.IsKnown)
            {
                return remaining;
            }

            Add(remaining, globalName, clock.SecondsUntil(state.GlobalCooldownEndTick));
            foreach (var cooldown in state.Cooldowns)
            {
                Add(remaining, cooldown.AbilityId, clock.SecondsUntil(cooldown.EndTick));
            }

            return remaining;
        }

        private static void Add(List<KeyValuePair<string, float>> remaining, string name, float seconds)
        {
            if (seconds > 0f)
            {
                remaining.Add(new KeyValuePair<string, float>(name, seconds));
            }
        }

        private void OnDestroy()
        {
            Unsubscribe();
        }

        private void OnAbilityCompleted(RealtimeAbilityIntentResult result)
        {
            LastResult = result;
            AbilityCompleted?.Invoke(result);
        }

        private void OnAbilityState(RealtimeOwnerAbilityState state)
        {
            State = state;
        }

        private void OnSessionEnded(RealtimeClientError error)
        {
            Clear();
        }

        private void Clear()
        {
            State = null;
            LastResult = null;
        }

        private void Unsubscribe()
        {
            if (!initialized || combatChannel == null)
            {
                return;
            }

            realtimeSession.SessionJoined -= Clear;
            realtimeSession.SessionEnded -= OnSessionEnded;
            combatChannel.AbilityIntentCompleted -= OnAbilityCompleted;
            combatChannel.OwnerAbilityStateReceived -= OnAbilityState;
            initialized = false;
        }
    }
}
