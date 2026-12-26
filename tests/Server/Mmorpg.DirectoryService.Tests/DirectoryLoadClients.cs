using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using Mmorpg.GameService.Accounts;
using Mmorpg.GameService.Accounts.Contracts;
using Mmorpg.Server.Common.Social;
using Mmorpg.Testing.Load;

namespace Mmorpg.DirectoryService.Tests;

// The game clients of the load. Visits begin and end on a schedule, and the calls of one visit follow
// each other as a player's do.
internal sealed class DirectoryLoadClients : IDisposable
{
    // What a player's client sends, as opposed to the services behind it.
    public static readonly string[] Kinds =
        ["shard-list", "login", "social-ticket", "character-list", "join", "logout"];

    private static readonly (string Kind, double At)[] ArrivalCalls =
        [("shard-list", 0), ("social-ticket", 0.4), ("social-consume", 0.5), ("character-list", 0.7), ("shard-list", 0.9), ("join", 1.1)];

    private static readonly (string Kind, double At)[] ChangeCalls = [("character-list", 0.3), ("join", 0.6)];
    private static readonly (string Kind, double At)[] DepartureCalls = [("character-list", 0.3), ("logout", 0.6)];
    private const double LoginAt = 0.1;

    private readonly DirectoryLoadTraffic traffic;
    private readonly DirectoryLoadGroups groups;
    private readonly DirectoryLoadSocial social;
    private readonly DirectoryLoadPool inWorld;
    private readonly DirectoryLoadPool away;
    private readonly DirectoryLoadPool signedOut;
    private readonly IReadOnlyList<Uri> addresses;
    private readonly HttpClient http;
    private readonly string password;
    private readonly int shardsPerGroup;
    private readonly bool isProxied;

    public DirectoryLoadClients(
        DirectoryLoadTraffic traffic, DirectoryLoadGroups groups, DirectoryLoadSocial social,
        DirectoryLoadPool inWorld, DirectoryLoadPool away, DirectoryLoadPool signedOut,
        IReadOnlyList<Uri> directory, LoadProxy? proxy, string password, int shardsPerGroup)
    {
        this.traffic = traffic;
        this.groups = groups;
        this.social = social;
        this.inWorld = inWorld;
        this.away = away;
        this.signedOut = signedOut;
        this.password = password;
        this.shardsPerGroup = shardsPerGroup;
        isProxied = proxy is not null;
        addresses = proxy is null ? directory : [proxy.Address];
        http = new HttpClient(proxy?.CreateHandler() ?? new SocketsHttpHandler { UseProxy = false }) { Timeout = Timeout.InfiniteTimeSpan };
    }

    // A player who is out comes, by password when it has no login.
    public void Arrive(long start, bool withLogin) => Schedule(start,
        withLogin ? [.. ArrivalCalls, ("login", LoginAt)] : ArrivalCalls,
        away,
        async (visit, player) =>
        {
            if (!await visit.CallAsync("shard-list", ct => ReadShardsAsync(player, ct))
                || (withLogin && !await visit.CallAsync("login", ct => LoginAsync(player, ct))))
            {
                return;
            }

            string? ticket = null;
            await visit.CallAsync("social-ticket", async ct => ticket = await ReadTicketAsync(player, ct));
            if (ticket is not null)
            {
                var (scheduled, due) = await visit.WaitAsync("social-consume");
                await social.ConsumeAsync(player, ticket, scheduled, due);
                visit.Answered();
            }

            if (await visit.CallAsync("character-list", ct => ReadCharactersAsync(player, ct))
                && await visit.CallAsync("shard-list", ct => ReadShardsAsync(player, ct))
                && await visit.CallAsync("join", ct => JoinAsync(player, ct)))
            {
                Enter(player);
            }
        });

    // A player in the World leaves it for character select and enters it again.
    public void ChangeWorld(long start) => Schedule(start, ChangeCalls, inWorld, async (visit, player) =>
    {
        Leave(player);
        if (await visit.CallAsync("character-list", ct => ReadCharactersAsync(player, ct))
            && await visit.CallAsync("join", ct => JoinAsync(player, ct)))
        {
            Enter(player);
        }
    });

    public void Depart(long start) => Schedule(start, DepartureCalls, inWorld, async (visit, player) =>
    {
        Leave(player);
        if (await visit.CallAsync("character-list", ct => ReadCharactersAsync(player, ct))
            && await visit.CallAsync("logout", ct => SendAsync(HttpMethod.Post, "/api/accounts/logout", player, null, ct)))
        {
            player.Token = null;
        }
    });

    // One request of a player who is in the World, for a measurement of the proxy.
    public Task RequestAsync(bool isShardList, long due)
    {
        var player = inWorld.Peek(1)[0];
        return isShardList
            ? traffic.CallAsync<object>("shard-list", due, due, async ct => await ReadShardsAsync(player, ct))
            : traffic.CallAsync<object>("character-list", due, due, async ct => await ReadCharactersAsync(player, ct));
    }

    public Task<object?> LoginNowAsync(DirectoryLoadPlayer player) =>
        traffic.CallNowAsync<object>("login", async ct => await LoginAsync(player, ct));

    // Whether the player is in the World again.
    public async Task<bool> JoinNowAsync(DirectoryLoadPlayer player) =>
        await traffic.CallNowAsync<object>("join", async ct => await JoinAsync(player, ct)) is not null && Enter(player);

    public void Dispose() => http.Dispose();

    // The player is looked for when the visit begins, and waits for the next one when it has ended.
    private void Schedule(
        long start, (string Kind, double At)[] calls, DirectoryLoadPool from, Func<Visit, DirectoryLoadPlayer, Task> run)
    {
        foreach (var (kind, at) in calls)
        {
            traffic.Plan(kind, LoadClock.After(start, at));
        }

        traffic.Start(start, async () =>
        {
            var player = from.Take() ?? throw new InvalidOperationException("The load has no player left for a visit.");
            await run(new Visit(traffic, start, calls), player);
            // One without a login does not come back in the same phase.
            (player.Playing is not null ? inWorld : player.Token is null ? signedOut : away).Add(player);
        });
    }

    private void Leave(DirectoryLoadPlayer player)
    {
        groups.Leave(player);
        social.Hint(player);
    }

    private bool Enter(DirectoryLoadPlayer player)
    {
        if (!groups.Enter(player))
        {
            return false;
        }

        social.Hint(player);
        return true;
    }

    private async Task<object> LoginAsync(DirectoryLoadPlayer player, CancellationToken ct)
    {
        var answer = await SendAsync(HttpMethod.Post, "/api/accounts/login",
            player, new LoginAccountRequest($"Player{player.Number}", password), ct, isSignedIn: false);
        var login = JsonSerializer.Deserialize<AuthResponse>(answer, JsonSerializerOptions.Web)!;
        if (login.AccountId != player.AccountId || login.SessionToken.Length == 0)
        {
            throw new InvalidDataException($"The login of {player.Name} named another account.");
        }

        player.SessionId = login.SessionId;
        player.Token = login.SessionToken;
        return login;
    }

    private async Task<string> ReadTicketAsync(DirectoryLoadPlayer player, CancellationToken ct)
    {
        var answer = await SendAsync(HttpMethod.Post, "/api/social/tickets", player, null, ct);
        return JsonSerializer.Deserialize<SocialTicket>(answer, JsonSerializerOptions.Web)!.Ticket;
    }

    private async Task<object> ReadShardsAsync(DirectoryLoadPlayer player, CancellationToken ct)
    {
        using var shards = JsonDocument.Parse(await SendAsync(HttpMethod.Get, "/api/shards", player, null, ct, isSignedIn: false));
        if (shards.RootElement.GetArrayLength() != groups.Count * shardsPerGroup)
        {
            throw new InvalidDataException($"The Shard list has {shards.RootElement.GetArrayLength()} Shards.");
        }

        return shards.RootElement.EnumerateArray().All(shard => shard.GetProperty("isOnline").GetBoolean())
            ? true : throw new LoadRefusal("a Shard was shown offline, so its report came too late");
    }

    private async Task<object> ReadCharactersAsync(DirectoryLoadPlayer player, CancellationToken ct)
    {
        using var characters = JsonDocument.Parse(await SendAsync(HttpMethod.Get, "/api/characters", player, null, ct));
        return characters.RootElement.GetArrayLength() == 1
            && characters.RootElement[0].GetProperty("id").GetGuid() == player.CharacterId
            && characters.RootElement[0].GetProperty("name").GetString() == player.Name
                ? true : throw new InvalidDataException($"The character list of {player.Name} is wrong.");
    }

    // Any Shard of the group where the character lives.
    private async Task<object> JoinAsync(DirectoryLoadPlayer player, CancellationToken ct)
    {
        var shardId = DirectoryLoadGroups.ShardIdOf(player.Group, Random.Shared.Next(shardsPerGroup));
        var answer = await SendAsync(HttpMethod.Post, $"/api/shards/{shardId}/join", player,
            new JoinShardRequest(player.CharacterId, 1, "simulation-1", "starter-world", "collision-1", "content-1"), ct);
        var ticket = JsonSerializer.Deserialize<JoinShardResponse>(answer, JsonSerializerOptions.Web)!;
        return ticket.CharacterId == player.CharacterId && ticket.Shard.Id == shardId && ticket.TransportKey.Length == 32
            ? ticket : throw new InvalidDataException($"The join ticket of {player.Name} is for something else.");
    }

    private async Task<byte[]> SendAsync(
        HttpMethod method, string path, DirectoryLoadPlayer player, object? body, CancellationToken ct, bool isSignedIn = true)
    {
        // The proxy sends an address to one process, so a player here stays with one too.
        using var request = new HttpRequestMessage(method, new Uri(addresses[player.Number % addresses.Count], path));
        if (!isProxied)
        {
            request.Headers.Add("X-Forwarded-For", player.Address);
        }

        if (isSignedIn)
        {
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", player.Token);
        }

        if (body is not null)
        {
            request.Content = JsonContent.Create(body, body.GetType());
        }

        using var response = await http.SendAsync(request, ct);
        var answer = await response.Content.ReadAsByteArrayAsync(ct);
        return response.IsSuccessStatusCode ? answer
            : throw new LoadRefusal($"answered with {(int)response.StatusCode} {CodeOf(answer)}".TrimEnd());
    }

    private static string? CodeOf(byte[] problem)
    {
        try
        {
            using var document = JsonDocument.Parse(problem);
            return document.RootElement.TryGetProperty("code", out var code) ? code.GetString() : null;
        }
        catch (JsonException)
        {
            return null;
        }
    }

    // The calls of one player after each other. Each waits for its time and for the one before.
    private sealed class Visit(DirectoryLoadTraffic traffic, long start, (string Kind, double At)[] calls)
    {
        private readonly List<(string Kind, double At)> left = [.. calls];
        private long answered;

        // Until the next call of the kind is due, which is not left after it.
        public async Task<(long Scheduled, long Due)> WaitAsync(string kind)
        {
            var next = left.Where(call => call.Kind == kind).MinBy(call => call.At);
            left.Remove(next);
            var scheduled = LoadClock.After(start, next.At);
            if (LoadClock.Now < scheduled)
            {
                await traffic.Clock.UntilAsync(scheduled);
            }

            return (scheduled, Math.Max(scheduled, answered));
        }

        public void Answered() => answered = LoadClock.Now;

        // False when it failed.
        public async Task<bool> CallAsync<T>(string kind, Func<CancellationToken, Task<T>> call)
            where T : class
        {
            var (scheduled, due) = await WaitAsync(kind);
            var answer = await traffic.CallAsync(kind, scheduled, due, call, isPlanned: true);
            Answered();
            return answer is not null;
        }
    }
}
