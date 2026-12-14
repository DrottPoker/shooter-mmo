using System;
using Mmorpg.GameProtocol;

namespace Mmorpg.Client.Networking
{
    // The combat of the joined session: the attack and ability intents of the controlled
    // character, its combat and ability state, its ability bar and action bar and the intents
    // that change them, and the state and events of every combatant it sees.
    public interface IRealtimeCombatChannel
    {
        event Action<RealtimeCombatIntentResult> CombatIntentCompleted;

        // The state of a combatant with reliable presence: a spawned player, a spawned world
        // actor, or the controlled entity.
        event Action<RealtimeCombatantState> CombatantStateReceived;

        event Action<RealtimeCombatEventBatch> CombatEventBatchReceived;

        event Action<RealtimeOwnerCombatState> OwnerCombatStateReceived;

        event Action<RealtimeAbilityIntentResult> AbilityIntentCompleted;

        // The cooldowns of the controlled character, after the join and after every change.
        event Action<RealtimeOwnerAbilityState> OwnerAbilityStateReceived;

        // The controlled character's ability bar, after the join and after every stored change.
        event Action<RealtimeOwnerAbilityBar> OwnerAbilityBarReceived;

        event Action<RealtimeAbilityBarIntentResult> AbilityBarIntentCompleted;

        // The controlled character's action bar, after the join and after every stored change.
        event Action<RealtimeOwnerActionBar> OwnerActionBarReceived;

        event Action<RealtimeActionBarIntentResult> ActionBarIntentCompleted;

        bool TrySendCombatIntent(RealtimeCombatIntent intent);

        bool TrySendAbilityIntent(RealtimeAbilityIntent intent);

        bool TrySendAbilityBarIntent(RealtimeAbilityBarIntent intent);

        bool TrySendActionBarIntent(RealtimeActionBarIntent intent);
    }

    internal sealed class RealtimeCombatChannel : IRealtimeCombatChannel
    {
        private static readonly Func<RealtimeCombatIntent, byte[]> EncodeIntent =
            RealtimeProtocol.EncodeCombatIntent;

        private static readonly Func<RealtimeAbilityIntent, byte[]> EncodeAbilityIntent =
            RealtimeProtocol.EncodeAbilityIntent;

        private static readonly Func<RealtimeAbilityBarIntent, byte[]> EncodeAbilityBarIntent =
            RealtimeProtocol.EncodeAbilityBarIntent;

        private static readonly Func<RealtimeActionBarIntent, byte[]> EncodeActionBarIntent =
            RealtimeProtocol.EncodeActionBarIntent;

        private readonly RealtimeSession session;
        private readonly RealtimePresenceRegistry presence;
        private readonly RealtimeSender sender;

        public RealtimeCombatChannel(
            RealtimeSession session,
            RealtimePresenceRegistry presence,
            RealtimeSender sender,
            RealtimeMessageTable messages)
        {
            this.session = session;
            this.presence = presence;
            this.sender = sender;
            messages.Register(
                RealtimeMessageType.CombatIntentResult,
                HandleCombatIntentResult,
                RealtimeStates.Joined,
                RealtimeStates.Leaving,
                "unexpected_combat_intent_result",
                "A combat intent result arrived without an active simulation session.");
            messages.Register(
                RealtimeMessageType.CombatantState,
                HandleCombatantState,
                RealtimeStates.Joined,
                RealtimeStates.Leaving,
                "unexpected_combatant_state",
                "Combatant state arrived without an active simulation session.");
            messages.Register(
                RealtimeMessageType.CombatEventBatch,
                HandleCombatEventBatch,
                RealtimeStates.Joined,
                RealtimeStates.Leaving,
                "unexpected_combat_event_batch",
                "Combat events arrived without an active simulation session.");
            messages.Register(
                RealtimeMessageType.OwnerCombatState,
                HandleOwnerCombatState,
                RealtimeStates.Joined,
                RealtimeStates.Leaving,
                "unexpected_owner_combat_state",
                "Owner combat state arrived without an active simulation session.");
            messages.Register(
                RealtimeMessageType.AbilityIntentResult,
                HandleAbilityIntentResult,
                RealtimeStates.Joined,
                RealtimeStates.Leaving,
                "unexpected_ability_intent_result",
                "An ability intent result arrived without an active simulation session.");
            messages.Register(
                RealtimeMessageType.OwnerAbilityState,
                HandleOwnerAbilityState,
                RealtimeStates.Joined,
                RealtimeStates.Leaving,
                "unexpected_owner_ability_state",
                "Owner ability state arrived without an active simulation session.");
            messages.Register(
                RealtimeMessageType.OwnerAbilityBar,
                HandleOwnerAbilityBar,
                RealtimeStates.Joined,
                RealtimeStates.Leaving,
                "unexpected_owner_ability_bar",
                "An owner ability bar arrived without an active simulation session.");
            messages.Register(
                RealtimeMessageType.AbilityBarIntentResult,
                HandleAbilityBarIntentResult,
                RealtimeStates.Joined,
                RealtimeStates.Leaving,
                "unexpected_ability_bar_intent_result",
                "An ability bar intent result arrived without an active simulation session.");
            messages.Register(
                RealtimeMessageType.OwnerActionBar,
                HandleOwnerActionBar,
                RealtimeStates.Joined,
                RealtimeStates.Leaving,
                "unexpected_owner_action_bar",
                "An owner action bar arrived without an active simulation session.");
            messages.Register(
                RealtimeMessageType.ActionBarIntentResult,
                HandleActionBarIntentResult,
                RealtimeStates.Joined,
                RealtimeStates.Leaving,
                "unexpected_action_bar_intent_result",
                "An action bar intent result arrived without an active simulation session.");
        }

        public event Action<RealtimeCombatIntentResult> CombatIntentCompleted;

        public event Action<RealtimeCombatantState> CombatantStateReceived;

        public event Action<RealtimeCombatEventBatch> CombatEventBatchReceived;

        public event Action<RealtimeOwnerCombatState> OwnerCombatStateReceived;

        public event Action<RealtimeAbilityIntentResult> AbilityIntentCompleted;

        public event Action<RealtimeOwnerAbilityState> OwnerAbilityStateReceived;

        public event Action<RealtimeOwnerAbilityBar> OwnerAbilityBarReceived;

        public event Action<RealtimeAbilityBarIntentResult> AbilityBarIntentCompleted;

        public event Action<RealtimeOwnerActionBar> OwnerActionBarReceived;

        public event Action<RealtimeActionBarIntentResult> ActionBarIntentCompleted;

        public bool TrySendCombatIntent(RealtimeCombatIntent intent)
        {
            return sender.TrySendIntent(intent, EncodeIntent, "Combat intent", RealtimeIntentKinds.Combat, intent?.OperationId ?? Guid.Empty);
        }

        // An ability intent counts as a combat intent in the diagnostics.
        public bool TrySendAbilityIntent(RealtimeAbilityIntent intent)
        {
            return sender.TrySendIntent(intent, EncodeAbilityIntent, "Ability intent", RealtimeIntentKinds.Combat, intent?.OperationId ?? Guid.Empty);
        }

        public bool TrySendAbilityBarIntent(RealtimeAbilityBarIntent intent)
        {
            return sender.TrySendIntent(intent, EncodeAbilityBarIntent, "Ability bar intent", RealtimeIntentKinds.AbilityBar, intent?.OperationId ?? Guid.Empty);
        }

        public bool TrySendActionBarIntent(RealtimeActionBarIntent intent)
        {
            return sender.TrySendIntent(intent, EncodeActionBarIntent, "Action bar intent", RealtimeIntentKinds.ActionBar, intent?.OperationId ?? Guid.Empty);
        }

        private void HandleCombatIntentResult(byte[] packet)
        {
            if (!RealtimeProtocol.TryDecodeCombatIntentResult(
                    packet,
                    out var result,
                    out var error))
            {
                session.FailProtocol("invalid_combat_intent_result", error);
                return;
            }

            sender.RecordIntentAnswered(result.OperationId);
            CombatIntentCompleted?.Invoke(result);
        }

        // The worker sends a combatant's state only after its reliable presence.
        private void HandleCombatantState(byte[] packet)
        {
            if (!RealtimeProtocol.TryDecodeCombatantState(
                    packet,
                    out var state,
                    out var error))
            {
                session.FailProtocol("invalid_combatant_state", error);
                return;
            }

            if (!presence.HasCombatantPresence(state.EntityId, session.MovementSession.ControlledEntityId))
            {
                session.FailProtocol(
                    "combatant_state_without_spawn",
                    "Combatant state arrived before reliable entity presence.");
                return;
            }

            CombatantStateReceived?.Invoke(state);
        }

        private void HandleCombatEventBatch(byte[] packet)
        {
            if (!RealtimeProtocol.TryDecodeCombatEventBatch(
                    packet,
                    out var batch,
                    out var error))
            {
                session.FailProtocol("invalid_combat_event_batch", error);
                return;
            }

            CombatEventBatchReceived?.Invoke(batch);
        }

        private void HandleOwnerCombatState(byte[] packet)
        {
            if (!RealtimeProtocol.TryDecodeOwnerCombatState(
                    packet,
                    out var state,
                    out var error))
            {
                session.FailProtocol("invalid_owner_combat_state", error);
                return;
            }

            OwnerCombatStateReceived?.Invoke(state);
        }

        private void HandleAbilityIntentResult(byte[] packet)
        {
            if (!RealtimeProtocol.TryDecodeAbilityIntentResult(
                    packet,
                    out var result,
                    out var error))
            {
                session.FailProtocol("invalid_ability_intent_result", error);
                return;
            }

            sender.RecordIntentAnswered(result.OperationId);
            AbilityIntentCompleted?.Invoke(result);
        }

        private void HandleOwnerAbilityState(byte[] packet)
        {
            if (!RealtimeProtocol.TryDecodeOwnerAbilityState(
                    packet,
                    out var state,
                    out var error))
            {
                session.FailProtocol("invalid_owner_ability_state", error);
                return;
            }

            OwnerAbilityStateReceived?.Invoke(state);
        }

        private void HandleOwnerAbilityBar(byte[] packet)
        {
            if (!RealtimeProtocol.TryDecodeOwnerAbilityBar(
                    packet,
                    out var bar,
                    out var error))
            {
                session.FailProtocol("invalid_owner_ability_bar", error);
                return;
            }

            OwnerAbilityBarReceived?.Invoke(bar);
        }

        private void HandleAbilityBarIntentResult(byte[] packet)
        {
            if (!RealtimeProtocol.TryDecodeAbilityBarIntentResult(
                    packet,
                    out var result,
                    out var error))
            {
                session.FailProtocol("invalid_ability_bar_intent_result", error);
                return;
            }

            sender.RecordIntentAnswered(result.OperationId);
            AbilityBarIntentCompleted?.Invoke(result);
        }

        private void HandleOwnerActionBar(byte[] packet)
        {
            if (!RealtimeProtocol.TryDecodeOwnerActionBar(
                    packet,
                    out var bar,
                    out var error))
            {
                session.FailProtocol("invalid_owner_action_bar", error);
                return;
            }

            OwnerActionBarReceived?.Invoke(bar);
        }

        private void HandleActionBarIntentResult(byte[] packet)
        {
            if (!RealtimeProtocol.TryDecodeActionBarIntentResult(
                    packet,
                    out var result,
                    out var error))
            {
                session.FailProtocol("invalid_action_bar_intent_result", error);
                return;
            }

            sender.RecordIntentAnswered(result.OperationId);
            ActionBarIntentCompleted?.Invoke(result);
        }
    }
}
