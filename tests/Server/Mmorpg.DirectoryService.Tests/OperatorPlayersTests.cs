using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using Dapper;
using Mmorpg.GameService.Testing;
using Mmorpg.Testing;

namespace Mmorpg.DirectoryService.Tests;

// The operator routes of the directory over HTTP, as the control panel's server calls them.
public sealed class OperatorPlayersTests
{
    private const string Key = "an-operator-key-that-only-this-test-knows";
    private const string Password = "a-long-password";

    [PostgresIntegrationFact]
    public async Task OnlyTheOperatorKeyOpensTheRoutes()
    {
        await using var directory = await StartAsync();
        var player = await RegisterAsync(directory, "opened");

        foreach (var authorization in new[]
        {
            null,
            "Operator",
            "Operator " + Key + "x",
            "Social " + Key,
            "Bearer " + player.GetProperty("sessionToken").GetString()
        })
        {
            using var client = Client(directory, authorization);
            Assert.Equal(HttpStatusCode.Unauthorized, (await client.GetAsync("/internal/operator/players", Token)).StatusCode);
            Assert.Equal(HttpStatusCode.Unauthorized, (await ActAsync(client, player, "ban")).StatusCode);
        }

        using var operatorClient = Client(directory);
        Assert.Equal(HttpStatusCode.OK, (await operatorClient.GetAsync("/internal/operator/players", Token)).StatusCode);
    }

    [PostgresIntegrationFact]
    public async Task WithoutAConfiguredKeyNobodyGetsIn()
    {
        await using var directory = await DirectoryTestService.CreateAsync(new() { ["Operator:ServiceKey"] = "" });
        await directory.StartAsync();
        using var client = Client(directory, "Operator ");

        Assert.Equal(HttpStatusCode.Unauthorized, (await client.GetAsync("/internal/operator/players", Token)).StatusCode);
    }

    [PostgresIntegrationFact]
    public async Task ABanEndsTheLoginAndRefusesTheNextOneUntilItIsLifted()
    {
        await using var directory = await StartAsync();
        using var client = Client(directory);
        var player = await RegisterAsync(directory, "banned");
        var operation = Guid.NewGuid();

        Assert.Equal(HttpStatusCode.NoContent, (await ActAsync(client, player, "ban", operation: operation)).StatusCode);

        Assert.Equal(HttpStatusCode.Unauthorized, await UseAsync(directory, player));
        using var refused = await LoginAsync(directory, "banned");
        Assert.Equal(HttpStatusCode.Forbidden, refused.StatusCode);
        Assert.Equal("account_banned", await CodeOfAsync(refused));

        // Sent again, the same request changes nothing more, also after the ban was lifted.
        Assert.Equal(HttpStatusCode.NoContent, (await ActAsync(client, player, "unban")).StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, (await ActAsync(client, player, "ban", operation: operation)).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await LoginAsync(directory, "banned")).StatusCode);
        Assert.Equal("account_not_banned", await CodeOfAsync(await ActAsync(client, player, "unban")));
        Assert.Equal("operation_conflict", await CodeOfAsync(await ActAsync(client, player, "kick", operation: operation)));

        // Another duration is another request.
        Assert.Equal("operation_conflict", await CodeOfAsync(await ActAsync(client, player, "ban", 60, operation)));
        var timed = Guid.NewGuid();
        Assert.Equal(HttpStatusCode.NoContent, (await ActAsync(client, player, "mute", 60, timed)).StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, (await ActAsync(client, player, "mute", 60, timed)).StatusCode);
        Assert.Equal("operation_conflict", await CodeOfAsync(await ActAsync(client, player, "mute", 61, timed)));

        var detail = await ReadAsync(client, player);
        Assert.Equal(["mute", "unban", "ban"], detail.GetProperty("actions").EnumerateArray().Select(action => action.GetProperty("action").GetString()));
        Assert.Equal(JsonValueKind.Null, detail.GetProperty("player").GetProperty("ban").ValueKind);
    }

    // A login that runs at the same time either sees the ban or is ended by it.
    [PostgresIntegrationFact]
    public async Task NoLoginSurvivesABan()
    {
        await using var directory = await StartAsync();
        using var client = Client(directory);
        var player = await RegisterAsync(directory, "hurried");

        for (var round = 0; round < 5; round++)
        {
            var login = LoginAsync(directory, "hurried");
            await Task.Delay(round * 60, Token);
            Assert.Equal(HttpStatusCode.NoContent, (await ActAsync(client, player, "ban")).StatusCode);
            using var answer = await login;
            Assert.Contains(answer.StatusCode, new[] { HttpStatusCode.OK, HttpStatusCode.Forbidden });

            Assert.False((await ReadAsync(client, player)).GetProperty("isLoggedIn").GetBoolean());
            Assert.Equal(HttpStatusCode.NoContent, (await ActAsync(client, player, "unban")).StatusCode);
        }
    }

    // A wrong password says nothing about the ban.
    [PostgresIntegrationFact]
    public async Task OnlyTheOwnerOfTheAccountHearsOfTheBan()
    {
        await using var directory = await StartAsync();
        using var client = Client(directory);
        var player = await RegisterAsync(directory, "guessed");
        await ActAsync(client, player, "ban");

        using var guess = await LoginAsync(directory, "guessed", "another-password");

        Assert.Equal("invalid_credentials", await CodeOfAsync(guess));
    }

    [PostgresIntegrationFact]
    public async Task ABanWithAnEndStopsCountingThere()
    {
        await using var directory = await StartAsync();
        using var client = Client(directory);
        var player = await RegisterAsync(directory, "timed");

        await ActAsync(client, player, "ban", minutes: 60);
        using var refused = await LoginAsync(directory, "timed");
        Assert.Contains("until", await refused.Content.ReadAsStringAsync(Token), StringComparison.Ordinal);
        await ExecuteAsync(directory, "update account_bans set banned_until = now() - interval '1 second';");

        Assert.Equal(HttpStatusCode.OK, (await LoginAsync(directory, "timed")).StatusCode);
        Assert.Equal(0, (await FindAsync(client, "?banned=true")).GetProperty("players").GetArrayLength());
    }

    [PostgresIntegrationFact]
    public async Task AKickEndsTheLoginAndNothingElse()
    {
        await using var directory = await StartAsync();
        using var client = Client(directory);
        var player = await RegisterAsync(directory, "kicked");

        Assert.Equal(HttpStatusCode.NoContent, (await ActAsync(client, player, "kick")).StatusCode);

        Assert.Equal(HttpStatusCode.Unauthorized, await UseAsync(directory, player));
        Assert.Equal("account_not_logged_in", await CodeOfAsync(await ActAsync(client, player, "kick")));
        Assert.Equal(HttpStatusCode.OK, (await LoginAsync(directory, "kicked")).StatusCode);

        // What did not happen is not recorded.
        Assert.Equal(1, (await ReadAsync(client, player)).GetProperty("actions").GetArrayLength());
    }

    [PostgresIntegrationFact]
    public async Task AMuteReachesWhoeverAsksAboutTheAccount()
    {
        await using var directory = await StartAsync();
        using var client = Client(directory);
        var player = await RegisterAsync(directory, "muted");
        await ExecuteAsync(directory, "delete from social_account_changes;");

        Assert.Equal(HttpStatusCode.BadRequest, (await ActAsync(client, player, "mute")).StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, (await ActAsync(client, player, "mute", minutes: 30)).StatusCode);

        var mutedUntil = (await ReadAsync(client, player)).GetProperty("player").GetProperty("mutedUntil").GetDateTime();
        Assert.InRange(mutedUntil, DateTime.UtcNow.AddMinutes(25), DateTime.UtcNow.AddMinutes(35));
        Assert.Equal("1", await directory.DataSource.ReadTextAsync("select count(*)::text from social_account_changes;"));
        Assert.Equal(HttpStatusCode.NoContent, (await ActAsync(client, player, "unmute")).StatusCode);
        Assert.Equal("account_not_muted", await CodeOfAsync(await ActAsync(client, player, "unmute")));
    }

    [PostgresIntegrationFact]
    public async Task PlayersAreFoundByNameCharacterAndWholeEmail()
    {
        await using var directory = await StartAsync();
        using var client = Client(directory);
        var first = await RegisterAsync(directory, "alpha_one");
        await RegisterAsync(directory, "alphaXone");
        await RegisterAsync(directory, "beta");
        var accountId = first.GetProperty("accountId").GetGuid();
        await ExecuteAsync(
            directory,
            """
            with created as (
                insert into account_characters (id, account_id, name, normalized_name, home_group, home_number)
                values (gen_random_uuid(), @AccountId, 'Zorro', 'ZORRO', 'group-1', 1)
                returning id
            )
            insert into account_plays (id, account_id, character_id, group_id, shard_id, shard_name, attempt, started_at)
            select gen_random_uuid(), @AccountId, id, 'group-1', 'shard-1', 'First', 1, now() from created;
            """,
            new { AccountId = accountId });

        Assert.Equal(["alpha_one"], await NamesAsync("?text=a_o"));
        Assert.Equal(["alpha_one"], await NamesAsync("?text=zorr"));
        Assert.Equal(["beta"], await NamesAsync("?text=beta@example.com"));
        Assert.Empty(await NamesAsync("?text=@example.com"));
        Assert.Equal(["alpha_one"], await NamesAsync("?online=true"));

        var page = await FindAsync(client, "?limit=2");
        Assert.Equal(["beta", "alphaXone"], NamesOf(page));
        var next = await FindAsync(client, "?limit=2&after=" + page.GetProperty("next").GetString());
        Assert.Equal(["alpha_one"], NamesOf(next));
        Assert.Equal(JsonValueKind.Null, next.GetProperty("next").ValueKind);

        var play = (await ReadAsync(client, first)).GetProperty("player").GetProperty("play");
        Assert.Equal(("Zorro", "First"), (play.GetProperty("characterName").GetString(), play.GetProperty("shardName").GetString()));
        var totals = await client.GetFromJsonAsync<JsonElement>("/internal/operator/players/totals", Token);
        Assert.Equal((3, 1), (totals.GetProperty("accounts").GetInt32(), totals.GetProperty("online").GetInt32()));

        async Task<string?[]> NamesAsync(string query) => NamesOf(await FindAsync(client, query));
        static string?[] NamesOf(JsonElement found) =>
            [.. found.GetProperty("players").EnumerateArray().Select(player => player.GetProperty("username").GetString())];
    }

    [PostgresIntegrationFact]
    public async Task NoAnswerHoldsAnEmailOrAPasswordHash()
    {
        await using var directory = await StartAsync();
        using var client = Client(directory);
        var player = await RegisterAsync(directory, "private");

        var answers = await client.GetStringAsync("/internal/operator/players", Token)
            + await client.GetStringAsync($"/internal/operator/players/{player.GetProperty("accountId").GetGuid()}", Token);

        Assert.DoesNotContain("example.com", answers, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("$2", answers, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("short")]
    [InlineData("has a space in it and is long enough otherwise")]
    public void AKeyThatIsNoSecretStopsTheStart(string key)
    {
        var settings = DirectoryTestService.Settings();
        settings["Operator:ServiceKey"] = key;

        var refusal = Assert.Throws<InvalidOperationException>(() => DirectoryTestService.Load(settings));

        Assert.Contains("Operator:ServiceKey", refusal.Message, StringComparison.Ordinal);
        Assert.DoesNotContain(key, refusal.Message, StringComparison.Ordinal);
    }

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    private static async Task<DirectoryTestService> StartAsync()
    {
        var directory = await DirectoryTestService.CreateAsync(new()
        {
            ["Operator:ServiceKey"] = Key,
            ["RateLimiting:Authentication:PermitLimit"] = "100"
        });
        await directory.StartAsync();
        return directory;
    }

    private static HttpClient Client(DirectoryTestService directory, string? authorization = "Operator " + Key)
    {
        var client = new HttpClient { BaseAddress = directory.Address };
        if (authorization is not null)
        {
            client.DefaultRequestHeaders.TryAddWithoutValidation("Authorization", authorization);
        }

        return client;
    }

    private static async Task<JsonElement> RegisterAsync(DirectoryTestService directory, string username)
    {
        using var client = Client(directory, null);
        using var response = await client.PostAsJsonAsync(
            "/api/accounts/register", new { email = username + "@example.com", username, password = Password }, Token);
        response.EnsureSuccessStatusCode();
        return await response.Content.ReadFromJsonAsync<JsonElement>(Token);
    }

    private static async Task<HttpResponseMessage> LoginAsync(
        DirectoryTestService directory, string username, string password = Password)
    {
        using var client = Client(directory, null);
        return await client.PostAsJsonAsync("/api/accounts/login", new { login = username, password }, Token);
    }

    // Whether the session that the player registered with still counts.
    private static async Task<HttpStatusCode> UseAsync(DirectoryTestService directory, JsonElement player)
    {
        using var client = Client(directory, null);
        client.DefaultRequestHeaders.Authorization =
            new AuthenticationHeaderValue("Bearer", player.GetProperty("sessionToken").GetString());
        return (await client.GetAsync("/api/accounts/session", Token)).StatusCode;
    }

    private static Task<HttpResponseMessage> ActAsync(
        HttpClient client, JsonElement player, string action, int? minutes = null, Guid? operation = null)
    {
        return client.PostAsJsonAsync(
            $"/internal/operator/players/{player.GetProperty("accountId").GetGuid()}/{action}",
            new { operationId = operation ?? Guid.NewGuid(), reason = "a test", minutes },
            Token);
    }

    private static Task<JsonElement> FindAsync(HttpClient client, string query)
    {
        return client.GetFromJsonAsync<JsonElement>("/internal/operator/players" + query, Token);
    }

    private static Task<JsonElement> ReadAsync(HttpClient client, JsonElement player)
    {
        return client.GetFromJsonAsync<JsonElement>(
            $"/internal/operator/players/{player.GetProperty("accountId").GetGuid()}", Token);
    }

    private static async Task<string?> CodeOfAsync(HttpResponseMessage response)
    {
        return (await response.Content.ReadFromJsonAsync<JsonElement>(Token)).GetProperty("code").GetString();
    }

    private static async Task ExecuteAsync(DirectoryTestService directory, string sql, object? parameters = null)
    {
        await using var connection = await directory.DataSource.OpenConnectionAsync(Token);
        await connection.ExecuteAsync(sql, parameters);
    }
}
