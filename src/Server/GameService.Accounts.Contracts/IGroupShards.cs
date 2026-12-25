namespace Mmorpg.GameService.Accounts.Contracts;

// What the directory of the release before asks a group about its Shards. This one reads the reports of
// the groups instead, so the next change of the service contract removes the call.
public interface IGroupShards
{
    // The ids of the Shards whose worker answers, in order.
    Task<IReadOnlyList<string>> ReadOnlineIdsAsync(CancellationToken cancellationToken);
}
