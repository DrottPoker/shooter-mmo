namespace Mmorpg.Server.Common.Social;

// Only exchanged between services. The socket protocol has no account or session ids.
public sealed record SocialAccount(
    Guid SessionId,
    Guid AccountId,
    string[] Names,
    string? Character,
    string? Shard,
    DateTime? ChatMutedUntil,
    long Generation)
{
    public string? ShardId { get; init; }
    public Guid[] CharacterIds { get; init; } = [];

    // Npgsql describes array columns as System.Array. Let Dapper set the typed properties.
    private SocialAccount() : this(default, default, [], null, null, null, 0) { }
}

public sealed record SocialTicket(string Ticket);
public sealed record SocialSessions(Guid[] Sessions);
public sealed record CharacterLookup(string Name);
public sealed record SocialCharacter(Guid AccountId, string Name);
public sealed record BlockFilter(Guid AccountId, long Revision, Guid[] Accounts)
{
    private BlockFilter() : this(default, 0, []) { }
}
