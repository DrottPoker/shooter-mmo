using Mmorpg.GameProtocol;

namespace Mmorpg.Tools.SimulationBotClient;

public enum SimulationBotClientState
{
    Created,
    Connecting,
    Joining,
    Joined,
    Leaving,
    Completed,
    Failed
}

// A bot and its join ticket: the public ticket id and the transport key that came with it, from
// which the bot derives its proof and the keys of its sealed datagrams.
public sealed record SimulationBotIdentity(
    int BotIndex,
    Guid AccountId,
    Guid CharacterId,
    string CharacterName,
    Guid TicketId,
    byte[] TransportKey,
    string ShardId,
    string WorldId);

public sealed record SimulationBotConnectionOptions(
    string Host,
    int UdpPort,
    TimeSpan JoinAndLeaveTimeout);

// The bot's newest authoritative position, from the join or the latest owner snapshot.
public readonly record struct SimulationBotPosition(float X, float Y, float Z);

public interface ISimulationBotInputSource
{
    // The path to follow this tick, or null to stand. Returning the same path keeps
    // following it, and a new route needs a new path id.
    RealtimeMovementPath? SelectPath(
        uint clientTick,
        RealtimeJoinAccepted joinedSession,
        SimulationBotPosition position);
}

// Sends one encoded message on the channel and with the delivery its protocol descriptor names.
public interface ISimulationBotTransport
{
    void Send(byte[] packet, byte channel, RealtimeDelivery delivery);
}

public interface ISimulationBotRealtimeObserver
{
    void OnJoined(RealtimeJoinAccepted session);

    void OnItemOperationResult(RealtimeItemOperationResult result);

    void OnCorpsePresence(RealtimeCorpsePresenceSnapshotChunk chunk);

    void OnCorpseInteractionResult(RealtimeCorpseInteractionResult result);

    void OnCorpseViewState(RealtimeCorpseViewStateChunk chunk);

    void OnCorpseViewClosed(RealtimeCorpseViewClosed closed);

    // The results of the playing intents. A bot that sends none needs none of them.
    void OnAbilityIntentResult(RealtimeAbilityIntentResult result)
    {
    }

    void OnCombatIntentResult(RealtimeCombatIntentResult result)
    {
    }

    void OnWorldInteractionOpened(RealtimeWorldInteractionOpened opened)
    {
    }

    void OnWorldInteractionResult(RealtimeWorldInteractionResult result)
    {
    }

    void OnGatheringState(RealtimeGatheringState state)
    {
    }

    void OnChatResult(RealtimeChatResult result)
    {
    }

    void OnChatMessage(RealtimeChatMessage message)
    {
    }

    void OnAdminIntentResult(RealtimeAdminIntentResult result)
    {
    }

    // The worker says whether GameService answers it; while it does not, it refuses items,
    // trade, and quests.
    void OnGameServiceAvailability(bool available)
    {
    }
}

// The counters a progress line reads while another thread polls the bot.
public readonly record struct SimulationBotProgress(
    SimulationBotClientState State,
    long SnapshotsReceived,
    long EstimatedMissingSnapshots);

// BodySeconds is how long the worker keeps the bot's body in the world after a completed leave,
// during which the bot's session stays active. RemoteCadence is set once the measurement window
// of the remote state cadence ended.
public sealed record SimulationBotClientSnapshot(
    int BotIndex,
    string CharacterName,
    SimulationBotClientState State,
    double? JoinLatencyMs,
    long PacketsSent,
    long BytesSent,
    long PacketsReceived,
    long BytesReceived,
    long SnapshotsReceived,
    long EstimatedMissingSnapshots,
    long SpawnPackets,
    long DespawnPackets,
    long UnacknowledgedInputsDropped,
    uint LatestServerTick,
    string? FailureCode,
    string? FailureMessage,
    int BodySeconds = 0,
    SimulationBotRemoteCadenceSummary? RemoteCadence = null);
