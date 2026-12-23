using Microsoft.Extensions.Logging.Abstractions;
using Mmorpg.Server.Common.Networking;

namespace Mmorpg.Tools.StackStressGenerator;

// The HTTP client of all players of a run, who reach GameService through the proxy: a call goes to
// a process that answers, and only what the proxy sends again is sent again.
public sealed class StressPlayersClient : IDisposable
{
    private readonly ServiceEndpointPool pool;

    public StressPlayersClient(StressGeneratorOptions options)
    {
        ArgumentNullException.ThrowIfNull(options);
        pool = new ServiceEndpointPool("GameService", options.GameServiceAddresses, NullLogger<ServiceEndpointPool>.Instance);
        Http = new HttpClient(new StressProxyRepeatRuleHandler
        {
            InnerHandler = new ServiceEndpointHandler(pool) { InnerHandler = pool.CreatePrimaryHandler() }
        })
        {
            BaseAddress = options.AuthorityUrl,
            Timeout = options.HttpTimeout
        };
    }

    public HttpClient Http { get; }

    public long CallsNotConnected => pool.CallsNotConnected;

    public long CallsRepeated => pool.CallsRepeated;

    public void Dispose()
    {
        Http.Dispose();
        pool.Dispose();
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
