using System.Collections.Concurrent;
using System.Net;
using System.Text;
using Mmorpg.Testing;
using Mmorpg.Tools.ControlPanel.Operations;

namespace Mmorpg.Tools.Tests;

public sealed class OperationsPageTests
{
    private static CancellationToken Cancellation => TestContext.Current.CancellationToken;
    private static readonly Dictionary<string, string> NothingChosen = [];

    [Fact]
    public async Task EveryChartOfTheGrafanaDashboardsIsRead()
    {
        var monitoring = new ScriptedMonitoring { Labels = { ["alertname"] = "TickBudget", ["severity"] = "warning", ["__name__"] = "ALERTS" } };
        var reader = new DashboardReader(RepositoryPaths.Root, monitoring);
        var names = reader.List();
        Assert.Equal("mmorpg-playtest", names[0].Uid);
        Assert.Equal(Directory.GetFiles(Path.Combine(RepositoryPaths.Root, "observability", "grafana", "dashboards"), "*.json").Length, names.Length);

        foreach (var name in names)
        {
            var answer = (await reader.Read(name.Uid, TimeSpan.FromMinutes(30), NothingChosen, Cancellation))!;
            Assert.Null(answer.Problem);
            var panels = answer.Rows.SelectMany(r => r.Panels).ToArray();
            Assert.NotEmpty(panels);
            Assert.All(panels, p => Assert.True(p.Problem == null, $"{name.Title}, {p.Title}: {p.Problem}"));
            Assert.All(panels.Where(p => p.Type is "stat" or "timeseries"), p => Assert.NotEmpty(p.Series));
        }
        Assert.DoesNotContain(monitoring.Queries, q => q.Contains('$', StringComparison.Ordinal));

        var playtest = (await reader.Read("mmorpg-playtest", TimeSpan.FromMinutes(30), NothingChosen, Cancellation))!;
        Assert.Contains(playtest.Rows.SelectMany(r => r.Panels).Single(p => p.Title == "Tick duration").Series, s => s is { Name: "budget", IsLimit: true });
        var alerts = playtest.Rows.SelectMany(r => r.Panels).Single(p => p.Type == "table").Table!;
        Assert.Contains("alertname", alerts.Columns);
        Assert.DoesNotContain("__name__", alerts.Columns);
        Assert.Null(await reader.Read("unknown", TimeSpan.FromMinutes(30), NothingChosen, Cancellation));
    }

    // Also when a step of the period is almost an hour, so what just went wrong is in it.
    [Fact]
    public async Task EveryPeriodEndsNow()
    {
        foreach (var window in new[] { TimeSpan.FromMinutes(30), TimeSpan.FromDays(7) })
        {
            var before = DateTimeOffset.UtcNow;
            var dashboard = await new DashboardReader(RepositoryPaths.Root, new ScriptedMonitoring()).Read("mmorpg-playtest", window, NothingChosen, Cancellation);
            int samples = dashboard!.Rows.SelectMany(r => r.Panels).First(p => p.Series.Length > 0).Series[0].Values.Length;
            var end = DateTimeOffset.FromUnixTimeSeconds(dashboard.Start + (long)dashboard.StepSeconds * (samples - 1));
            Assert.InRange(end, before.AddSeconds(-11), DateTimeOffset.UtcNow);
        }
    }

    [Fact]
    public async Task OnlyAnExistingValueFiltersADashboard()
    {
        async Task<string[]> Queries(string worker)
        {
            var monitoring = new ScriptedMonitoring();
            var chosen = new Dictionary<string, string> { ["worker"] = worker };
            await new DashboardReader(RepositoryPaths.Root, monitoring).Read("mmorpg-playtest", TimeSpan.FromMinutes(30), chosen, Cancellation);
            return [.. monitoring.Queries];
        }
        Assert.Contains(await Queries("worker.1"), q => q.Contains(@"=~""worker\\.1""", StringComparison.Ordinal));
        string[] all = await Queries("\"} or evil");
        Assert.Contains(all, q => q.Contains("=~\".*\"", StringComparison.Ordinal));
        Assert.DoesNotContain(all, q => q.Contains("evil", StringComparison.Ordinal));
    }

    [Fact]
    public async Task WithoutTheMonitoringStackTheServicesAreStillShown()
    {
        var monitoring = new ScriptedMonitoring { Problem = "The monitoring stack does not answer." };
        var dashboard = await new DashboardReader(RepositoryPaths.Root, monitoring).Read("mmorpg-playtest", TimeSpan.FromMinutes(30), NothingChosen, Cancellation);
        Assert.Equal(monitoring.Problem, dashboard!.Problem);

        using var services = new ServiceStatus(LocalService.All, new ScriptedAnswers(new()
        {
            ["http://127.0.0.1:5000/health/ready"] = (HttpStatusCode.OK, """{"service":"d","status":"ready","dependencies":[{"name":"postgres","isReachable":true},{"name":"redis","isReachable":true}]}"""),
            ["http://127.0.0.1:5020/health/ready"] = (HttpStatusCode.ServiceUnavailable, """{"service":"g","status":"unavailable","dependencies":[{"name":"postgres","isReachable":false}]}"""),
            ["http://127.0.0.1:5000/api/shards"] = (HttpStatusCode.OK, """[{"displayName":"Shard 1","isOnline":true,"activePlayers":3,"capacity":100}]""")
        }));
        var system = await new SystemMap(services, monitoring).Read(Cancellation);
        Assert.Equal(monitoring.Problem, system.Problem);
        Assert.Empty(system.Flows);
        // A second process that is not running is not a fault.
        Assert.Equal(
        [
            new("DirectoryService", "directory", PartState.Ready, "Ready"),
            new("GameService", "game", PartState.NotReady, "Cannot reach postgres"),
            new("SocialService", "social", PartState.Offline, "Does not answer"),
            new("postgres", "postgres", PartState.Offline, "A service cannot reach it"),
            new("redis", "redis", PartState.Ready, "Reachable"),
            new("Shard 1", "worker", PartState.Ready, "3 of 100 places taken")
        ], system.Parts);
    }

    [Fact]
    public async Task TheMapDrawsEveryConnection()
    {
        using var services = new ServiceStatus(LocalService.All, new ScriptedAnswers([]));
        var system = await new SystemMap(services, new ScriptedMonitoring()).Read(Cancellation);
        string script = await File.ReadAllTextAsync(Path.Combine(RepositoryPaths.Root, "tools", "ControlPanel", "web", "operations.js"), Cancellation);
        Assert.NotEmpty(system.Flows);
        Assert.All(system.Flows, f => Assert.Contains($"'{f.From}-{f.To}': [", script, StringComparison.Ordinal));
        Assert.All(StackControl.Commands.Keys, action => Assert.Contains($"'{action}': '", script, StringComparison.Ordinal));
        Assert.All(system.Flows.SelectMany(f => f.Values), v => Assert.Equal(1, v.Value));
    }

    [Fact]
    public async Task SamplesKeepTheirPlaceAndNoNumberIsNoValue()
    {
        var start = DateTimeOffset.FromUnixTimeSeconds(1000);
        var answers = new ScriptedAnswers(new()
        {
            ["http://grafana/api/datasources/proxy/uid/prometheus/api/v1/query_range"] = (HttpStatusCode.OK,
                """{"data":{"result":[{"metric":{"a":"b"},"values":[[1010,"2.5"],[1020,"NaN"],[1030,"4"]]}]}}"""),
            ["http://grafana/api/datasources/proxy/uid/loki/loki/api/v1/query_range"] = (HttpStatusCode.OK,
                """{"data":{"result":[{"stream":{"service_name":"game-service","detected_level":"error"},"values":[["1000000000000","old"],["2000000000000","new"]]}]}}""")
        });
        using var client = new GrafanaClient(new("http://grafana/"), answers);
        var series = Assert.Single(await client.Range("up", start, start.AddSeconds(40), TimeSpan.FromSeconds(10), Cancellation));
        Assert.Equal([null, 2.5, null, 4, null], series.Values);
        Assert.Equal("b", series.Labels["a"]);

        var logs = await client.Logs("{}", start, start.AddSeconds(40), 1, Cancellation);
        Assert.Equal(new(DateTime.UnixEpoch.AddSeconds(2000), "game-service", "error", "new", null), Assert.Single(logs));
        // Prometheus reads seconds and Loki nanoseconds.
        Assert.Collection(answers.Asked,
            asked => Assert.Contains("start=1000&end=1040&", asked, StringComparison.Ordinal),
            asked => Assert.Contains("start=1000000000000&end=1040000000000&", asked, StringComparison.Ordinal));
        await Assert.ThrowsAsync<MonitoringException>(() => client.Now("up", Cancellation));
    }

    [Fact]
    public async Task OnlyKnownCommandsRunAndOneAtATime()
    {
        var ends = new TaskCompletionSource<int>();
        List<StackCommand> ran = [];
        var stack = new StackControl((command, line) =>
        {
            ran.Add(command);
            line("Building.");
            return ends.Task;
        });
        Assert.NotNull(stack.Start("stop-game; whoami"));
        Assert.Null(stack.Start("start-game"));
        Assert.NotNull(stack.Start("stop-game"));
        Assert.Equal("start-game", stack.State().Running);
        ends.SetResult(3);
        await stack.Running;
        var last = stack.State().Last!;
        Assert.Equal(("start-game", 3), (last.Action, last.ExitCode));
        Assert.Equal(["Building."], last.Output);
        Assert.Equal([StackControl.Commands["start-game"]], ran);

        var broken = new StackControl((_, _) => throw new IOException("Could not start docker."));
        Assert.Null(broken.Start("start-monitoring"));
        await broken.Running;
        Assert.Contains("Could not start docker.", Assert.Single(broken.State().Last!.Output), StringComparison.Ordinal);
    }
}

// Answers every query with one series and remembers what was asked.
internal sealed class ScriptedMonitoring : IMonitoring
{
    internal Dictionary<string, string> Labels { get; } = [];
    internal string? Problem { get; init; }
    internal ConcurrentQueue<string> Queries { get; } = [];

    public Task<IReadOnlyList<MetricSeries>> Range(string query, DateTimeOffset start, DateTimeOffset end, TimeSpan step, CancellationToken token) =>
        Answer<MetricSeries>(query, new(Labels, [.. Enumerable.Repeat<double?>(1, (int)((end - start) / step) + 1)]));

    public Task<IReadOnlyList<MetricSeries>> Now(string query, CancellationToken token) => Answer<MetricSeries>(query, new(Labels, [1]));

    public Task<IReadOnlyList<string>> LabelValues(string selector, string label, DateTimeOffset start, DateTimeOffset end, CancellationToken token) =>
        Answer(selector, "worker.1");

    public Task<IReadOnlyList<LogEntry>> Logs(string query, DateTimeOffset start, DateTimeOffset end, int limit, CancellationToken token) =>
        Answer<LogEntry>(query, new(DateTime.UnixEpoch, "game-service", "error", "Failed.", null));

    private Task<IReadOnlyList<T>> Answer<T>(string query, T answer)
    {
        Queries.Enqueue(query);
        return Problem == null ? Task.FromResult<IReadOnlyList<T>>([answer]) : Task.FromException<IReadOnlyList<T>>(new MonitoringException(Problem));
    }
}

// An address without an answer refuses the connection.
internal sealed class ScriptedAnswers(Dictionary<string, (HttpStatusCode Code, string Body)> answers) : HttpMessageHandler
{
    internal ConcurrentQueue<string> Asked { get; } = [];

    protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        Asked.Enqueue(request.RequestUri!.Query);
        return answers.TryGetValue(request.RequestUri.GetLeftPart(UriPartial.Path), out var answer)
            ? Task.FromResult(new HttpResponseMessage(answer.Code) { Content = new StringContent(answer.Body, Encoding.UTF8, "application/json") })
            : throw new HttpRequestException("Connection refused.");
    }
}
