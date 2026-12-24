using System.Net;
using Mmorpg.Server.Common.Networking;
using Mmorpg.Server.Common.Social;

namespace Mmorpg.SocialService;

// Each call says whether it may be sent once more to another DirectoryService process when the first
// one was cut off. A ticket works once, so its call may not: the client asks for a new one instead.
internal sealed class DirectoryGateway(HttpClient http)
{
    private const string AddressKey = "Social:DirectoryServiceBaseUrl";
    private const string FormerAddressKey = "Social:GameServiceBaseUrl";

    // The former key is an error, because the default would hide that its address is not used.
    public static IReadOnlyList<Uri> ReadAddresses(IConfiguration configuration)
    {
        if (configuration[FormerAddressKey] is not null)
        {
            throw new InvalidOperationException(
                $"{FormerAddressKey} is no longer used. Set {AddressKey} to the address of DirectoryService instead.");
        }

        return ServiceAddresses.TryParse(
            configuration[AddressKey] ?? "http://localhost:5000", out var addresses, out var problem)
            ? addresses
            : throw new InvalidOperationException($"{AddressKey} {problem}");
    }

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
        ?? throw new InvalidDataException("DirectoryService returned no data.");
}
