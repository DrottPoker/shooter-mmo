namespace Mmorpg.GameService.Accounts.Contracts;

// A Shard Group as the directory reaches it. Every call on it is a call between two services: the
// caller holds no lock and no connection while it waits, and it must expect that no answer comes,
// which ShardGroupUnavailableException says.
public sealed record ShardGroup(
    string Id,
    IGroupNotes Notes,
    IGroupPlays Plays,
    IGroupCharacters Characters,
    IGroupMoves Moves,
    IGroupItems Items,
    IGroupShards Shards)
{
    // Where players reach the group's GameService: an address, or a path below the directory's own.
    // DirectoryService requires it. Null only in a test whose players reach the group directly.
    public string? PublicAddress { get; init; }
}

// The Shard Group that this service is. Exactly one instance is registered.
public sealed record OwnShardGroup(string Id);

// The Shard Groups that the directory knows. Exactly one instance is registered.
public sealed class ShardGroups
{
    // The group that every character lives in until a second one opens.
    public const string First = "group-1";

    public ShardGroups(IReadOnlyList<ShardGroup> all)
    {
        ArgumentNullException.ThrowIfNull(all);
        if (all.Count == 0 || all.DistinctBy(group => group.Id, StringComparer.Ordinal).Count() != all.Count)
        {
            throw new ArgumentException("The directory needs Shard Groups with an id each.", nameof(all));
        }

        All = all;
    }

    public IReadOnlyList<ShardGroup> All { get; }

    public ShardGroup? Find(string groupId)
    {
        return All.FirstOrDefault(group => string.Equals(group.Id, groupId, StringComparison.Ordinal));
    }
}

// The other service did not answer, so nobody knows whether it did what it was asked.
public sealed class ShardGroupUnavailableException : Exception
{
    // The group is there and failed at this one call, so its other calls may well succeed.
    public bool HasFailed { get; init; }

    public ShardGroupUnavailableException()
        : base("The Shard Group did not answer.")
    {
    }

    public ShardGroupUnavailableException(string message)
        : base(message)
    {
    }

    public ShardGroupUnavailableException(string message, Exception innerException)
        : base(message, innerException)
    {
    }
}
