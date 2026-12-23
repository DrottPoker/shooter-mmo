using Mmorpg.GameSimulation;
using Mmorpg.SimulationWorker.GameServiceApi;

namespace Mmorpg.SimulationWorker.Sessions;

public sealed record ActiveSimulationSession(
    Guid SimulationSessionId,
    string SimulationSessionToken,
    Guid AccountId,
    Guid CharacterId,
    string CharacterName,
    string ShardId,
    string WorldId,
    string WorkerId,
    string WorkerRuntimeId,
    DateTime JoinedAt,
    DateTime SessionExpiresAt,
    PlayerCarryState CarryState,
    bool IsReconnect)
{
    public bool IsSyntheticBot { get; init; }

    public SyntheticPlayerSpawn? SyntheticSpawn { get; init; }

    public DateTime? AccountCreatedAt { get; init; }

    public long BlockRevision { get; init; }

    public Guid[]? BlockedAccounts { get; init; }

    public DateTime? ChatMutedUntil { get; init; }

    public string? ChatMuteReason { get; init; }

    // The character's saved place and vitals when this session started, or null when it has none.
    public SimulationSavedCharacterState? SavedState { get; init; }

    // The character's level and experience when this session started, or null when GameService
    // gave none, as for a development bot. The join sends it to the player.
    public SimulationProgression? Progression { get; init; }

    // The order in which GameService issued the session's tokens, which grows with every rotation:
    // of two generations of one session the higher is the newer, whichever registered here first.
    // 0 when GameService gives none, as for a development bot, and then nothing is ordered.
    public long Generation { get; init; }

    // The epoch of the worker runtime's session lease that the session lives on. The store that
    // holds the session keeps that lease, which decides whether the session is current;
    // SessionExpiresAt is only what the client is told. Null for a development bot, whose lease
    // GameService keeps apart.
    public long? LeaseEpoch { get; init; }

    public static ActiveSimulationSession FromJoinTicket(ConsumedSimulationJoinTicketResponse ticket)
    {
        return new ActiveSimulationSession(
            ticket.SimulationSessionId,
            ticket.SimulationSessionToken,
            ticket.AccountId,
            ticket.CharacterId,
            ticket.CharacterName,
            ticket.ShardId,
            ticket.WorldId,
            ticket.WorkerId,
            ticket.WorkerRuntimeId,
            DateTime.UtcNow,
            ticket.SessionExpiresAt,
            new PlayerCarryState(
                ticket.ItemStateRevision,
                ticket.CarriedWeight,
                ticket.CarryCapacity),
            ticket.IsReconnect)
        {
            IsSyntheticBot = ticket.IsSyntheticBot,
            SyntheticSpawn = ticket.SyntheticSpawn,
            AccountCreatedAt = ticket.AccountCreatedAt,
            BlockRevision = ticket.BlockRevision,
            BlockedAccounts = ticket.BlockedAccounts,
            ChatMutedUntil = ticket.ChatMutedUntil,
            ChatMuteReason = ticket.ChatMuteReason,
            SavedState = ticket.SavedState,
            Progression = ticket.Progression,
            Generation = ticket.SessionGeneration,
            LeaseEpoch = ticket.SessionLeaseEpoch
        };
    }
}
