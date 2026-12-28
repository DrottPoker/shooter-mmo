using System.Net.Http.Json;
using System.Text.Json;

namespace Mmorpg.Tools.ControlPanel.Operations;

// The addresses of tools/LocalStack.ps1. An optional process is shown only while it answers.
internal sealed record LocalService(string Name, string Component, string Address, bool IsOptional = false)
{
    internal static readonly LocalService[] All =
    [
        new("DirectoryService", "directory", "http://127.0.0.1:5000/"),
        new("GameService", "game", "http://127.0.0.1:5020/"),
        new("GameService-2", "game", "http://127.0.0.1:5021/", true),
        new("GameService-Group-2", "game", "http://127.0.0.1:5030/", true),
        new("SocialService", "social", "http://127.0.0.1:5010/"),
        new("SocialService-2", "social", "http://127.0.0.1:5011/", true)
    ];
}

internal enum PartState { Ready, NotReady, Offline, Unknown }
internal sealed record Part(string Name, string Component, PartState State, string Detail);

// Asks the services on this computer themselves, so the state is right also without the monitoring stack.
internal sealed class ServiceStatus(LocalService[] services, HttpMessageHandler? handler = null) : IDisposable
{
    private readonly HttpClient http = new(handler ?? new SocketsHttpHandler { ConnectTimeout = TimeSpan.FromSeconds(1) }) { Timeout = TimeSpan.FromSeconds(4) };

    private sealed record Dependency(string Name, bool IsReachable);
    private sealed record Health(string Status, Dependency[]? Dependencies);
    private sealed record Shard(string DisplayName, bool IsOnline, int ActivePlayers, int Capacity);

    public void Dispose() => http.Dispose();

    internal async Task<Part[]> Read(CancellationToken token)
    {
        var answers = await Task.WhenAll(services.Select(s => Service(s, token)));
        var parts = answers.Where(a => a.Part != null).Select(a => a.Part!).ToList();
        // A database is as reachable as the services say.
        foreach (var dependency in answers.SelectMany(a => a.Dependencies).GroupBy(d => d.Name, StringComparer.OrdinalIgnoreCase))
        {
            bool reachable = dependency.All(d => d.IsReachable);
            parts.Add(new(dependency.Key, dependency.Key.ToLowerInvariant(), reachable ? PartState.Ready : PartState.Offline, reachable ? "Reachable" : "A service cannot reach it"));
        }
        parts.AddRange(await Shards(token));
        return [.. parts];
    }

    private async Task<(Part? Part, Dependency[] Dependencies)> Service(LocalService service, CancellationToken token)
    {
        try
        {
            using var response = await http.GetAsync(service.Address + "health/ready", token);
            var health = await response.Content.ReadFromJsonAsync<Health>(PanelSite.Json, token);
            bool ready = response.IsSuccessStatusCode;
            string[] missing = [.. (health?.Dependencies ?? []).Where(d => !d.IsReachable).Select(d => d.Name)];
            return (new(service.Name, service.Component, ready ? PartState.Ready : PartState.NotReady,
                ready ? "Ready" : missing.Length != 0 ? $"Cannot reach {string.Join(", ", missing)}" : $"Answers {health?.Status ?? "nothing readable"}"), health?.Dependencies ?? []);
        }
        catch (Exception ex) when (IsNoAnswer(ex, token))
        {
            return (service.IsOptional ? null : new(service.Name, service.Component, ex is JsonException ? PartState.NotReady : PartState.Offline, "Does not answer"), []);
        }
    }

    // A worker has no address of its own to ask. The Shard list says which of them play.
    private async Task<Part[]> Shards(CancellationToken token)
    {
        string directory = services.First(s => s.Component == "directory").Address;
        try
        {
            var shards = await http.GetFromJsonAsync<Shard[]>(directory + "api/shards", PanelSite.Json, token) ?? [];
            return [.. shards.Select(s => new Part(s.DisplayName, "worker", s.IsOnline ? PartState.Ready : PartState.Offline,
                s.IsOnline ? $"{s.ActivePlayers} of {s.Capacity} places taken" : "Offline"))];
        }
        catch (Exception ex) when (IsNoAnswer(ex, token))
        {
            return [new("SimulationWorker", "worker", PartState.Unknown, "DirectoryService does not answer")];
        }
    }

    private static bool IsNoAnswer(Exception ex, CancellationToken token) =>
        ex is HttpRequestException or JsonException || ex is OperationCanceledException && !token.IsCancellationRequested;
}
