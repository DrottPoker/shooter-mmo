using System.Diagnostics;
using System.Globalization;
using System.Text.Json;
using Mmorpg.Server.Common.Networking;
using Mmorpg.Testing;
using Mmorpg.Tools.StackStressGenerator;

namespace Mmorpg.Tools.Tests;

// A run of several GameService processes on one database, and the stop of one of them: the plan,
// what it refuses, the callers, and the operations around the stop.
public sealed class StressGameServiceStopTests : IDisposable
{
    private readonly DirectoryInfo folder = Directory.CreateTempSubdirectory("game-service-stop-");

    public void Dispose() => folder.Delete(true);

    [Theory]
    [InlineData("shards-smoke")]
    [InlineData("playing-smoke")]
    public void ThePlanRunsSeveralProcessesOnOneDatabaseAndStopsTheFirst(string scenario)
    {
        var plan = Plan(scenario, "--game-services", "2", "--stop-game-service", "kill", "--duration-seconds", "90");
        var one = Plan(scenario);
        var options = Options(plan);

        Assert.Equal(
            [
                new StressGameServiceProcess("game-service", "http://127.0.0.1:5520"),
                new StressGameServiceProcess("game-service-process-2", "http://127.0.0.1:5521")
            ],
            plan.GameServices);
        Assert.Equal([5500, 5520, 5521], plan.TcpPorts);
        Assert.Equal("http://127.0.0.1:5520", plan.GameServiceUrl);
        // The script gives every process these settings with its own address, so no limit differs.
        Assert.Equal(one.GameServiceEnvironment, plan.GameServiceEnvironment);
        Assert.Equal("http://127.0.0.1:5520", plan.GameServiceEnvironment["ASPNETCORE_URLS"]);
        if (plan.NeedsWorker)
        {
            Assert.Equal("http://127.0.0.1:5520;http://127.0.0.1:5521", plan.WorkerEnvironment["GAME_SERVICE_BASE_URL"]);
        }

        Assert.Equal([new Uri("http://127.0.0.1:5520"), new Uri("http://127.0.0.1:5521")], options.GameServiceAddresses);
        Assert.Equal(options.GameServiceAddresses[0], options.AuthorityUrl);
        Assert.Equal(128, options.DatabasePoolSize);
        Assert.Equal(StressGameServiceStopKind.Kill, options.GameServiceStop!.Kind);
        Assert.Equal((TimeSpan.FromSeconds(20), TimeSpan.FromSeconds(20)), (options.GameServiceStop.At, options.GameServiceStop.Duration));
        Assert.Equal(
            new StressGameServiceStopPlan(
                "kill",
                20,
                20,
                Path.Combine(folder.FullName, "game-service-stop-request.json"),
                Path.Combine(folder.FullName, "game-service-stop-window.json"),
                "game-service-restarted"),
            plan.GameServiceStop);
        // The script and the generator meet at the same files.
        Assert.Equal(plan.GameServiceStop!.RequestPath, options.GameServiceStop.RequestPath);
        Assert.Equal(plan.GameServiceStop.WindowPath, options.GameServiceStop.WindowPath);
    }

    // The judge reads the logs of every process that a plan can name.
    [Fact]
    public void TheJudgeKnowsTheLogsOfEveryProcess()
    {
        var plan = Plan("shards-smoke", "--game-services", "4", "--stop-game-service", "orderly", "--duration-seconds", "90");
        var logs = StressRunJudge.ServiceLogFiles.ToArray();

        Assert.Equal([5500, 5520, 5521, 5522, 5523], plan.TcpPorts);
        foreach (var name in plan.GameServices.Select(process => process.Name).Append(plan.GameServiceStop!.RestartedName))
        {
            Assert.Contains(("game-service", name + ".log", false), logs);
            Assert.Contains(("game-service", name + ".err.log", true), logs);
        }
    }

    [Fact]
    public void OneProcessWithoutAStopIsTheDefault()
    {
        var plan = Plan("playing-smoke", "--game-services", "1", "--stop-game-service", "none");

        Assert.Equal(Plan("playing-smoke").GeneratorArguments, plan.GeneratorArguments);
        Assert.Equal([5500, 5520], plan.TcpPorts);
        Assert.Equal("http://127.0.0.1:5520", plan.WorkerEnvironment["GAME_SERVICE_BASE_URL"]);
        Assert.Equal(new StressGameServiceProcess("game-service", "http://127.0.0.1:5520"), Assert.Single(plan.GameServices));
        Assert.Null(plan.GameServiceStop);
        Assert.Null(Options(plan).GameServiceStop);
        Assert.Empty(Plan("worker-only-200").GameServices);
    }

    [Theory]
    [InlineData("worker-only-200", "is worker-only", "--game-services", "2")]
    [InlineData("worker-only-200", "is worker-only", "--stop-game-service", "kill")]
    [InlineData("playing-smoke", "needs -GameServices 2 or more", "--stop-game-service", "orderly")]
    [InlineData("outage-60s", "outage of the only GameService", "--game-services", "2", "--stop-game-service", "orderly")]
    [InlineData("outage-60s", "outage of the only GameService", "--game-services", "2")]
    [InlineData("shards-smoke", "Pass -DurationSeconds 90", "--game-services", "2", "--stop-game-service", "kill")]
    [InlineData("playing-smoke", "Pass -DurationSeconds 90", "--game-services", "2", "--stop-game-service", "kill", "--duration-seconds", "69")]
    [InlineData("playing-smoke", "between 1 and 4", "--game-services", "5")]
    [InlineData("playing-smoke", "none, orderly, or kill", "--game-services", "2", "--stop-game-service", "gently")]
    public void ThePlanRefusesWhatARunCannotDo(string scenario, string expected, params string[] arguments)
    {
        var exception = Assert.Throws<StressGeneratorOptionException>(() => Plan(scenario, arguments));

        Assert.Contains(expected, exception.Message, StringComparison.Ordinal);
    }

    // Development stops without a drain, and a deployment never does.
    [Theory]
    [InlineData("shards-smoke")]
    [InlineData("playing-smoke")]
    public void AnOrderlyStopDrainsAsInADeployment(string scenario)
    {
        var plan = Plan(scenario, "--game-services", "2", "--stop-game-service", "orderly", "--duration-seconds", "70");

        Assert.Equal(StressGameServiceStopKind.Orderly, Options(plan).GameServiceStop!.Kind);
        Assert.InRange(int.Parse(plan.GameServiceEnvironment["Http__ShutdownDrainSeconds"], CultureInfo.InvariantCulture), 5, 15);
        Assert.DoesNotContain("Http__ShutdownDrainSeconds", Plan(scenario).GameServiceEnvironment.Keys);
    }

    // A benchmark compares runs of one GameService, and so does a baseline.
    [Theory]
    [InlineData("-Integrated or -BenchmarkId", "-GameServices", "2", "-Integrated")]
    [InlineData("-Integrated or -BenchmarkId", "-StopGameService", "kill", "-BenchmarkId", "0123456789abcdef0123456789abcdef")]
    [InlineData("-UpdateBaseline", "-GameServices", "2", "-UpdateBaseline")]
    [InlineData("-UpdateBaseline", "-StopGameService", "orderly", "-UpdateBaseline")]
    public async Task TheScriptRefusesABenchmarkAndABaseline(string expected, params string[] arguments)
    {
        var start = new ProcessStartInfo("pwsh")
        {
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            WorkingDirectory = RepositoryPaths.Root
        };
        var script = Path.Combine(RepositoryPaths.Root, "tools", "Test-Load.ps1");
        foreach (var argument in new[] { "-NoProfile", "-File", script, "-Scenario", "shards-smoke", "-Plan" }.Concat(arguments))
        {
            start.ArgumentList.Add(argument);
        }

        using var process = Process.Start(start)!;
        var error = process.StandardError.ReadToEndAsync(TestContext.Current.CancellationToken);
        var output = await process.StandardOutput.ReadToEndAsync(TestContext.Current.CancellationToken) + await error;
        await process.WaitForExitAsync(TestContext.Current.CancellationToken);

        Assert.Contains(expected, output, StringComparison.Ordinal);
        Assert.Equal(2, process.ExitCode);
    }

    [Fact]
    public void TheGeneratorReadsSeveralAddressesAndProcessIds()
    {
        var options = Parse("--game-service-url", "http://127.0.0.1:5520;http://127.0.0.1:5521", "--game-service-process-id", "4242;4343");

        Assert.Equal([new Uri("http://127.0.0.1:5520"), new Uri("http://127.0.0.1:5521")], options.GameServiceAddresses);
        Assert.Equal(new Uri("http://127.0.0.1:5520"), options.AuthorityUrl);
        Assert.Equal([4242, 4343], options.GameServiceProcessIds);
        Assert.Null(options.GameServiceStop);
    }

    [Theory]
    [InlineData("loopback", "--game-service-url", "http://127.0.0.1:5520;http://example.test:5521")]
    [InlineData("must not name the same address twice", "--game-service-url", "http://127.0.0.1:5520;http://127.0.0.1:5520")]
    [InlineData("absolute HTTP URL", "--game-service-url", "https://127.0.0.1:5520")]
    [InlineData("--game-service-process-id must", "--game-service-process-id", "4242;")]
    [InlineData("--game-service-process-id must", "--game-service-process-id", "4242;4242")]
    [InlineData("--game-service-process-id must", "--game-service-process-id", "0")]
    [InlineData("needs --game-service-stop-at-seconds", "--game-service-stop-at-seconds", "20")]
    [InlineData("must name several", "--game-service-stop-at-seconds", "20", "--game-service-stop-seconds", "20", "--game-service-stop-kind", "kill")]
    [InlineData("orderly or kill", "--game-service-url", "http://127.0.0.1:5520;http://127.0.0.1:5521", "--game-service-stop-at-seconds", "20", "--game-service-stop-seconds", "20", "--game-service-stop-kind", "none")]
    [InlineData("leaves less than 30 s", "--duration-seconds", "60", "--game-service-url", "http://127.0.0.1:5520;http://127.0.0.1:5521", "--game-service-stop-at-seconds", "20", "--game-service-stop-seconds", "20", "--game-service-stop-kind", "kill")]
    public void TheGeneratorRefusesOptionsThatDoNotFit(string expected, params string[] arguments)
    {
        var exception = Assert.Throws<StressGeneratorOptionException>(() => Parse(arguments));

        Assert.Contains(expected, exception.Message, StringComparison.Ordinal);
    }

    // The players reach GameService through the proxy, which repeats only a cut off GET.
    [Theory]
    [InlineData("GET", RepeatRule.Read)]
    [InlineData("POST", RepeatRule.Never)]
    [InlineData("PUT", RepeatRule.Never)]
    [InlineData("DELETE", RepeatRule.Never)]
    public async Task ThePlayersCallsRepeatAsTheProxyDoes(string method, RepeatRule expected)
    {
        var last = new RuleHandler();
        using var client = new HttpClient(new StressProxyRepeatRuleHandler { InnerHandler = last });
        using var request = new HttpRequestMessage(new HttpMethod(method), "http://127.0.0.1/");

        using var response = await client.SendAsync(request, TestContext.Current.CancellationToken);

        Assert.Equal(expected, last.Seen);
    }

    // The second set of numbers holds what was under way at the stop or due until 5 s after the
    // return, timed from when it was due, and nothing else.
    [Fact]
    public async Task TheCallsAroundTheStopAreCountedApart()
    {
        var tracker = Tracker();
        var calls = new ShardsCalls(1) { Stop = tracker };
        calls.BeginSteady(0);
        await Send(ShardsCallKind.ItemMove, 60_000, null);
        Assert.False(tracker.RequestIfDue(TimeSpan.FromSeconds(19.9)));
        Assert.True(tracker.RequestIfDue(TimeSpan.FromSeconds(20)));
        Assert.False(tracker.RequestIfDue(TimeSpan.FromSeconds(21)));
        Assert.True(File.Exists(tracker.Options.RequestPath));

        // Ended before the stop.
        await Send(ShardsCallKind.ItemMove, 50_000, null);
        await Task.Delay(20, TestContext.Current.CancellationToken);
        var stopped = DateTime.UtcNow;
        await Task.Delay(20, TestContext.Current.CancellationToken);
        Assert.Null(tracker.TakeRestartedProcess());
        await Send(ShardsCallKind.ItemMove, 3_000, null);
        await Send(ShardsCallKind.ItemMove, 0, "refused");
        WriteWindow(tracker, stopped, DateTime.UtcNow, 4242);
        Assert.Equal(4242, tracker.TakeRestartedProcess());
        Assert.Null(tracker.TakeRestartedProcess());
        await Send(ShardsCallKind.Checkpoint, 40, null);
        _ = calls.RunAsync(ShardsCallKind.JoinTicket, _ => new TaskCompletionSource<string?>().Task, CancellationToken.None);
        calls.Close(0);

        var stop = tracker.Capture(callsNotConnected: 7, callsRepeated: 2);

        Assert.Null(stop.WindowProblem);
        Assert.Equal("kill", stop.Kind);
        Assert.Equal((7, 2), (stop.CallsNotConnected, stop.CallsRepeated));
        Assert.Equal((4, 2), (stop.Operations.Count, stop.Operations.Failures));
        Assert.Equal(new Dictionary<string, long> { ["refused"] = 1, ["unanswered"] = 1 }, stop.Operations.FailureCodes);
        Assert.InRange(stop.Operations.LongestMs, 3_000, 30_000);
        Assert.Equal([ShardsCallKind.Checkpoint, ShardsCallKind.ItemMove, ShardsCallKind.JoinTicket], stop.OperationsByKind.Keys);
        Assert.Equal((2, 1), (stop.OperationsByKind[ShardsCallKind.ItemMove].Count, stop.OperationsByKind[ShardsCallKind.ItemMove].Failures));
        Assert.Equal(1, stop.OperationsByKind[ShardsCallKind.Checkpoint].Count);
        // The run's own numbers still hold every call.
        Assert.Equal(4, calls.Capture()[ShardsCallKind.ItemMove].Calls);

        Task Send(string kind, int dueMillisecondsAgo, string? code)
        {
            var due = ShardsSchedule.Add(Stopwatch.GetTimestamp(), TimeSpan.FromMilliseconds(-dueMillisecondsAgo));
            return calls.Start(kind, due, _ => Task.FromResult(code), CancellationToken.None);
        }
    }

    // What was still on its way counts from when it was due; what was due later than 5 s after the
    // return met no stop.
    [Fact]
    public void AnOperationDueLongAfterTheReturnIsNotCounted()
    {
        var tracker = Tracker();
        tracker.RequestIfDue(TimeSpan.FromSeconds(20));
        tracker.Record("item_move", 58_000, null);
        tracker.Record("item_move", 10, "refused");
        WriteWindow(tracker, DateTime.UtcNow.AddSeconds(-60), DateTime.UtcNow.AddSeconds(-40), null);

        var stop = tracker.Capture(0, 0);

        Assert.Equal((1, 0), (stop.Operations.Count, stop.Operations.Failures));
        Assert.Equal(58_000, stop.Operations.LongestMs, 1d);
        Assert.Equal(20, stop.MeasuredSeconds!.Value, 0.5);
    }

    // A bot's operation and a client's request count where they complete; a conflict that the
    // workload expects is no failure.
    [Fact]
    public void TheBotsOperationsAndTheirRequestsAreCounted()
    {
        var tracker = Tracker();
        var gameplay = new StressGameplayMetrics(1) { Stop = tracker };
        var http = new FullStackStressMetrics(1) { Stop = tracker };
        tracker.RequestIfDue(TimeSpan.FromSeconds(20));
        gameplay.RecordResult("item_move", 120, true, null, expectedRejection: false);
        gameplay.RecordResult("loot_all", 30, false, "corpse_empty", expectedRejection: true);
        gameplay.RecordResult("item_move", 40, false, "auth_service_unavailable", expectedRejection: false);
        gameplay.RecordTimeout("equip", TimeSpan.FromSeconds(30));
        http.Record("inventory_refresh", 15, 200, null);
        http.Record("join_ticket", 25, 0, "http_unavailable");
        WriteWindow(tracker, DateTime.UtcNow.AddSeconds(-1), DateTime.UtcNow, null);

        var stop = tracker.Capture(0, 0);

        Assert.Equal((6, 3), (stop.Operations.Count, stop.Operations.Failures));
        Assert.Equal(
            new Dictionary<string, long> { ["auth_service_unavailable"] = 1, ["http_unavailable"] = 1, ["operation_timeout"] = 1 },
            stop.Operations.FailureCodes);
        Assert.Equal(30_000, stop.Operations.LongestMs, 1d);
        Assert.Equal(0, stop.OperationsByKind["loot_all"].Failures);
    }

    [Fact]
    public void AStopWithoutAReadableWindowSaysWhy()
    {
        var tracker = Tracker();
        tracker.RequestIfDue(TimeSpan.FromSeconds(20));
        tracker.Record("item_move", 10, null);

        var missing = tracker.Capture(0, 0);
        File.WriteAllText(tracker.Options.WindowPath, """{ "stoppedAt": "2026-11-15T12:01:00Z", "processId": 4242 }""");
        var half = tracker.Capture(0, 0);

        Assert.Contains("reported no GameService stop window", missing.WindowProblem, StringComparison.Ordinal);
        Assert.Contains("lacks the stop or the ready time", half.WindowProblem, StringComparison.Ordinal);
        Assert.Equal(0, half.Operations.Count);
        Assert.Null(half.MeasuredSeconds);
    }

    // The pool's last line counts every call on its way to a process that was gone, also those
    // that the first line named one by one. A process that was only slow has a line per call.
    [Fact]
    public void TheWorkersMovedCallsComeFromItsLog()
    {
        var log = Path.Combine(folder.FullName, "simulation-worker.log");
        const string Pool = "info: Mmorpg.Server.Common.Networking.ServiceEndpointPool[0]";
        const string Repeated = "      A call to GameService at http://127.0.0.1:5520/ was cut off and is sent once more to http://127.0.0.1:5521/, which its repeat rule ";
        File.WriteAllLines(
            log,
            [
                Pool, Repeated + "OperationId allows.",
                Pool, Repeated + "Read allows.",
                Pool, "      A call found no connection to GameService at http://127.0.0.1:5521/ in time and goes to http://127.0.0.1:5520/.",
                Pool, "      GameService at http://127.0.0.1:5520/ is ready again and gets calls. 5 calls on their way to it went to another process.",
                "info: Mmorpg.SimulationWorker.Other[0]",
                "      GameService at http://127.0.0.1:5520/ is ready again and gets calls. 9 calls on their way to it went to another process."
            ]);

        var logs = StressServiceLogs.Read([(StressServiceLogs.WorkerService, log, false)], []);

        Assert.Equal((4, 2), (logs.WorkerCallsNotConnected, logs.WorkerCallsRepeated));
    }

    private StressGameServiceStopTracker Tracker()
    {
        return new StressGameServiceStopTracker(new StressGameServiceStopOptions(
            StressGameServiceStopKind.Kill,
            TimeSpan.FromSeconds(20),
            TimeSpan.FromSeconds(20),
            folder.FullName));
    }

    private static void WriteWindow(StressGameServiceStopTracker tracker, DateTime stopped, DateTime ready, int? processId)
    {
        File.WriteAllText(tracker.Options.WindowPath, JsonSerializer.Serialize(new
        {
            stoppedAt = stopped.ToString("O", CultureInfo.InvariantCulture),
            readyAt = ready.ToString("O", CultureInfo.InvariantCulture),
            processId
        }));
    }

    private StressLoadPlan Plan(string scenario, params string[] arguments)
    {
        var (path, request) = StressLoadPlanRequest.Parse(
        [
            "--scenario", Path.Combine(RepositoryPaths.Root, "tools", "load", "scenarios", scenario + ".json"),
            "--run-folder", folder.FullName,
            .. arguments
        ]);
        return StressLoadPlan.Create(StressLoadScenario.Load(path), request, RepositoryPaths.Root);
    }

    private static StressGeneratorOptions Options(StressLoadPlan plan)
    {
        return StressGeneratorOptions.Parse(
            [.. plan.GeneratorArguments],
            RepositoryPaths.Root,
            name => plan.GeneratorEnvironment.GetValueOrDefault(name));
    }

    private static StressGeneratorOptions Parse(params string[] arguments)
    {
        return StressGeneratorOptions.Parse(
            [
                "--mode", "full-stack",
                "--postgres-connection-string", "Host=127.0.0.1;Database=shooter_mmo_stack_stress_test;Username=test;Password=test",
                "--confirm-disposable-database", "shooter_mmo_stack_stress_test",
                "--confirm-disposable-directory-database", StressLoadPlan.DirectoryDatabase,
                .. arguments
            ],
            RepositoryPaths.Root,
            name => name == StressGeneratorOptions.DirectoryPostgresConnectionEnvironmentVariable
                ? $"Host=127.0.0.1;Database={StressLoadPlan.DirectoryDatabase};Username=test;Password=test"
                : null);
    }

    private sealed class RuleHandler : HttpMessageHandler
    {
        public RepeatRule? Seen { get; private set; }

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            Seen = request.GetRepeatRule();
            return Task.FromResult(new HttpResponseMessage());
        }
    }
}
