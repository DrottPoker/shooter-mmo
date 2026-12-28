using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.RegularExpressions;
using Mmorpg.Server.Common.Configuration;
using Mmorpg.Tools.ControlPanel.Operations;

namespace Mmorpg.Tools.ControlPanel.Admin;

// Json is what the service answered, and Refusal is a sentence for the person at the panel.
internal sealed record AdminAnswer(HttpStatusCode Status, JsonElement? Json, string? Refusal);

// Calls the operator routes of the services on this computer. It adds the operator key itself, so the key
// never reaches the browser.
internal sealed partial class GameAdmin(string root, LocalService[] services, HttpMessageHandler? handler = null) : IDisposable
{
    internal const string KeyName = "Operator__ServiceKey";
    internal static readonly string[] AccountActions = ["ban", "unban", "kick", "mute", "unmute"];
    private readonly HttpClient http = new(handler ?? new SocketsHttpHandler { ConnectTimeout = TimeSpan.FromSeconds(1) }) { Timeout = TimeSpan.FromSeconds(15) };
    private Dictionary<string, LocalService[]> groups = [];

    private sealed record Problem(string? Detail);

    public void Dispose() => http.Dispose();

    internal Task<AdminAnswer> Directory(HttpMethod method, string path, JsonElement? body, CancellationToken token) =>
        Send(services.Where(s => s.Component == "directory"), method, path, body, token);

    // A Shard Group is known by what its processes say, because its address does not name it.
    internal async Task<AdminAnswer> Group(string id, HttpMethod method, string path, JsonElement? body, CancellationToken token)
    {
        if (!groups.ContainsKey(id))
        {
            await Catalogs(token);
        }
        if (groups.TryGetValue(id, out var processes))
        {
            var answer = await Send(processes, method, path, body, token);
            if (answer.Status != HttpStatusCode.ServiceUnavailable)
            {
                return answer;
            }
            // Another process of the group may have started since.
            await Catalogs(token);
            return groups.TryGetValue(id, out var current) && !current.SequenceEqual(processes)
                ? await Send(current, method, path, body, token) : answer;
        }
        return new(HttpStatusCode.ServiceUnavailable, null, $"No GameService of {id} answers. Start the game services on the Operations page.");
    }

    // What every Shard Group that answers has to give, with the names that players see.
    internal async Task<AdminAnswer> Catalogs(CancellationToken token)
    {
        var games = services.Where(s => s.Component == "game").ToArray();
        var answers = await Task.WhenAll(games.Select(s => Send([s], HttpMethod.Get, "catalog", null, token)));
        var found = games.Zip(answers).Where(a => a.Second.Json != null)
            .GroupBy(a => a.Second.Json!.Value.GetProperty("groupId").GetString()!, StringComparer.Ordinal).ToArray();
        if (found.Length == 0)
        {
            return answers[0];
        }
        groups = found.ToDictionary(g => g.Key, g => g.Select(a => a.First).ToArray(), StringComparer.Ordinal);
        return new(HttpStatusCode.OK, JsonSerializer.SerializeToElement(
            new { groups = found.Select(g => g.First().Second.Json), names = Names() }, PanelSite.Json), null);
    }

    // The processes are equal, and an order or action has its own id, so the next one may get what the first did not answer.
    private async Task<AdminAnswer> Send(IEnumerable<LocalService> processes, HttpMethod method, string path, JsonElement? body, CancellationToken token)
    {
        if (ReadKey() is not { Length: > 0 } key)
        {
            return new(HttpStatusCode.ServiceUnavailable, null, "The panel has no operator key yet. Start the game services on the Operations page, which writes one to .env.");
        }
        string name = "The service";
        foreach (var process in processes)
        {
            name = process.Name;
            try
            {
                using var request = new HttpRequestMessage(method, process.Address + "internal/operator/" + path);
                request.Headers.Authorization = new AuthenticationHeaderValue("Operator", key);
                request.Content = body is { } json ? JsonContent.Create(json) : null;
                using var response = await http.SendAsync(request, token);
                return await Read(process, response, token);
            }
            catch (Exception ex) when (ex is HttpRequestException || ex is OperationCanceledException && !token.IsCancellationRequested)
            {
            }
        }
        return new(HttpStatusCode.ServiceUnavailable, null, $"{name} does not answer. Start the game services on the Operations page.");
    }

    private static async Task<AdminAnswer> Read(LocalService process, HttpResponseMessage response, CancellationToken token)
    {
        if (response.StatusCode == HttpStatusCode.Unauthorized)
        {
            return new(HttpStatusCode.BadGateway, null, $"{process.Name} refuses the panel's key. Restart it on the Operations page, so that it reads the key in .env.");
        }
        try
        {
            string text = await response.Content.ReadAsStringAsync(token);
            if (response.IsSuccessStatusCode)
            {
                return new(HttpStatusCode.OK, text.Length == 0 ? null : JsonSerializer.Deserialize<JsonElement>(text), null);
            }
            string? detail = text.Length == 0 ? null : JsonSerializer.Deserialize<Problem>(text, PanelSite.Json)?.Detail;
            return new(response.StatusCode, null, detail ?? $"{process.Name} answered {(int)response.StatusCode}. It may be older than the panel; restart it on the Operations page.");
        }
        catch (JsonException)
        {
            return new(HttpStatusCode.BadGateway, null, $"{process.Name} gave no readable answer.");
        }
    }

    // As the services read it: the environment goes before the file.
    private string? ReadKey()
    {
        string file = Path.Combine(root, ".env");
        return Environment.GetEnvironmentVariable(KeyName) ??
            (File.Exists(file) ? DotEnvConfigurationExtensions.Parse(".env", File.ReadLines(file)).GetValueOrDefault(KeyName.Replace("__", ":", StringComparison.Ordinal)) : null);
    }

    private Dictionary<string, string> Names()
    {
        var names = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (string table in new[] { "items", "quests" })
        {
            string file = Path.Combine(root, "src", "Shared", "WorldData", "Generated", "Text", "en", $"{table}.text-table.json");
            if (!File.Exists(file))
            {
                continue;
            }
            using var document = JsonDocument.Parse(File.ReadAllBytes(file));
            foreach (var entry in document.RootElement.GetProperty("entries").EnumerateArray())
            {
                if (NameKey().Match(entry.GetProperty("key").GetString()!) is { Success: true } match)
                {
                    names[match.Groups[1].Value] = entry.GetProperty("text").GetString()!;
                }
            }
        }
        return names;
    }

    [GeneratedRegex("^(?:item|quest)/([^/]+)/(?:name|title)$")]
    private static partial Regex NameKey();
}
