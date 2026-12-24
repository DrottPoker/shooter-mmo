using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using Mmorpg.GameService.Accounts.Calls;
using Mmorpg.GameService.Accounts.Contracts;
using Mmorpg.GameService.Testing;
using Mmorpg.Testing;

namespace Mmorpg.DirectoryService.Tests;

// DirectoryService on a real socket, with a Shard Group on another.
public sealed class DirectoryServiceHostTests
{
    private const string Password = "TestPass123!";

    [PostgresIntegrationFact]
    public async Task APlayerRegistersLogsInAndJoinsAShardOfTheGroup()
    {
        await using var group = await TestShardGroup.StartAsync();
        await using var directory = await DirectoryTestService.CreateAsync(group.DirectorySettings);
        await directory.StartAsync();
        await group.ReportToAsync(directory);
        using var client = new HttpClient { BaseAddress = directory.Address };
        Assert.Equal((HttpStatusCode.OK, "ready"), await ReadinessAsync(client));

        await RegisterAsync(client);
        await LogInAsync(client);
        var hero = await SendAsync(client, HttpMethod.Post, "/api/characters", new { name = "Socket Hero" });
        Assert.Equal(HttpStatusCode.OK, hero.Status);
        var heroId = hero.Body.GetProperty("id").GetGuid();
        var characters = await SendAsync(client, HttpMethod.Get, "/api/characters");
        Assert.Equal([heroId], characters.Body.EnumerateArray().Select(character => character.GetProperty("id").GetGuid()));
        var joined = await SendAsync(
            client,
            HttpMethod.Post,
            $"/api/shards/{TestShardGroup.ShardId}/join",
            PostgresIntegrationTestContext.CreateJoinRequest(heroId));

        Assert.Equal(HttpStatusCode.OK, joined.Status);
        Assert.Equal(TestShardGroup.ShardId, joined.Body.GetProperty("shard").GetProperty("id").GetString());
        Assert.Equal(1, await group.Context.ExecuteScalarIntAsync("select count(*) from simulation_join_tickets;"));
        Assert.Equal(1, await group.Context.ExecuteScalarIntAsync($"select count(*) from characters where id = '{heroId}';"));
    }

    // The directory goes on without its group: who has a login keeps it, character select shows what
    // it showed last, and what needs the group says so. Taking the directory out of rotation would
    // help nobody, so it stays ready.
    [PostgresIntegrationFact]
    public async Task AGroupThatStopsTakesOnlyItsOwnPartWithIt()
    {
        await using var group = await TestShardGroup.StartAsync();
        await using var directory = await DirectoryTestService.CreateAsync(group.DirectorySettings);
        await directory.StartAsync();
        await group.ReportToAsync(directory);
        using var client = new HttpClient { BaseAddress = directory.Address };
        await RegisterAsync(client);
        await LogInAsync(client);
        var hero = await SendAsync(client, HttpMethod.Post, "/api/characters", new { name = "Socket Hero" });
        await SendAsync(client, HttpMethod.Get, "/api/characters");

        await group.StopAsync();

        await LogInAsync(client);
        Assert.Equal(HttpStatusCode.OK, (await SendAsync(client, HttpMethod.Get, "/api/accounts/me")).Status);
        var characters = await SendAsync(client, HttpMethod.Get, "/api/characters");
        Assert.Equal(
            [hero.Body.GetProperty("id").GetGuid()],
            characters.Body.EnumerateArray().Select(character => character.GetProperty("id").GetGuid()));
        Assert.All(
            [
                await SendAsync(client, HttpMethod.Get, "/api/character-appearance"),
                await SendAsync(client, HttpMethod.Post, "/api/characters", new { name = "Second Hero" }),
                await SendAsync(
                    client,
                    HttpMethod.Post,
                    $"/api/shards/{TestShardGroup.ShardId}/join",
                    PostgresIntegrationTestContext.CreateJoinRequest(hero.Body.GetProperty("id").GetGuid()))
            ],
            refused =>
            {
                Assert.Equal(HttpStatusCode.ServiceUnavailable, refused.Status);
                Assert.Equal("shard_group_unavailable", refused.Body.GetProperty("code").GetString());
            });
        Assert.Equal((HttpStatusCode.OK, "ready"), await ReadinessAsync(client));
    }

    // While the directory did not run nobody could reach it, so its groups were not silent, and no
    // join may take the player of one of them for gone.
    [PostgresIntegrationFact]
    public async Task TheSilenceOfAGroupBeginsWhenTheDirectoryStarts()
    {
        await using var directory = await DirectoryTestService.CreateAsync();
        await directory.DataSource.ExecuteAsync(
            "insert into shard_group_contacts (group_id, heard_at) values ('group-1', now() - interval '1 hour');");

        await directory.StartAsync();

        Assert.Equal("true", await directory.DataSource.ReadTextAsync(
            "select (heard_at > now() - interval '1 minute')::text from shard_group_contacts;"));
    }

    // A player's request has a small limit. A group that reports a full worker has its own.
    [PostgresIntegrationFact]
    public async Task OnlyACallOfAGroupMayBeLarge()
    {
        await using var directory = await DirectoryTestService.CreateAsync();
        await directory.StartAsync();
        using var client = new HttpClient { BaseAddress = directory.Address };
        var caller = new DirectoryClient(
            new ServiceCaller(
                client,
                ShardGroups.First,
                SplitServiceHost.SecretOf(ShardGroups.First),
                DirectoryClient.Unavailable,
                Microsoft.Extensions.Logging.Abstractions.NullLogger<ServiceCaller>.Instance),
            ShardGroups.First);
        var confirmed = Enumerable.Range(0, 20_000).Select(_ => Guid.NewGuid()).ToArray();
        Assert.True(JsonSerializer.SerializeToUtf8Bytes(confirmed).Length > DirectoryServiceComposition.MaximumRequestBodyBytes);

        await caller.ConfirmAsync(ShardGroups.First, confirmed, TestContext.Current.CancellationToken);
        using var tooLarge = new StringContent(
            new string(' ', (int)DirectoryServiceComposition.MaximumRequestBodyBytes) + "{}", Encoding.UTF8, "application/json");
        using var refused = await client.PostAsync("/api/accounts/login", tooLarge, TestContext.Current.CancellationToken);

        Assert.Equal(HttpStatusCode.RequestEntityTooLarge, refused.StatusCode);
    }

    [PostgresIntegrationFact]
    public async Task ACallWithoutTheSecretOfItsGroupIsRefused()
    {
        await using var directory = await DirectoryTestService.CreateAsync();
        await directory.StartAsync();
        using var client = new HttpClient { BaseAddress = directory.Address };

        var missing = await SendAsync(client, HttpMethod.Post, DirectoryCalls.CheckLogin.Path, "hash");
        client.DefaultRequestHeaders.Add(ShardGroupAuthentication.GroupIdHeader, ShardGroups.First);
        client.DefaultRequestHeaders.Add(ShardGroupAuthentication.SecretHeader, "another-secret");
        var wrong = await SendAsync(client, HttpMethod.Post, DirectoryCalls.CheckLogin.Path, "hash");

        Assert.Equal((HttpStatusCode.Unauthorized, HttpStatusCode.Unauthorized), (missing.Status, wrong.Status));
    }

    private static Task RegisterAsync(HttpClient client)
    {
        return AuthenticateAsync(client, "register", new { email = "socket@example.com", username = "socket_player", password = Password });
    }

    private static Task LogInAsync(HttpClient client)
    {
        return AuthenticateAsync(client, "login", new { login = "socket_player", password = Password });
    }

    private static async Task AuthenticateAsync(HttpClient client, string action, object request)
    {
        var answer = await SendAsync(client, HttpMethod.Post, $"/api/accounts/{action}", request);
        Assert.Equal(HttpStatusCode.OK, answer.Status);
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue(
            "Bearer", answer.Body.GetProperty("sessionToken").GetString());
    }

    private static async Task<(HttpStatusCode Status, JsonElement Body)> SendAsync(
        HttpClient client,
        HttpMethod method,
        string path,
        object? body = null)
    {
        using var request = new HttpRequestMessage(method, path);
        if (body is not null)
        {
            request.Content = JsonContent.Create(body);
        }

        using var response = await client.SendAsync(request, TestContext.Current.CancellationToken);
        return (response.StatusCode,
            await response.Content.ReadFromJsonAsync<JsonElement>(TestContext.Current.CancellationToken));
    }

    private static async Task<(HttpStatusCode Status, string? Readiness)> ReadinessAsync(HttpClient client)
    {
        var health = await SendAsync(client, HttpMethod.Get, "/health/ready");
        return (health.Status, health.Body.GetProperty("status").GetString());
    }
}
