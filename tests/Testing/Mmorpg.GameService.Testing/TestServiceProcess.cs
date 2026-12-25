using System.Net;
using System.Net.Sockets;
using Microsoft.AspNetCore.Builder;
using Mmorpg.GameService.Platform.Hosting;

namespace Mmorpg.GameService.Testing;

// A service as its Program.cs builds it, on a loopback port that it keeps when it stops and starts
// again, so the other services find it where it was. Its commands need no start.
internal abstract class TestServiceProcess : IAsyncDisposable
{
    private readonly Func<int, WebApplication> build;
    private WebApplication application;

    protected TestServiceProcess(Uri address, Func<int, WebApplication> build)
    {
        this.build = build;
        Address = address;
        application = build(address.Port);
    }

    public Uri Address { get; }

    public IServiceProvider Services => application.Services;

    // A loopback address that nothing listens at. The port is below those that Linux and Windows give
    // to outgoing connections, so no connection takes it before the service starts or while it is
    // stopped.
    public static Uri FreeAddress()
    {
        for (var attempt = 0; ; attempt++)
        {
            var port = Random.Shared.Next(20_000, 32_000);
            try
            {
                using var listener = new TcpListener(IPAddress.Loopback, port);
                listener.Start();
                return new Uri($"http://127.0.0.1:{port}");
            }
            catch (SocketException) when (attempt < 100)
            {
                // Something has this port, so another one is tried.
            }
        }
    }

    // As Program.cs starts it, with its background services.
    public async Task StartAsync()
    {
        await application.PrepareDatabaseAsync(TestContext.Current.CancellationToken);
        await application.StartAsync(TestContext.Current.CancellationToken);
    }

    // The next start is a new process with the same settings.
    public async Task StopAsync()
    {
        await application.StopAsync(TestContext.Current.CancellationToken);
        await application.DisposeAsync();
        application = build(Address.Port);
    }

    public virtual ValueTask DisposeAsync()
    {
        return application.DisposeAsync();
    }
}
