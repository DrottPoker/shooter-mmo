using System.Net.WebSockets;
using System.Text.Json;
using System.Threading.RateLimiting;

namespace Mmorpg.SocialService;

internal sealed class SocialSocket(SocialHub hub, DirectoryGateway directory, ILogger<SocialSocket> log) : IDisposable
{
    // A client that has to wait gets its turn within the time that a handshake may take.
    private readonly ConcurrencyLimiter handshakes = new(new ConcurrencyLimiterOptions { PermitLimit = 128, QueueLimit = 10_000 });
    private readonly CancellationTokenSource closed = new();
    private volatile bool refusing;

    // A stopping process takes no connection that it would close again within seconds.
    public void Refuse() => refusing = true;
    public void CloseAll() => closed.Cancel();

    public async Task RunAsync(HttpContext context)
    {
        if (!context.WebSockets.IsWebSocketRequest || context.Request.QueryString.HasValue)
        {
            context.Response.StatusCode = StatusCodes.Status400BadRequest;
            return;
        }

        if (refusing)
        {
            context.Response.StatusCode = StatusCodes.Status503ServiceUnavailable;
            return;
        }

        using var lifetime = CancellationTokenSource.CreateLinkedTokenSource(context.RequestAborted, closed.Token);
        lifetime.CancelAfter(TimeSpan.FromSeconds(8));
        using var slot = await TurnAsync(lifetime.Token);
        if (slot is not { IsAcquired: true })
        {
            context.Response.StatusCode = StatusCodes.Status429TooManyRequests;
            return;
        }

        using var socket = await context.WebSockets.AcceptWebSocketAsync();
        SocialPeer? peer = null;
        try
        {
            var buffer = new byte[8192];
            var hello = await ReadAsync(socket, buffer, lifetime.Token);
            if (hello is not { Action: "hello", Version: 1 or 2 or 3, Value.Length: 43 })
            {
                await socket.CloseOutputAsync(WebSocketCloseStatus.ProtocolError, "Unsupported hello", lifetime.Token);
                return;
            }

            var verified = Environment.TickCount64;
            var account = await directory.ConsumeAsync(hello.Value, lifetime.Token);
            if (account is null)
            {
                return;
            }

            peer = await hub.AttachAsync(account, verified, lifetime, hello.Version);
            if (peer is null)
            {
                return;
            }

            slot.Dispose();
            lifetime.CancelAfter(Timeout.InfiniteTimeSpan);
            var writer = WriteAsync(socket, peer, lifetime.Token);
            try
            {
                while (!lifetime.IsCancellationRequested && await ReadAsync(socket, buffer, lifetime.Token) is { } intent)
                {
                    await hub.HandleAsync(peer, intent, lifetime.Token);
                }
            }
            finally
            {
                lifetime.Cancel();
                await writer;
            }
        }
        catch (Exception error) when (error is OperationCanceledException or WebSocketException or JsonException)
        {
            // Disconnected, slow or malformed peer.
        }
        catch (Exception error)
        {
            log.LogWarning("Social connection ended ({Failure})", error.GetType().Name);
        }
        finally
        {
            if (peer is not null)
            {
                hub.Detach(peer);
            }
        }
    }

    private async Task<RateLimitLease?> TurnAsync(CancellationToken ct)
    {
        try
        {
            return await handshakes.AcquireAsync(1, ct);
        }
        catch (OperationCanceledException)
        {
            return null;
        }
    }

    private async Task WriteAsync(WebSocket socket, SocialPeer peer, CancellationToken ct)
    {
        try
        {
            while (await peer.WaitAsync(ct))
            {
                using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
                timeout.CancelAfter(TimeSpan.FromSeconds(5));
                if (hub.Send(peer, socket, timeout.Token) is { } send)
                {
                    await send;
                }
            }
        }
        finally
        {
            peer.Close();
        }
    }

    private static async Task<Intent?> ReadAsync(WebSocket socket, byte[] buffer, CancellationToken ct)
    {
        var used = 0;
        while (used < buffer.Length)
        {
            var frame = await socket.ReceiveAsync(buffer.AsMemory(used), ct);
            if (frame.MessageType != WebSocketMessageType.Text)
            {
                return null;
            }

            used += frame.Count;
            if (frame.EndOfMessage)
            {
                return JsonSerializer.Deserialize<Intent>(buffer.AsSpan(0, used), JsonSerializerOptions.Web);
            }
        }

        return null;
    }

    public void Dispose()
    {
        handshakes.Dispose();
        closed.Dispose();
    }
}
