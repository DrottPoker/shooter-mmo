using System.Net;
using System.Net.Sockets;

namespace Mmorpg.SocialService.Tests;

// The line between a process and something that it needs, which a test can break.
internal sealed class TestLine : IDisposable
{
    private readonly TcpListener listener = new(IPAddress.Loopback, 0);
    private readonly HashSet<TcpClient> open = [];
    private readonly string host;
    private readonly int port;
    private bool cut;

    internal TestLine(string host, int port)
    {
        (this.host, this.port) = (host, port);
        listener.Start();
        _ = AcceptAsync();
    }

    internal int Port => ((IPEndPoint)listener.LocalEndpoint).Port;

    // Drops every connection and refuses new ones, or lets them through again.
    internal void Cut(bool value)
    {
        TcpClient[] dropped;
        lock (open)
        {
            cut = value;
            dropped = value ? [.. open] : [];
        }

        foreach (var client in dropped)
        {
            client.Dispose();
        }
    }

    private async Task AcceptAsync()
    {
        try
        {
            while (true)
            {
                _ = CarryAsync(await listener.AcceptTcpClientAsync());
            }
        }
        catch (Exception end) when (end is SocketException or ObjectDisposedException)
        {
            // The test is over.
        }
    }

    private async Task CarryAsync(TcpClient near)
    {
        using var far = new TcpClient();
        try
        {
            near.NoDelay = far.NoDelay = true;
            await far.ConnectAsync(host, port);
            lock (open)
            {
                if (cut)
                {
                    return;
                }

                open.Add(near);
                open.Add(far);
            }

            await Task.WhenAny(near.GetStream().CopyToAsync(far.GetStream()), far.GetStream().CopyToAsync(near.GetStream()));
        }
        catch (Exception end) when (end is IOException or SocketException or ObjectDisposedException or InvalidOperationException)
        {
            // Either side closed, or the test cut the line.
        }
        finally
        {
            near.Dispose();
            lock (open)
            {
                open.Remove(near);
                open.Remove(far);
            }
        }
    }

    public void Dispose()
    {
        listener.Dispose();
        Cut(true);
    }
}
