using System;
using System.Collections.Generic;
using Mmorpg.Client.Networking;
using Mmorpg.GameProtocol;
using UnityEngine;

namespace Mmorpg.Client.Combat
{
    // Persistent adapter between the realtime client and the controlled character's abilities. It
    // sends an ability intent on the character's selected target, keeps the newest ability state,
    // and tells what the worker answered. The worker checks every rule; the ability bar reads the
    // catalog to show what the client can already tell, and the abilities that the worker
    // answered as not available in this session. The selected target lives in the World scene,
    // whose composition hands its source over.
    [DisallowMultipleComponent]
    public sealed class AbilityClientController : MonoBehaviour
    {
        private readonly HashSet<string> notAvailable = new HashSet<string>(StringComparer.Ordinal);
        private IRealtimeCombatChannel combatChannel;
        private IRealtimeSession realtimeSession;
        private IRealtimeMovementChannel realtimeMovement;
        private ICombatTargetSource targetSource;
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
            IRealtimeMovementChannel movement)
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

            if (initialized)
            {
                Unsubscribe();
            }

            combatChannel = combat;
            realtimeSession = session;
            realtimeMovement = movement;
            realtimeSession.SessionJoined += Clear;
            realtimeSession.SessionEnded += OnSessionEnded;
            combatChannel.AbilityIntentCompleted += OnAbilityCompleted;
            combatChannel.OwnerAbilityStateReceived += OnAbilityState;
            initialized = true;
            Clear();
        }

        // Whether the worker answered a use of the ability with ability_not_available in this
        // session. The client never guesses it; the next session asks again.
        public bool IsKnownNotAvailable(string abilityId)
        {
            return abilityId != null && notAvailable.Contains(abilityId);
        }

        // The character's selected target, or 0 without one or outside a World scene.
        public ulong TargetEntityId
        {
            get
            {
                // A source of a scene that was unloaded is a destroyed component.
                return targetSource != null && !(targetSource is UnityEngine.Object component && component == null)
                    ? targetSource.TargetEntityId
                    : 0;
            }
        }

        // The selected target of the open World scene, or null to use no target.
        public void SetTargetSource(ICombatTargetSource source)
        {
            targetSource = source;
        }

        // Uses the ability on the character's selected target, or on no target.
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

        // The seconds left of the ability's own cooldown by the client's server clock, or 0 when
        // it does not run. Allocates nothing, so the bar reads it every frame.
        public static float CooldownSecondsLeft(
            RealtimeOwnerAbilityState state,
            CombatServerClock clock,
            string abilityId)
        {
            if (state == null || !clock.IsKnown || state.Cooldowns == null)
            {
                return 0f;
            }

            var cooldowns = state.Cooldowns;
            for (var index = 0; index < cooldowns.Length; index++)
            {
                if (string.Equals(cooldowns[index].AbilityId, abilityId, StringComparison.Ordinal))
                {
                    return Mathf.Max(0f, clock.SecondsUntil(cooldowns[index].EndTick));
                }
            }

            return 0f;
        }

        // The seconds left of the global cooldown, or 0 when it does not run.
        public static float GlobalCooldownSecondsLeft(RealtimeOwnerAbilityState state, CombatServerClock clock)
        {
            return state == null || !clock.IsKnown
                ? 0f
                : Mathf.Max(0f, clock.SecondsUntil(state.GlobalCooldownEndTick));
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
            if (result != null
                && !result.Succeeded
                && !string.IsNullOrEmpty(result.AbilityId)
                && string.Equals(result.Error?.Code, RealtimeAbilityErrorCodes.NotAvailable, StringComparison.Ordinal))
            {
                notAvailable.Add(result.AbilityId);
            }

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
            notAvailable.Clear();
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
