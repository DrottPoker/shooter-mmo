using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using Mmorpg.GameProtocol;
using Mmorpg.GameSimulation;
using Mmorpg.Tools.SimulationBotClient;

namespace Mmorpg.Tools.DeploySmokeTest;

// What the stack answered: the status, the body, the code of a Problem Details answer, and whether
// a service gave the answer. The proxy names itself in the Via header of every answer that it passes
// on, and not in one of its own.
public sealed record StackResponse(
    HttpStatusCode Status,
    string Body,
    string? ProblemCode,
    TimeSpan? RetryAfter,
    bool WasForwarded = true)
{
    public bool IsSuccess => (int)Status is >= 200 and < 300;

    public T Read<T>()
    {
        return JsonSerializer.Deserialize<T>(Body, StackApi.Json)
            ?? throw new SmokeException($"The stack returned an empty {typeof(T).Name}.");
    }
}

public sealed class SmokeException(string message) : Exception(message);

// The HTTP surface of the stack as a player's client calls it, through the proxy: the directory at
// the configured address, and the Shard's group where the Shard list says that it is. Each typed call
// fails with a SmokeException that names the status and the problem code, never the request.
public sealed class StackApi(HttpClient client, TimeSpan? rateLimitMargin = null)
{
    public static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    public Uri DirectoryAddress => client.BaseAddress
        ?? throw new InvalidOperationException("The client has no address of the directory.");

    // A path of the directory, or an absolute address, such as one of the group.
    public Task<StackResponse> SendAsync(
        HttpMethod method,
        string path,
        object? body = null,
        string? bearerToken = null,
        IReadOnlyDictionary<string, string>? headers = null,
        CancellationToken cancellationToken = default)
    {
        return SendAsync(
            method, ShardGroupAddress.At(DirectoryAddress, path), body, bearerToken, headers, cancellationToken);
    }

    public Task<StackResponse> SendAsync(
        HttpMethod method,
        Uri address,
        object? body = null,
        string? bearerToken = null,
        IReadOnlyDictionary<string, string>? headers = null,
        CancellationToken cancellationToken = default)
    {
        return SendCoreAsync(method, address, body, bearerToken, headers, cancellationToken);
    }

    // Where the group of a Shard answers, as the directory says.
    public async Task<Uri> FindGroupAsync(string shardId, CancellationToken cancellationToken = default)
    {
        return ShardGroupAddress.Of(DirectoryAddress, (await FindShardAsync(shardId, cancellationToken)).GameServiceAddress);
    }

    public async Task<AuthAnswer> RegisterAsync(string email, string username, string password, CancellationToken cancellationToken = default)
    {
        var response = await SendPacedAsync("/api/accounts/register", new { email, username, password }, cancellationToken);
        return Succeeded(response, "register").Read<AuthAnswer>();
    }

    public async Task<AuthAnswer> LoginAsync(string login, string password, CancellationToken cancellationToken = default)
    {
        var response = await SendPacedAsync("/api/accounts/login", new { login, password }, cancellationToken);
        return Succeeded(response, "login").Read<AuthAnswer>();
    }

    public Task<StackResponse> ValidateSessionAsync(string sessionToken, CancellationToken cancellationToken = default)
    {
        return SendAsync(HttpMethod.Get, "/api/accounts/session", bearerToken: sessionToken, cancellationToken: cancellationToken);
    }

    public async Task<CharacterAnswer> CreateCharacterAsync(string sessionToken, string name, CancellationToken cancellationToken = default)
    {
        var response = await SendAsync(
            HttpMethod.Post,
            "/api/characters",
            new { name },
            sessionToken,
            cancellationToken: cancellationToken);
        return Succeeded(response, "character create").Read<CharacterAnswer>();
    }

    public async Task<IReadOnlyList<CharacterAnswer>> ListCharactersAsync(string sessionToken, CancellationToken cancellationToken = default)
    {
        var response = await SendAsync(HttpMethod.Get, "/api/characters", bearerToken: sessionToken, cancellationToken: cancellationToken);
        return Succeeded(response, "character list").Read<CharacterAnswer[]>();
    }

    public async Task<IReadOnlyList<ShardAnswer>> ListShardsAsync(CancellationToken cancellationToken = default)
    {
        var response = await SendAsync(HttpMethod.Get, "/api/shards", cancellationToken: cancellationToken);
        return Succeeded(response, "shard list").Read<ShardAnswer[]>();
    }

    // The answer of the group with everything that the character has.
    public Task<StackResponse> ReadItemStateAsync(
        Uri group, string sessionToken, Guid characterId, CancellationToken cancellationToken = default)
    {
        return SendAsync(
            HttpMethod.Get,
            ShardGroupAddress.At(group, $"/api/characters/{characterId:D}/item-state"),
            bearerToken: sessionToken,
            cancellationToken: cancellationToken);
    }

    private sealed record Manifest(string ContentRevision);

    public async Task<JoinAnswer> JoinAsync(string sessionToken, string shardId, Guid characterId, CancellationToken cancellationToken = default)
    {
        var versions = await ReadJoinVersionsAsync(shardId, cancellationToken);
        var response = await AskToJoinAsync(sessionToken, shardId, characterId, versions, cancellationToken);
        return Succeeded(response, "join").Read<JoinAnswer>();
    }

    // What a client knows of the World and the content of a Shard before it joins.
    public async Task<JoinVersions> ReadJoinVersionsAsync(string shardId, CancellationToken cancellationToken = default)
    {
        var shard = await FindShardAsync(shardId, cancellationToken);
        var worldId = shard.WorldId;
        var collisionRevision = SimulationBotNavigation.ReadCollisionRevision(
            Path.Combine(AppContext.BaseDirectory, "WorldData", "Worlds"), worldId);
        var group = ShardGroupAddress.Of(DirectoryAddress, shard.GameServiceAddress);
        var manifest = await SendAsync(
            HttpMethod.Get, ShardGroupAddress.At(group, "/api/content"), cancellationToken: cancellationToken);
        return new JoinVersions(
            worldId, collisionRevision, Succeeded(manifest, "content manifest").Read<Manifest>().ContentRevision);
    }

    // The answer to a join, also when it is a refusal. The join names the protocol version and
    // simulation revision of this build, as a player's client does, so a worker of other versions
    // refuses it before a ticket exists.
    public Task<StackResponse> AskToJoinAsync(
        string sessionToken,
        string shardId,
        Guid characterId,
        JoinVersions versions,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(versions);
        return SendAsync(
            HttpMethod.Post,
            $"/api/shards/{Uri.EscapeDataString(shardId)}/join",
            new
            {
                characterId,
                protocolVersion = (int)RealtimeProtocol.Version,
                simulationRevision = GameSimulationCompatibility.Revision,
                versions.WorldId,
                versions.CollisionRevision,
                versions.ContentRevision
            },
            sessionToken,
            cancellationToken: cancellationToken);
    }

    // What a client connects to SocialService with, once.
    public async Task<string> RequestSocialTicketAsync(string sessionToken, CancellationToken cancellationToken = default)
    {
        var response = await SendAsync(HttpMethod.Post, "/api/social/tickets", bearerToken: sessionToken, cancellationToken: cancellationToken);
        return Succeeded(response, "social ticket").Read<SocialTicketAnswer>().Ticket;
    }

    public Task<StackResponse> LogoutAsync(string sessionToken, CancellationToken cancellationToken = default)
    {
        return SendAsync(HttpMethod.Post, "/api/accounts/logout", bearerToken: sessionToken, cancellationToken: cancellationToken);
    }

    private async Task<ShardAnswer> FindShardAsync(string shardId, CancellationToken cancellationToken)
    {
        return (await ListShardsAsync(cancellationToken)).SingleOrDefault(shard => shard.Id == shardId)
            ?? throw new SmokeException($"Shard '{shardId}' is missing from the Shard list.");
    }

    // Registering and logging in are limited per client address, and a second run within the same
    // minute meets the window of the first. It waits out a Retry-After of at most a minute, twice,
    // as a player's client waits before it tries again, and fails with the refusal after that. The
    // margin is how long it waits beyond the Retry-After.
    private async Task<StackResponse> SendPacedAsync(string path, object body, CancellationToken cancellationToken)
    {
        for (var attempt = 0; ; attempt++)
        {
            var response = await SendAsync(HttpMethod.Post, path, body, cancellationToken: cancellationToken);
            if (response.Status != HttpStatusCode.TooManyRequests
                || attempt >= 2
                || response.RetryAfter is not { } wait
                || wait > TimeSpan.FromSeconds(65))
            {
                return response;
            }

            await Task.Delay(wait + (rateLimitMargin ?? TimeSpan.FromSeconds(1)), cancellationToken);
        }
    }

    private async Task<StackResponse> SendCoreAsync(
        HttpMethod method,
        Uri address,
        object? body,
        string? bearerToken,
        IReadOnlyDictionary<string, string>? headers,
        CancellationToken cancellationToken)
    {
        using var request = new HttpRequestMessage(method, address);
        if (body is not null)
        {
            request.Content = JsonContent.Create(body, options: Json);
        }

        if (bearerToken is not null)
        {
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", bearerToken);
        }

        if (headers is not null)
        {
            foreach (var (name, value) in headers)
            {
                request.Headers.TryAddWithoutValidation(name, value);
            }
        }

        using var response = await client.SendAsync(request, cancellationToken);
        var text = await response.Content.ReadAsStringAsync(cancellationToken);
        return new StackResponse(
            response.StatusCode,
            text,
            ReadProblemCode(text),
            response.Headers.RetryAfter?.Delta,
            response.Headers.Via.Count > 0);
    }

    private static StackResponse Succeeded(StackResponse response, string operation)
    {
        if (!response.IsSuccess)
        {
            throw new SmokeException(
                $"{operation} answered {(int)response.Status}{(response.ProblemCode is null ? string.Empty : $" {response.ProblemCode}")}.");
        }

        return response;
    }

    private static string? ReadProblemCode(string body)
    {
        if (string.IsNullOrWhiteSpace(body) || body[0] != '{')
        {
            return null;
        }

        try
        {
            using var document = JsonDocument.Parse(body);
            return document.RootElement.TryGetProperty("code", out var code) && code.ValueKind == JsonValueKind.String
                ? code.GetString()
                : null;
        }
        catch (JsonException)
        {
            return null;
        }
    }
}

public sealed record AuthAnswer(Guid AccountId, string Username, Guid SessionId, string SessionToken, DateTime ExpiresAt);

public sealed record SocialTicketAnswer(string Ticket);

public sealed record CharacterAnswer(Guid Id, string Name, int Level = 0);

public sealed record JoinVersions(string WorldId, string CollisionRevision, string ContentRevision);

public sealed record ShardAnswer(string Id, string DisplayName, string WorldId, bool IsOnline, int ActivePlayers, int Capacity)
{
    // Where the group of the Shard answers. ShardGroupAddress reads it.
    public string? GameServiceAddress { get; init; }
}

public sealed record EndpointAnswer(
    string WorkerId,
    string RuntimeId,
    string Host,
    int UdpPort,
    int ProtocolVersion);
