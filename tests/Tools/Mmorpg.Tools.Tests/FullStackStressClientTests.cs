using System.Net;
using System.Net.Http.Json;
using Mmorpg.Tools.StackStressGenerator;

namespace Mmorpg.Tools.Tests;

public sealed class FullStackStressClientTests
{
    [Fact]
    public async Task RegisterUsesNormalAccountEndpointAndRecordsLatency()
    {
        string? requestPath = null;
        string? requestBody = null;
        using var handler = new StubHttpMessageHandler(async request =>
        {
            requestPath = request.RequestUri?.AbsolutePath;
            requestBody = await request.Content!.ReadAsStringAsync();
            return new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = JsonContent.Create(new FullStackAuthResponse(
                    Guid.NewGuid(),
                    "stress_run_1",
                    Guid.NewGuid(),
                    "session-token",
                    DateTime.UtcNow.AddHours(1)))
            };
        });
        using var httpClient = new HttpClient(handler)
        {
            BaseAddress = new Uri("http://127.0.0.1:5000")
        };
        var metrics = new FullStackStressMetrics(1337);
        var client = new FullStackStressClient(httpClient, metrics);

        var response = await client.RegisterAsync(
            "stress@example.test",
            "stress_run_1",
            "TestPassword123!",
            CancellationToken.None);

        Assert.Equal("/api/accounts/register", requestPath);
        Assert.Contains("stress_run_1", requestBody, StringComparison.Ordinal);
        Assert.Equal("session-token", response.SessionToken);
        var operation = metrics.Capture()["account_register"];
        Assert.Equal(1, operation.Requests);
        Assert.Equal(1, operation.Successes);
        Assert.Equal(0, operation.Failures);
        Assert.NotNull(operation.Latency);
    }

    // Provisioning honours the authentication limit like a patient client: it waits for the
    // Retry-After of every 429 and sends again, and the report counts the waits.
    [Fact]
    public async Task ProvisioningWaitsOutTheRateLimitAndCountsTheWaits()
    {
        var attempts = 0;
        using var handler = new StubHttpMessageHandler(_ =>
        {
            attempts++;
            if (attempts <= 2)
            {
                var limited = new HttpResponseMessage(HttpStatusCode.TooManyRequests)
                {
                    Content = JsonContent.Create(new { code = "rate_limit_exceeded", detail = "Too many attempts." })
                };
                limited.Headers.RetryAfter = new System.Net.Http.Headers.RetryConditionHeaderValue(TimeSpan.Zero);
                return Task.FromResult(limited);
            }

            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = JsonContent.Create(new FullStackAuthResponse(
                    Guid.NewGuid(),
                    "stress_run_1",
                    Guid.NewGuid(),
                    "session-token",
                    DateTime.UtcNow.AddHours(1)))
            });
        });
        using var httpClient = new HttpClient(handler)
        {
            BaseAddress = new Uri("http://127.0.0.1:5000")
        };
        var metrics = new FullStackStressMetrics(1337);
        var client = new FullStackStressClient(httpClient, metrics);

        var response = await client.LoginAsync(
            "stress_run_1",
            "TestPassword123!",
            CancellationToken.None,
            paceRateLimit: true);

        Assert.Equal("session-token", response.SessionToken);
        Assert.Equal(3, attempts);
        var operation = metrics.Capture()["account_login"];
        Assert.Equal(1, operation.Requests);
        Assert.Equal(1, operation.Successes);
        Assert.Equal(0, operation.Failures);
        Assert.Equal(2, operation.RateLimitWaits);
    }

    // A login refused by GameService's password hashing lane waits its Retry-After and sends
    // again; the refusal is counted as a wait, never as a failure.
    [Fact]
    public async Task ALoginWaitsOutAuthBusyAndCountsTheWait()
    {
        var attempts = 0;
        using var handler = new StubHttpMessageHandler(_ =>
        {
            attempts++;
            if (attempts == 1)
            {
                var busy = new HttpResponseMessage(HttpStatusCode.ServiceUnavailable)
                {
                    Content = JsonContent.Create(new { code = "auth_busy", detail = "Busy." })
                };
                busy.Headers.RetryAfter = new System.Net.Http.Headers.RetryConditionHeaderValue(TimeSpan.FromSeconds(1));
                return Task.FromResult(busy);
            }

            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = JsonContent.Create(new FullStackAuthResponse(
                    Guid.NewGuid(),
                    "stress_run_1",
                    Guid.NewGuid(),
                    "session-token",
                    DateTime.UtcNow.AddHours(1)))
            });
        });
        using var httpClient = new HttpClient(handler) { BaseAddress = new Uri("http://127.0.0.1:5000") };
        var metrics = new FullStackStressMetrics(1337);
        var client = new FullStackStressClient(httpClient, metrics);
        var waited = 0;

        var response = await client.LoginAsync(
            "stress_run_1",
            "TestPassword123!",
            CancellationToken.None,
            busyWaited: () => waited++);

        Assert.Equal("session-token", response.SessionToken);
        Assert.Equal(2, attempts);
        Assert.Equal(1, waited);
        var operation = metrics.Capture()["account_login"];
        Assert.Equal(1, operation.Requests);
        Assert.Equal(0, operation.Failures);
        Assert.Equal(1, operation.BusyWaits);
    }

    // Another 503, such as a session cache that could not store a tombstone, is a failure.
    [Fact]
    public async Task AnotherServiceUnavailableIsNotWaitedOut()
    {
        var attempts = 0;
        using var handler = new StubHttpMessageHandler(_ =>
        {
            attempts++;
            var unavailable = new HttpResponseMessage(HttpStatusCode.ServiceUnavailable)
            {
                Content = JsonContent.Create(new { code = "session_cache_invalidation_unavailable", detail = "Redis." })
            };
            unavailable.Headers.RetryAfter = new System.Net.Http.Headers.RetryConditionHeaderValue(TimeSpan.FromSeconds(1));
            return Task.FromResult(unavailable);
        });
        using var httpClient = new HttpClient(handler) { BaseAddress = new Uri("http://127.0.0.1:5000") };
        var metrics = new FullStackStressMetrics(1337);
        var client = new FullStackStressClient(httpClient, metrics);

        var exception = await Assert.ThrowsAsync<FullStackApiException>(() =>
            client.LoginAsync("stress_run_1", "TestPassword123!", CancellationToken.None));

        Assert.Equal("session_cache_invalidation_unavailable", exception.Code);
        Assert.Equal(1, attempts);
        Assert.Equal(1, metrics.Capture()["account_login"].Failures);
    }

    [Fact]
    public void ABusyWaitKeepsRetryAfterBetweenOneAndThirtySeconds()
    {
        Assert.Equal(TimeSpan.FromSeconds(5), FullStackStressClient.BusyWait(null));
        Assert.Equal(TimeSpan.FromSeconds(5), FullStackStressClient.BusyWait(TimeSpan.Zero));
        Assert.Equal(TimeSpan.FromSeconds(1), FullStackStressClient.BusyWait(TimeSpan.FromMilliseconds(200)));
        Assert.Equal(TimeSpan.FromSeconds(7), FullStackStressClient.BusyWait(TimeSpan.FromSeconds(7)));
        Assert.Equal(TimeSpan.FromSeconds(30), FullStackStressClient.BusyWait(TimeSpan.FromSeconds(90)));
    }

    [Fact]
    public async Task RateLimitProblemPreservesStableFailureCode()
    {
        using var handler = new StubHttpMessageHandler(_ =>
            Task.FromResult(new HttpResponseMessage(HttpStatusCode.TooManyRequests)
            {
                Content = JsonContent.Create(new
                {
                    code = "rate_limit_exceeded",
                    detail = "Too many authentication attempts."
                })
            }));
        using var httpClient = new HttpClient(handler)
        {
            BaseAddress = new Uri("http://127.0.0.1:5000")
        };
        var metrics = new FullStackStressMetrics(1337);
        var client = new FullStackStressClient(httpClient, metrics);

        var exception = await Assert.ThrowsAsync<FullStackApiException>(() =>
            client.LoginAsync(
                "stress_run_1",
                "TestPassword123!",
                CancellationToken.None));

        Assert.Equal("rate_limit_exceeded", exception.Code);
        Assert.Equal(429, exception.StatusCode);
        var operation = metrics.Capture()["account_login"];
        Assert.Equal(1, operation.Failures);
        Assert.Equal(1, operation.FailureCodes["rate_limit_exceeded"]);
    }

    [Fact]
    public async Task SessionValidationUsesAuthenticatedNoContentEndpoint()
    {
        string? requestPath = null;
        string? authorization = null;
        using var handler = new StubHttpMessageHandler(request =>
        {
            requestPath = request.RequestUri?.AbsolutePath;
            authorization = request.Headers.Authorization?.ToString();
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.NoContent));
        });
        using var httpClient = new HttpClient(handler)
        {
            BaseAddress = new Uri("http://127.0.0.1:5000")
        };
        var metrics = new FullStackStressMetrics(1337);
        var client = new FullStackStressClient(httpClient, metrics);

        await client.ValidateSessionAsync("session-token", CancellationToken.None);

        Assert.Equal("/api/accounts/session", requestPath);
        Assert.Equal("Bearer session-token", authorization);
        Assert.Equal(1, metrics.Capture()["account_session_validate"].Successes);
    }

    [Fact]
    public async Task LootFixtureUsesGuardedDevelopmentEndpointAndAuthorityHeader()
    {
        string? requestPath = null;
        string? authority = null;
        string? authorization = null;
        var corpseId = Guid.NewGuid();
        using var handler = new StubHttpMessageHandler(request =>
        {
            requestPath = request.RequestUri?.AbsolutePath;
            authority = request.Headers.GetValues("X-Stack-Stress-Fixture-Key").Single();
            authorization = request.Headers.Authorization?.ToString();
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = JsonContent.Create(new FullStackStackStressLootHotspotResponse(
                    corpseId,
                    "fixture.ore",
                    24,
                    50,
                    DateTime.UtcNow.AddMinutes(5)))
            });
        });
        using var httpClient = new HttpClient(handler)
        {
            BaseAddress = new Uri("http://127.0.0.1:5000")
        };
        var client = new FullStackStressClient(
            httpClient,
            new FullStackStressMetrics(1337));

        var response = await client.CreateLootHotspotAsync(
            "account-session",
            new FullStackStackStressLootHotspotRequest(
                "run123",
                Guid.NewGuid(),
                "shard-1",
                0,
                0,
                -16,
                300),
            "fixture-secret-that-is-long-enough-2026",
            CancellationToken.None);

        Assert.Equal("/api/development/stack-stress/loot-hotspot", requestPath);
        Assert.Equal("fixture-secret-that-is-long-enough-2026", authority);
        Assert.Equal("Bearer account-session", authorization);
        Assert.Equal(corpseId, response.CorpseId);
    }

    // The join names the versions of this build, so a worker of other versions refuses it with a
    // code before a ticket exists.
    [Fact]
    public async Task JoinNamesTheProtocolVersionAndSimulationRevisionOfThisBuild()
    {
        string? requestPath = null;
        string? requestBody = null;
        using var handler = new StubHttpMessageHandler(async request =>
        {
            if (request.RequestUri?.AbsolutePath == "/api/content")
            {
                return new HttpResponseMessage(HttpStatusCode.OK)
                {
                    Content = System.Net.Http.Json.JsonContent.Create(new { contentRevision = "current" })
                };
            }

            requestPath = request.RequestUri?.AbsolutePath;
            requestBody = await request.Content!.ReadAsStringAsync();
            return new HttpResponseMessage(HttpStatusCode.Conflict)
            {
                Content = JsonContent.Create(new { code = "incompatible_protocol", detail = "Update." })
            };
        });
        using var httpClient = new HttpClient(handler) { BaseAddress = new Uri("http://127.0.0.1:5000") };
        var client = new FullStackStressClient(httpClient, new FullStackStressMetrics(1337));
        var characterId = Guid.NewGuid();

        await Assert.ThrowsAnyAsync<Exception>(() => client.JoinShardAsync(
            "session-token",
            "local-shard-1",
            "world",
            "collision",
            characterId,
            CancellationToken.None));

        Assert.Equal("/api/shards/local-shard-1/join", requestPath);
        using var body = System.Text.Json.JsonDocument.Parse(requestBody!);
        Assert.Equal("world", body.RootElement.GetProperty("worldId").GetString());
        Assert.Equal("collision", body.RootElement.GetProperty("collisionRevision").GetString());
        Assert.Equal("current", body.RootElement.GetProperty("contentRevision").GetString());
        Assert.Equal(characterId, body.RootElement.GetProperty("characterId").GetGuid());
        Assert.Equal(
            Mmorpg.GameProtocol.RealtimeProtocol.Version,
            body.RootElement.GetProperty("protocolVersion").GetInt32());
        Assert.Equal(
            Mmorpg.GameSimulation.GameSimulationCompatibility.Revision,
            body.RootElement.GetProperty("simulationRevision").GetString());
    }

    private sealed class StubHttpMessageHandler(
        Func<HttpRequestMessage, Task<HttpResponseMessage>> handler) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(
            HttpRequestMessage request,
            CancellationToken cancellationToken)
        {
            cancellationToken.ThrowIfCancellationRequested();
            return handler(request);
        }
    }
}
