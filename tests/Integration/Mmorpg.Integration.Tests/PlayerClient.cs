using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using Mmorpg.GameService.Accounts;
using Mmorpg.GameService.Accounts.Contracts;
using Mmorpg.GameService.Platform.Http;
using Mmorpg.GameService.Testing;

namespace Mmorpg.Integration.Tests;

// A player's client as far as HTTP goes: logins, character select and joins at the directory, and the
// items of a character at the address that the Shard list names.
internal sealed class PlayerClient(Uri directory) : IDisposable
{
    private const string Password = "TestPass123!";

    private readonly HttpClient http = new() { BaseAddress = directory, Timeout = TimeSpan.FromSeconds(20) };

    public async Task RegisterAsync(string name)
    {
        await UseAsync(await http.PostAsJsonAsync(
            "/api/accounts/register",
            new RegisterAccountRequest($"{name}@example.com", $"{name}_player", Password),
            TestContext.Current.CancellationToken));
    }

    // Ends the login that the account had anywhere else.
    public async Task LogInAsync(string name)
    {
        await UseAsync(await http.PostAsJsonAsync(
            "/api/accounts/login",
            new LoginAccountRequest($"{name}_player", Password),
            TestContext.Current.CancellationToken));
    }

    public async Task<CharacterResponse> CreateCharacterAsync(string name)
    {
        using var response = await http.PostAsJsonAsync(
            "/api/characters", new CreateCharacterRequest(name), TestContext.Current.CancellationToken);
        return await ReadAsync<CharacterResponse>(response);
    }

    public Task<CharacterResponse[]> ReadCharactersAsync()
    {
        return GetAsync<CharacterResponse[]>("/api/characters");
    }

    public Task<ShardResponse[]> ReadShardsAsync()
    {
        return GetAsync<ShardResponse[]>("/api/shards");
    }

    public async Task<JoinShardResponse> JoinAsync(Guid characterId, string shardId = TwoServices.ShardId)
    {
        using var response = await SendJoinAsync(characterId, shardId);
        return await ReadAsync<JoinShardResponse>(response);
    }

    public async Task<(HttpStatusCode Status, string? Code)> TryJoinAsync(
        Guid characterId, string shardId = TwoServices.ShardId)
    {
        var (_, status, code) = await AskToJoinAsync(characterId, shardId);
        return (status, code);
    }

    // The ticket, or the refusal.
    public async Task<(JoinShardResponse? Ticket, HttpStatusCode Status, string? Code)> AskToJoinAsync(
        Guid characterId, string shardId)
    {
        using var response = await SendJoinAsync(characterId, shardId);
        if (response.IsSuccessStatusCode)
        {
            return (await ReadAsync<JoinShardResponse>(response), response.StatusCode, null);
        }

        var (status, code) = await RefusalAsync(response);
        return (null, status, code);
    }

    public async Task<(HttpStatusCode Status, string? Code)> TryReadItemsAsync(Uri group, Guid characterId)
    {
        using var response = await http.GetAsync(
            new Uri(group, $"/api/characters/{characterId}/item-state"), TestContext.Current.CancellationToken);
        return await RefusalAsync(response);
    }

    public async Task<(HttpStatusCode Status, string? Code)> TryDestroyItemAsync(Uri group, Guid characterId)
    {
        using var response = await http.PostAsJsonAsync(
            new Uri(group, $"/api/characters/{characterId}/item-operations/destroy"),
            new { },
            TestContext.Current.CancellationToken);
        return await RefusalAsync(response);
    }

    public void Dispose()
    {
        http.Dispose();
    }

    private Task<HttpResponseMessage> SendJoinAsync(Guid characterId, string shardId)
    {
        return http.PostAsJsonAsync(
            $"/api/shards/{shardId}/join",
            PostgresIntegrationTestContext.CreateJoinRequest(characterId),
            TestContext.Current.CancellationToken);
    }

    private async Task UseAsync(HttpResponseMessage response)
    {
        using (response)
        {
            var login = await ReadAsync<AuthResponse>(response);
            http.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", login.SessionToken);
        }
    }

    private async Task<T> GetAsync<T>(string path)
    {
        using var response = await http.GetAsync(path, TestContext.Current.CancellationToken);
        return await ReadAsync<T>(response);
    }

    private static async Task<T> ReadAsync<T>(HttpResponseMessage response)
    {
        Assert.True(
            response.IsSuccessStatusCode,
            $"{response.StatusCode}: {await response.Content.ReadAsStringAsync(TestContext.Current.CancellationToken)}");
        return (await response.Content.ReadFromJsonAsync<T>(TestContext.Current.CancellationToken))!;
    }

    private static async Task<(HttpStatusCode Status, string? Code)> RefusalAsync(HttpResponseMessage response)
    {
        return (response.StatusCode, response.IsSuccessStatusCode
            ? null
            : (await response.Content.ReadFromJsonAsync<ErrorResponse>(TestContext.Current.CancellationToken))!.Code);
    }
}
