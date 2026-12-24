using System.Diagnostics;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using Mmorpg.GameProtocol;
using Mmorpg.GameSimulation;

namespace Mmorpg.Tools.StackStressGenerator;

// What a player's client calls: the directory for the account, its characters, the Shards and the
// join, and the Shard's group for everything that the character is and has.
public sealed class FullStackStressClient(
    HttpClient directory,
    HttpClient group,
    FullStackStressMetrics metrics)
{
    private static readonly JsonSerializerOptions JsonOptions =
        new(JsonSerializerDefaults.Web);

    // Both services; the first one that is not ready is the answer.
    public async Task CheckReadyAsync(CancellationToken cancellationToken)
    {
        foreach (var service in new[] { directory, group })
        {
            await SendNoContentAsync(
                service,
                "health_ready",
                HttpMethod.Get,
                "/health/ready",
                null,
                null,
                cancellationToken);
        }
    }

    // A paced registration or login waits out a 429 for its Retry-After and sends again, as the
    // provisioning before a measured run does to stay inside the authentication limit.
    public const int MaximumRateLimitWaits = 10;
    private static readonly TimeSpan LongestRateLimitWait = TimeSpan.FromSeconds(60);

    // Every registration and login waits out DirectoryService's 503 auth_busy for its Retry-After, at
    // least a second and at most 30, five without one, and sends again, at most this often; a
    // refusal is expected under a burst, not a failure.
    public const string AuthBusyCode = "auth_busy";
    public const int MaximumBusyWaits = 10;
    public static readonly TimeSpan DefaultBusyWait = TimeSpan.FromSeconds(5);
    public static readonly TimeSpan ShortestBusyWait = TimeSpan.FromSeconds(1);
    public static readonly TimeSpan LongestBusyWait = TimeSpan.FromSeconds(30);

    public Task<FullStackAuthResponse> RegisterAsync(
        string email,
        string username,
        string password,
        CancellationToken cancellationToken,
        bool paceRateLimit = false,
        Action? busyWaited = null)
    {
        return SendAsync<FullStackAuthResponse>(
            directory,
            "account_register",
            HttpMethod.Post,
            "/api/accounts/register",
            new FullStackRegisterRequest(email, username, password),
            null,
            cancellationToken,
            paceRateLimit: paceRateLimit,
            retryBusy: true,
            busyWaited: busyWaited);
    }

    public Task<FullStackAuthResponse> LoginAsync(
        string login,
        string password,
        CancellationToken cancellationToken,
        bool paceRateLimit = false,
        Action? busyWaited = null)
    {
        return SendAsync<FullStackAuthResponse>(
            directory,
            "account_login",
            HttpMethod.Post,
            "/api/accounts/login",
            new FullStackLoginRequest(login, password),
            null,
            cancellationToken,
            paceRateLimit: paceRateLimit,
            retryBusy: true,
            busyWaited: busyWaited);
    }

    // How long to wait after an auth_busy answer: its Retry-After, kept between one and 30 seconds,
    // or five seconds without a usable one.
    public static TimeSpan BusyWait(TimeSpan? retryAfter)
    {
        if (retryAfter is not { } wait || wait <= TimeSpan.Zero)
        {
            return DefaultBusyWait;
        }

        return wait < ShortestBusyWait ? ShortestBusyWait : wait > LongestBusyWait ? LongestBusyWait : wait;
    }

    public Task<FullStackCharacterResponse> CreateCharacterAsync(
        string sessionToken,
        string name,
        CancellationToken cancellationToken)
    {
        return SendAsync<FullStackCharacterResponse>(
            directory,
            "character_create",
            HttpMethod.Post,
            "/api/characters",
            new FullStackCreateCharacterRequest(name),
            sessionToken,
            cancellationToken);
    }

    public Task<IReadOnlyList<FullStackCharacterResponse>> ListCharactersAsync(
        string sessionToken,
        CancellationToken cancellationToken)
    {
        return SendAsync<IReadOnlyList<FullStackCharacterResponse>>(
            directory,
            "character_list",
            HttpMethod.Get,
            "/api/characters",
            null,
            sessionToken,
            cancellationToken);
    }

    public Task ValidateSessionAsync(
        string sessionToken,
        CancellationToken cancellationToken)
    {
        return SendNoContentAsync(
            directory,
            "account_session_validate",
            HttpMethod.Get,
            "/api/accounts/session",
            null,
            sessionToken,
            cancellationToken);
    }

    public Task<IReadOnlyList<FullStackShardResponse>> ListShardsAsync(
        CancellationToken cancellationToken)
    {
        return SendAsync<IReadOnlyList<FullStackShardResponse>>(
            directory,
            "shard_list",
            HttpMethod.Get,
            "/api/shards",
            null,
            null,
            cancellationToken);
    }

    // All players of a run use the same content. Share one public manifest read.
    private readonly Lazy<Task<string>> contentRevision = new(async () =>
    {
        var manifest = await group.GetFromJsonAsync<Manifest>("/api/content");
        return manifest?.ContentRevision ?? throw new InvalidDataException("Missing content revision.");
    });

    private sealed record Manifest(string ContentRevision);

    public async Task<FullStackJoinShardResponse> JoinShardAsync(
        string sessionToken,
        string shardId,
        string worldId,
        string collisionRevision,
        Guid characterId,
        CancellationToken cancellationToken)
    {
        var revision = await contentRevision.Value.WaitAsync(cancellationToken);
        return await SendAsync<FullStackJoinShardResponse>(
            directory,
            "join_ticket",
            HttpMethod.Post,
            $"/api/shards/{Uri.EscapeDataString(shardId)}/join",
            new FullStackJoinShardRequest(
                characterId,
                RealtimeProtocol.Version,
                GameSimulationCompatibility.Revision,
                worldId,
                collisionRevision,
                revision),
            sessionToken,
            cancellationToken);
    }

    public Task<FullStackCharacterInventoryResponse> GetInventoryAsync(
        string sessionToken,
        Guid characterId,
        CancellationToken cancellationToken)
    {
        return SendAsync<FullStackCharacterInventoryResponse>(
            group,
            "inventory_refresh",
            HttpMethod.Get,
            $"/api/characters/{characterId:D}/item-state",
            null,
            sessionToken,
            cancellationToken);
    }

    public Task<FullStackStackStressInventoryFixtureResponse> SeedInventoryFixtureAsync(
        string sessionToken,
        Guid characterId,
        string workload,
        string runId,
        string fixtureSecret,
        CancellationToken cancellationToken)
    {
        return SendAsync<FullStackStackStressInventoryFixtureResponse>(
            group,
            "stress_inventory_fixture",
            HttpMethod.Post,
            $"/api/development/stack-stress/characters/{characterId:D}/inventory-fixture",
            new FullStackStackStressInventoryFixtureRequest(workload, runId),
            sessionToken,
            cancellationToken,
            fixtureSecret);
    }

    public Task<FullStackStackStressKitResponse> SeedKitAsync(
        string sessionToken,
        Guid characterId,
        string kit,
        string runId,
        string fixtureSecret,
        CancellationToken cancellationToken)
    {
        return SendAsync<FullStackStackStressKitResponse>(
            group,
            "stress_kit_fixture",
            HttpMethod.Post,
            $"/api/development/stack-stress/characters/{characterId:D}/kit",
            new FullStackStackStressKitRequest(kit, runId),
            sessionToken,
            cancellationToken,
            fixtureSecret);
    }

    public Task<FullStackStackStressLootHotspotResponse> CreateLootHotspotAsync(
        string sessionToken,
        FullStackStackStressLootHotspotRequest request,
        string fixtureSecret,
        CancellationToken cancellationToken)
    {
        return SendAsync<FullStackStackStressLootHotspotResponse>(
            group,
            "stress_loot_hotspot_fixture",
            HttpMethod.Post,
            "/api/development/stack-stress/loot-hotspot",
            request,
            sessionToken,
            cancellationToken,
            fixtureSecret);
    }

    public Task LogoutAsync(
        string sessionToken,
        CancellationToken cancellationToken)
    {
        return SendNoContentAsync(
            directory,
            "account_logout",
            HttpMethod.Post,
            "/api/accounts/logout",
            null,
            sessionToken,
            cancellationToken);
    }

    private async Task<T> SendAsync<T>(
        HttpClient service,
        string operation,
        HttpMethod method,
        string path,
        object? body,
        string? sessionToken,
        CancellationToken cancellationToken,
        string? fixtureSecret = null,
        bool paceRateLimit = false,
        bool retryBusy = false,
        Action? busyWaited = null)
    {
        var started = Stopwatch.GetTimestamp();
        try
        {
            using var response = await SendPacedAsync(
                service,
                operation,
                () => CreateRequest(method, path, body, sessionToken, fixtureSecret),
                paceRateLimit,
                retryBusy,
                busyWaited,
                timestamp => started = timestamp,
                cancellationToken);
            var statusCode = (int)response.StatusCode;
            if (!response.IsSuccessStatusCode)
            {
                var problem = await TryReadProblemAsync(response, cancellationToken);
                var code = problem?.Code ?? $"http_{statusCode}";
                var message = problem?.Detail
                    ?? $"{NameOf(service)} returned HTTP {statusCode} {response.ReasonPhrase}.";
                metrics.Record(operation, ElapsedMilliseconds(started), statusCode, code);
                throw new FullStackApiException(code, message, statusCode);
            }

            T? value;
            try
            {
                value = await response.Content.ReadFromJsonAsync<T>(
                    JsonOptions,
                    cancellationToken);
            }
            catch (JsonException exception)
            {
                metrics.Record(
                    operation,
                    ElapsedMilliseconds(started),
                    statusCode,
                    "invalid_response");
                throw new FullStackApiException(
                    "invalid_response",
                    $"{NameOf(service)} returned invalid JSON: {exception.Message}",
                    statusCode);
            }

            if (value is null)
            {
                metrics.Record(
                    operation,
                    ElapsedMilliseconds(started),
                    statusCode,
                    "invalid_response");
                throw new FullStackApiException(
                    "invalid_response",
                    $"{NameOf(service)} returned an empty JSON response.",
                    statusCode);
            }

            metrics.Record(operation, ElapsedMilliseconds(started), statusCode, null);
            return value;
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            metrics.Record(operation, ElapsedMilliseconds(started), 0, "http_timeout");
            throw new FullStackApiException(
                "http_timeout",
                $"{NameOf(service)} did not complete {operation} before the HTTP timeout.",
                0);
        }
        catch (HttpRequestException exception)
        {
            metrics.Record(operation, ElapsedMilliseconds(started), 0, "http_unavailable");
            throw new FullStackApiException("http_unavailable", exception.Message, 0);
        }
    }

    // Sends the request; a paced one that is answered 429 waits for Retry-After, at most a
    // minute, and is sent again, one that may retry auth_busy waits for its Retry-After as
    // BusyWait says, and only the attempt that counts is timed.
    private async Task<HttpResponseMessage> SendPacedAsync(
        HttpClient service,
        string operation,
        Func<HttpRequestMessage> createRequest,
        bool paceRateLimit,
        bool retryBusy,
        Action? busyWaited,
        Action<long> attemptStarted,
        CancellationToken cancellationToken)
    {
        var rateLimitWaits = 0;
        var busyWaits = 0;
        while (true)
        {
            attemptStarted(Stopwatch.GetTimestamp());
            using var request = createRequest();
            var response = await service.SendAsync(request, cancellationToken);
            if (paceRateLimit
                && response.StatusCode == System.Net.HttpStatusCode.TooManyRequests
                && rateLimitWaits < MaximumRateLimitWaits)
            {
                rateLimitWaits++;
                metrics.RecordRateLimitWait(operation);
                var wait = response.Headers.RetryAfter?.Delta ?? TimeSpan.FromSeconds(5);
                response.Dispose();
                await Task.Delay(wait < LongestRateLimitWait ? wait : LongestRateLimitWait, cancellationToken);
                continue;
            }

            if (retryBusy
                && busyWaits < MaximumBusyWaits
                && response.StatusCode == System.Net.HttpStatusCode.ServiceUnavailable
                && await IsAuthBusyAsync(response, cancellationToken))
            {
                busyWaits++;
                metrics.RecordBusyWait(operation);
                busyWaited?.Invoke();
                var wait = BusyWait(response.Headers.RetryAfter?.Delta);
                response.Dispose();
                await Task.Delay(wait, cancellationToken);
                continue;
            }

            return response;
        }
    }

    private async Task SendNoContentAsync(
        HttpClient service,
        string operation,
        HttpMethod method,
        string path,
        object? body,
        string? sessionToken,
        CancellationToken cancellationToken,
        string? fixtureSecret = null)
    {
        var started = Stopwatch.GetTimestamp();
        try
        {
            using var request = CreateRequest(
                method,
                path,
                body,
                sessionToken,
                fixtureSecret);
            using var response = await service.SendAsync(request, cancellationToken);
            var statusCode = (int)response.StatusCode;
            if (!response.IsSuccessStatusCode)
            {
                var problem = await TryReadProblemAsync(response, cancellationToken);
                var code = problem?.Code ?? $"http_{statusCode}";
                var message = problem?.Detail
                    ?? $"{NameOf(service)} returned HTTP {statusCode} {response.ReasonPhrase}.";
                metrics.Record(operation, ElapsedMilliseconds(started), statusCode, code);
                throw new FullStackApiException(code, message, statusCode);
            }

            metrics.Record(operation, ElapsedMilliseconds(started), statusCode, null);
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            metrics.Record(operation, ElapsedMilliseconds(started), 0, "http_timeout");
            throw new FullStackApiException(
                "http_timeout",
                $"{NameOf(service)} did not complete {operation} before the HTTP timeout.",
                0);
        }
        catch (HttpRequestException exception)
        {
            metrics.Record(operation, ElapsedMilliseconds(started), 0, "http_unavailable");
            throw new FullStackApiException("http_unavailable", exception.Message, 0);
        }
    }

    private static HttpRequestMessage CreateRequest(
        HttpMethod method,
        string path,
        object? body,
        string? sessionToken,
        string? fixtureSecret)
    {
        var request = new HttpRequestMessage(method, path);
        if (body is not null)
        {
            request.Content = JsonContent.Create(body, options: JsonOptions);
        }

        if (!string.IsNullOrWhiteSpace(sessionToken))
        {
            request.Headers.Authorization = new AuthenticationHeaderValue(
                "Bearer",
                sessionToken);
        }

        if (!string.IsNullOrWhiteSpace(fixtureSecret))
        {
            request.Headers.Add("X-Stack-Stress-Fixture-Key", fixtureSecret);
        }

        return request;
    }

    // Reads the buffered body as text, so the caller can still read the problem of an answer
    // that is not auth_busy.
    private static async Task<bool> IsAuthBusyAsync(
        HttpResponseMessage response,
        CancellationToken cancellationToken)
    {
        try
        {
            var body = await response.Content.ReadAsStringAsync(cancellationToken);
            return JsonSerializer.Deserialize<FullStackProblem>(body, JsonOptions)?.Code == AuthBusyCode;
        }
        catch (JsonException)
        {
            return false;
        }
    }

    private static async Task<FullStackProblem?> TryReadProblemAsync(
        HttpResponseMessage response,
        CancellationToken cancellationToken)
    {
        try
        {
            return await response.Content.ReadFromJsonAsync<FullStackProblem>(
                JsonOptions,
                cancellationToken);
        }
        catch (JsonException)
        {
            return null;
        }
    }

    private string NameOf(HttpClient service) => ReferenceEquals(service, directory) ? "DirectoryService" : "GameService";

    private static double ElapsedMilliseconds(long started)
    {
        return Stopwatch.GetElapsedTime(started).TotalMilliseconds;
    }
}

public sealed class FullStackApiException(
    string code,
    string message,
    int statusCode) : Exception(message)
{
    public string Code { get; } = code;

    public int StatusCode { get; } = statusCode;
}

public sealed record FullStackRegisterRequest(string Email, string Username, string Password);

public sealed record FullStackLoginRequest(string Login, string Password);

public sealed record FullStackAuthResponse(
    Guid AccountId,
    string Username,
    Guid SessionId,
    string SessionToken,
    DateTime ExpiresAt);

public sealed record FullStackCreateCharacterRequest(string Name);

public sealed record FullStackCharacterResponse(
    Guid Id,
    string Name,
    long Currency,
    DateTime CreatedAt);

public sealed record FullStackShardResponse(
    string Id,
    string DisplayName,
    string WorldId,
    string FleetId,
    string FleetDisplayName,
    string RegionCode,
    string RuleSet,
    bool IsOnline,
    int ActivePlayers,
    int Capacity)
{
    // Where the client reaches the Shard's group, by the rule of ShardGroupAddress.
    public string? GameServiceAddress { get; init; }
}

// The join names the protocol version and simulation revision of this build, as a player's client
// does, so a worker of other versions refuses it before a ticket exists.
public sealed record FullStackJoinShardRequest(
    Guid CharacterId,
    int ProtocolVersion,
    string SimulationRevision,
    string WorldId,
    string CollisionRevision,
    string ContentRevision);

public sealed record FullStackSimulationEndpointResponse(
    string WorkerId,
    string RuntimeId,
    string Host,
    int UdpPort,
    int ProtocolVersion,
    string SimulationRevision,
    string CollisionRevision);

public sealed record FullStackJoinShardResponse(
    FullStackShardResponse Shard,
    FullStackSimulationEndpointResponse Endpoint,
    Guid CharacterId,
    Guid JoinTicketId,
    byte[] TransportKey,
    DateTime ExpiresAt,
    bool IsReconnect);

public sealed record FullStackProblem(string? Code, string? Detail);

public sealed record FullStackItemInstanceResponse(
    Guid ItemInstanceId,
    string DefinitionId,
    int Quantity,
    long Revision);

public sealed record FullStackItemSlotResponse(
    int SlotIndex,
    string SlotKind,
    IReadOnlyList<string> AcceptedTags,
    FullStackItemInstanceResponse? Item);

public sealed record FullStackItemContainerResponse(
    Guid ContainerId,
    string ContainerType,
    long Revision,
    int? SlotCapacity,
    IReadOnlyList<FullStackItemSlotResponse> Slots);

public sealed record FullStackEquipmentSlotResponse(
    string EquipmentSlotId,
    int SortOrder,
    FullStackItemInstanceResponse? Item);

public sealed record FullStackEquippedBagResponse(
    FullStackItemInstanceResponse Item,
    FullStackItemContainerResponse Contents);

public sealed record FullStackRecoveryStorageResponse(
    Guid ContainerId,
    long Revision,
    IReadOnlyList<object> Deliveries);

public sealed record FullStackCharacterInventoryResponse(
    Guid CharacterId,
    string CatalogRevision,
    long ItemStateRevision,
    FullStackItemContainerResponse PermanentInventory,
    IReadOnlyList<FullStackEquipmentSlotResponse> Equipment,
    FullStackEquippedBagResponse? EquippedBag,
    FullStackItemContainerResponse Bank,
    FullStackRecoveryStorageResponse RecoveryStorage,
    long CarriedWeight,
    long CarryCapacity,
    int LoadRatioBasisPoints,
    int MovementMultiplierBasisPoints)
{
    public long Currency { get; init; }
}

public sealed record FullStackStackStressInventoryFixtureRequest(
    string Workload,
    string RunId);

public sealed record FullStackStackStressInventoryFixtureResponse(
    string Workload,
    FullStackCharacterInventoryResponse Inventory,
    string InventoryDefinitionId,
    string LootDefinitionId);

public sealed record FullStackStackStressKitRequest(string Kit, string RunId);

public sealed record FullStackStackStressKitResponse(
    string Kit,
    FullStackCharacterInventoryResponse Inventory);

public sealed record FullStackStackStressLootHotspotRequest(
    string RunId,
    Guid CharacterId,
    string ShardId,
    double PositionX,
    double PositionY,
    double PositionZ,
    double LifetimeSeconds);

public sealed record FullStackStackStressLootHotspotResponse(
    Guid CorpseId,
    string LootDefinitionId,
    int LootStacks,
    int QuantityPerStack,
    DateTime ExpiresAt);
