using System.Buffers;
using System.Net;
using System.Net.Http.Json;
using System.Net.WebSockets;
using System.Text.Json;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Mmorpg.GameService.Platform.Configuration;
using Mmorpg.Server.Common.Social;
using Npgsql;

namespace Mmorpg.SocialService.Tests;

// Only DirectoryService is simulated. The socket, writers, maintenance and database are real.
internal sealed class SocialSocketLoad(SocialAccount[] accounts) : HttpMessageHandler
{
    private readonly Dictionary<Guid, SocialAccount> sessions = accounts.ToDictionary(a => a.SessionId);
    private readonly Dictionary<string, SocialAccount> tickets = accounts.ToDictionary(Ticket);
    private readonly DateTime mutedUntil = DateTime.UtcNow.AddHours(1);
    private volatile bool muted;

    internal void MuteAll() => muted = true;

    internal static string Ticket(SocialAccount account) => account.SessionId.ToString("N").PadRight(43, '0');

    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
    {
        if (request.RequestUri!.AbsolutePath == "/consume")
        {
            var ticket = await request.Content!.ReadFromJsonAsync<SocialTicket>(ct);
            return new(HttpStatusCode.OK) { Content = JsonContent.Create(tickets[ticket!.Ticket]) };
        }

        Assert.Equal("/sessions", request.RequestUri.AbsolutePath);
        var body = await request.Content!.ReadFromJsonAsync<SocialSessions>(ct);
        Assert.InRange(body!.Sessions.Length, 1, 250);
        var updates = body.Sessions.Select(id => muted ? sessions[id] with { ChatMutedUntil = mutedUntil } : sessions[id]);
        return new(HttpStatusCode.OK) { Content = JsonContent.Create(updates.ToArray()) };
    }

    internal WebApplication Host(NpgsqlDataSource db)
    {
        var builder = WebApplication.CreateSlimBuilder();
        builder.WebHost.ConfigureKestrel(options => options.Listen(IPAddress.Loopback, 0));
        builder.Logging.SetMinimumLevel(LogLevel.Warning);
        builder.Services.AddSingleton(db);
        builder.Services.AddSingleton(_ => new HttpClient(this, disposeHandler: false)
        {
            BaseAddress = new Uri("http://directory.test/")
        });
        builder.Services.AddSingleton<DirectoryGateway>();
        builder.Services.AddSingleton<SocialStore>();
        builder.Services.AddSingleton<SocialHub>();
        builder.Services.AddSingleton<SocialSocket>();
        builder.Services.AddHostedService<SocialMaintenance>();
        builder.Services.AddSingleton(new PlatformOptions(SocialHostTests.Identity, db.ConnectionString, TimeSpan.FromSeconds(2), true)
        {
            Http = HttpServerOptions.Default with { ShutdownDrain = TimeSpan.Zero }
        });
        builder.Services.AddSocialStop();
        var app = builder.Build();
        app.UseWebSockets();
        app.Map("/social", (HttpContext context, SocialSocket socket) => socket.RunAsync(context));
        return app;
    }

    internal static async Task<SocialAccount[]> SeedAsync(NpgsqlDataSource db, int players, int group, CancellationToken ct)
    {
        var accounts = Enumerable.Range(0, players).Select(i =>
            new SocialAccount(Guid.NewGuid(), Guid.NewGuid(), [$"Hero{i}"], $"Hero{i}", $"Shard{i % 10}", null, 1)
            { CharacterIds = [Guid.NewGuid()], ShardId = $"shard-{i % 10}" }).ToArray();
        await using var seed = db.CreateCommand("""
            insert into contacts(id, sender, recipient, sender_name, recipient_name, friends_since, expires_at)
            select gen_random_uuid(), (@ids)[i + 1], (@ids)[j + 1], 'Hero' || i, 'Hero' || j, now(), null
            from generate_series(0, @players - 1) i
            cross join lateral generate_series(i + 1, (i / @size + 1) * @size - 1) j;
            analyze contacts;
            """);
        seed.Parameters.AddWithValue("ids", accounts.Select(a => a.AccountId).ToArray());
        seed.Parameters.AddWithValue("players", players);
        seed.Parameters.AddWithValue("size", group);
        await seed.ExecuteNonQueryAsync(ct);
        return accounts;
    }
}

internal sealed class SocialLoadClient : IDisposable
{
    private readonly ClientWebSocket socket = new();
    public Guid Friend { get; private set; }

    public async Task ConnectAsync(Uri endpoint, SocialAccount account, int friends, string partner, CancellationToken ct)
    {
        socket.Options.Proxy = null;
        await socket.ConnectAsync(endpoint, ct);
        await SendAsync(new("hello", SocialSocketLoad.Ticket(account), Version: 3), ct);
        var snapshot = await ReceiveAsync(ct);
        Assert.Equal("snapshot", snapshot.GetProperty("type").GetString());
        var rows = snapshot.GetProperty("rows");
        Assert.Equal(friends, rows.GetArrayLength());
        Friend = rows.EnumerateArray().Single(r => r.GetProperty("name").GetString() == partner).GetProperty("id").GetGuid();
    }

    public Task SendAsync(Intent intent, CancellationToken ct) =>
        socket.SendAsync(new ArraySegment<byte>(JsonSerializer.SerializeToUtf8Bytes(intent, JsonSerializerOptions.Web)),
            WebSocketMessageType.Text, true, ct);

    public async Task<JsonElement> UntilAsync(Func<JsonElement, bool> matches, CancellationToken ct)
    {
        while (true)
        {
            var frame = await ReceiveAsync(ct);
            if (matches(frame))
            {
                return frame;
            }

            Assert.Equal("delta", frame.GetProperty("type").GetString());
            Assert.Equal(0, frame.GetProperty("notices").GetArrayLength());
        }
    }

    private async Task<JsonElement> ReceiveAsync(CancellationToken ct)
    {
        var bytes = ArrayPool<byte>.Shared.Rent(4096);
        try
        {
            var used = 0;
            while (used < SocialPeer.MaximumBytes)
            {
                if (used == bytes.Length)
                {
                    var larger = ArrayPool<byte>.Shared.Rent(used * 2);
                    bytes.CopyTo(larger, 0);
                    ArrayPool<byte>.Shared.Return(bytes);
                    bytes = larger;
                }

                var part = await socket.ReceiveAsync(bytes.AsMemory(used), ct);
                if (part.MessageType != WebSocketMessageType.Text)
                {
                    throw new InvalidDataException("SocialService disconnected a load client.");
                }

                used += part.Count;
                if (part.EndOfMessage)
                {
                    return JsonSerializer.Deserialize<JsonElement>(bytes.AsSpan(0, used));
                }
            }

            throw new InvalidDataException("Oversized social frame.");
        }
        finally
        {
            ArrayPool<byte>.Shared.Return(bytes);
        }
    }

    public void Dispose() => socket.Dispose();
}
