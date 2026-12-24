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

    // The revision of the account's block filter that GameService has, or null from one that does not
    // say. A database that went back to an earlier moment can have lost a newer one.
    public long? BlockRevision { get; init; }

    // Npgsql describes array columns as System.Array. Let Dapper set the typed properties.
    private SocialAccount() : this(default, default, [], null, null, null, 0) { }
}

public sealed record SocialTicket(string Ticket);
public sealed record SocialSessions(Guid[] Sessions);

// An account whose session, place in the world, or chat mute changed. It says that something
// changed, not what: SocialService asks for the session. It confirms the revision once it has.
public sealed record SocialAccountChange(Guid AccountId, long Revision);

public sealed record SocialChangesRequest(SocialAccountChange[] Confirmed);

// The unconfirmed changes, the oldest first, at most MaximumChanges of them, and the Shards whose
// worker answers. A character in another Shard is not shown in the World.
public sealed record SocialChanges(SocialAccountChange[] Changes, string[] OnlineShards)
{
    public const int MaximumChanges = 1_000;
}

public sealed record CharacterLookup(string Name);
public sealed record SocialCharacter(Guid AccountId, string Name);
public sealed record BlockFilter(Guid AccountId, long Revision, Guid[] Accounts)
{
    private BlockFilter() : this(default, 0, []) { }
}
