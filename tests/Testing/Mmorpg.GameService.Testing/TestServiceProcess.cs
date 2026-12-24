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

    // A loopback address that nothing listens at.
    public static Uri FreeAddress()
    {
        using var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        return new Uri($"http://127.0.0.1:{((IPEndPoint)listener.LocalEndpoint).Port}");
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
