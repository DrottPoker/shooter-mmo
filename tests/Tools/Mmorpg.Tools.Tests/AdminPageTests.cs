using System.Net;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using Mmorpg.Tools.Benchmark;
using Mmorpg.Tools.ControlPanel;
using Mmorpg.Tools.ControlPanel.Admin;
using Mmorpg.Tools.ControlPanel.Operations;

namespace Mmorpg.Tools.Tests;

// The Admin page's server between a browser that must never see the operator key and services that
// answer only with it.
public sealed class AdminPageTests : IDisposable
{
    private const string Key = "the-operator-key-of-the-admin-tests";
    private static readonly LocalService[] Services =
    [
        new("DirectoryService", "directory", "http://directory/"),
        new("GameService", "game", "http://game/"),
        new("GameService-2", "game", "http://game-2/", true),
        new("GameService-Group-2", "game", "http://group-2/", true)
    ];
    private static CancellationToken Cancellation => TestContext.Current.CancellationToken;
    private readonly DirectoryInfo root = Directory.CreateTempSubdirectory();

    public AdminPageTests() => File.WriteAllText(Path.Combine(root.FullName, ".env"), $"Operator__ServiceKey={Key}\n");

    public void Dispose() => root.Delete(true);

    [Fact]
    public async Task OnlyThePanelsOwnPageReachesTheServicesAndItNeverSeesTheKey()
    {
        var game = new ScriptedGame();
        game.Answers["GET http://directory/internal/operator/players"] = (HttpStatusCode.OK, """{"players":[],"next":null}""");
        game.Answers["GET http://game/internal/operator/catalog"] = (HttpStatusCode.OK, """{"groupId":"group-1","items":[]}""");
        var account = Guid.NewGuid();
        game.Answers[$"POST http://directory/internal/operator/players/{account}/ban"] = (HttpStatusCode.NoContent, "");
        var benchmarkEnds = new TaskCompletionSource<int>();
        var benchmark = new Panel(root.FullName, "v1", (_, _, stop) => benchmarkEnds.Task.WaitAsync(stop), _ => Task.FromResult(true));
        using var admin = new GameAdmin(root.FullName, Services, game);
        using var status = new ServiceStatus(Services, new ScriptedAnswers([]));
        var monitoring = new ScriptedMonitoring();
        await using var app = PanelSite.Create(root.FullName, 0, benchmark, admin, new(root.FullName, monitoring), new(status, monitoring), new((_, _) => Task.FromResult(0)));
        await app.StartAsync(Cancellation);
        using var http = new HttpClient { BaseAddress = new(app.Urls.Single()) };
        async Task<(HttpStatusCode, string)> Send(HttpMethod method, string path, string? token = null)
        {
            using var request = new HttpRequestMessage(method, path);
            if (method == HttpMethod.Post)
            {
                request.Content = JsonContent.Create(new { operationId = Guid.NewGuid(), reason = "spam", minutes = 60 });
            }
            if (token != null)
            {
                request.Headers.Add(PanelSite.TokenHeader, token);
            }
            using var response = await http.SendAsync(request, Cancellation);
            string text = await response.Content.ReadAsStringAsync(Cancellation);
            Assert.DoesNotContain(Key, text + response.Headers, StringComparison.Ordinal);
            return (response.StatusCode, text);
        }

        Assert.Equal(HttpStatusCode.OK, (await Send(HttpMethod.Get, "admin/")).Item1);
        Assert.Equal(HttpStatusCode.OK, (await Send(HttpMethod.Get, "api/admin/catalog")).Item1);
        Assert.Equal(HttpStatusCode.OK, (await Send(HttpMethod.Get, "api/admin/players?text=a%26banned%3Dtrue&online=true&banned=false")).Item1);
        Assert.Equal("?text=a%26banned%3Dtrue&online=True&banned=False", game.Requests[^1].Query);

        int before = game.Requests.Count;
        Assert.Equal(HttpStatusCode.Forbidden, (await Send(HttpMethod.Post, $"api/admin/players/{account}/ban")).Item1);
        Assert.Equal(HttpStatusCode.NotFound, (await Send(HttpMethod.Post, $"api/admin/players/{account}/delete", benchmark.Token)).Item1);
        Assert.Equal(before, game.Requests.Count);
        Assert.Equal((HttpStatusCode.NoContent, ""), await Send(HttpMethod.Post, $"api/admin/players/{account}/ban", benchmark.Token));
        Assert.Equal(("spam", 60), (game.Requests[^1].Body!.Value.GetProperty("reason").GetString(), game.Requests[^1].Body!.Value.GetProperty("minutes").GetInt32()));
        Assert.All(game.Requests, request => Assert.Equal("Operator " + Key, request.Authorization));

        // The services on these addresses belong to a benchmark run while it measures.
        Assert.Null(benchmark.Start("quick"));
        before = game.Requests.Count;
        Assert.Equal((HttpStatusCode.ServiceUnavailable, PanelSite.BenchmarkRuns), await Send(HttpMethod.Get, "api/admin/totals"));
        Assert.Equal(before, game.Requests.Count);
        benchmark.Stop();
        await benchmark.Running;
    }

    [Fact]
    public async Task ACharacterIsAskedAboutInItsOwnGroupAndOfAnyProcessOfIt()
    {
        var game = new ScriptedGame();
        game.Answers["GET http://game-2/internal/operator/catalog"] = game.Answers["GET http://game/internal/operator/catalog"] = (HttpStatusCode.OK, """{"groupId":"group-1"}""");
        game.Answers["GET http://group-2/internal/operator/catalog"] = (HttpStatusCode.OK, """{"groupId":"group-2"}""");
        game.Answers["GET http://group-2/internal/operator/characters/a"] = (HttpStatusCode.OK, """{"name":"second"}""");
        game.Answers["GET http://game-2/internal/operator/characters/a"] = (HttpStatusCode.OK, """{"name":"first"}""");
        using var admin = new GameAdmin(root.FullName, Services, game);
        async Task<string?> Name(string group) =>
            (await admin.Group(group, HttpMethod.Get, "characters/a", null, Cancellation)).Json?.GetProperty("name").GetString();

        Assert.Equal("second", await Name("group-2"));
        // The first process of the group is closed, so the second one answers.
        Assert.Equal("first", await Name("group-1"));
        // And when the process that was known is closed, the one that started since is found.
        game.Answers.Remove("GET http://group-2/internal/operator/characters/a");
        game.Answers["GET http://game/internal/operator/catalog"] = (HttpStatusCode.OK, """{"groupId":"group-2"}""");
        game.Answers["GET http://game/internal/operator/characters/a"] = (HttpStatusCode.OK, """{"name":"moved"}""");
        Assert.Equal("moved", await Name("group-2"));
        Assert.Contains("No GameService of group-3", (await admin.Group("group-3", HttpMethod.Get, "characters/a", null, Cancellation)).Refusal, StringComparison.Ordinal);
    }

    [Fact]
    public async Task ARefusalSaysWhatToDo()
    {
        const string totals = "GET http://directory/internal/operator/players/totals";
        var game = new ScriptedGame();
        using var admin = new GameAdmin(root.FullName, Services, game);
        async Task<(HttpStatusCode, string)> Refusal()
        {
            var answer = await admin.Directory(HttpMethod.Get, "players/totals", null, Cancellation);
            Assert.Null(answer.Json);
            return (answer.Status, answer.Refusal!);
        }

        var (status, text) = await Refusal();
        Assert.Equal(HttpStatusCode.ServiceUnavailable, status);
        Assert.StartsWith("DirectoryService does not answer.", text, StringComparison.Ordinal);
        foreach (var (code, body, expected, start) in new[]
        {
            (HttpStatusCode.Unauthorized, "", HttpStatusCode.BadGateway, "DirectoryService refuses the panel's key."),
            (HttpStatusCode.NotFound, "", HttpStatusCode.NotFound, "DirectoryService answered 404. It may be older"),
            (HttpStatusCode.OK, "<html>", HttpStatusCode.BadGateway, "DirectoryService gave no readable answer."),
            (HttpStatusCode.Conflict, """{"code":"account_not_banned","detail":"The account is not banned."}""", HttpStatusCode.Conflict, "The account is not banned.")
        })
        {
            game.Answers[totals] = (code, body);
            (status, text) = await Refusal();
            Assert.Equal(expected, status);
            Assert.StartsWith(start, text, StringComparison.Ordinal);
        }
        int asked = game.Requests.Count;
        File.Delete(Path.Combine(root.FullName, ".env"));
        Assert.StartsWith("The panel has no operator key yet.", (await Refusal()).Item2, StringComparison.Ordinal);
        Assert.Equal(asked, game.Requests.Count);
    }

    private sealed record Asked(string Query, string? Authorization, JsonElement? Body);

    // Refuses the connection of what it has no answer for.
    private sealed class ScriptedGame : HttpMessageHandler
    {
        public Dictionary<string, (HttpStatusCode Code, string Body)> Answers { get; } = [];
        public List<Asked> Requests { get; } = [];

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            Requests.Add(new(request.RequestUri!.Query, request.Headers.Authorization?.ToString(),
                request.Content == null ? null : await request.Content.ReadFromJsonAsync<JsonElement>(cancellationToken)));
            return Answers.TryGetValue($"{request.Method} {request.RequestUri.GetLeftPart(UriPartial.Path)}", out var answer)
                ? new HttpResponseMessage(answer.Code) { Content = new StringContent(answer.Body, Encoding.UTF8, "application/json") }
                : throw new HttpRequestException("Connection refused.");
        }
    }
}
