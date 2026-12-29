using System.Collections.Concurrent;
using System.Net;
using System.Net.Sockets;

namespace Mmorpg.Testing;

// Ports for services that a test starts, whose addresses must be known before they listen.
public static class LoopbackPorts
{
    // Below the ports that Linux and Windows give to outgoing connections, so no connection takes
    // one before its service starts or while the service is stopped.
    private const int First = 20_000;
    private const int End = 32_000;

    private static readonly ConcurrentDictionary<int, bool> Taken = new();

    // A port that nothing listens at on 127.0.0.1, and that this process has not taken before.
    public static int Take()
    {
        for (var attempt = 0; ; attempt++)
        {
            var port = Random.Shared.Next(First, End);
            try
            {
                using var listener = new TcpListener(IPAddress.Loopback, port);
                listener.Start();
                if (Taken.TryAdd(port, true))
                {
                    return port;
                }
            }
            catch (SocketException) when (attempt < 100)
            {
                // Something has this port, so another one is tried.
            }
        }
    }
}
