using System.Collections.Concurrent;
using System.Diagnostics;
using System.Net;
using System.Net.Http;
using System.Net.Sockets;
using System.Net.WebSockets;
using System.Text.Json;
using Mmorpg.Server.Common.Social;
using Mmorpg.Testing.Load;

namespace Mmorpg.SocialService.Tests;

// A client that reads all the time, as the game does, and says when something that it waits for has come.
internal sealed class LoadPlayer : IDisposable
{
    private const int SmallestBuffer = 4 * 1024;
    private static readonly TimeSpan Patience = TimeSpan.FromSeconds(30);
    private static long frames;
    private readonly ClientWebSocket socket = new();
    private readonly SemaphoreSlim sending = new(1);
    private readonly SemaphoreSlim turn = new(1);
    private readonly SemaphoreSlim writing = new(1);
    private readonly ConcurrentDictionary<string, string> seen = new();
    private readonly ConcurrentDictionary<(string Name, string Status), TaskCompletionSource> awaited = new();
    private volatile TaskCompletionSource<JsonElement>? sent;
    private volatile TaskCompletionSource? receipt;
    private volatile TaskCompletionSource? opened;
    private volatile bool leaving;
    private byte[] buffer = new byte[SmallestBuffer];
    private int written;
    private volatile Exception? failure;

    public required string Name { get; init; }
    public string Partner { get; private set; } = "";
    public Dictionary<string, Guid> Friends { get; } = [];

    // How many messages the player wrote. Its next connection goes on from here.
    public int Written
    {
        get => written;
        init => written = value;
    }

    public bool IsAway { get; private set; }
    public Exception? Failure => failure;

    // What all players together have received.
    public static long Frames => Interlocked.Read(ref frames);

    // One for each of the addresses that a service listens at. A proxy has one address for all.
    public static HttpMessageInvoker[] CreateSources(LoadProxy? proxy) =>
        [.. Enumerable.Range(1, SocialServiceProcess.Hosts).Select(host => Source(host, proxy))];

    // Windows hands out 16,384 client ports for all addresses and programs together. These clients
    // take ports of their own below that range, on loopback addresses that nothing else uses.
    private static HttpMessageInvoker Source(int host, LoadProxy? proxy)
    {
        var next = Random.Shared.Next(20_000, 40_000);
        return new(new SocketsHttpHandler
        {
            UseProxy = false,
            SslOptions = proxy?.CreateSslOptions() ?? new(),
            ConnectCallback = async (context, ct) =>
            {
                for (var attempt = 1; ; attempt++)
                {
                    var port = 20_000 + (Interlocked.Increment(ref next) % 29_000);
                    var tcp = new Socket(AddressFamily.InterNetwork, SocketType.Stream, ProtocolType.Tcp) { NoDelay = true };
                    try
                    {
                        tcp.Bind(new IPEndPoint(new IPAddress([127, 0, 0, (byte)(10 + host)]), port));
                        await (proxy is null
                            ? tcp.ConnectAsync(context.DnsEndPoint, ct)
                            : tcp.ConnectAsync(new IPEndPoint(IPAddress.Loopback, proxy.Port), ct));
                        return new NetworkStream(tcp, ownsSocket: true);
                    }
                    catch (SocketException taken) when (attempt < 20 && taken.SocketErrorCode
                        is SocketError.AddressAlreadyInUse or SocketError.AccessDenied)
                    {
                        tcp.Dispose();
                    }
                    catch
                    {
                        tcp.Dispose();
                        throw;
                    }
                }
            }
        });
    }

    // Connects until the first token ends, and reads until the second one does.
    public static async Task<LoadPlayer> ConnectAsync(Uri endpoint, HttpMessageInvoker source, string ticket,
        SocialAccount account, int written, CancellationToken ct, CancellationToken reading)
    {
        var player = new LoadPlayer { Name = account.Character!, Written = written };
        await player.socket.ConnectAsync(endpoint, source, ct);
        await player.SendAsync(new("hello", ticket, Version: 3), ct);
        using var snapshot = await player.ReceiveAsync(ct);
        foreach (var row in snapshot.RootElement.GetProperty("rows").EnumerateArray())
        {
            player.Friends.Add(row.GetProperty("name").GetString()!, row.GetProperty("id").GetGuid());
            player.seen[row.GetProperty("name").GetString()!] = row.GetProperty("status").GetString()!;
        }

        player.Partner = player.Friends.Keys.First();
        _ = Task.Run(() => player.ReadAsync(reading), CancellationToken.None);
        return player;
    }

    // Turns away or back, and returns after how many milliseconds the last friend saw it.
    public async Task<double> ChangeAsync(LoadPlayer[] friends, CancellationToken ct)
    {
        await turn.WaitAsync(ct);
        try
        {
            IsAway = !IsAway;
            var all = SeenByAsync(friends, Name, IsAway ? "away" : "world", ct);
            var start = Stopwatch.GetTimestamp();
            await SendAsync(new("activity", IsAway ? "away" : "active"), ct);
            await all;
            return Stopwatch.GetElapsedTime(start).TotalMilliseconds;
        }
        finally
        {
            turn.Release();
        }
    }

    // Goes to another place, which the client hints at, and returns when the friends saw it.
    public async Task MoveAsync(LoadPlayer[] friends, string status, Action move, CancellationToken ct)
    {
        await turn.WaitAsync(ct);
        try
        {
            var all = SeenByAsync(friends, Name, status, ct);
            move();
            await SendAsync(new("hint"), ct);
            await all;
        }
        finally
        {
            turn.Release();
        }
    }

    // Closes the connection as the game does, and returns when the friends saw it.
    public async Task LeaveAsync(LoadPlayer[] friends, CancellationToken ct)
    {
        var all = SeenByAsync(friends, Name, "offline", ct);
        leaving = true;
        await socket.CloseOutputAsync(WebSocketCloseStatus.NormalClosure, null, ct);
        await all;
        socket.Dispose();
    }

    // Lets strangers write, and returns when SocialService says that they may.
    public async Task OpenToEveryoneAsync(CancellationToken ct)
    {
        var open = opened = new(TaskCreationOptions.RunContinuationsAsynchronously);
        await SendAsync(new("audience", "everyone"), ct);
        await open.Task.WaitAsync(Patience, ct);
    }

    // Every one of the friends must see it, or the run fails.
    public static Task SeenByAsync(LoadPlayer[] friends, string name, string status, CancellationToken ct) =>
        Task.WhenAll(friends.Select(friend => friend.SeesAsync(name, status))).WaitAsync(Patience, ct);

    // Writes to a friend or a stranger, and returns after how many milliseconds the receipt says that
    // it arrived.
    public async Task<double> WriteAsync(LoadPlayer other, CancellationToken ct)
    {
        await writing.WaitAsync(ct);
        try
        {
            var sendId = Guid.NewGuid();
            var answer = sent = new(TaskCreationOptions.RunContinuationsAsynchronously);
            var arrived = receipt = new(TaskCreationOptions.RunContinuationsAsynchronously);
            var start = Stopwatch.GetTimestamp();
            await SendAsync(Friends.TryGetValue(other.Name, out var friend)
                ? new("send", "Hello", friend, SendId: sendId, AsName: Name)
                : new("send", "Hello", SendId: sendId, To: other.Name, AsName: Name), ct);
            var reply = await answer.Task.WaitAsync(Patience, ct);
            Assert.Equal(sendId, reply.GetProperty("sendId").GetGuid());
            Assert.Equal(JsonValueKind.Null, reply.GetProperty("error").ValueKind);
            Interlocked.Increment(ref written);
            await arrived.Task.WaitAsync(Patience, ct);
            return Stopwatch.GetElapsedTime(start).TotalMilliseconds;
        }
        finally
        {
            writing.Release();
        }
    }

    public void Dispose() => socket.Dispose();

    private Task SeesAsync(string name, string status)
    {
        var source = awaited.GetOrAdd((name, status), _ => new(TaskCreationOptions.RunContinuationsAsynchronously));
        if (seen.GetValueOrDefault(name) == status)
        {
            Arrived(name, status);
        }

        return source.Task;
    }

    private void Arrived(string name, string status)
    {
        if (awaited.TryRemove((name, status), out var source))
        {
            source.TrySetResult();
        }
    }

    private async Task ReadAsync(CancellationToken ct)
    {
        try
        {
            while (true)
            {
                using var document = await ReceiveAsync(ct);
                var frame = document.RootElement;
                switch (frame.GetProperty("type").GetString())
                {
                    case "delta":
                        foreach (var row in frame.GetProperty("rows").EnumerateArray())
                        {
                            var (name, status) = (row.GetProperty("name").GetString()!, row.GetProperty("status").GetString()!);
                            seen[name] = status;
                            Arrived(name, status);
                        }

                        if (frame.GetProperty("mail") is { ValueKind: JsonValueKind.Object } mail && mail.GetProperty("everyone").GetBoolean())
                        {
                            opened?.TrySetResult();
                        }

                        // 60 commands a minute and player. More players or fewer seconds stay below it.
                        Assert.True(frame.GetProperty("notices").GetArrayLength() == 0, $"{Name} reached a limit: {frame.GetProperty("notices")}");
                        if (frame.GetProperty("inboxChanged").GetBoolean())
                        {
                            await SendAsync(new("inbox"), ct);
                        }

                        if (frame.GetProperty("receiptsChanged").GetBoolean())
                        {
                            receipt?.TrySetResult();
                        }

                        break;
                    case "sent":
                        sent?.TrySetResult(frame.Clone());
                        break;
                    case "inbox":
                        var letters = frame.GetProperty("inbox").GetProperty("delivery").EnumerateArray()
                            .Select(letter => letter.GetProperty("id").GetGuid()).ToArray();
                        if (letters.Length != 0)
                        {
                            await SendAsync(new("delivered", Ids: letters), ct);
                        }

                        break;
                }
            }
        }
        catch (Exception error)
        {
            failure = leaving ? null : error;
        }
    }

    private async Task SendAsync(Intent intent, CancellationToken ct)
    {
        await sending.WaitAsync(ct);
        try
        {
            await socket.SendAsync(new ArraySegment<byte>(JsonSerializer.SerializeToUtf8Bytes(intent, JsonSerializerOptions.Web)),
                WebSocketMessageType.Text, true, ct);
        }
        finally
        {
            sending.Release();
        }
    }

    // Most messages are small, so only a player who gets a large one has a large buffer.
    private async Task<JsonDocument> ReceiveAsync(CancellationToken ct)
    {
        for (var used = 0; used < SocialPeer.MaximumBytes;)
        {
            if (used == buffer.Length)
            {
                Array.Resize(ref buffer, Math.Min(buffer.Length * 2, SocialPeer.MaximumBytes));
            }

            var part = await socket.ReceiveAsync(buffer.AsMemory(used), ct);
            if (part.MessageType != WebSocketMessageType.Text)
            {
                throw new InvalidDataException($"SocialService disconnected {Name}.");
            }

            used += part.Count;
            if (part.EndOfMessage)
            {
                Interlocked.Increment(ref frames);
                return JsonDocument.Parse(buffer.AsMemory(0, used));
            }
        }

        throw new InvalidDataException("Oversized social frame.");
    }
}
