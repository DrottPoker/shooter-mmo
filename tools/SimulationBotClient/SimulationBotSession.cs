using System.Diagnostics;
using Mmorpg.GameProtocol;

namespace Mmorpg.Tools.SimulationBotClient;

// The protocol side of one headless bot connection, apart from its transport: the join and
// leave flow, the movement inputs and their acknowledgement, and the checks on every message
// the worker sends. A message must travel on the channel and with the delivery that its
// protocol descriptor names and must decode, as the Unity client requires. With a world view,
// the session also keeps what the messages say about the world in it; it decides nothing.
// Timestamps are Stopwatch timestamps that the caller passes in, so the session runs the same
// in tests.
public sealed class SimulationBotSession
{
    private const int MaximumTrackedUnacknowledgedInputs = 256;
    private const int MaximumInputsPerUpdate = 3;

    // The most reliable messages of other channels that wait for the join acceptance.
    private const int MaximumHeldBeforeJoin = 8192;

    private readonly SimulationBotIdentity identity;
    private readonly TimeSpan joinAndLeaveTimeout;
    private readonly ISimulationBotInputSource inputSource;
    private readonly Action<double>? inputAcknowledged;
    private readonly ISimulationBotRealtimeObserver? realtimeObserver;
    private readonly SimulationBotWorldView? world;
    private readonly List<PendingInput> pendingInputs = [];
    private readonly List<byte[]> heldBeforeJoin = [];
    private readonly SimulationBotRemoteCadence remoteCadence = new();
    private ISimulationBotTransport? transport;
    private RealtimeJoinAccepted? joinedSession;
    private long startedTimestamp;
    private long joinDeadlineTimestamp;
    private long nextInputTimestamp;
    private long leaveDeadlineTimestamp;
    private uint nextInputSequence;
    private uint clientTick;
    private uint lastSnapshotSequence;
    private bool hasSnapshotSequence;
    private SimulationBotPosition latestPosition;
    private uint confirmedPathId;
    private string? failureCode;
    private string? failureMessage;
    private double? joinLatencyMs;
    private long packetsSent;
    private long bytesSent;
    private long packetsReceived;
    private long bytesReceived;
    private long snapshotsReceived;
    private long estimatedMissingSnapshots;
    private long spawnPackets;
    private long despawnPackets;
    private long unacknowledgedInputsDropped;
    private uint latestServerTick;
    private int bodySeconds;
    private long ownerCombatRevision = -1;
    private bool ownerDead;

    public SimulationBotSession(
        SimulationBotIdentity identity,
        TimeSpan joinAndLeaveTimeout,
        ISimulationBotInputSource inputSource,
        Action<double>? inputAcknowledged = null,
        ISimulationBotRealtimeObserver? realtimeObserver = null,
        SimulationBotWorldView? world = null)
    {
        this.identity = identity ?? throw new ArgumentNullException(nameof(identity));
        this.inputSource = inputSource ?? throw new ArgumentNullException(nameof(inputSource));
        if (joinAndLeaveTimeout <= TimeSpan.Zero)
        {
            throw new ArgumentOutOfRangeException(
                nameof(joinAndLeaveTimeout),
                "The join and leave timeout must be positive.");
        }

        if (identity.BotIndex < 1
            || identity.AccountId == Guid.Empty
            || identity.CharacterId == Guid.Empty
            || string.IsNullOrWhiteSpace(identity.CharacterName)
            || identity.TicketId == Guid.Empty
            || identity.TransportKey is not { Length: RealtimeTransportKeys.TransportKeySize }
            || string.IsNullOrWhiteSpace(identity.ShardId)
            || string.IsNullOrWhiteSpace(identity.WorldId))
        {
            throw new ArgumentException("Simulation bot identity is invalid.", nameof(identity));
        }

        this.joinAndLeaveTimeout = joinAndLeaveTimeout;
        this.inputAcknowledged = inputAcknowledged;
        this.realtimeObserver = realtimeObserver;
        this.world = world;
    }

    public SimulationBotClientState State { get; private set; } =
        SimulationBotClientState.Created;

    // The world view the session keeps, or null when it keeps none.
    public SimulationBotWorldView? World => world;

    // The transport is connecting; the join must complete before the join timeout.
    public void Start(long nowTimestamp)
    {
        if (State != SimulationBotClientState.Created)
        {
            throw new InvalidOperationException("Simulation bot session can only be started once.");
        }

        startedTimestamp = nowTimestamp;
        joinDeadlineTimestamp = AddDuration(nowTimestamp, joinAndLeaveTimeout);
        State = SimulationBotClientState.Connecting;
    }

    // The transport connected; the session asks to join with its one-time ticket's id and the
    // proof that it holds the ticket's transport key.
    public void OnConnected(ISimulationBotTransport connectedTransport)
    {
        ArgumentNullException.ThrowIfNull(connectedTransport);
        if (State != SimulationBotClientState.Connecting)
        {
            return;
        }

        transport = connectedTransport;
        State = SimulationBotClientState.Joining;
        var proofKey = RealtimeTransportKeys.DeriveProofKey(identity.TransportKey);
        try
        {
            Send(
                RealtimeMessageType.JoinRequest,
                RealtimeProtocol.EncodeJoinRequest(RealtimeJoinProof.CreateRequest(proofKey, identity.TicketId, identity.ShardId)));
        }
        finally
        {
            Array.Clear(proofKey);
        }
    }

    public void OnDisconnected(string reason)
    {
        OnDisconnected(reason, [], 0);
    }

    // The worker puts the message that ends the session into its disconnect too, so a session
    // whose reliable copy the line lost or held back handles it from there, as on the channel
    // its descriptor names. Other data counts as none.
    public void OnDisconnected(string reason, byte[] data, long nowTimestamp)
    {
        ArgumentNullException.ThrowIfNull(data);
        if (State is not (SimulationBotClientState.Completed or SimulationBotClientState.Failed)
            && RealtimeProtocol.TryReadMessageType(data, out var messageType)
            && messageType is RealtimeMessageType.LeaveAccepted
                or RealtimeMessageType.ServerDisconnect
                or RealtimeMessageType.JoinRejected
            && RealtimeProtocol.TryGetDescriptor(messageType, out var descriptor))
        {
            Receive(data, descriptor.Channel, RealtimeDelivery.ReliableOrdered, nowTimestamp);
        }

        Fail(
            "connection_closed",
            $"SimulationWorker closed the simulation bot connection with reason {reason}.");
    }

    // Ends the join or leave that ran out of time, and sends the movement inputs that are due.
    public void Update(long nowTimestamp)
    {
        if (State is SimulationBotClientState.Connecting or SimulationBotClientState.Joining
            && nowTimestamp >= joinDeadlineTimestamp)
        {
            Fail(
                "join_timeout",
                "SimulationWorker did not accept the simulation bot before the join timeout.");
        }
        else if (State == SimulationBotClientState.Joined)
        {
            SendDueInputs(nowTimestamp);
        }
        else if (State == SimulationBotClientState.Leaving
            && nowTimestamp >= leaveDeadlineTimestamp)
        {
            Fail(
                "leave_timeout",
                "SimulationWorker did not acknowledge the simulation bot leave request.");
        }
    }

    public void BeginLeave(long nowTimestamp)
    {
        if (State != SimulationBotClientState.Joined || joinedSession is null)
        {
            return;
        }

        Send(
            RealtimeMessageType.LeaveRequest,
            RealtimeProtocol.EncodeLeaveRequest(joinedSession.SimulationSessionId));
        State = SimulationBotClientState.Leaving;
        leaveDeadlineTimestamp = AddDuration(nowTimestamp, joinAndLeaveTimeout);
    }

    // The window in which the bot measures how often it receives each remote player's state.
    public void BeginRemoteCadenceWindow(long nowTimestamp)
    {
        remoteCadence.BeginWindow(nowTimestamp);
    }

    public void EndRemoteCadenceWindow(long nowTimestamp)
    {
        remoteCadence.EndWindow(nowTimestamp);
    }

    public bool SendItemOperation(RealtimeItemOperationIntent intent)
    {
        ArgumentNullException.ThrowIfNull(intent);
        return SendJoined(
            RealtimeMessageType.ItemOperationIntent,
            RealtimeProtocol.EncodeItemOperationIntent(intent));
    }

    public bool SendCorpseInteraction(RealtimeCorpseInteractionIntent intent)
    {
        ArgumentNullException.ThrowIfNull(intent);
        return SendJoined(
            RealtimeMessageType.CorpseInteractionIntent,
            RealtimeProtocol.EncodeCorpseInteractionIntent(intent));
    }

    public bool SendCombatIntent(RealtimeCombatIntent intent)
    {
        ArgumentNullException.ThrowIfNull(intent);
        return SendJoined(
            RealtimeMessageType.CombatIntent,
            RealtimeProtocol.EncodeCombatIntent(intent));
    }

    public bool SendAbilityIntent(RealtimeAbilityIntent intent)
    {
        ArgumentNullException.ThrowIfNull(intent);
        return SendJoined(RealtimeMessageType.AbilityIntent, RealtimeProtocol.EncodeAbilityIntent(intent));
    }

    public bool SendAbilityBar(RealtimeAbilityBarIntent intent)
    {
        ArgumentNullException.ThrowIfNull(intent);
        return SendJoined(RealtimeMessageType.AbilityBarIntent, RealtimeProtocol.EncodeAbilityBarIntent(intent));
    }

    public bool SendActionBar(RealtimeActionBarIntent intent)
    {
        ArgumentNullException.ThrowIfNull(intent);
        return SendJoined(RealtimeMessageType.ActionBarIntent, RealtimeProtocol.EncodeActionBarIntent(intent));
    }

    public bool SendWorldInteraction(RealtimeWorldInteractionIntent intent)
    {
        ArgumentNullException.ThrowIfNull(intent);
        return SendJoined(
            RealtimeMessageType.WorldInteractionIntent,
            RealtimeProtocol.EncodeWorldInteractionIntent(intent));
    }

    public bool SendChat(RealtimeChatSend request)
    {
        ArgumentNullException.ThrowIfNull(request);
        return SendJoined(RealtimeMessageType.ChatSend, RealtimeProtocol.EncodeChatSend(request));
    }

    // Only a worker that allows the development admin tools carries an admin intent out.
    public bool SendAdminIntent(RealtimeAdminIntent intent)
    {
        ArgumentNullException.ThrowIfNull(intent);
        return SendJoined(
            RealtimeMessageType.AdminIntent,
            RealtimeProtocol.EncodeAdminIntent(intent));
    }

    // Handles one received packet. After the session completed or failed, packets only count
    // as traffic, so the first failure reason stays.
    public void Receive(
        byte[] packet,
        byte channel,
        RealtimeDelivery delivery,
        long nowTimestamp)
    {
        ArgumentNullException.ThrowIfNull(packet);
        packetsReceived++;
        bytesReceived += packet.Length;
        if (State is SimulationBotClientState.Completed or SimulationBotClientState.Failed)
        {
            return;
        }

        if (!RealtimeProtocol.TryReadMessageType(packet, out var messageType)
            || !RealtimeProtocol.TryGetDescriptor(messageType, out var descriptor))
        {
            Fail(
                "invalid_packet",
                "SimulationWorker sent a packet with an invalid realtime header.");
            return;
        }

        if (descriptor.Direction != RealtimeMessageDirection.ServerToClient)
        {
            Fail(
                "unexpected_message",
                $"SimulationWorker sent {messageType}, which only clients send.");
            return;
        }

        if (channel != descriptor.Channel || delivery != descriptor.Delivery)
        {
            Fail(
                "invalid_delivery",
                $"{messageType} arrived on channel {channel} with {delivery} delivery; the protocol requires channel {descriptor.Channel} with {descriptor.Delivery}.");
            return;
        }

        switch (messageType)
        {
            case RealtimeMessageType.JoinAccepted:
                HandleJoinAccepted(packet, nowTimestamp);
                ReleaseHeldMessages(nowTimestamp);
                return;
            case RealtimeMessageType.JoinRejected:
                HandleJoinRejected(packet);
                return;
            case RealtimeMessageType.LeaveAccepted:
                HandleLeaveAccepted(packet);
                return;
            case RealtimeMessageType.LeaveRejected:
                HandleLeaveRejected(packet);
                return;
            case RealtimeMessageType.ServerDisconnect:
                HandleServerDisconnect(packet);
                return;
        }

        if (State is not (SimulationBotClientState.Joined or SimulationBotClientState.Leaving))
        {
            // A snapshot can overtake the reliable join acceptance, so one that arrives early is
            // dropped. A reliable message of another channel can overtake it too and waits for
            // it; every other message must follow the acceptance.
            if (descriptor.Delivery == RealtimeDelivery.Unreliable)
            {
                return;
            }

            if (State == SimulationBotClientState.Joining
                && descriptor.Channel != RealtimeProtocol.SessionChannel
                && heldBeforeJoin.Count < MaximumHeldBeforeJoin)
            {
                heldBeforeJoin.Add(packet);
                return;
            }

            Fail(
                "unexpected_message",
                $"SimulationWorker sent {messageType} before it accepted the join.");
            return;
        }

        // The worker keeps sending until it has released the session, so every message
        // of a joined session is also valid while a leave is pending.
        HandleSessionMessage(messageType, packet, nowTimestamp);
    }

    // Handles what waited for the join acceptance in the order it arrived.
    private void ReleaseHeldMessages(long nowTimestamp)
    {
        var held = heldBeforeJoin.ToArray();
        heldBeforeJoin.Clear();
        foreach (var packet in held)
        {
            if (State != SimulationBotClientState.Joined)
            {
                return;
            }

            RealtimeProtocol.TryReadMessageType(packet, out var messageType);
            HandleSessionMessage(messageType, packet, nowTimestamp);
        }
    }

    // Only plain counters, so another thread may read them while the session runs.
    public SimulationBotProgress CaptureProgress()
    {
        return new SimulationBotProgress(
            State,
            Volatile.Read(ref snapshotsReceived),
            Volatile.Read(ref estimatedMissingSnapshots));
    }

    public SimulationBotClientSnapshot Capture()
    {
        return new SimulationBotClientSnapshot(
            identity.BotIndex,
            identity.CharacterName,
            State,
            joinLatencyMs,
            packetsSent,
            bytesSent,
            packetsReceived,
            bytesReceived,
            snapshotsReceived,
            estimatedMissingSnapshots,
            spawnPackets,
            despawnPackets,
            unacknowledgedInputsDropped,
            latestServerTick,
            failureCode,
            failureMessage,
            bodySeconds,
            remoteCadence.Capture());
    }

    public void Fail(string code, string message)
    {
        if (State is SimulationBotClientState.Completed or SimulationBotClientState.Failed)
        {
            return;
        }

        failureCode = string.IsNullOrWhiteSpace(code) ? "simulation_bot_failed" : code;
        failureMessage = string.IsNullOrWhiteSpace(message)
            ? "The simulation bot failed without a detailed message."
            : message;
        State = SimulationBotClientState.Failed;
    }

    // Every message must decode. A bot with a world view keeps what the messages say in it, and
    // the observer hears the results of the bot's own operations. A server-to-client message
    // type that is missing here fails the bot, and a test feeds every protocol vector through
    // this switch.
    private void HandleSessionMessage(
        RealtimeMessageType messageType,
        byte[] packet,
        long nowTimestamp)
    {
        switch (messageType)
        {
            case RealtimeMessageType.SimulationSnapshot:
                if (Decode<RealtimeSimulationSnapshot>(packet, "invalid_snapshot", RealtimeProtocol.TryDecodeSimulationSnapshot, out var remoteSnapshot))
                {
                    snapshotsReceived++;
                    foreach (var entity in remoteSnapshot.Entities)
                    {
                        remoteCadence.OnRecord(
                            entity.EntityId,
                            remoteSnapshot.SnapshotSequence,
                            nowTimestamp,
                            (entity.PositionX, entity.PositionZ),
                            (latestPosition.X, latestPosition.Z));
                    }

                    world?.ApplySnapshot(remoteSnapshot);
                }

                break;
            case RealtimeMessageType.OwnerSimulationSnapshot:
                if (Decode<RealtimeOwnerSimulationSnapshot>(packet, "invalid_owner_snapshot", RealtimeProtocol.TryDecodeOwnerSimulationSnapshot, out var ownerSnapshot))
                {
                    HandleOwnerSnapshot(ownerSnapshot, nowTimestamp);
                }

                break;
            case RealtimeMessageType.EntitySpawn:
                if (Decode<RealtimeEntitySpawn>(packet, "invalid_entity_spawn", RealtimeProtocol.TryDecodeEntitySpawn, out var spawn))
                {
                    spawnPackets++;
                    remoteCadence.OnSpawn(spawn.EntityId, nowTimestamp);
                    world?.ApplyEntitySpawn(spawn);
                }

                break;
            case RealtimeMessageType.EntityDespawn:
                if (Decode<RealtimeEntityDespawn>(packet, "invalid_entity_despawn", RealtimeProtocol.TryDecodeEntityDespawn, out var despawn))
                {
                    despawnPackets++;
                    remoteCadence.OnDespawn(despawn.EntityId, nowTimestamp);
                    world?.ApplyEntityDespawn(despawn);
                }

                break;
            case RealtimeMessageType.WorldActorSpawn:
                if (Decode<RealtimeWorldActorSpawn>(packet, "invalid_world_actor_spawn", RealtimeProtocol.TryDecodeWorldActorSpawn, out var actorSpawn))
                {
                    spawnPackets++;
                    world?.ApplyWorldActorSpawn(actorSpawn);
                }

                break;
            case RealtimeMessageType.WorldActorDespawn:
                if (Decode<RealtimeWorldActorDespawn>(packet, "invalid_world_actor_despawn", RealtimeProtocol.TryDecodeWorldActorDespawn, out var actorDespawn))
                {
                    despawnPackets++;
                    world?.ApplyWorldActorDespawn(actorDespawn);
                }

                break;
            case RealtimeMessageType.WorldActorState:
                if (Decode<RealtimeWorldActorState>(packet, "invalid_world_actor_state", RealtimeProtocol.TryDecodeWorldActorState, out var actorState))
                {
                    world?.ApplyWorldActorState(actorState);
                }

                break;
            case RealtimeMessageType.ItemOperationResult:
                if (Decode<RealtimeItemOperationResult>(packet, "invalid_item_operation_result", RealtimeProtocol.TryDecodeItemOperationResult, out var itemResult))
                {
                    if (itemResult.CarryState is not null)
                    {
                        world?.Items.ObserveCarry(itemResult.CarryState);
                    }

                    realtimeObserver?.OnItemOperationResult(itemResult);
                }

                break;
            case RealtimeMessageType.CorpsePresenceSnapshotChunk:
                if (Decode<RealtimeCorpsePresenceSnapshotChunk>(packet, "invalid_corpse_presence", RealtimeProtocol.TryDecodeCorpsePresenceSnapshotChunk, out var presence))
                {
                    world?.ApplyCorpsePresence(presence);
                    realtimeObserver?.OnCorpsePresence(presence);
                }

                break;
            case RealtimeMessageType.CorpseInteractionResult:
                if (Decode<RealtimeCorpseInteractionResult>(packet, "invalid_corpse_interaction_result", RealtimeProtocol.TryDecodeCorpseInteractionResult, out var corpseResult))
                {
                    world?.ApplyCorpseInteractionResult(corpseResult);
                    realtimeObserver?.OnCorpseInteractionResult(corpseResult);
                }

                break;
            case RealtimeMessageType.CorpseViewStateChunk:
                if (Decode<RealtimeCorpseViewStateChunk>(packet, "invalid_corpse_view_state", RealtimeProtocol.TryDecodeCorpseViewStateChunk, out var viewState))
                {
                    world?.ApplyCorpseViewState(viewState);
                    realtimeObserver?.OnCorpseViewState(viewState);
                }

                break;
            case RealtimeMessageType.CorpseViewClosed:
                if (Decode<RealtimeCorpseViewClosed>(packet, "invalid_corpse_view_closed", RealtimeProtocol.TryDecodeCorpseViewClosed, out var viewClosed))
                {
                    world?.ApplyCorpseViewClosed(viewClosed);
                    realtimeObserver?.OnCorpseViewClosed(viewClosed);
                }

                break;
            case RealtimeMessageType.CarryStateChanged:
                if (Decode<RealtimeCarryState>(packet, "invalid_carry_state", RealtimeProtocol.TryDecodeCarryStateChanged, out var carryState))
                {
                    world?.Items.ObserveCarry(carryState);
                }

                break;
            case RealtimeMessageType.OwnerItemQuantityChanged:
                if (Decode<RealtimeOwnerItemQuantityChanged>(packet, "invalid_owner_item_quantity", RealtimeProtocol.TryDecodeOwnerItemQuantityChanged, out var quantityChange))
                {
                    world?.Items.Apply(quantityChange);
                }

                break;
            case RealtimeMessageType.OwnerItemStateChanged:
                if (Decode<RealtimeOwnerItemStateChanged>(packet, "invalid_owner_item_state", RealtimeProtocol.TryDecodeOwnerItemStateChanged, out var itemChange))
                {
                    world?.Items.Apply(itemChange);
                }

                break;
            case RealtimeMessageType.EntityAppearanceChanged:
                Decode<RealtimeEntityAppearanceChanged>(packet, "invalid_entity_appearance", RealtimeProtocol.TryDecodeEntityAppearanceChanged, out _);
                break;
            case RealtimeMessageType.EntityToolChanged:
                Decode<RealtimeEntityToolChanged>(packet, "invalid_entity_tool", RealtimeProtocol.TryDecodeEntityToolChanged, out _);
                break;
            case RealtimeMessageType.AppearanceIntentResult:
                Decode<RealtimeAppearanceIntentResult>(packet, "invalid_appearance_intent_result", RealtimeProtocol.TryDecodeAppearanceIntentResult, out _);
                break;
            case RealtimeMessageType.AdminIntentResult:
                if (Decode<RealtimeAdminIntentResult>(packet, "invalid_admin_intent_result", RealtimeProtocol.TryDecodeAdminIntentResult, out var adminResult))
                {
                    realtimeObserver?.OnAdminIntentResult(adminResult);
                }

                break;
            case RealtimeMessageType.AdminStateChanged:
                if (Decode<RealtimeAdminStateChanged>(packet, "invalid_admin_state", RealtimeProtocol.TryDecodeAdminStateChanged, out var adminState))
                {
                    world?.ApplyAdminState(adminState);
                }

                break;
            case RealtimeMessageType.ChatMessage:
                if (Decode<RealtimeChatMessage>(packet, "invalid_chat_message", RealtimeProtocol.TryDecodeChatMessage, out var chat))
                {
                    realtimeObserver?.OnChatMessage(chat);
                }

                break;
            case RealtimeMessageType.ChatResult:
                if (Decode<RealtimeChatResult>(packet, "invalid_chat_result", RealtimeProtocol.TryDecodeChatResult, out var chatResult))
                {
                    realtimeObserver?.OnChatResult(chatResult);
                }

                break;
            case RealtimeMessageType.PartyState:
                Decode<RealtimePartyState>(packet, "invalid_party_state", RealtimeProtocol.TryDecodePartyState, out _);
                break;
            case RealtimeMessageType.PartyInvitation:
                Decode<RealtimePartyInvitation>(packet, "invalid_party_invitation", RealtimeProtocol.TryDecodePartyInvitation, out _);
                break;
            case RealtimeMessageType.PartyLootRoll:
                Decode<RealtimePartyLootRoll>(packet, "invalid_party_loot_roll", RealtimeProtocol.TryDecodePartyLootRoll, out _);
                break;
            case RealtimeMessageType.PartyNotice:
                Decode<RealtimePartyNotice>(packet, "invalid_party_notice", RealtimeProtocol.TryDecodePartyNotice, out _);
                break;
            case RealtimeMessageType.QuestIntentResult:
                Decode<RealtimeQuestIntentResult>(packet, "invalid_quest_intent_result", RealtimeProtocol.TryDecodeQuestIntentResult, out _);
                break;
            case RealtimeMessageType.QuestLogChanged:
                Decode<RealtimeQuestLogChanged>(packet, "invalid_quest_log_change", RealtimeProtocol.TryDecodeQuestLogChanged, out _);
                break;
            case RealtimeMessageType.QuestDropInCorpse:
                Decode<RealtimeQuestDropInCorpse>(packet, "invalid_quest_drop", RealtimeProtocol.TryDecodeQuestDropInCorpse, out _);
                break;
            case RealtimeMessageType.OwnerProgressionChanged:
                if (Decode<RealtimeOwnerProgressionChanged>(packet, "invalid_owner_progression", RealtimeProtocol.TryDecodeOwnerProgressionChanged, out var progression))
                {
                    world?.ApplyProgression(progression);
                }

                break;
            case RealtimeMessageType.EntityLeveledUp:
                Decode<RealtimeEntityLeveledUp>(packet, "invalid_entity_leveled_up", RealtimeProtocol.TryDecodeEntityLeveledUp, out _);
                break;
            case RealtimeMessageType.OwnerCharacterStats:
                Decode<RealtimeOwnerCharacterStats>(packet, "invalid_owner_character_stats", RealtimeProtocol.TryDecodeOwnerCharacterStats, out _);
                break;
            case RealtimeMessageType.OwnerPlaceTransition:
                // The snapshots after it carry the bot's new position.
                Decode<RealtimeOwnerPlaceTransition>(packet, "invalid_owner_place_transition", RealtimeProtocol.TryDecodeOwnerPlaceTransition, out _);
                break;
            case RealtimeMessageType.GameServiceAvailabilityChanged:
                if (Decode<bool>(packet, "invalid_game_service_availability", RealtimeProtocol.TryDecodeGameServiceAvailabilityChanged, out var available))
                {
                    realtimeObserver?.OnGameServiceAvailability(available);
                }

                break;
            case RealtimeMessageType.WorldInteractionOpened:
                if (Decode<RealtimeWorldInteractionOpened>(packet, "invalid_world_interaction_opened", RealtimeProtocol.TryDecodeWorldInteractionOpened, out var interactionOpened))
                {
                    world?.ApplyWorldInteractionOpened(interactionOpened);
                    realtimeObserver?.OnWorldInteractionOpened(interactionOpened);
                }

                break;
            case RealtimeMessageType.WorldInteractionResult:
                if (Decode<RealtimeWorldInteractionResult>(packet, "invalid_world_interaction_result", RealtimeProtocol.TryDecodeWorldInteractionResult, out var interactionResult))
                {
                    world?.ApplyWorldInteractionResult(interactionResult);
                    realtimeObserver?.OnWorldInteractionResult(interactionResult);
                }

                break;
            case RealtimeMessageType.WorldInteractionClosed:
                if (Decode<RealtimeWorldInteractionClosed>(packet, "invalid_world_interaction_closed", RealtimeProtocol.TryDecodeWorldInteractionClosed, out var interactionClosed))
                {
                    world?.ApplyWorldInteractionClosed(interactionClosed);
                }

                break;
            case RealtimeMessageType.GatheringState:
                if (Decode<RealtimeGatheringState>(packet, "invalid_gathering_state", RealtimeProtocol.TryDecodeGatheringState, out var gathering))
                {
                    world?.ApplyGatheringState(gathering);
                    realtimeObserver?.OnGatheringState(gathering);
                }

                break;
            case RealtimeMessageType.CombatIntentResult:
                if (Decode<RealtimeCombatIntentResult>(packet, "invalid_combat_intent_result", RealtimeProtocol.TryDecodeCombatIntentResult, out var combatResult))
                {
                    realtimeObserver?.OnCombatIntentResult(combatResult);
                }

                break;
            case RealtimeMessageType.CombatantState:
                if (Decode<RealtimeCombatantState>(packet, "invalid_combatant_state", RealtimeProtocol.TryDecodeCombatantState, out var combatantState))
                {
                    world?.ApplyCombatantState(combatantState);
                }

                break;
            case RealtimeMessageType.CombatEventBatch:
                if (Decode<RealtimeCombatEventBatch>(packet, "invalid_combat_event_batch", RealtimeProtocol.TryDecodeCombatEventBatch, out var combatEvents))
                {
                    world?.ApplyCombatEvents(combatEvents);
                }

                break;
            case RealtimeMessageType.OwnerCombatState:
                if (Decode<RealtimeOwnerCombatState>(packet, "invalid_owner_combat_state", RealtimeProtocol.TryDecodeOwnerCombatState, out var ownerCombat))
                {
                    ObserveOwnerLife(ownerCombat);
                    world?.ApplyOwnerCombatState(ownerCombat);
                }

                break;
            case RealtimeMessageType.AbilityIntentResult:
                if (Decode<RealtimeAbilityIntentResult>(packet, "invalid_ability_intent_result", RealtimeProtocol.TryDecodeAbilityIntentResult, out var abilityResult))
                {
                    realtimeObserver?.OnAbilityIntentResult(abilityResult);
                }

                break;
            case RealtimeMessageType.OwnerAbilityState:
                if (Decode<RealtimeOwnerAbilityState>(packet, "invalid_owner_ability_state", RealtimeProtocol.TryDecodeOwnerAbilityState, out var abilityState))
                {
                    world?.ApplyAbilityState(abilityState);
                }

                break;
            case RealtimeMessageType.AbilityBarIntentResult:
                Decode<RealtimeAbilityBarIntentResult>(packet, "invalid_ability_bar_intent_result", RealtimeProtocol.TryDecodeAbilityBarIntentResult, out _);
                break;
            case RealtimeMessageType.OwnerAbilityBar:
                if (Decode<RealtimeOwnerAbilityBar>(packet, "invalid_owner_ability_bar", RealtimeProtocol.TryDecodeOwnerAbilityBar, out var abilityBar))
                {
                    world?.ApplyAbilityBar(abilityBar);
                }

                break;
            case RealtimeMessageType.ActionBarIntentResult:
                Decode<RealtimeActionBarIntentResult>(packet, "invalid_action_bar_intent_result", RealtimeProtocol.TryDecodeActionBarIntentResult, out _);
                break;
            case RealtimeMessageType.OwnerActionBar:
                if (Decode<RealtimeOwnerActionBar>(packet, "invalid_owner_action_bar", RealtimeProtocol.TryDecodeOwnerActionBar, out var actionBar))
                {
                    world?.ApplyActionBar(actionBar);
                }

                break;
            default:
                Fail(
                    "unexpected_message",
                    $"SimulationWorker sent message type {messageType}, which the simulation bot does not handle.");
                break;
        }
    }

    private delegate bool Decoder<T>(byte[] packet, out T value, out string error);

    private bool Decode<T>(byte[] packet, string code, Decoder<T> decode, out T value)
    {
        if (decode(packet, out value, out var error))
        {
            return true;
        }

        Fail(code, error);
        return false;
    }

    private void HandleJoinAccepted(byte[] packet, long nowTimestamp)
    {
        if (State != SimulationBotClientState.Joining)
        {
            Fail("invalid_join_acceptance", "Join acceptance arrived outside a pending join.");
            return;
        }

        if (!RealtimeProtocol.TryDecodeJoinAccepted(packet, out var session, out var error))
        {
            Fail("invalid_join_acceptance", error);
            return;
        }

        if (!Guid.TryParse(session.AccountId, out var accountId)
            || accountId != identity.AccountId
            || !Guid.TryParse(session.CharacterId, out var characterId)
            || characterId != identity.CharacterId
            || !string.Equals(session.CharacterName, identity.CharacterName, StringComparison.Ordinal)
            || !string.Equals(session.ShardId, identity.ShardId, StringComparison.Ordinal)
            || !string.Equals(session.WorldId, identity.WorldId, StringComparison.Ordinal))
        {
            Fail(
                "join_identity_mismatch",
                "Join acceptance does not match the issued simulation bot identity and assignment.");
            return;
        }

        joinedSession = session;
        remoteCadence.SetOwnEntity(session.ControlledEntityId);
        latestPosition = new SimulationBotPosition(
            session.InitialPlayerState.PositionX,
            session.InitialPlayerState.PositionY,
            session.InitialPlayerState.PositionZ);
        confirmedPathId = 0;
        State = SimulationBotClientState.Joined;
        joinLatencyMs = ElapsedMilliseconds(startedTimestamp, nowTimestamp);
        nextInputTimestamp = nowTimestamp;
        world?.ApplyJoin(session);
        realtimeObserver?.OnJoined(session);
    }

    private void HandleJoinRejected(byte[] packet)
    {
        if (RealtimeProtocol.TryDecodeJoinRejected(packet, out var rejection, out var error))
        {
            Fail(rejection.Code, rejection.Message);
            return;
        }

        Fail("invalid_join_rejection", error);
    }

    private void HandleLeaveAccepted(byte[] packet)
    {
        if (State != SimulationBotClientState.Leaving)
        {
            Fail("invalid_leave_acceptance", "Leave acceptance arrived without a pending leave.");
            return;
        }

        if (!RealtimeProtocol.TryDecodeLeaveAccepted(packet, out var seconds, out var error))
        {
            Fail("invalid_leave_acceptance", error);
            return;
        }

        bodySeconds = seconds;
        State = SimulationBotClientState.Completed;
    }

    private void HandleLeaveRejected(byte[] packet)
    {
        if (RealtimeProtocol.TryDecodeLeaveRejected(packet, out var rejection, out var error))
        {
            Fail(rejection.Code, rejection.Message);
            return;
        }

        Fail("invalid_leave_rejection", error);
    }

    private void HandleServerDisconnect(byte[] packet)
    {
        if (RealtimeProtocol.TryDecodeServerDisconnect(packet, out var reason, out var error))
        {
            Fail(reason.Code, reason.Message);
            return;
        }

        Fail("invalid_server_disconnect", error);
    }

    private void HandleOwnerSnapshot(RealtimeOwnerSimulationSnapshot snapshot, long nowTimestamp)
    {
        snapshotsReceived++;
        var isNewest = true;
        if (!hasSnapshotSequence)
        {
            hasSnapshotSequence = true;
            lastSnapshotSequence = snapshot.SnapshotSequence;
        }
        else if (snapshot.SnapshotSequence > lastSnapshotSequence)
        {
            if (snapshot.SnapshotSequence > lastSnapshotSequence + 1)
            {
                estimatedMissingSnapshots += snapshot.SnapshotSequence - lastSnapshotSequence - 1;
            }

            lastSnapshotSequence = snapshot.SnapshotSequence;
        }
        else
        {
            isNewest = false;
        }

        // A reordered older snapshot must not move the bot back or unconfirm its path.
        if (isNewest)
        {
            latestServerTick = snapshot.ServerTick;
            latestPosition = new SimulationBotPosition(
                snapshot.State.PositionX,
                snapshot.State.PositionY,
                snapshot.State.PositionZ);
            confirmedPathId = snapshot.PathProgress.PathId;
            world?.ApplyOwnerSnapshot(snapshot);
        }

        AcknowledgeInputs(snapshot.LastProcessedInputSequence, nowTimestamp);
    }

    // The worker drops the inputs of a dead character until it respawns, so their
    // acknowledgement waits for the respawn. Those inputs, and the ones still unacknowledged
    // when the death arrives, measure the death and not the input path, so they are not
    // measured.
    private void ObserveOwnerLife(RealtimeOwnerCombatState state)
    {
        if (state.StateRevision < ownerCombatRevision)
        {
            return;
        }

        ownerCombatRevision = state.StateRevision;
        var dead = state.LifeState == RealtimeCombatLifeState.Dead;
        if (dead && !ownerDead)
        {
            for (var index = 0; index < pendingInputs.Count; index++)
            {
                pendingInputs[index] = pendingInputs[index] with { Measured = false };
            }
        }

        ownerDead = dead;
    }

    private void SendDueInputs(long nowTimestamp)
    {
        if (joinedSession is null)
        {
            return;
        }

        var intervalTicks = DurationToTimestampTicks(
            TimeSpan.FromSeconds(1d / joinedSession.MovementSettings.TickRateHz));
        var sentThisUpdate = 0;
        while (nowTimestamp >= nextInputTimestamp && sentThisUpdate < MaximumInputsPerUpdate)
        {
            unchecked
            {
                nextInputSequence++;
                clientTick++;
            }

            var path = inputSource.SelectPath(clientTick, joinedSession, latestPosition);
            var command = new RealtimeMovementInput(
                nextInputSequence,
                clientTick,
                path?.PathId ?? 0);
            pendingInputs.Add(new PendingInput(command, nowTimestamp, !ownerDead));
            if (pendingInputs.Count > MaximumTrackedUnacknowledgedInputs)
            {
                pendingInputs.RemoveAt(0);
                unacknowledgedInputsDropped++;
            }

            var batchCount = Math.Min(RealtimeProtocol.MaximumInputBatchSize, pendingInputs.Count);
            var batch = new RealtimeMovementInput[batchCount];
            for (var index = 0; index < batchCount; index++)
            {
                batch[index] = pendingInputs[pendingInputs.Count - batchCount + index].Command;
            }

            // The path travels with every batch until an owner snapshot confirms it.
            Send(
                RealtimeMessageType.MovementInputBatch,
                RealtimeProtocol.EncodeMovementInputBatch(new RealtimeMovementInputBatch(
                    batch,
                    path is not null && path.PathId != confirmedPathId ? path : null)));
            nextInputTimestamp += intervalTicks;
            sentThisUpdate++;
        }

        // A bot that fell far behind skips the missed inputs instead of bursting them.
        if (sentThisUpdate == MaximumInputsPerUpdate && nowTimestamp >= nextInputTimestamp)
        {
            nextInputTimestamp = nowTimestamp + intervalTicks;
        }
    }

    private void AcknowledgeInputs(uint acknowledgedSequence, long nowTimestamp)
    {
        var removeCount = 0;
        foreach (var pending in pendingInputs)
        {
            if (pending.Command.InputSequence > acknowledgedSequence)
            {
                break;
            }

            if (pending.Measured)
            {
                inputAcknowledged?.Invoke(ElapsedMilliseconds(pending.SentTimestamp, nowTimestamp));
            }

            removeCount++;
        }

        if (removeCount > 0)
        {
            pendingInputs.RemoveRange(0, removeCount);
        }
    }

    private bool SendJoined(RealtimeMessageType messageType, byte[] packet)
    {
        if (State != SimulationBotClientState.Joined || joinedSession is null)
        {
            return false;
        }

        Send(messageType, packet);
        return true;
    }

    // Every message leaves on the channel and with the delivery that the protocol names.
    private void Send(RealtimeMessageType messageType, byte[] packet)
    {
        if (transport is null || !RealtimeProtocol.TryGetDescriptor(messageType, out var descriptor))
        {
            throw new InvalidOperationException($"The simulation bot cannot send {messageType} now.");
        }

        transport.Send(packet, descriptor.Channel, descriptor.Delivery);
        packetsSent++;
        bytesSent += packet.Length;
    }

    private static double ElapsedMilliseconds(long startTimestamp, long endTimestamp)
    {
        return Math.Max(0, endTimestamp - startTimestamp) * 1000d / Stopwatch.Frequency;
    }

    private static long AddDuration(long timestamp, TimeSpan duration)
    {
        return timestamp + DurationToTimestampTicks(duration);
    }

    private static long DurationToTimestampTicks(TimeSpan duration)
    {
        return (long)Math.Ceiling(duration.TotalSeconds * Stopwatch.Frequency);
    }

    private sealed record PendingInput(
        RealtimeMovementInput Command,
        long SentTimestamp,
        bool Measured);
}
