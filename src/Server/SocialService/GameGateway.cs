using System.Net;
using Mmorpg.Server.Common.Networking;
using Mmorpg.Server.Common.Social;

namespace Mmorpg.SocialService;

// Each call says whether it may be sent once more to another GameService process when the first one
// was cut off. A ticket works once, so its call may not: the client asks for a new one instead.
internal sealed class GameGateway(HttpClient http)
{
    public async Task<SocialAccount?> ConsumeAsync(string ticket, CancellationToken ct)
    {
        using var response = await PostAsync("consume", RepeatRule.Never, new SocialTicket(ticket), ct);
        return response.StatusCode == HttpStatusCode.Unauthorized
            ? null : await ReadAsync<SocialAccount>(response, ct);
    }

    public async Task<SocialCharacter?> LookupAsync(string name, CancellationToken ct)
    {
        using var response = await PostAsync("lookup", RepeatRule.Read, new CharacterLookup(name), ct);
        return response.StatusCode == HttpStatusCode.NotFound
            ? null : await ReadAsync<SocialCharacter>(response, ct);
    }

    public async Task<SocialAccount[]> ValidateAsync(Guid[] sessions, CancellationToken ct)
    {
        using var response = await PostAsync("sessions", RepeatRule.Read, new SocialSessions(sessions), ct);
        return await ReadAsync<SocialAccount[]>(response, ct);
    }

    public async Task<SocialChanges> ChangesAsync(SocialAccountChange[] confirmed, CancellationToken ct)
    {
        using var response = await PostAsync("changes", RepeatRule.Idempotent, new SocialChangesRequest(confirmed), ct);
        return await ReadAsync<SocialChanges>(response, ct);
    }

    public async Task<bool> PublishAsync(BlockFilter filter, CancellationToken ct)
    {
        using var response = await PostAsync("filters", RepeatRule.Idempotent, filter, ct);
        return response.IsSuccessStatusCode;
    }

    private async Task<HttpResponseMessage> PostAsync<T>(string path, RepeatRule rule, T body, CancellationToken ct)
    {
        using var request = new HttpRequestMessage(HttpMethod.Post, path) { Content = JsonContent.Create(body) };
        request.SetRepeatRule(rule);
        return await http.SendAsync(request, ct);
    }

    private static async Task<T> ReadAsync<T>(HttpResponseMessage response, CancellationToken ct) =>
        await response.EnsureSuccessStatusCode().Content.ReadFromJsonAsync<T>(ct)
        ?? throw new InvalidDataException("GameService returned no data.");
}
