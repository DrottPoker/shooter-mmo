using System.Net.WebSockets;
using System.Text.Json;

namespace Mmorpg.SocialService.Tests;

internal sealed class SocialFrameReader : WebSocket
{
    public JsonElement Last { get; private set; }

    public override Task SendAsync(ArraySegment<byte> buffer, WebSocketMessageType messageType,
        bool endOfMessage, CancellationToken cancellationToken)
    {
        Last = JsonSerializer.Deserialize<JsonElement>(buffer);
        return Task.CompletedTask;
    }

    public override WebSocketCloseStatus? CloseStatus => null;
    public override string? CloseStatusDescription => null;
    public override WebSocketState State => WebSocketState.Open;
    public override string? SubProtocol => null;
    public override void Abort() => throw new NotSupportedException();
    public override Task CloseAsync(WebSocketCloseStatus status, string? description, CancellationToken ct) =>
        throw new NotSupportedException();
    public override Task CloseOutputAsync(WebSocketCloseStatus status, string? description, CancellationToken ct) =>
        throw new NotSupportedException();
    public override Task<WebSocketReceiveResult> ReceiveAsync(ArraySegment<byte> buffer, CancellationToken ct) =>
        throw new NotSupportedException();
    public override void Dispose() { }
}
