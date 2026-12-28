using System.IO.Pipes;
using System.Net;
using System.Net.Http.Json;
using Mmorpg.Testing;
using Mmorpg.Tools.Benchmark;
using Mmorpg.Tools.ControlPanel;
using Mmorpg.Tools.ControlPanel.Admin;
using Mmorpg.Tools.ControlPanel.Operations;
using Mmorpg.Tools.StackStressGenerator;

namespace Mmorpg.Tools.Tests;

public sealed class BenchmarkPanelTests : IDisposable
{
    private static readonly StressMachine Machine = new("cpu", 8, 17179869184, "Windows", ".NET 10");
    private static CancellationToken Cancellation => TestContext.Current.CancellationToken;
    private readonly DirectoryInfo root = Directory.CreateTempSubdirectory();
    private readonly Suite suite = ResolvedSuite.Load(RepositoryPaths.Root, "v1").Definition;

    public void Dispose() => root.Delete(true);

    private static Execution Saved(int day, string cpu, params (string Task, string Status, double Seconds)[] attempts) =>
        new(1, "run", new DateTime(2026, 12, day, 0, 0, 0, DateTimeKind.Utc), "full",
            new("commit", false, "clean", "build", "content", Machine with { Cpu = cpu }, LoadRunner.Version, ""),
            [.. attempts.Select(a => new Attempt(new(a.Task, 1337, 1), "id", a.Status, 0) { Seconds = a.Seconds })]);

    [Fact]
    public void TheEstimateUsesTheNewestMeasuredAttemptsOfThisComputer()
    {
        const double around = RunEstimate.StartSeconds + RunEstimate.WaitSeconds;
        double Quick(params Execution[] saved) => new RunEstimate(suite, saved, Machine, true).Of("quick").Seconds;
        var smoke = suite.Tasks.Single(t => t.Id == "server.smoke");
        double load = smoke.WarmupSeconds + smoke.DurationSeconds + smoke.RecoverySeconds;

        Assert.Equal(around + load + RunEstimate.UnknownSetupSeconds, Quick());
        Assert.Equal(around + 100, Quick(Saved(1, "cpu", ("server.smoke", "measured", 90), ("server.smoke", "measured", 110))));
        // Another computer, an attempt that did not count and older attempts than the last five.
        Assert.Equal(around + 100, Quick(
            Saved(3, "other", ("server.smoke", "measured", 900)),
            Saved(2, "cpu", [("server.smoke", "disturbed", 900), .. Enumerable.Repeat(("server.smoke", "measured", 100d), 5)]),
            Saved(1, "cpu", [.. Enumerable.Repeat(("server.smoke", "measured", 900d), 9)])));
    }

    [Fact]
    public void UnmeasuredTasksTakeTheSetupOfTheirAreaAndTheClientIsBuiltOnce()
    {
        var measured = suite.Tasks.Single(t => t.Id == "server.playing-500");
        double load = measured.WarmupSeconds + measured.DurationSeconds + measured.RecoverySeconds;
        Execution[] saved = [Saved(1, "cpu", ("server.playing-500", "measured", load + 60))];
        var built = new RunEstimate(suite, saved, Machine, true);
        var full = built.Of("full");
        double expected = RunEstimate.StartSeconds + Execution.MeasuredTime(suite.Tasks).TotalSeconds +
            suite.Tasks.Sum(t => Execution.Samples(t).Count() * (RunEstimate.WaitSeconds + (suite.AreaOf(t) == "server" ? 60 : RunEstimate.UnknownSetupSeconds)));
        Assert.Equal(expected, full.Seconds, 3);
        Assert.Equal((suite.Tasks.Length, 1, false), (full.Tasks, full.Known, full.BuildsClient));
        Assert.True(built.Of("standard").Seconds < full.Seconds);

        var unbuilt = new RunEstimate(suite, saved, Machine, false);
        Assert.Equal(expected + RunEstimate.ClientBuildSeconds, unbuilt.Of("full").Seconds, 3);
        // Quick measures only the server.
        Assert.Equal(built.Of("quick"), unbuilt.Of("quick"));
    }

    [Fact]
    public void TheRemainingTimeShrinksWithFinishedAttemptsAndNeverPassesTheCurrentStep()
    {
        var estimate = new RunEstimate(suite, [], Machine, true);
        double total = estimate.Of("full").Seconds;
        Assert.Equal((0, total), estimate.Remaining("full", null, TimeSpan.Zero));
        Assert.Equal((0, total - RunEstimate.StartSeconds), estimate.Remaining("full", null, TimeSpan.FromHours(1)));

        var first = suite.Tasks[0];
        double each = RunEstimate.WaitSeconds + RunEstimate.UnknownSetupSeconds + first.WarmupSeconds + first.DurationSeconds + first.RecoverySeconds;
        var run = Saved(1, "cpu", (first.Id, "measured", 1), (first.Id, "running", 0));
        var (finished, seconds) = estimate.Remaining("full", run, TimeSpan.FromSeconds(10));
        Assert.Equal(1, finished);
        Assert.Equal(total - RunEstimate.StartSeconds - each - 10, seconds, 3);
        // An attempt that hangs does not promise an earlier end.
        Assert.Equal(total - RunEstimate.StartSeconds - 2 * each, estimate.Remaining("full", run, TimeSpan.FromHours(9)).Seconds, 3);
        // An invalid sample ends its task.
        Assert.Equal(Execution.Samples(first).Count(), estimate.Remaining("full", Saved(1, "cpu", (first.Id, "invalid", 1)), TimeSpan.Zero).Finished);
    }

    [Fact]
    public async Task OnlyThePanelsOwnPageCanStartAndStopOneRun()
    {
        var announced = new TaskCompletionSource();
        var ended = new TaskCompletionSource<int>();
        List<string> started = [];
        var panel = new Panel(root.FullName, "v1", async (selection, line, stop) =>
        {
            started.Add(selection);
            line("Run 0123456789abcdef0123456789abcdef");
            announced.TrySetResult();
            return await ended.Task.WaitAsync(stop);
        }, _ => Task.FromResult(true));
        var monitoring = new ScriptedMonitoring();
        using var services = new ServiceStatus([new("DirectoryService", "directory", "http://directory/")], new ScriptedAnswers([]));
        using var admin = new GameAdmin(root.FullName, [], new ScriptedAnswers([]));
        var stackEnds = new TaskCompletionSource<int>();
        var stack = new StackControl((_, _) => stackEnds.Task);
        await using var app = PanelSite.Create(root.FullName, 0, panel, admin, new(RepositoryPaths.Root, monitoring), new(services, monitoring), stack);
        await app.StartAsync(Cancellation);
        using var http = new HttpClient { BaseAddress = new(app.Urls.Single()) };
        async Task<HttpStatusCode> Post(string path, string? token)
        {
            using var request = new HttpRequestMessage(HttpMethod.Post, path);
            if (token != null)
            {
                request.Headers.Add(PanelSite.TokenHeader, token);
            }
            using var response = await http.SendAsync(request, Cancellation);
            return response.StatusCode;
        }
        async Task<PanelState> State() => (await http.GetFromJsonAsync<PanelState>("api/benchmark/state", Files.Json, Cancellation))!;

        Assert.Contains($"const token = \"{panel.Token}\";", await http.GetStringAsync("benchmark/", Cancellation), StringComparison.Ordinal);
        Assert.Contains(panel.Token, await http.GetStringAsync("operations/", Cancellation), StringComparison.Ordinal);
        Assert.DoesNotContain(panel.Token, await http.GetStringAsync("api/benchmark/state", Cancellation), StringComparison.Ordinal);
        using (var foreign = new HttpRequestMessage(HttpMethod.Get, "/operations/") { Headers = { Host = "evil.example" } })
        using (var response = await http.SendAsync(foreign, Cancellation))
        {
            Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
            // An open page of an earlier panel sees by this that it has to load itself again.
            string instance = Assert.Single(response.Headers.GetValues(PanelSite.InstanceHeader));
            Assert.Contains($"content=\"{instance}\"", await http.GetStringAsync("operations/", Cancellation), StringComparison.Ordinal);
        }
        Assert.Equal(HttpStatusCode.Forbidden, await Post("api/benchmark/run/quick", null));
        Assert.Equal(HttpStatusCode.Forbidden, await Post("api/benchmark/run/quick", "wrong"));
        Assert.Equal(HttpStatusCode.Conflict, await Post("api/benchmark/run/server.smoke", panel.Token));
        Assert.Equal(HttpStatusCode.Forbidden, await Post("api/operations/stack/stop-game", null));
        Assert.Null((await State()).Running);

        // Starting services would disturb a run, and a run would disturb them.
        Assert.Equal(HttpStatusCode.Accepted, await Post("api/operations/stack/start-game", panel.Token));
        Assert.Equal(HttpStatusCode.Conflict, await Post("api/benchmark/run/quick", panel.Token));
        stackEnds.SetResult(0);
        await stack.Running;

        // The page links to its evidence as a saved dashboard does.
        string runs = Path.Combine(root.FullName, "artifacts", "benchmarks", "runs");
        await File.WriteAllTextAsync(Path.Combine(runs, "report.html"), "<script></script>", Cancellation);
        using (var report = await http.GetAsync("benchmark/../runs/report.html", Cancellation))
        {
            Assert.Equal(HttpStatusCode.OK, report.StatusCode);
            Assert.Contains("script-src 'self' 'unsafe-inline'", report.Headers.GetValues("Content-Security-Policy").Single(), StringComparison.Ordinal);
        }

        // A run from the command line holds this file open. One left behind stops nothing.
        string live = Path.Combine(runs, ".live");
        int before = monitoring.Queries.Count;
        using (new FileStream(live, FileMode.Create, FileAccess.ReadWrite, FileShare.None))
        {
            Assert.Equal(HttpStatusCode.Conflict, await Post("api/benchmark/run/quick", panel.Token));
            Assert.Equal(HttpStatusCode.Conflict, await Post("api/operations/stack/start-game", panel.Token));
            Assert.Contains("\"system\":null", await http.GetStringAsync("api/operations/system", Cancellation), StringComparison.Ordinal);
        }
        Assert.Equal(before, monitoring.Queries.Count);
        Assert.True(File.Exists(live));

        Assert.Equal(HttpStatusCode.Accepted, await Post("api/benchmark/run/quick", panel.Token));
        Assert.Equal(HttpStatusCode.Conflict, await Post("api/benchmark/run/full", panel.Token));
        await announced.Task.WaitAsync(TimeSpan.FromSeconds(30), Cancellation);
        Assert.Equal("0123456789abcdef0123456789abcdef", (await State()).Running?.Id);
        int asked = monitoring.Queries.Count;
        Assert.Equal(HttpStatusCode.Conflict, await Post("api/operations/stack/stop-game", panel.Token));
        using (var dashboard = await http.GetAsync("api/operations/dashboards/mmorpg-playtest", Cancellation))
        {
            Assert.Equal(HttpStatusCode.Conflict, dashboard.StatusCode);
        }
        Assert.Contains("\"system\":null", await http.GetStringAsync("api/operations/system", Cancellation), StringComparison.Ordinal);
        Assert.Equal(asked, monitoring.Queries.Count);
        Assert.Equal(HttpStatusCode.Accepted, await Post("api/benchmark/stop", panel.Token));
        await panel.Running;
        var last = (await State()).Last!;
        Assert.Equal(("quick", 2, true), (last.Selection, last.ExitCode, last.Stopped));

        ended.SetResult(1);
        Assert.Equal(HttpStatusCode.Accepted, await Post("api/benchmark/run/standard", panel.Token));
        await panel.Running;
        last = (await State()).Last!;
        Assert.Equal(("standard", 1, false), (last.Selection, last.ExitCode, last.Stopped));
        Assert.Equal(["quick", "standard"], started);
    }

    [Fact]
    public async Task AnEngineRunsUnderThePanelAndReportsItsOutput()
    {
        List<string> lines = [];
        int code = await EngineProcess.Run(RepositoryPaths.Root, "dotnet",
            [typeof(Panel).Assembly.Location, "plan", "v1", "quick"], line => { lock (lines) { lines.Add(line); } }, CancellationToken.None);
        Assert.True(code == 0, string.Join('\n', lines));
        Assert.Contains(lines, l => l.StartsWith("server.smoke:", StringComparison.Ordinal));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task TheEngineStopsWhenThePanelClosesItsPipeOrAsksForIt(bool ask)
    {
        string name = "mmorpg-benchmark-test-" + Guid.NewGuid().ToString("N");
        using var pipe = new NamedPipeServerStream(name, PipeDirection.Out, 1,
            PipeTransmissionMode.Byte, PipeOptions.Asynchronous | PipeOptions.CurrentUserOnly);
        using var stop = new CancellationTokenSource();
        await Task.WhenAll(pipe.WaitForConnectionAsync(Cancellation), EngineProcess.Listen(name, stop));
        Assert.False(stop.IsCancellationRequested);
        if (ask)
        {
            pipe.WriteByte(0);
        }
        else
        {
            pipe.Dispose();
        }
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => Task.Delay(TimeSpan.FromSeconds(30), stop.Token));
    }
}
