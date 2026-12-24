using System.Net.WebSockets;
using System.Text.Json;
using System.Threading.RateLimiting;

namespace Mmorpg.SocialService;

internal sealed class SocialSocket(SocialHub hub, DirectoryGateway directory, IHostApplicationLifetime host,
    ILogger<SocialSocket> log) : IDisposable
{
    private readonly ConcurrencyLimiter handshakes = new(new ConcurrencyLimiterOptions { PermitLimit = 128 });

    public async Task RunAsync(HttpContext context)
    {
        if (!context.WebSockets.IsWebSocketRequest || context.Request.QueryString.HasValue)
        {
            context.Response.StatusCode = StatusCodes.Status400BadRequest;
            return;
        }

        using var slot = handshakes.AttemptAcquire();
        if (!slot.IsAcquired)
        {
            context.Response.StatusCode = StatusCodes.Status429TooManyRequests;
            return;
        }

        using var lifetime = CancellationTokenSource.CreateLinkedTokenSource(
            context.RequestAborted, host.ApplicationStopping);
        using var socket = await context.WebSockets.AcceptWebSocketAsync();
        SocialPeer? peer = null;
        try
        {
            lifetime.CancelAfter(TimeSpan.FromSeconds(8));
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
                await hub.DetachAsync(peer);
            }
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

    public void Dispose() => handshakes.Dispose();
}
