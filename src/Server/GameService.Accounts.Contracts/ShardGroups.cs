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
    // The Shards of the group. The only group has no list: it answers for every id, also for one
    // that does not exist.
    public IReadOnlyCollection<string>? ShardIds { get; init; }

    // How long a worker of the group can go on without it, so nobody plays there any more once the
    // group has been gone for longer.
    public required TimeSpan SessionLease { get; init; }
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

        if (all.Count > 1 && all.Any(group => group.ShardIds is null))
        {
            throw new ArgumentException("Several Shard Groups need a list of their Shards each.", nameof(all));
        }

        All = all;
    }

    public IReadOnlyList<ShardGroup> All { get; }

    public ShardGroup? Find(string groupId)
    {
        return All.FirstOrDefault(group => string.Equals(group.Id, groupId, StringComparison.Ordinal));
    }

    public ShardGroup? FindOfShard(string shardId)
    {
        return All.FirstOrDefault(group => group.ShardIds?.Contains(shardId, StringComparer.Ordinal) ?? true);
    }
}

// The other service did not answer, so nobody knows whether it did what it was asked. A call to a
// service in the same process never throws it.
public sealed class ShardGroupUnavailableException : Exception
{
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
