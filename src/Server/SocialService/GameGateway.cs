using System.Net;
using Mmorpg.Server.Common.Social;

namespace Mmorpg.SocialService;

internal sealed class GameGateway(HttpClient http)
{
    public async Task<SocialAccount?> ConsumeAsync(string ticket, CancellationToken ct)
    {
        using var response = await http.PostAsJsonAsync("consume", new SocialTicket(ticket), ct);
        return response.StatusCode == HttpStatusCode.Unauthorized
            ? null : await ReadAsync<SocialAccount>(response, ct);
    }

    public async Task<SocialCharacter?> LookupAsync(string name, CancellationToken ct)
    {
        using var response = await http.PostAsJsonAsync("lookup", new CharacterLookup(name), ct);
        return response.StatusCode == HttpStatusCode.NotFound
            ? null : await ReadAsync<SocialCharacter>(response, ct);
    }

    public async Task<SocialAccount[]> ValidateAsync(Guid[] sessions, CancellationToken ct)
    {
        using var response = await http.PostAsJsonAsync("sessions", new SocialSessions(sessions), ct);
        return await ReadAsync<SocialAccount[]>(response, ct);
    }

    public async Task<SocialChanges> ChangesAsync(SocialAccountChange[] confirmed, CancellationToken ct)
    {
        using var response = await http.PostAsJsonAsync("changes", new SocialChangesRequest(confirmed), ct);
        return await ReadAsync<SocialChanges>(response, ct);
    }

    public async Task<bool> PublishAsync(BlockFilter filter, CancellationToken ct)
    {
        using var response = await http.PostAsJsonAsync("filters", filter, ct);
        return response.IsSuccessStatusCode;
    }

    private static async Task<T> ReadAsync<T>(HttpResponseMessage response, CancellationToken ct) =>
        await response.EnsureSuccessStatusCode().Content.ReadFromJsonAsync<T>(ct)
        ?? throw new InvalidDataException("GameService returned no data.");
}
