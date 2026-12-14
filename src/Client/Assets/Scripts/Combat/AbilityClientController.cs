using System;
using System.Collections.Generic;
using System.Globalization;
using Mmorpg.Client.Networking;
using Mmorpg.GameProtocol;
using UnityEngine;

namespace Mmorpg.Client.Combat
{
    // Whether the controlled character casts an ability, so a walk that would cancel the cast is
    // not started for it.
    public interface IAbilityCastSource
    {
        bool IsCasting { get; }
    }

    // The controlled character's running cast as the worker reported it: the ability, the entity
    // it is cast on, the tick of the batch that started it, and the release tick.
    public readonly struct AbilityCast
    {
        public AbilityCast(string abilityId, ulong targetEntityId, uint startTick, uint releaseTick)
        {
            AbilityId = abilityId;
            TargetEntityId = targetEntityId;
            StartTick = startTick;
            ReleaseTick = releaseTick;
        }

        public string AbilityId { get; }

        public ulong TargetEntityId { get; }

        public uint StartTick { get; }

        public uint ReleaseTick { get; }

        // The cast's length in seconds, never below one tick.
        public float DurationSeconds(int tickRateHz)
        {
            var ticks = unchecked((int)(ReleaseTick - StartTick));
            return tickRateHz > 0 ? Mathf.Max(1, ticks) / (float)tickRateHz : 0f;
        }

        // The seconds left until the release by the client's server clock, never below 0, or the
        // whole cast while the clock is unknown.
        public float SecondsLeft(CombatServerClock clock)
        {
            return clock.IsKnown
                ? Mathf.Clamp(clock.SecondsUntil(ReleaseTick), 0f, DurationSeconds(clock.TickRateHz))
                : DurationSeconds(clock.TickRateHz);
        }

        // The share of the cast that passed, from 0 at its start to 1 at its release.
        public float Progress(CombatServerClock clock)
        {
            var duration = DurationSeconds(clock.TickRateHz);
            return clock.IsKnown && duration > 0f ? Mathf.Clamp01(1f - (SecondsLeft(clock) / duration)) : 0f;
        }
    }

    // Persistent adapter between the realtime client and the controlled character's abilities. It
    // sends an ability intent on the character's selected target, keeps the newest ability state
    // and the character's ability bar, asks the worker to change the bar, and tells what the
    // worker answered. The worker checks every rule and owns the bar: the client shows the bar the
    // worker sent last and never changes it itself. The ability bar reads the catalog to show what
    // the client can already tell, and the abilities that the worker answered as not available in
    // this session. The selected target lives in the World scene, whose composition hands its
    // source over. It follows the character's cast from the worker's ability events: an
    // AbilityStarted of the character starts it, and its AbilityReleased or AbilityCancelled, the
    // character's death, and a new or ended session end it. The client never predicts a cast.
    [DisallowMultipleComponent]
    public sealed class AbilityClientController : MonoBehaviour, IAbilityCastSource
    {
        private readonly HashSet<string> notAvailable = new HashSet<string>(StringComparer.Ordinal);
        private IRealtimeCombatChannel combatChannel;
        private IRealtimeSession realtimeSession;
        private IRealtimeMovementChannel realtimeMovement;
        private ICombatTargetSource targetSource;
        private Guid pendingBarOperationId;
        private bool initialized;

        // The worker's answer to an ability intent of this client.
        public event Action<RealtimeAbilityIntentResult> AbilityCompleted;

        // The character's cast ended before its release: the worker cancelled it.
        public event Action<AbilityCast> CastCancelled;

        // The bar changed: the worker sent one, or a new session emptied it.
        public event Action BarChanged;

        // The worker's answer to an ability bar intent of this client.
        public event Action<RealtimeAbilityBarIntentResult> BarChangeCompleted;

        // The character's ability bar as the worker sent it last, empty until the first of the
        // session.
        public AbilityBar Bar { get; private set; } = new AbilityBar();

        // Whether the worker sent the bar of this session yet.
        public bool HasBar { get; private set; }

        // The newest answer to an ability bar intent, or null before the first of the session.
        public RealtimeAbilityBarIntentResult LastBarResult { get; private set; }

        // Whether a bar change of this client waits for the worker's answer. Another change is
        // refused until it comes, because it would start from a bar that the first may replace.
        public bool IsBarChangePending
        {
            get { return pendingBarOperationId != Guid.Empty; }
        }

        // The newest cooldowns of the controlled character, its consumable cooldown groups
        // included, or null before the first.
        public RealtimeOwnerAbilityState State { get; private set; }

        // The newest answer, or null before the first of the session.
        public RealtimeAbilityIntentResult LastResult { get; private set; }

        // Whether the character casts an ability now, as the worker reported it.
        public bool IsCasting { get; private set; }

        // The running cast, meaningful only while IsCasting.
        public AbilityCast Cast { get; private set; }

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
            combatChannel.OwnerAbilityBarReceived += OnAbilityBar;
            combatChannel.AbilityBarIntentCompleted += OnBarChangeCompleted;
            combatChannel.CombatEventBatchReceived += OnCombatEvents;
            combatChannel.OwnerCombatStateReceived += OnOwnerCombatState;
            initialized = true;
            Clear();
        }

        // Whether the worker answered a use of the ability with ability_not_available in this
        // session and has not used it since. The client never guesses it; the next session asks
        // again.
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

        // Asks the worker to put the ability in the slot at a zero-based index, or to empty it for
        // null, on the bar the worker sent last. The bar changes when the worker sends the stored
        // one, before its answer. While a change waits for its answer, another is refused and
        // sends nothing; IsBarChangePending tells that refusal apart.
        public bool TrySetBarSlot(int slotIndex, string abilityId, out Guid operationId, out string error)
        {
            if (slotIndex < 0 || slotIndex >= AbilityBar.SlotCount)
            {
                operationId = Guid.Empty;
                error = "The ability bar has no such slot.";
                return false;
            }

            return TrySetBar(Bar.With(slotIndex, abilityId), out operationId, out error);
        }

        // Asks the worker to store a whole bar, such as the bar after a drag that swapped two
        // slots, so one change of the player is one intent. The same rules as TrySetBarSlot hold:
        // the bar changes when the worker sends the stored one, and while a change waits for its
        // answer, another is refused and sends nothing.
        public bool TrySetBar(AbilityBar bar, out Guid operationId, out string error)
        {
            operationId = Guid.Empty;
            if (bar == null)
            {
                error = "An ability bar is required.";
                return false;
            }

            if (!initialized || !realtimeSession.IsJoined || !HasBar)
            {
                error = "The ability bar requires an active simulation connection.";
                return false;
            }

            if (IsBarChangePending)
            {
                error = "The last ability bar change still waits for the worker's answer.";
                return false;
            }

            var intent = new RealtimeAbilityBarIntent(Guid.NewGuid(), bar.ToWireSlots());
            if (!combatChannel.TrySendAbilityBarIntent(intent))
            {
                error = "The ability bar change could not be sent.";
                return false;
            }

            pendingBarOperationId = intent.OperationId;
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

        // The running consumable cooldown groups by the client's server clock, in the state's
        // order, with the seconds each has left; a group whose end the clock has passed is left out.
        public static IReadOnlyList<KeyValuePair<string, float>> RemainingConsumableCooldowns(
            RealtimeOwnerAbilityState state,
            CombatServerClock clock)
        {
            var remaining = new List<KeyValuePair<string, float>>();
            if (state == null || !clock.IsKnown || state.ConsumableCooldowns == null)
            {
                return remaining;
            }

            foreach (var cooldown in state.ConsumableCooldowns)
            {
                Add(remaining, cooldown.Group, clock.SecondsUntil(cooldown.EndTick));
            }

            return remaining;
        }

        // The seconds left of a consumable cooldown group by the client's server clock, or 0 when
        // it does not run.
        public static float ConsumableCooldownSecondsLeft(
            RealtimeOwnerAbilityState state,
            CombatServerClock clock,
            string group)
        {
            if (state == null || !clock.IsKnown || state.ConsumableCooldowns == null)
            {
                return 0f;
            }

            var cooldowns = state.ConsumableCooldowns;
            for (var index = 0; index < cooldowns.Length; index++)
            {
                if (string.Equals(cooldowns[index].Group, group, StringComparison.Ordinal))
                {
                    return Mathf.Max(0f, clock.SecondsUntil(cooldowns[index].EndTick));
                }
            }

            return 0f;
        }

        // The running cast for the Debug menu: the ability, its release tick, and the seconds left
        // by the client's server clock, or "none".
        public static string CastText(bool isCasting, AbilityCast cast, CombatServerClock clock)
        {
            if (!isCasting)
            {
                return "none";
            }

            return cast.AbilityId
                + " until tick " + cast.ReleaseTick.ToString(CultureInfo.InvariantCulture)
                + (clock.IsKnown
                    ? ", " + cast.SecondsLeft(clock).ToString("0.0", CultureInfo.InvariantCulture) + " s left"
                    : string.Empty);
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
            else if (result != null && result.Succeeded && !string.IsNullOrEmpty(result.AbilityId))
            {
                // A worker that runs the ability now has the last word.
                notAvailable.Remove(result.AbilityId);
            }

            LastResult = result;
            AbilityCompleted?.Invoke(result);
        }

        private void OnAbilityState(RealtimeOwnerAbilityState state)
        {
            State = state;
        }

        private void OnAbilityBar(RealtimeOwnerAbilityBar bar)
        {
            Bar = AbilityBar.FromSlots(bar.Slots);
            HasBar = true;
            BarChanged?.Invoke();
        }

        private void OnBarChangeCompleted(RealtimeAbilityBarIntentResult result)
        {
            if (result != null && result.OperationId == pendingBarOperationId)
            {
                pendingBarOperationId = Guid.Empty;
            }

            LastBarResult = result;
            BarChangeCompleted?.Invoke(result);
        }

        // The character's own ability events start and end its cast; its death ends it as well. A
        // release ends the cast as it arrives, since its tick names the impact after any flight.
        private void OnCombatEvents(RealtimeCombatEventBatch batch)
        {
            var session = realtimeMovement != null ? realtimeMovement.MovementSession : null;
            if (batch == null || batch.Events == null || session == null || session.ControlledEntityId == 0)
            {
                return;
            }

            var own = session.ControlledEntityId;
            foreach (var combatEvent in batch.Events)
            {
                switch (combatEvent.Kind)
                {
                    case RealtimeCombatEventKind.AbilityStarted when combatEvent.SourceEntityId == own:
                        Cast = new AbilityCast(combatEvent.AbilityId, combatEvent.TargetEntityId, batch.ServerTick, combatEvent.Tick);
                        IsCasting = true;
                        break;
                    case RealtimeCombatEventKind.AbilityReleased when IsCastOf(combatEvent, own):
                        EndCast();
                        break;
                    case RealtimeCombatEventKind.AbilityCancelled when IsCastOf(combatEvent, own):
                        var cancelled = Cast;
                        EndCast();
                        CastCancelled?.Invoke(cancelled);
                        break;
                    case RealtimeCombatEventKind.Died when combatEvent.TargetEntityId == own:
                        EndCast();
                        break;
                }
            }
        }

        private void OnOwnerCombatState(RealtimeOwnerCombatState state)
        {
            if (state != null && state.LifeState == RealtimeCombatLifeState.Dead)
            {
                EndCast();
            }
        }

        private bool IsCastOf(RealtimeCombatEvent combatEvent, ulong own)
        {
            return IsCasting
                && combatEvent.SourceEntityId == own
                && string.Equals(combatEvent.AbilityId, Cast.AbilityId, StringComparison.Ordinal);
        }

        private void EndCast()
        {
            IsCasting = false;
            Cast = default(AbilityCast);
        }

        private void OnSessionEnded(RealtimeClientError error)
        {
            Clear();
        }

        private void Clear()
        {
            EndCast();
            State = null;
            LastResult = null;
            notAvailable.Clear();
            LastBarResult = null;
            pendingBarOperationId = Guid.Empty;
            var hadBar = HasBar;
            Bar = new AbilityBar();
            HasBar = false;
            if (hadBar)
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
            combatChannel.AbilityIntentCompleted -= OnAbilityCompleted;
            combatChannel.OwnerAbilityStateReceived -= OnAbilityState;
            combatChannel.OwnerAbilityBarReceived -= OnAbilityBar;
            combatChannel.AbilityBarIntentCompleted -= OnBarChangeCompleted;
            combatChannel.CombatEventBatchReceived -= OnCombatEvents;
            combatChannel.OwnerCombatStateReceived -= OnOwnerCombatState;
            initialized = false;
        }
    }
}
