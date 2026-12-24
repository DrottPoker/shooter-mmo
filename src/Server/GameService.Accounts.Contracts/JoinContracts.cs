namespace Mmorpg.GameService.Accounts.Contracts;

// The join of a character, with the versions of the client that asks: its realtime protocol
// version and simulation revision, the content revision it resolved, and the World data. The
// Shard's group checks the content it serves and the versions of the Shard's worker before it
// issues a ticket. A request without versions requires a client update.
public sealed record JoinShardRequest(
    Guid CharacterId,
    int? ProtocolVersion = null,
    string? SimulationRevision = null,
    string? WorldId = null,
    string? CollisionRevision = null,
    string? ContentRevision = null);

// A join ticket: its public id, which travels over UDP in clear, and the transport key, which
// never does. The key travels only in this HTTPS response and, once the join proved it, in the
// consume response to the worker.
public sealed record JoinShardResponse(
    ShardResponse Shard,
    SimulationEndpointResponse Endpoint,
    Guid CharacterId,
    Guid JoinTicketId,
    byte[] TransportKey,
    DateTime ExpiresAt,
    long ServerTimeUnixMilliseconds,
    bool IsReconnect);

public sealed record ShardResponse(
    string Id,
    string DisplayName,
    string WorldId,
    string FleetId,
    string FleetDisplayName,
    string RegionCode,
    string RuleSet,
    bool IsOnline,
    int ActivePlayers,
    int Capacity)
{
    // Where the client reaches the Shard's group. Null means the address that it already uses. The
    // directory fills it in.
    public string? GameServiceAddress { get; init; }
}

public sealed record SimulationEndpointResponse(
    string WorkerId,
    string RuntimeId,
    string Host,
    int UdpPort,
    int ProtocolVersion,
    string SimulationRevision,
    string CollisionRevision);
