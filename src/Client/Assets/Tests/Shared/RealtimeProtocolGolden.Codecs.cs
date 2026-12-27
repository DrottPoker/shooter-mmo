#nullable disable
using System;
using System.Collections.Generic;
using Mmorpg.GameProtocol;

namespace Mmorpg.SharedTests
{
    // The public encode and decode entry points of every message type.
    public static partial class RealtimeProtocolGolden
    {
        private delegate bool TypedDecoder<T>(byte[] data, out T value, out string error);

        private static Dictionary<RealtimeMessageType, Codec> CreateCodecs()
        {
            return new Dictionary<RealtimeMessageType, Codec>
            {
                [RealtimeMessageType.JoinRequest] = Typed<RealtimeJoinRequest>(
                    RealtimeProtocol.TryDecodeJoinRequest,
                    RealtimeProtocol.EncodeJoinRequest),
                [RealtimeMessageType.JoinAccepted] = Typed<RealtimeJoinAccepted>(
                    RealtimeProtocol.TryDecodeJoinAccepted,
                    RealtimeProtocol.EncodeJoinAccepted),
                [RealtimeMessageType.JoinRejected] = Typed<RealtimeError>(
                    RealtimeProtocol.TryDecodeJoinRejected,
                    value => RealtimeProtocol.EncodeJoinRejected(value.Code, value.Message)),
                [RealtimeMessageType.LeaveRequest] = Typed<string>(
                    RealtimeProtocol.TryDecodeLeaveRequest,
                    RealtimeProtocol.EncodeLeaveRequest),
                [RealtimeMessageType.LeaveAccepted] = Typed<ushort>(
                    RealtimeProtocol.TryDecodeLeaveAccepted,
                    RealtimeProtocol.EncodeLeaveAccepted),
                [RealtimeMessageType.LeaveRejected] = Typed<RealtimeError>(
                    RealtimeProtocol.TryDecodeLeaveRejected,
                    value => RealtimeProtocol.EncodeLeaveRejected(value.Code, value.Message)),
                [RealtimeMessageType.ServerDisconnect] = Typed<RealtimeError>(
                    RealtimeProtocol.TryDecodeServerDisconnect,
                    value => RealtimeProtocol.EncodeServerDisconnect(value.Code, value.Message)),
                [RealtimeMessageType.MovementInputBatch] = Typed<RealtimeMovementInputBatch>(
                    RealtimeProtocol.TryDecodeMovementInputBatch,
                    RealtimeProtocol.EncodeMovementInputBatch),
                [RealtimeMessageType.SimulationSnapshot] = Typed<RealtimeSimulationSnapshot>(
                    RealtimeProtocol.TryDecodeSimulationSnapshot,
                    RealtimeProtocol.EncodeSimulationSnapshot),
                [RealtimeMessageType.EntitySpawn] = Typed<RealtimeEntitySpawn>(
                    RealtimeProtocol.TryDecodeEntitySpawn,
                    RealtimeProtocol.EncodeEntitySpawn),
                [RealtimeMessageType.EntityDespawn] = Typed<RealtimeEntityDespawn>(
                    RealtimeProtocol.TryDecodeEntityDespawn,
                    RealtimeProtocol.EncodeEntityDespawn),
                [RealtimeMessageType.CarryStateChanged] = Typed<RealtimeCarryState>(
                    RealtimeProtocol.TryDecodeCarryStateChanged,
                    RealtimeProtocol.EncodeCarryStateChanged),
                [RealtimeMessageType.ItemOperationIntent] = Typed<RealtimeItemOperationIntent>(
                    RealtimeProtocol.TryDecodeItemOperationIntent,
                    RealtimeProtocol.EncodeItemOperationIntent),
                [RealtimeMessageType.ItemOperationResult] = Typed<RealtimeItemOperationResult>(
                    RealtimeProtocol.TryDecodeItemOperationResult,
                    RealtimeProtocol.EncodeItemOperationResult),
                [RealtimeMessageType.CorpsePresenceSnapshotChunk] = Typed<RealtimeCorpsePresenceSnapshotChunk>(
                    RealtimeProtocol.TryDecodeCorpsePresenceSnapshotChunk,
                    RealtimeProtocol.EncodeCorpsePresenceSnapshotChunk),
                [RealtimeMessageType.CorpseInteractionIntent] = Typed<RealtimeCorpseInteractionIntent>(
                    RealtimeProtocol.TryDecodeCorpseInteractionIntent,
                    RealtimeProtocol.EncodeCorpseInteractionIntent),
                [RealtimeMessageType.CorpseInteractionResult] = Typed<RealtimeCorpseInteractionResult>(
                    RealtimeProtocol.TryDecodeCorpseInteractionResult,
                    RealtimeProtocol.EncodeCorpseInteractionResult),
                [RealtimeMessageType.CorpseViewStateChunk] = Typed<RealtimeCorpseViewStateChunk>(
                    RealtimeProtocol.TryDecodeCorpseViewStateChunk,
                    RealtimeProtocol.EncodeCorpseViewStateChunk),
                [RealtimeMessageType.CorpseViewClosed] = Typed<RealtimeCorpseViewClosed>(
                    RealtimeProtocol.TryDecodeCorpseViewClosed,
                    RealtimeProtocol.EncodeCorpseViewClosed),
                [RealtimeMessageType.WorldActorSpawn] = Typed<RealtimeWorldActorSpawn>(
                    RealtimeProtocol.TryDecodeWorldActorSpawn,
                    RealtimeProtocol.EncodeWorldActorSpawn),
                [RealtimeMessageType.WorldActorState] = Typed<RealtimeWorldActorState>(
                    RealtimeProtocol.TryDecodeWorldActorState,
                    RealtimeProtocol.EncodeWorldActorState),
                [RealtimeMessageType.WorldActorDespawn] = Typed<RealtimeWorldActorDespawn>(
                    RealtimeProtocol.TryDecodeWorldActorDespawn,
                    RealtimeProtocol.EncodeWorldActorDespawn),
                [RealtimeMessageType.WorldInteractionIntent] = Typed<RealtimeWorldInteractionIntent>(
                    RealtimeProtocol.TryDecodeWorldInteractionIntent,
                    RealtimeProtocol.EncodeWorldInteractionIntent),
                [RealtimeMessageType.WorldInteractionOpened] = Typed<RealtimeWorldInteractionOpened>(
                    RealtimeProtocol.TryDecodeWorldInteractionOpened,
                    RealtimeProtocol.EncodeWorldInteractionOpened),
                [RealtimeMessageType.WorldInteractionResult] = Typed<RealtimeWorldInteractionResult>(
                    RealtimeProtocol.TryDecodeWorldInteractionResult,
                    RealtimeProtocol.EncodeWorldInteractionResult),
                [RealtimeMessageType.WorldInteractionClosed] = Typed<RealtimeWorldInteractionClosed>(
                    RealtimeProtocol.TryDecodeWorldInteractionClosed,
                    RealtimeProtocol.EncodeWorldInteractionClosed),
                [RealtimeMessageType.OwnerSimulationSnapshot] = Typed<RealtimeOwnerSimulationSnapshot>(
                    RealtimeProtocol.TryDecodeOwnerSimulationSnapshot,
                    RealtimeProtocol.EncodeOwnerSimulationSnapshot),
                [RealtimeMessageType.CombatIntent] = Typed<RealtimeCombatIntent>(
                    RealtimeProtocol.TryDecodeCombatIntent,
                    RealtimeProtocol.EncodeCombatIntent),
                [RealtimeMessageType.CombatIntentResult] = Typed<RealtimeCombatIntentResult>(
                    RealtimeProtocol.TryDecodeCombatIntentResult,
                    RealtimeProtocol.EncodeCombatIntentResult),
                [RealtimeMessageType.CombatantState] = Typed<RealtimeCombatantState>(
                    RealtimeProtocol.TryDecodeCombatantState,
                    RealtimeProtocol.EncodeCombatantState),
                [RealtimeMessageType.CombatEventBatch] = Typed<RealtimeCombatEventBatch>(
                    RealtimeProtocol.TryDecodeCombatEventBatch,
                    RealtimeProtocol.EncodeCombatEventBatch),
                [RealtimeMessageType.OwnerCombatState] = Typed<RealtimeOwnerCombatState>(
                    RealtimeProtocol.TryDecodeOwnerCombatState,
                    RealtimeProtocol.EncodeOwnerCombatState),
                [RealtimeMessageType.OwnerItemQuantityChanged] = Typed<RealtimeOwnerItemQuantityChanged>(
                    RealtimeProtocol.TryDecodeOwnerItemQuantityChanged,
                    RealtimeProtocol.EncodeOwnerItemQuantityChanged),
                [RealtimeMessageType.OwnerItemStateChanged] = Typed<RealtimeOwnerItemStateChanged>(
                    RealtimeProtocol.TryDecodeOwnerItemStateChanged,
                    RealtimeProtocol.EncodeOwnerItemStateChanged),
                [RealtimeMessageType.GatheringState] = Typed<RealtimeGatheringState>(
                    RealtimeProtocol.TryDecodeGatheringState,
                    RealtimeProtocol.EncodeGatheringState),
                [RealtimeMessageType.EntityAppearanceChanged] = Typed<RealtimeEntityAppearanceChanged>(
                    RealtimeProtocol.TryDecodeEntityAppearanceChanged,
                    RealtimeProtocol.EncodeEntityAppearanceChanged),
                [RealtimeMessageType.EntityToolChanged] = Typed<RealtimeEntityToolChanged>(
                    RealtimeProtocol.TryDecodeEntityToolChanged,
                    RealtimeProtocol.EncodeEntityToolChanged),
                [RealtimeMessageType.AppearanceIntent] = Typed<RealtimeAppearanceIntent>(
                    RealtimeProtocol.TryDecodeAppearanceIntent,
                    RealtimeProtocol.EncodeAppearanceIntent),
                [RealtimeMessageType.AppearanceIntentResult] = Typed<RealtimeAppearanceIntentResult>(
                    RealtimeProtocol.TryDecodeAppearanceIntentResult,
                    RealtimeProtocol.EncodeAppearanceIntentResult),
                [RealtimeMessageType.AdminIntent] = Typed<RealtimeAdminIntent>(
                    RealtimeProtocol.TryDecodeAdminIntent,
                    RealtimeProtocol.EncodeAdminIntent),
                [RealtimeMessageType.AdminIntentResult] = Typed<RealtimeAdminIntentResult>(
                    RealtimeProtocol.TryDecodeAdminIntentResult,
                    RealtimeProtocol.EncodeAdminIntentResult),
                [RealtimeMessageType.AdminStateChanged] = Typed<RealtimeAdminStateChanged>(
                    RealtimeProtocol.TryDecodeAdminStateChanged,
                    RealtimeProtocol.EncodeAdminStateChanged),
                [RealtimeMessageType.PartyIntent] = Typed<RealtimePartyIntent>(
                    RealtimeProtocol.TryDecodePartyIntent,
                    RealtimeProtocol.EncodePartyIntent),
                [RealtimeMessageType.PartyState] = Typed<RealtimePartyState>(
                    RealtimeProtocol.TryDecodePartyState,
                    RealtimeProtocol.EncodePartyState),
                [RealtimeMessageType.ChatSend] = Typed<RealtimeChatSend>(
                    RealtimeProtocol.TryDecodeChatSend,
                    RealtimeProtocol.EncodeChatSend),
                [RealtimeMessageType.ChatMessage] = Typed<RealtimeChatMessage>(
                    RealtimeProtocol.TryDecodeChatMessage,
                    RealtimeProtocol.EncodeChatMessage),
                [RealtimeMessageType.ChatResult] = Typed<RealtimeChatResult>(
                    RealtimeProtocol.TryDecodeChatResult,
                    RealtimeProtocol.EncodeChatResult),
                [RealtimeMessageType.ChatSilence] = Typed<RealtimeChatSilence>(
                    RealtimeProtocol.TryDecodeChatSilence,
                    RealtimeProtocol.EncodeChatSilence),
                [RealtimeMessageType.PartyInvitation] = Typed<RealtimePartyInvitation>(
                    RealtimeProtocol.TryDecodePartyInvitation,
                    RealtimeProtocol.EncodePartyInvitation),
                [RealtimeMessageType.PartyLootRoll] = Typed<RealtimePartyLootRoll>(
                    RealtimeProtocol.TryDecodePartyLootRoll,
                    RealtimeProtocol.EncodePartyLootRoll),
                [RealtimeMessageType.PartyNotice] = Typed<RealtimePartyNotice>(
                    RealtimeProtocol.TryDecodePartyNotice,
                    RealtimeProtocol.EncodePartyNotice),
                [RealtimeMessageType.QuestIntent] = Typed<RealtimeQuestIntent>(
                    RealtimeProtocol.TryDecodeQuestIntent,
                    RealtimeProtocol.EncodeQuestIntent),
                [RealtimeMessageType.QuestIntentResult] = Typed<RealtimeQuestIntentResult>(
                    RealtimeProtocol.TryDecodeQuestIntentResult,
                    RealtimeProtocol.EncodeQuestIntentResult),
                [RealtimeMessageType.QuestLogChanged] = Typed<RealtimeQuestLogChanged>(
                    RealtimeProtocol.TryDecodeQuestLogChanged,
                    RealtimeProtocol.EncodeQuestLogChanged),
                [RealtimeMessageType.QuestDropInCorpse] = Typed<RealtimeQuestDropInCorpse>(
                    RealtimeProtocol.TryDecodeQuestDropInCorpse,
                    RealtimeProtocol.EncodeQuestDropInCorpse),
                [RealtimeMessageType.GameServiceAvailabilityChanged] = Typed<bool>(
                    RealtimeProtocol.TryDecodeGameServiceAvailabilityChanged,
                    RealtimeProtocol.EncodeGameServiceAvailabilityChanged),
                [RealtimeMessageType.OwnerProgressionChanged] = Typed<RealtimeOwnerProgressionChanged>(
                    RealtimeProtocol.TryDecodeOwnerProgressionChanged,
                    RealtimeProtocol.EncodeOwnerProgressionChanged),
                [RealtimeMessageType.EntityLeveledUp] = Typed<RealtimeEntityLeveledUp>(
                    RealtimeProtocol.TryDecodeEntityLeveledUp,
                    RealtimeProtocol.EncodeEntityLeveledUp),
                [RealtimeMessageType.OwnerCharacterStats] = Typed<RealtimeOwnerCharacterStats>(
                    RealtimeProtocol.TryDecodeOwnerCharacterStats,
                    RealtimeProtocol.EncodeOwnerCharacterStats),
                [RealtimeMessageType.OwnerPlaceTransition] = Typed<RealtimeOwnerPlaceTransition>(
                    RealtimeProtocol.TryDecodeOwnerPlaceTransition,
                    RealtimeProtocol.EncodeOwnerPlaceTransition),
                [RealtimeMessageType.AbilityIntent] = Typed<RealtimeAbilityIntent>(
                    RealtimeProtocol.TryDecodeAbilityIntent,
                    RealtimeProtocol.EncodeAbilityIntent),
                [RealtimeMessageType.AbilityIntentResult] = Typed<RealtimeAbilityIntentResult>(
                    RealtimeProtocol.TryDecodeAbilityIntentResult,
                    RealtimeProtocol.EncodeAbilityIntentResult),
                [RealtimeMessageType.OwnerAbilityState] = Typed<RealtimeOwnerAbilityState>(
                    RealtimeProtocol.TryDecodeOwnerAbilityState,
                    RealtimeProtocol.EncodeOwnerAbilityState),
                [RealtimeMessageType.AbilityBarIntent] = Typed<RealtimeAbilityBarIntent>(
                    RealtimeProtocol.TryDecodeAbilityBarIntent,
                    RealtimeProtocol.EncodeAbilityBarIntent),
                [RealtimeMessageType.AbilityBarIntentResult] = Typed<RealtimeAbilityBarIntentResult>(
                    RealtimeProtocol.TryDecodeAbilityBarIntentResult,
                    RealtimeProtocol.EncodeAbilityBarIntentResult),
                [RealtimeMessageType.OwnerAbilityBar] = Typed<RealtimeOwnerAbilityBar>(
                    RealtimeProtocol.TryDecodeOwnerAbilityBar,
                    RealtimeProtocol.EncodeOwnerAbilityBar),
                [RealtimeMessageType.ActionBarIntent] = Typed<RealtimeActionBarIntent>(
                    RealtimeProtocol.TryDecodeActionBarIntent,
                    RealtimeProtocol.EncodeActionBarIntent),
                [RealtimeMessageType.ActionBarIntentResult] = Typed<RealtimeActionBarIntentResult>(
                    RealtimeProtocol.TryDecodeActionBarIntentResult,
                    RealtimeProtocol.EncodeActionBarIntentResult),
                [RealtimeMessageType.OwnerActionBar] = Typed<RealtimeOwnerActionBar>(
                    RealtimeProtocol.TryDecodeOwnerActionBar,
                    RealtimeProtocol.EncodeOwnerActionBar)
            };
        }

        private static Codec Typed<T>(TypedDecoder<T> decode, Func<T, byte[]> encode)
        {
            return new Codec(
                data => decode(data, out var value, out _) ? new Decoded(true, value) : Decoded.Rejected,
                value => encode((T)value));
        }
    }
}
