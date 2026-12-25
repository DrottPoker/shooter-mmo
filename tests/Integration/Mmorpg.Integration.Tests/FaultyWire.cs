using System.Collections.Concurrent;
using System.Net;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Logging;
using Mmorpg.GameService.Accounts.Calls;
using Mmorpg.GameService.Testing;

namespace Mmorpg.Integration.Tests;

internal enum WireFault
{
    None,
    LosesTheRequest,
    LosesTheAnswer,

    // The request arrives twice, and the caller gets the second answer.
    Repeats,

    // Every request needs a second more than it should.
    Slow,

    // The caller speaks another version of the calls.
    OtherVersion
}

// The network in front of one service: a proxy with real sockets that loses, repeats, delays or
// changes the calls between the services. Everything else passes.
internal sealed class FaultyWire : IAsyncDisposable
{
    private static readonly TimeSpan Delay = TimeSpan.FromSeconds(1);

    private readonly HttpClient toService;
    private readonly WebApplication application;
    private readonly ConcurrentQueue<string> faulted = new();

    private FaultyWire(Uri service)
    {
        toService = new HttpClient { BaseAddress = service, Timeout = Timeout.InfiniteTimeSpan };
        Address = TestServiceProcess.FreeAddress();
        var builder = WebApplication.CreateSlimBuilder();
        builder.Logging.ClearProviders();
        builder.WebHost.ConfigureKestrel(options => options.Listen(IPAddress.Loopback, Address.Port));
        application = builder.Build();
        application.Run(PassAsync);
    }

    public Uri Address { get; }

    // What happens to a call by its path, now.
    public Func<string, WireFault> Fault { get; set; } = _ => WireFault.None;

    // Runs before a call goes on to the service.
    public Func<string, Task>? OnTheWay { get; set; }

    // The paths of the calls that something happened to, in order.
    public IReadOnlyList<string> Faulted => [.. faulted];

    public static async Task<FaultyWire> StartAsync(Uri service)
    {
        var wire = new FaultyWire(service);
        await wire.application.StartAsync(TestContext.Current.CancellationToken);
        return wire;
    }

    public async ValueTask DisposeAsync()
    {
        await application.DisposeAsync();
        toService.Dispose();
    }

    private async Task PassAsync(HttpContext context)
    {
        var path = context.Request.Path.Value!;
        var isCall = path.StartsWith("/internal/", StringComparison.Ordinal);
        var fault = isCall ? Fault(path) : WireFault.None;
        if (isCall && OnTheWay is { } onTheWay)
        {
            await onTheWay(path);
        }

        if (fault != WireFault.None)
        {
            faulted.Enqueue(path);
        }

        if (fault == WireFault.LosesTheRequest)
        {
            context.Abort();
            return;
        }

        if (fault == WireFault.Slow)
        {
            await Task.Delay(Delay, context.RequestAborted);
        }

        using var body = new MemoryStream();
        await context.Request.Body.CopyToAsync(body, context.RequestAborted);
        try
        {
            if (fault == WireFault.Repeats)
            {
                using var first = await SendAsync(context.Request, body.ToArray(), fault);
            }

            using var answer = await SendAsync(context.Request, body.ToArray(), fault);
            if (fault == WireFault.LosesTheAnswer)
            {
                context.Abort();
                return;
            }

            context.Response.StatusCode = (int)answer.StatusCode;
            context.Response.ContentType = answer.Content.Headers.ContentType?.ToString();
            await answer.Content.CopyToAsync(context.Response.Body, context.RequestAborted);
        }
        catch (HttpRequestException)
        {
            // The service is gone.
            context.Abort();
        }
    }

    // The service does what it was asked also when the caller hangs up meanwhile.
    private async Task<HttpResponseMessage> SendAsync(HttpRequest request, byte[] body, WireFault fault)
    {
        using var copy = new HttpRequestMessage(new HttpMethod(request.Method), request.Path + request.QueryString);
        copy.Content = new ByteArrayContent(body);
        foreach (var (name, values) in request.Headers)
        {
            var sent = fault == WireFault.OtherVersion && name == ServiceCalls.VersionHeader ? ["999"] : values.ToArray();
            if (name is "Host" or "Content-Length" or "Transfer-Encoding" or "Connection")
            {
                continue;
            }

            if (!copy.Headers.TryAddWithoutValidation(name, sent))
            {
                copy.Content.Headers.TryAddWithoutValidation(name, sent);
            }
        }

        var answer = await toService.SendAsync(copy, CancellationToken.None);
        await answer.Content.LoadIntoBufferAsync();
        return answer;
    }
}
