namespace Mmorpg.GameService.Accounts.Contracts;

// What the directory asks a group about its Shards.
public interface IGroupShards
{
    // The ids of the Shards whose worker answers, in order.
    Task<IReadOnlyList<string>> ReadOnlineIdsAsync(CancellationToken cancellationToken);
}
