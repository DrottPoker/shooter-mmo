using Mmorpg.Server.Common.Networking;

namespace Mmorpg.GameService.Accounts.Calls;

// The way to the service on the other side of the directory seam: a pool of its processes, a client
// on it, and the caller that carries the credentials of one Shard Group. Nothing connects before
// the first call. Whoever creates it ends it, and the client goes before the pool that it uses.
public sealed class ServiceConnection : IDisposable
{
    private readonly ServiceEndpointPool pool;
    private readonly HttpClient http;

    public ServiceConnection(
        string poolName,
        IReadOnlyList<Uri> serviceAddresses,
        string groupId,
        string secret,
        Func<CallFailure, Exception> unavailable,
        ILoggerFactory loggers)
    {
        ArgumentNullException.ThrowIfNull(serviceAddresses);
        ArgumentNullException.ThrowIfNull(loggers);
        pool = new ServiceEndpointPool(poolName, serviceAddresses, loggers.CreateLogger<ServiceEndpointPool>());

        // The endpoint handler replaces the origin when there are several. ServiceCaller has the
        // time limits, one for each call.
        http = new HttpClient(new ServiceEndpointHandler(pool) { InnerHandler = pool.CreatePrimaryHandler() })
        {
            BaseAddress = serviceAddresses[0],
            Timeout = Timeout.InfiniteTimeSpan
        };
        Caller = new ServiceCaller(http, groupId, secret, unavailable, loggers.CreateLogger<ServiceCaller>());
    }

    public ServiceCaller Caller { get; }

    public void Dispose()
    {
        http.Dispose();
        pool.Dispose();
    }
}
