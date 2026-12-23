using Mmorpg.GameService.Characters.Contracts;
using Mmorpg.GameService.Placement.Contracts;
using Mmorpg.GameService.Platform.Http;

namespace Mmorpg.GameService.Placement;

internal sealed record ShardResponse(
    string Id,
    string DisplayName,
    string WorldId,
    string FleetId,
    string FleetDisplayName,
    string RegionCode,
    string RuleSet,
    bool IsOnline,
    int ActivePlayers,
    int Capacity);

internal sealed record SimulationEndpointResponse(
    string WorkerId,
    string RuntimeId,
    string Host,
    int UdpPort,
    int ProtocolVersion,
    string SimulationRevision,
    string CollisionRevision);

internal sealed record SimulationWorkerHeartbeatRequest(
    string? FleetId,
    string? NodeId,
    string? ShardId,
    string? WorldId,
    string? RuntimeId,
    DateTime StartedAt,
    string? Host,
    int UdpPort,
    int MaxConnections,
    int ActiveConnections,
    int ProtocolVersion,
    string? SimulationRevision,
    string? CollisionRevision,
    string? ItemCatalogRevision,
    string? QuestCatalogRevision = null,
    string? AbilityCatalogRevision = null,
    // ServiceContract.Version of the worker; a heartbeat of another version, or of none, is refused.
    int? ServiceContractVersion = null,
    int? CompatibleProtocolVersion = null)
{
    // The session changes of earlier answers that the worker has applied, by their revision.
    public SimulationSessionChangeConfirmation[]? ConfirmedSessionChanges { get; init; }
}

internal sealed record SimulationWorkerHeartbeatResponse(
    string WorkerId,
    string RuntimeId,
    string FleetId,
    string NodeId,
    string ShardId,
    string WorldId,
    string RuleSet,
    string Host,
    int UdpPort,
    int MaxConnections,
    int ActiveConnections,
    int ProtocolVersion,
    string SimulationRevision,
    string CollisionRevision,
    string ItemCatalogRevision,
    string QuestCatalogRevision,
    string AbilityCatalogRevision,
    DateTime LastHeartbeatAt,
    DateTime OnlineUntil,
    // The lease that every simulation session of this worker runtime lives on, counted from when
    // the worker sent the heartbeat, which the worker checks against its own timing settings.
    int SessionLeaseSeconds,
    // Which lease of this worker it is. It grows when a new lease begins, after the one before ran
    // out or was taken over, and then GameService has released every session of an earlier epoch.
    long SessionLeaseEpoch)
{
    // What changed for the worker's sessions and it has not confirmed, the oldest first. An answer
    // names at most SimulationSessionChangeFeed.MaximumChanges; the next ones carry the rest.
    public SimulationSessionChange[] SessionChanges { get; init; } = [];
}

internal sealed record SimulationSessionChangeConfirmation(Guid SimulationSessionId, long Revision);

// The current facts of a session that changed, and the generation of the session they are true for:
// a reconnect starts a new generation with an account session of its own. The worker confirms the
// revision once it applied the facts to that generation, and gets them again until then.
internal sealed record SimulationSessionChange(
    Guid SimulationSessionId,
    long Revision,
    long SessionGeneration,
    SimulationSessionFacts Facts);

// What a worker must know about a session and cannot see itself.
internal sealed record SimulationSessionFacts(
    // How the session's account session ended, account_session_replaced or account_session_ended,
    // or null while it is valid. The session goes on: the worker ends the connection and keeps the
    // character's body.
    string? AccountSessionEnded,
    DateTime? ChatMutedUntil,
    string? ChatMuteReason,
    long BlockRevision,
    // Null when the worker already has this revision.
    Guid[]? BlockedAccounts);

internal sealed record SimulationWorkerOfflineRequest(string? RuntimeId);

internal sealed record SimulationWorkerOfflineResponse(
    string WorkerId,
    string RuntimeId,
    DateTime OfflineAt);

// The join of a character, with the versions of the client that asks: its realtime protocol
// version and simulation revision, the content revision it resolved, and the World data.
// GameService checks the content it serves and the versions of the Shard's worker before it
// issues a ticket. A request without versions requires a client update.
internal sealed record JoinShardRequest(
    Guid CharacterId,
    int? ProtocolVersion = null,
    string? SimulationRevision = null,
    string? WorldId = null,
    string? CollisionRevision = null,
    string? ContentRevision = null);

// A join ticket: its public id, which travels over UDP in clear, and the transport key, which
// never does. The key travels only in this HTTPS response and, once the join proved it, in the
// consume response to the worker.
internal sealed record JoinShardResponse(
    ShardResponse Shard,
    SimulationEndpointResponse Endpoint,
    Guid CharacterId,
    Guid JoinTicketId,
    byte[] TransportKey,
    DateTime ExpiresAt,
    long ServerTimeUnixMilliseconds,
    bool IsReconnect);

// The worker forwards the ticket id, the client's nonce, and its proof from the join request,
// with the protocol version of the request and the worker's own identity.
internal sealed record ConsumeSimulationJoinTicketRequest(
    Guid TicketId,
    byte[]? ClientNonce,
    byte[]? Proof,
    int ProtocolVersion,
    string? WorkerId,
    string? RuntimeId,
    string? ShardId);

internal sealed record ConsumedSimulationJoinTicketResponse(
    Guid AccountId,
    Guid CharacterId,
    string CharacterName,
    string ShardId,
    string WorldId,
    string WorkerId,
    string WorkerRuntimeId,
    Guid SimulationSessionId,
    string SimulationSessionToken,
    DateTime SessionExpiresAt,
    long ItemStateRevision,
    long CarriedWeight,
    long CarryCapacity,
    bool IsReconnect)
{
    public bool IsSyntheticBot { get; init; }

    public DateTime? AccountCreatedAt { get; init; }

    public long BlockRevision { get; init; }

    public Guid[]? BlockedAccounts { get; init; }

    public DateTime? ChatMutedUntil { get; init; }

    public string? ChatMuteReason { get; init; }

    // The lease of the worker that the session lives on; null for a development bot, whose session
    // GameService keeps in memory while the session comparison names it.
    public long? SessionLeaseEpoch { get; init; }

    // How many times GameService issued the session's token: it grows with every reconnect's
    // consumption of a ticket, which rotates the token, so of two joins of one session the one with
    // the higher number consumed last, whatever order their answers arrive in. 0 when GameService
    // gives none, as for a development bot, and then the join is not ordered.
    public long SessionGeneration { get; init; }

    // What the character has equipped at ItemStateRevision.
    public IReadOnlyList<SimulationEquippedItem> Equipment { get; init; } = [];

    // How the character looks; null for a development bot, which the worker dresses itself.
    public SimulationAppearance? Appearance { get; init; }

    // The character's stored ability bar, or null when it never stored one, as for a new character
    // or a development bot; the worker then gives it the default bar.
    public SimulationAbilityBar? AbilityBar { get; init; }

    // The character's stored action bar, or null when it never stored one, as for a new character
    // or a development bot; the worker then gives it an empty bar.
    public SimulationActionBar? ActionBar { get; init; }

    // The character's saved place and vitals, or null when it has none, as for a development bot.
    public SimulationSavedCharacterState? SavedState { get; init; }

    // The character's level and experience at the consume; null for a development bot.
    public SimulationProgression? Progression { get; init; }

    // The ticket's transport key, from which the worker derives the keys of the sealed datagrams.
    public byte[] TransportKey { get; init; } = [];
}

// A character's saved place and vitals: the World and its collision revision when the state was
// saved, the position and facing as the simulation's floats, and health and mana.
internal sealed record SimulationSavedCharacterState(
    string WorldId,
    string CollisionRevision,
    float PositionX,
    float PositionY,
    float PositionZ,
    float YawDegrees,
    int Health,
    int Mana)
{
    public static SimulationSavedCharacterState From(CharacterSimulationState state) => new(
        state.WorldId,
        state.CollisionRevision,
        state.PositionX,
        state.PositionY,
        state.PositionZ,
        state.YawDegrees,
        state.Health,
        state.Mana);
}

// A character's level, the experience it gathered inside that level, what the level needs, and
// the highest Mob level that gives it no experience: int.MaxValue at the highest level, where no
// Mob gives any.
internal sealed record SimulationProgression(
    int Level,
    long Experience,
    long ExperienceToNextLevel,
    int HighestMobLevelWithoutExperience)
{
    public static SimulationProgression From(CharacterProgressionSnapshot snapshot) => new(
        snapshot.Level,
        snapshot.Experience,
        snapshot.ExperienceToNextLevel,
        snapshot.HighestMobLevelWithoutExperience);
}

// A character's place and vitals as the worker sends them, numbered within its simulation
// session.
internal sealed record SimulationCharacterStateRequest(
    long Sequence,
    float PositionX,
    float PositionY,
    float PositionZ,
    float YawDegrees,
    int Health,
    int Mana);

// The release of a session, with the final state of its character when the worker has one.
internal sealed record SimulationSessionReleaseRequest(
    string? WorkerRuntimeId,
    string? SessionToken,
    SimulationCharacterStateRequest? FinalState = null)
{
    public SimulationSessionCredentialRequest Credentials => new(WorkerRuntimeId, SessionToken);
}

// One character state of a checkpoint: the simulation session that has it, the sequence within
// that session, and the state.
internal sealed record SimulationCharacterCheckpointEntry(
    Guid SimulationSessionId,
    long Sequence,
    float PositionX,
    float PositionY,
    float PositionZ,
    float YawDegrees,
    int Health,
    int Mana)
{
    public SimulationCharacterStateRequest State => new(
        Sequence,
        PositionX,
        PositionY,
        PositionZ,
        YawDegrees,
        Health,
        Mana);
}

// The character states of one worker runtime's sessions that changed since its last checkpoint.
internal sealed record SimulationCharacterCheckpointRequest(
    string? RuntimeId,
    SimulationCharacterCheckpointEntry[]? States);

// How many states a checkpoint saved, and how many it skipped because their session was not the
// character's active session on the worker runtime or a newer state of that session was stored.
internal sealed record SimulationCharacterCheckpointResponse(int Accepted, int Skipped);

// A character's look as the worker sends it to every client: its body model, the choices of its
// look, and whether it lowered its headwear.
internal sealed record SimulationAppearance(string BodyModel, SimulationAppearanceChoice[] Choices, bool HeadwearLowered)
{
    public static SimulationAppearance From(CharacterAppearanceState state) => new(
        state.BodyModel,
        state.Choices.Select(choice => new SimulationAppearanceChoice(choice.Kind, choice.Slot, choice.Option)).ToArray(),
        state.HeadwearLowered);
}

internal sealed record SimulationAppearanceChoice(string Kind, string Slot, string Option);

// A change of the look of a session's character: lowering or raising its headwear, or in
// Development another body model and look.
internal sealed record SimulationAppearanceChangeRequest(
    string? WorkerRuntimeId,
    string? SessionToken,
    string? Change,
    bool? HeadwearLowered,
    string? BodyModel,
    SimulationAppearanceChoice[]? Choices);

// A character's ability bar: its slots in order, each an ability id or null for an empty slot.
internal sealed record SimulationAbilityBar(string?[] Slots)
{
    public static SimulationAbilityBar From(CharacterAbilityBarState state) => new(state.Slots.ToArray());
}

// The whole new ability bar of a session's character, whose abilities the worker checked against
// its ability catalog.
internal sealed record SimulationAbilityBarChangeRequest(
    string? WorkerRuntimeId,
    string? SessionToken,
    string?[]? Slots);

// A character's action bar: its slots in order, each an item definition id or null for an empty
// slot.
internal sealed record SimulationActionBar(string?[] Slots)
{
    public static SimulationActionBar From(CharacterActionBarState state) => new(state.Slots.ToArray());
}

// The whole new action bar of a session's character, whose items the worker found to be
// consumables of its ability catalog.
internal sealed record SimulationActionBarChangeRequest(
    string? WorkerRuntimeId,
    string? SessionToken,
    string?[]? Slots);

internal sealed record SimulationSessionCredentialRequest(
    string? WorkerRuntimeId,
    string? SessionToken);

// The complete list of the simulation sessions that a worker runtime holds, with what it knows
// about each.
internal sealed record SimulationSessionComparisonRequest(
    string? RuntimeId,
    SimulationSessionComparisonEntry[]? Sessions);

// A session with the token that proves it, as the release proves it.
internal sealed record SimulationSessionComparisonEntry(Guid SimulationSessionId, string? SessionToken)
{
    public long ItemStateRevision { get; init; }

    public long BlockRevision { get; init; }

    public DateTime? ChatMutedUntil { get; init; }

    public bool AccountSessionEnded { get; init; }
}

// The sessions of the list that the worker must change. It names no session that agrees.
internal sealed record SimulationSessionComparisonResponse(SimulationSessionDifference[] Differences);

// Error is invalid_simulation_session for a session that is released, not live, not the worker
// runtime's, or proved by another token. Otherwise Facts and ItemState hold what differs.
internal sealed record SimulationSessionDifference(Guid SimulationSessionId)
{
    public ErrorResponse? Error { get; init; }

    public SimulationSessionFacts? Facts { get; init; }

    public SimulationSessionItemState? ItemState { get; init; }
}

// The carry state of a session's character and what it has equipped at that revision.
internal sealed record SimulationSessionItemState(
    long ItemStateRevision,
    long CarriedWeight,
    long CarryCapacity,
    IReadOnlyList<SimulationEquippedItem> Equipment);

internal sealed record SimulationSessionLeaseResponse(
    Guid SimulationSessionId,
    Guid CharacterId,
    string ShardId,
    string WorkerId,
    string WorkerRuntimeId,
    DateTime ExpiresAt,
    long ItemStateRevision,
    long CarriedWeight,
    long CarryCapacity,
    bool Released)
{
    // What the character has equipped at ItemStateRevision.
    public IReadOnlyList<SimulationEquippedItem> Equipment { get; init; } = [];

    // Whether a release stored the final state it carried.
    public bool FinalStateSaved { get; init; }
}
