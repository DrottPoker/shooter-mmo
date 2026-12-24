namespace Mmorpg.GameService.Accounts.Contracts;

// A Shard Group as the directory reaches it. Every call on it is a call between two services: the
// caller holds no lock and no connection while it waits, and it must expect that no answer comes.
public sealed record ShardGroup(string Id, IGroupNotes Notes);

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
