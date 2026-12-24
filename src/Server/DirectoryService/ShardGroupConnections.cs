using Mmorpg.DirectoryService.Config;
using Mmorpg.GameService.Accounts.Calls;
using Mmorpg.GameService.Accounts.Contracts;
using Mmorpg.Server.Common.Networking;

namespace Mmorpg.DirectoryService;

// The way to every Shard Group: a pool of its processes, a client on it, and the group as the
// directory calls it. The host owns the one instance, which ends the clients and pools with it.
internal sealed class ShardGroupConnections : IDisposable
{
    private readonly List<IDisposable> connections = [];

    public ShardGroupConnections(IReadOnlyList<ShardGroupSettings> groups, ILoggerFactory loggers)
    {
        ArgumentNullException.ThrowIfNull(groups);
        ArgumentNullException.ThrowIfNull(loggers);
        Groups = new ShardGroups([.. groups.Select(group => Connect(group, loggers))]);
    }

    public ShardGroups Groups { get; }

    // A client goes before the pool that it uses.
    public void Dispose()
    {
        foreach (var connection in Enumerable.Reverse(connections))
        {
            connection.Dispose();
        }
    }

    private ShardGroup Connect(ShardGroupSettings group, ILoggerFactory loggers)
    {
        var pool = new ServiceEndpointPool(
            $"ShardGroup {group.Id}", group.ServiceAddresses, loggers.CreateLogger<ServiceEndpointPool>());
        connections.Add(pool);

        // The endpoint handler replaces the origin when there are several. ServiceCaller has the
        // time limits, one for each call.
        var http = new HttpClient(new ServiceEndpointHandler(pool) { InnerHandler = pool.CreatePrimaryHandler() })
        {
            BaseAddress = group.ServiceAddresses[0],
            Timeout = Timeout.InfiniteTimeSpan
        };
        connections.Add(http);

        var client = new GroupClient(new ServiceCaller(
            http, group.Id, group.Secret, GroupClient.Unavailable, loggers.CreateLogger<ServiceCaller>()));
        return new ShardGroup(group.Id, client, client, client, client, client, client)
        {
            PublicAddress = group.PublicAddress
        };
    }
}
