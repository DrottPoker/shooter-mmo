using System.Collections.Concurrent;
using System.Diagnostics;
using System.Net.Security;
using System.Net.WebSockets;
using System.Text.Json;

namespace Mmorpg.Tools.DeploySmokeTest;

// A player at character select with the friends window: connects to SocialService through the proxy,
// again whenever the connection ends, reads every letter, and repeats a letter until it is confirmed.
public sealed class SocialPlayer(
    StackApi api, RemoteCertificateValidationCallback trust, AuthAnswer account, string name)
{
    private const int MaximumBytes = 256 * 1024;

    // A refused or broken attempt is followed by the next one after this, as the client's first.
    private static readonly TimeSpan Retry = TimeSpan.FromSeconds(1);
    private readonly ConcurrentDictionary<Guid, SocialRow> rows = new();
    private readonly ConcurrentDictionary<Guid, TaskCompletionSource<JsonElement>> answers = new();
    private readonly SemaphoreSlim sending = new(1);
    private volatile ClientWebSocket? current;
    private long lost;

    public string Name => name;
    public bool IsConnected => current is not null;
    public int Connections { get; private set; }
    public TimeSpan LongestAway { get; private set; }

    // The text of every letter that was confirmed, and how often each letter arrived here by its id.
    public ConcurrentBag<string> Confirmed { get; } = [];
    public ConcurrentDictionary<Guid, string> Received { get; } = new();

    public SocialRow? RowOf(SocialPlayer other)
    {
        return rows.Values.FirstOrDefault(row => row.Name == other.Name);
    }

    public bool SeesOnline(SocialPlayer friend)
    {
        return IsConnected && RowOf(friend) is { Kind: "friend", Status: not (null or "offline") };
    }

    public async Task RunAsync(CancellationToken cancellationToken)
    {
        while (!cancellationToken.IsCancellationRequested)
        {
            try
            {
                await StayAsync(cancellationToken);
            }
            catch (Exception end) when (!cancellationToken.IsCancellationRequested
                && end is WebSocketException or HttpRequestException or SmokeException or OperationCanceledException or IOException or JsonException or ObjectDisposedException)
            {
                // Its instance stopped, it was told to reconnect, or none answers yet.
            }

            if (current is not null)
            {
                lost = Stopwatch.GetTimestamp();
                current = null;
            }

            foreach (var answer in answers.Values)
            {
                answer.TrySetCanceled(CancellationToken.None);
            }

            await Task.Delay(Retry, cancellationToken);
        }
    }

    // Breaks the connection, and the next one may reach another instance.
    public void Reconnect()
    {
        current?.Abort();
    }

    public Task RequestAsync(SocialPlayer friend, CancellationToken cancellationToken)
    {
        return SendAsync(new { action = "request", value = friend.Name }, cancellationToken);
    }

    public Task AcceptAsync(Guid request, CancellationToken cancellationToken)
    {
        return SendAsync(new { action = "accept", id = request }, cancellationToken);
    }

    // The same letter again after a lost answer, also over the next connection.
    public async Task WriteAsync(SocialPlayer friend, string body, CancellationToken cancellationToken)
    {
        var sendId = Guid.NewGuid();
        while (true)
        {
            var reply = await AskAsync(sendId, () => RowOf(friend) is { Kind: "friend" } row
                ? new { action = "send", value = body, id = row.Id, sendId, asName = name }
                : null, cancellationToken);
            if (reply is { } answer && answer.GetProperty("result").ValueKind == JsonValueKind.Object)
            {
                Confirmed.Add(body);
                return;
            }

            await Task.Delay(Retry, cancellationToken);
        }
    }

    // Whether the friend has read the newest letters of this player, as the receipts here say.
    public async Task<bool> SeesReadAsync(SocialPlayer friend, CancellationToken cancellationToken)
    {
        if (RowOf(friend) is not { } row)
        {
            return false;
        }

        var reply = await AskAsync(row.Id, () => new { action = "history", id = row.Id }, cancellationToken);
        return reply is { } answer
            && answer.GetProperty("history") is { ValueKind: JsonValueKind.Object } history
            && history.GetProperty("messages").EnumerateArray().Where(letter => letter.GetProperty("mine").GetBoolean()).ToArray() is { Length: > 0 } mine
            && mine.All(letter => letter.GetProperty("receipt").GetInt32() == 2);
    }

    private async Task<JsonElement?> AskAsync(Guid id, Func<object?> question, CancellationToken cancellationToken)
    {
        var answer = answers[id] = new(TaskCreationOptions.RunContinuationsAsynchronously);
        try
        {
            if (!IsConnected || question() is not { } intent)
            {
                return null;
            }

            await SendAsync(intent, cancellationToken);
            return await answer.Task.WaitAsync(TimeSpan.FromSeconds(5), cancellationToken);
        }
        catch (Exception failure) when (!cancellationToken.IsCancellationRequested
            && failure is WebSocketException or TimeoutException or OperationCanceledException or ObjectDisposedException or InvalidOperationException or SmokeException)
        {
            return null;
        }
        finally
        {
            answers.TryRemove(id, out _);
        }
    }

    private async Task StayAsync(CancellationToken cancellationToken)
    {
        using var socket = new ClientWebSocket();
        socket.Options.RemoteCertificateValidationCallback = trust;
        var buffer = new byte[MaximumBytes];
        using (var handshake = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken))
        {
            handshake.CancelAfter(TimeSpan.FromSeconds(10));
            var ticket = await api.RequestSocialTicketAsync(account.SessionToken, handshake.Token);
            var address = new UriBuilder(api.DirectoryAddress) { Scheme = "wss", Path = "/social" }.Uri;
            await socket.ConnectAsync(address, handshake.Token);
            await SendAsync(socket, new { action = "hello", value = ticket, version = 3 }, handshake.Token);
            var snapshot = await ReceiveAsync(socket, buffer, handshake.Token);
            rows.Clear();
            Apply(snapshot);
        }

        if (lost != 0 && Stopwatch.GetElapsedTime(lost) is var away && away > LongestAway)
        {
            LongestAway = away;
        }

        Connections++;
        current = socket;
        await SendAsync(socket, new { action = "inbox" }, cancellationToken);
        while (true)
        {
            var frame = await ReceiveAsync(socket, buffer, cancellationToken);
            switch (frame.GetProperty("type").GetString())
            {
                case "sent":
                    Answer(frame.GetProperty("sendId").GetGuid(), frame);
                    break;
                case "history":
                    Answer(frame.GetProperty("id").GetGuid(), frame);
                    break;
                case "inbox":
                    var letters = frame.GetProperty("inbox").GetProperty("delivery").EnumerateArray().ToArray();
                    foreach (var letter in letters)
                    {
                        Received[letter.GetProperty("id").GetGuid()] = letter.GetProperty("body").GetString()!;
                    }

                    if (letters.Length > 0)
                    {
                        await SendAsync(socket, new { action = "read", ids = letters.Select(letter => letter.GetProperty("id").GetGuid()).ToArray() }, cancellationToken);
                    }

                    break;
                default:
                    if (Apply(frame))
                    {
                        await SendAsync(socket, new { action = "inbox" }, cancellationToken);
                    }

                    break;
            }
        }
    }

    private void Answer(Guid id, JsonElement frame)
    {
        if (answers.TryGetValue(id, out var answer))
        {
            answer.TrySetResult(frame);
        }
    }

    // Returns whether letters wait.
    private bool Apply(JsonElement update)
    {
        foreach (var removed in update.GetProperty("removed").EnumerateArray())
        {
            rows.TryRemove(removed.GetGuid(), out _);
        }

        foreach (var row in update.GetProperty("rows").Deserialize<SocialRow[]>(StackApi.Json)!)
        {
            rows[row.Id] = row;
        }

        return update.GetProperty("inboxChanged").GetBoolean();
    }

    private Task SendAsync(object intent, CancellationToken cancellationToken)
    {
        return SendAsync(current ?? throw new SmokeException($"{name} is not connected."), intent, cancellationToken);
    }

    private async Task SendAsync(ClientWebSocket socket, object intent, CancellationToken cancellationToken)
    {
        await sending.WaitAsync(cancellationToken);
        try
        {
            await socket.SendAsync(
                JsonSerializer.SerializeToUtf8Bytes(intent, StackApi.Json), WebSocketMessageType.Text, true, cancellationToken);
        }
        finally
        {
            sending.Release();
        }
    }

    private static async Task<JsonElement> ReceiveAsync(ClientWebSocket socket, byte[] buffer, CancellationToken cancellationToken)
    {
        var used = 0;
        while (true)
        {
            var frame = await socket.ReceiveAsync(buffer.AsMemory(used), cancellationToken);
            if (frame.MessageType == WebSocketMessageType.Close)
            {
                throw new WebSocketException(WebSocketError.ConnectionClosedPrematurely);
            }

            used += frame.Count;
            if (frame.EndOfMessage)
            {
                return JsonSerializer.Deserialize<JsonElement>(buffer.AsSpan(0, used));
            }
        }
    }
}

public sealed record SocialRow(Guid Id, string Kind, string Name, string? Status = null);
