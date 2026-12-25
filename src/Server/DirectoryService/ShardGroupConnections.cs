using Mmorpg.DirectoryService.Config;
using Mmorpg.GameService.Accounts.Calls;
using Mmorpg.GameService.Accounts.Contracts;

namespace Mmorpg.DirectoryService;

// The way to every Shard Group, and the group as the directory calls it. The host owns the one
// instance, which ends the connections with it.
internal sealed class ShardGroupConnections : IDisposable
{
    private readonly List<ServiceConnection> connections = [];

    public ShardGroupConnections(IReadOnlyList<ShardGroupSettings> groups, ILoggerFactory loggers)
    {
        ArgumentNullException.ThrowIfNull(groups);
        ArgumentNullException.ThrowIfNull(loggers);
        Groups = new ShardGroups([.. groups.Select(group => Connect(group, loggers))]);
    }

    public ShardGroups Groups { get; }

    public void Dispose()
    {
        foreach (var connection in connections)
        {
            connection.Dispose();
        }
    }

    private ShardGroup Connect(ShardGroupSettings group, ILoggerFactory loggers)
    {
        var connection = new ServiceConnection(
            $"ShardGroup {group.Id}", group.ServiceAddresses, group.Id, group.Secret, GroupClient.Unavailable, loggers);
        connections.Add(connection);

        var client = new GroupClient(connection.Caller);
        return new ShardGroup(group.Id, client, client, client, client, client, client)
        {
            PublicAddress = group.PublicAddress
        };
    }
}
