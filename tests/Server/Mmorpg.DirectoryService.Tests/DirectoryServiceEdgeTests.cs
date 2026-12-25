using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.Extensions.DependencyInjection;
using Mmorpg.GameService.Platform.Health;
using Mmorpg.GameService.Testing;
using Mmorpg.Testing;

namespace Mmorpg.DirectoryService.Tests;

// DirectoryService as the proxy, the prober and a client from before it meet it. The test client
// connects from 127.0.0.1, so trusting that address makes it a proxy on the same host.
public sealed class DirectoryServiceEdgeTests
{
    private const string FirstClient = "203.0.113.20";
    private const string SecondClient = "203.0.113.21";

    [PostgresIntegrationFact]
    public async Task TheLoginLimitCountsEachClientBehindATrustedProxy()
    {
        await using var directory = await StartBehindAsync("127.0.0.1");
        using var client = new HttpClient { BaseAddress = directory.Address };

        Assert.Equal(HttpStatusCode.BadRequest, await LoginAsync(client, FirstClient));
        Assert.Equal(HttpStatusCode.BadRequest, await LoginAsync(client, FirstClient));
        Assert.Equal(HttpStatusCode.TooManyRequests, await LoginAsync(client, FirstClient));
        Assert.Equal(HttpStatusCode.BadRequest, await LoginAsync(client, SecondClient));
    }

    // A caller that is not a trusted proxy keeps its own address, so naming another client in
    // X-Forwarded-For neither escapes its limit nor fails the request.
    [PostgresIntegrationFact]
    public async Task AForwardedAddressFromAnUntrustedCallerIsIgnored()
    {
        await using var directory = await StartBehindAsync("10.0.0.1");
        using var client = new HttpClient { BaseAddress = directory.Address };

        Assert.Equal(HttpStatusCode.BadRequest, await LoginAsync(client, FirstClient));
        Assert.Equal(HttpStatusCode.BadRequest, await LoginAsync(client, SecondClient));
        Assert.Equal(HttpStatusCode.TooManyRequests, await LoginAsync(client, "203.0.113.22"));
    }

    // Nothing listens at the address of Redis in these tests.
    [PostgresIntegrationFact]
    public async Task ARedisThatIsDownDoesNotTakeAServiceOutOfRotationThatDoesNotUseIt()
    {
        await using var disabled = await DirectoryTestService.CreateAsync();
        await using var enabled = await DirectoryTestService.CreateAsync(new() { ["RedisAcceleration:Enabled"] = "true" });

        var without = await disabled.Services.GetRequiredService<ServiceHealthService>().CheckReadinessAsync(CancellationToken.None);
        var with = await enabled.Services.GetRequiredService<ServiceHealthService>().CheckReadinessAsync(CancellationToken.None);

        Assert.Equal("ready", without.Status);
        Assert.Equal(["postgres"], without.Dependencies.Select(dependency => dependency.Name));
        Assert.Equal("not_ready", with.Status);
        Assert.Equal(["postgres", "redis"], with.Dependencies.Select(dependency => dependency.Name));
    }

    // It reads only format 1 and then tells the player to update, so nothing else may be in here.
    [PostgresIntegrationFact]
    public async Task AClientFromBeforeTheSwitchHearsThatItMustUpdate()
    {
        await using var directory = await DirectoryTestService.CreateAsync();
        await directory.StartAsync();
        using var client = new HttpClient { BaseAddress = directory.Address };

        using var response = await client.GetAsync("/api/content", TestContext.Current.CancellationToken);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal("application/json", response.Content.Headers.ContentType?.MediaType);
        Assert.True(response.Headers.CacheControl?.NoStore);
        using var manifest = JsonDocument.Parse(await response.Content.ReadAsStringAsync(TestContext.Current.CancellationToken));
        Assert.Equal(
            """{"formatVersion":2,"contentRevision":"","assetReleaseUrl":"","files":[]}""",
            JsonSerializer.Serialize(manifest.RootElement));
    }

    private static async Task<DirectoryTestService> StartBehindAsync(string trustedProxies)
    {
        var directory = await DirectoryTestService.CreateAsync(new()
        {
            ["Http:TrustedProxies"] = trustedProxies,
            ["RateLimiting:Authentication:PermitLimit"] = "2"
        });
        await directory.StartAsync();
        return directory;
    }

    private static async Task<HttpStatusCode> LoginAsync(HttpClient client, string forwardedFor)
    {
        using var request = new HttpRequestMessage(HttpMethod.Post, "/api/accounts/login")
        {
            // Empty credentials are refused before PostgreSQL, after the limit counted them.
            Content = JsonContent.Create(new { login = "", password = "" })
        };
        request.Headers.Add("X-Forwarded-For", forwardedFor);
        using var response = await client.SendAsync(request, TestContext.Current.CancellationToken);
        return response.StatusCode;
    }
}
