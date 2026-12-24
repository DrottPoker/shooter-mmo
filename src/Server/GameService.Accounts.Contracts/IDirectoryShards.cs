namespace Mmorpg.GameService.Accounts.Contracts;

// The Shards of a group as players see them, and how long a worker of the group can go on without
// it. Nobody plays there any more once the group has been gone for longer.
public sealed record ShardGroupReport(IReadOnlyList<ShardResponse> Shards, int SessionLeaseSeconds);

// Where a group reports its Shards, so the directory can show them all without asking anyone.
// Exactly one implementation is registered.
public interface IDirectoryShards
{
    // Replaces what the group reported before. May be repeated.
    Task ReportAsync(string groupId, ShardGroupReport report, CancellationToken cancellationToken);
}
