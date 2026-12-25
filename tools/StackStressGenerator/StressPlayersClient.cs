using Microsoft.Extensions.Logging.Abstractions;
using Mmorpg.Server.Common.Networking;

namespace Mmorpg.Tools.StackStressGenerator;

// The HTTP clients of all players of a run. They log in at the directory and reach the Shard Group
// through the proxy: a call goes to a process that answers, and only what the proxy sends again is
// sent again.
public sealed class StressPlayersClient : IDisposable
{
    private readonly ServiceEndpointPool directoryPool;
    private readonly ServiceEndpointPool pool;
    private readonly ServiceEndpointPool? secondGroupPool;

    public StressPlayersClient(StressGeneratorOptions options)
    {
        ArgumentNullException.ThrowIfNull(options);
        directoryPool = CreatePool("DirectoryService", [options.DirectoryServiceUrl]);
        pool = CreatePool("GameService", options.GameServiceAddresses);
        DirectoryHttp = CreateClient(directoryPool, options.DirectoryServiceUrl, options.HttpTimeout);
        GroupHttp = CreateClient(pool, options.AuthorityUrl, options.HttpTimeout);
        if (options.SecondGroup is { } secondGroup)
        {
            secondGroupPool = CreatePool("GameService", [secondGroup.GameServiceUrl]);
            SecondGroupHttp = CreateClient(secondGroupPool, secondGroup.GameServiceUrl, options.HttpTimeout);
        }
    }

    public HttpClient DirectoryHttp { get; }

    public HttpClient GroupHttp { get; }

    // Null in a run with one group.
    public HttpClient? SecondGroupHttp { get; }

    // Of the calls to GameService, the only service that a run stops.
    public long CallsNotConnected => pool.CallsNotConnected + (secondGroupPool?.CallsNotConnected ?? 0);

    public long CallsRepeated => pool.CallsRepeated + (secondGroupPool?.CallsRepeated ?? 0);

    public void Dispose()
    {
        DirectoryHttp.Dispose();
        GroupHttp.Dispose();
        directoryPool.Dispose();
        pool.Dispose();
        SecondGroupHttp?.Dispose();
        secondGroupPool?.Dispose();
    }

    private static ServiceEndpointPool CreatePool(string service, IReadOnlyList<Uri> addresses)
    {
        return new ServiceEndpointPool(service, addresses, NullLogger<ServiceEndpointPool>.Instance);
    }

    private static HttpClient CreateClient(ServiceEndpointPool pool, Uri address, TimeSpan timeout)
    {
        return new HttpClient(new StressProxyRepeatRuleHandler
        {
            InnerHandler = new ServiceEndpointHandler(pool) { InnerHandler = pool.CreatePrimaryHandler() }
        })
        {
            BaseAddress = address,
            Timeout = timeout
        };
    }
}

// The proxy knows a request only by its method, so it sends a cut off GET again and nothing else,
// as deploy/Caddyfile says.
public sealed class StressProxyRepeatRuleHandler : DelegatingHandler
{
    protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        request.SetRepeatRule(request.Method == HttpMethod.Get ? RepeatRule.Read : RepeatRule.Never);
        return base.SendAsync(request, cancellationToken);
    }
}
