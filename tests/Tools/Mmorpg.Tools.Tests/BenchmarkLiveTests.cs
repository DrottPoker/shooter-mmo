using System.Text.Json;
using System.Text.Json.Nodes;
using Mmorpg.Testing;
using Mmorpg.Tools.Benchmark;

namespace Mmorpg.Tools.Tests;

public sealed class BenchmarkLiveTests : IDisposable
{
    private const string Task = "live.playing-1000";
    private readonly DirectoryInfo folder = Directory.CreateTempSubdirectory();
    private readonly ResolvedSuite suite = BenchmarkSuiteTests.Draft();
    private readonly LiveSuite live = LiveSuite.Load(RepositoryPaths.Root, "v1");

    public void Dispose() => folder.Delete(true);

    private string PathOf(string name) => Path.Combine(folder.FullName, name);

    private BenchmarkTask Scored(string id = Task) => suite.Definition.Tasks.Single(t => t.Id == id);

    private static EnvironmentStamp Stamp() =>
        new("abc", false, "tree", "build", "content", new("cpu", 8, 17179869184, "Windows", ".NET 10"), LoadRunner.Version, "");

    private LiveReport Report(Verdict verdict, params Requirement[] checks) =>
        new("id", "five", "normal", "same", false, verdict, [.. checks], null, [])
        {
            Commit = "abc",
            Dirty = false,
            Metrics = BenchmarkSuiteTests.Best(suite, Scored()),
            Activity = Scored().Activity.ToDictionary(a => a, _ => 1_000_000)
        };

    private Observation Read(LiveReport? report, string status = "measured")
    {
        if (report != null)
        {
            Files.Write(PathOf(LiveEvidence.Result), report);
        }
        return LiveEvidence.Read(folder.FullName, new(new(Task, 1337, 1), "id", status, 0), Scored(), Stamp());
    }

    private TaskScore Score(Observation observation) => Assert.Single(Scoring.Evaluate(suite, Task,
        [.. Execution.Samples(Scored()).Select(s => observation with { Sample = s })], true).Tasks);

    private static Mark At(long ms, string line) => Mark.Parse($"{ms * 10_000} {line}");

    [Fact]
    public void RepeatedActionsPairByKeyAndTheEndOfTheRunCutsTheLastOneOff()
    {
        var evidence = IntegratedBenchmarkTests.Evidence();
        evidence.AddRange([At(2000, "BenchA input turn 0"), At(2120, "BenchA frame turn 0"), At(2130, "BenchA input swap 0"),
            At(2140, "BenchA prediction swap -"), At(2200, "BenchA sent inventory next"), At(2330, "BenchA frame swap 0"),
            At(2010, "BenchB input turn 0"), At(2090, "BenchB frame turn 0"), At(6000, "BenchB input mend 3")]);
        var timeline = ActionTimeline.Read(evidence);
        Assert.Equal(11, timeline.Actions.Count);
        Assert.Equal([("BenchA", "turn", 120d), ("BenchB", "turn", 80d), ("BenchA", "swap", 200d)],
            timeline.Responses.OrderBy(r => r.From).Select(r => (r.Player, r.Action, r.Milliseconds)));
        Assert.Throws<InvalidDataException>(() => ActionTimeline.Read([.. evidence, At(7000, "BenchB frame swap 9")]));
        Assert.Throws<InvalidDataException>(() => ActionTimeline.Read([.. evidence, At(5000, "BenchB frame mend 3")]));
    }

    [Fact]
    public void ResponsesCountAsAShareOfWhatTheNetworkAllows()
    {
        Response[] Repeat(string action, int count, long ms) => [.. Enumerable.Range(1, count)
            .Select(i => new Response(i % 2 == 0 ? "BenchA" : "BenchB", action, 1, 1 + ms * i * 10_000))];
        List<Requirement> checks = [];
        var values = LiveEvidence.Measure([.. Repeat("turn", 60, 1), .. Repeat("mend", 40, 3), .. Repeat("swap", 100, 6)],
            live.Profiles["normal"], 300, 0.5, checks);
        // The 95th of 100 answers: 3 ms steps reach 105 ms there, and 6 ms steps 570 ms, of 600 ms.
        Assert.Equal((17.5m, 95m, 0.5m), (values["world_response_p95_percent"], values["item_response_p95_percent"], values["remote_starved_percent"]));
        Assert.Equal((30m, 57m, 60m), (values["detail.turnP50Ms"], values["detail.turnP95Ms"], values["detail.turnMaximumMs"]));
        Assert.All(checks, c => Assert.True(c.Met));
        Assert.Equal(["measured turns", "measured swaps", "measured mends"], checks.Select(c => c.Name));

        checks.Clear();
        Assert.Equal(["remote_starved_percent"], LiveEvidence.Measure([], live.Profiles["normal"], 300, 0, checks).Keys);
        Assert.All(checks, c => Assert.False(c.Met));
        checks.Clear();
        LiveEvidence.Measure([], live.Profiles["normal"], live.Cases["interruption"].Seconds, 0, checks);
        Assert.Empty(checks);
    }

    [Fact]
    public void AMissedCheckNamesTheWorsePlayerOnceAndFailsTheTask()
    {
        Assert.Equal(100m, Score(Read(Report(Verdict.Passed, new Requirement("client", "BenchA.p95Ms", 9, 0.01, 16.67, "BenchA.json")))).Score);
        var observation = Read(Report(Verdict.Failed,
            new("endToEnd", "BenchA.silenceMs", 700, 0, 600, "BenchA.json"),
            new("endToEnd", "BenchB.silenceMs", 912.5, 0, 600, "BenchB.json"),
            new("endToEnd", "measured mends", 2, 5, int.MaxValue, "BenchA.trace"),
            new("client", "BenchA.remoteStarvedPercent", 9, 0, 5, "BenchA.json"),
            new("server", "simulation_tick_p99_ms", 100, 0, 33.34, "summary.json")));
        Assert.Equal(["player.silenceMs 912.5 misses 600.", "measured mends 2 misses 5."], observation.Reasons);
        Assert.Equal(700m, observation.Values["detail.BenchA.silenceMs"]);
        var score = Score(observation);
        Assert.Equal((Verdict.Failed, 50m), (score.Verdict, score.Score));
        Assert.Equal(["player.silenceMs", "measured mends"], Opportunities.Causes(score, suite.Definition.MetricsFor(Scored()), [observation]));
    }

    [Fact]
    public void AStoppedPlayerScoresNothingAndACrashIsCritical()
    {
        string raw = Directory.CreateDirectory(PathOf("benchmark-raw")).FullName;
        var session = new LiveSession(Guid.NewGuid().ToString("N"), "v1", "five", "normal", false, Stamp(), "host", "configuration");
        Files.Write(Path.Combine(raw, "session.json"), session);
        // Alone it proves nothing, because players also stop when the stack around them does.
        File.WriteAllText(Path.Combine(raw, "BenchB.failure"), "Turn timed out.");
        Assert.Equal(Verdict.Incomplete, LiveReport.Read(RepositoryPaths.Root, live, raw, 2).Status);
        File.WriteAllText(Path.Combine(raw, LiveEvidence.PlayerFailed), "BenchB did not finish. Turn timed out.\n");
        Assert.Equal(Verdict.Invalid, LiveReport.Read(RepositoryPaths.Root, live, raw, 1).Status);
        Files.Write(Path.Combine(raw, "network-proxy.json"), new { clientToServer = new { latenessMs = new { p99 = 1.9 } }, serverToClient = new { } });
        var report = LiveReport.Read(RepositoryPaths.Root, live, raw, 1);
        Assert.Equal((Verdict.Failed, true), (report.Status, report.Unfinished));
        Assert.Equal(["BenchB did not finish. Turn timed out."], report.Issues);

        // A failure after the load leaves the generator's own summary, which nothing has judged yet.
        var summary = JsonNode.Parse(File.ReadAllText(Path.Combine(RepositoryPaths.Root, "tools/load/baselines/smoke.json")))!;
        Files.Write(Path.Combine(raw, "summary.json"), summary);
        Assert.Equal(Verdict.Failed, LiveReport.Read(RepositoryPaths.Root, live, raw, 0).Status);
        File.Delete(Path.Combine(raw, LiveEvidence.PlayerFailed));
        Assert.Equal(Verdict.Incomplete, LiveReport.Read(RepositoryPaths.Root, live, raw, 4).Status);
        File.WriteAllText(Path.Combine(raw, LiveEvidence.PlayerFailed), "BenchB did not finish. Turn timed out.");
        var poll = summary["verdict"]!.AsArray().Single(rule => (string?)rule!["rule"] == "generator_poll_lateness_p99_ms")!;
        poll["measured"] = 16.8;
        Files.Write(Path.Combine(raw, "summary.json"), summary);
        Assert.Equal(Verdict.Invalid, LiveReport.Read(RepositoryPaths.Root, live, raw, 0).Status);
        poll["measured"] = 16.6;
        Files.Write(Path.Combine(raw, "summary.json"), summary);
        Assert.Equal(Verdict.Failed, LiveReport.Read(RepositoryPaths.Root, live, raw, 0).Status);
        Files.Write(Path.Combine(raw, "network-proxy.json"), new { clientToServer = new { }, serverToClient = new { latenessMs = new { p99 = 2.1 } } });
        var late = LiveReport.Read(RepositoryPaths.Root, live, raw, 0);
        Assert.Equal((Verdict.Invalid, false), (late.Status, late.Unfinished));

        var score = Score(Read(report with { Id = "id" }));
        Assert.Equal((Verdict.Failed, 0m), (score.Verdict, score.Score));

        // The players stop when a service crashes, so the crash is the cause.
        File.WriteAllText(Path.Combine(raw, "crash"), "SimulationWorker ended during the run");
        Assert.Equal(Verdict.Critical, LiveReport.Read(RepositoryPaths.Root, live, raw, 3).Status);
        File.WriteAllText(PathOf("crash"), "BenchA crashed with exit code 5");
        var crash = Read(null, "critical");
        Assert.Equal(Verdict.Critical, crash.Verdict);
        Assert.Equal(["Live run crashed. BenchA crashed with exit code 5."], crash.Reasons);
    }

    [Theory]
    [InlineData(0, "Passed", 0)]
    [InlineData(1, "Failed", 1)]
    [InlineData(1, "Critical", 1)]
    [InlineData(1, "Invalid", 4)]
    [InlineData(4, "Invalid", 4)]
    [InlineData(4, "Incomplete", 2)]
    [InlineData(0, "Incomplete", 2)]
    [InlineData(2, "Passed", 2)]
    [InlineData(3, "Critical", 3)]
    public void OnlyCompleteEvidenceCountsAndALeftStackEndsTheRun(int code, string status, int outcome) =>
        Assert.Equal(outcome, Integrated.Outcome(code, Enum.Parse<Verdict>(status)));

    [Theory]
    [InlineData(null, 0, null)]
    [InlineData(1, 0, null)]
    [InlineData(1, 5, "BenchB crashed with exit code 5")]
    [InlineData(-1073741819, null, "BenchA crashed with exit code -1073741819")]
    public void ACrashIsNamedEvenWhenTheOtherPlayerStoppedFirst(int? first, int? second, string? crash) =>
        Assert.Equal(crash, Participants.Crash(first, second));

    [Fact]
    public void AWindowWithOtherSettingsMeasuresSomethingElse()
    {
        static bool Rendered(ClientStamp? client, int width = 1920, int sync = 0, int limit = 120, string card = "Card X") =>
            ClientEvidence.Rendered(JsonSerializer.SerializeToElement(new
            {
                screenWidth = width,
                screenHeight = 1080,
                vSyncCount = sync,
                targetFrameRate = limit,
                graphicsDevice = card
            }), LiveEvidence.FrameLimit, client);
        var client = new ClientStamp("player", "inputs", "Card X 32.0.1; Card X Ti 32.0.1");
        Assert.True(Rendered(client));
        Assert.True(Rendered(client, card: "Card X Ti"));
        Assert.True(Rendered(null, card: "Card on another host"));
        Assert.False(Rendered(client, card: "Card"));
        Assert.False(Rendered(client, width: 1904));
        Assert.False(Rendered(client, sync: 1));
        Assert.False(Rendered(client, limit: -1));
        Assert.False(Rendered(client, limit: 60));
    }

    [Fact]
    public void EvidenceOfAnotherRunOrNoneNeverScores()
    {
        Assert.Equal(Verdict.Incomplete, Read(null).Verdict);
        foreach (var other in new[]
        {
            Report(Verdict.Passed) with { Id = "other" }, Report(Verdict.Passed) with { Case = "churn" },
            Report(Verdict.Passed) with { Profile = "poor" }, Report(Verdict.Passed) with { Commit = "def" },
            Report(Verdict.Passed) with { Dirty = true }
        })
        {
            Assert.Equal(Verdict.Invalid, Read(other).Verdict);
        }
        Assert.Equal(Verdict.Incomplete, Score(Read(Report(Verdict.Passed) with { Metrics = null })).Verdict);
    }

    [Theory]
    [InlineData("Passed", "measured")]
    [InlineData("Failed", "measured")]
    [InlineData("Invalid", "invalid")]
    [InlineData("Critical", "measured")]
    [InlineData("Incomplete", "running")]
    public void AnInterruptedEngineFindsAJudgedAttemptAgain(string verdict, string status)
    {
        var attempt = new Attempt(new(Task, 1337, 1), Guid.NewGuid().ToString("N"), "running", null);
        string directory = Directory.CreateDirectory(PathOf(attempt.Id)).FullName;
        Files.Write(Path.Combine(directory, "session.json"), new { });
        Assert.Equal(attempt, LoadEvidence.Recover(folder.FullName, attempt));
        Files.Write(Path.Combine(directory, LiveEvidence.Result), Report(Enum.Parse<Verdict>(verdict)));
        Assert.Equal(status, LoadEvidence.Recover(folder.FullName, attempt).Status);
    }

    [Fact]
    public async Task TheArchiveKeepsEveryFileOfTheJudgeAndTheLoadDuringTheRun()
    {
        string raw = Directory.CreateDirectory(PathOf("raw")).FullName;
        string archive = Directory.CreateDirectory(PathOf("archive")).FullName;
        foreach (string name in Receipt.Names.Except(["background.json", "machine-before.json"]))
        {
            File.WriteAllText(Path.Combine(raw, name), name);
        }
        Files.Write(Path.Combine(raw, "background.json"), new { processors = 0.5, graphicsPercent = 1 });
        Files.Write(Path.Combine(raw, "machine-before.json"), new { processors = 9, largest = 9 });
        await LoadRunner.ArchiveAndCleanup(raw, archive, () => throw new IOException("The stack was already removed."));
        Assert.All(Receipt.Names, name => Assert.Equal(File.ReadAllText(Path.Combine(raw, name)), File.ReadAllText(Path.Combine(archive, name))));
    }

    [Fact]
    public void LiveTasksNameACaseWithItsOwnDurationAndANetwork()
    {
        Assert.Equal(998, suite.Workloads[Task].Bots);
        Assert.Equal(1248, suite.Workloads["live.playing-1250"].Bots);
        Assert.NotEqual(suite.Workloads[Task].NetworkHash, suite.Workloads["live.poor-network-1000"].NetworkHash);
        Assert.Equal(Integrated.Configuration(RepositoryPaths.Root, live), suite.Live);

        void Reject(Func<BenchmarkTask, BenchmarkTask> change) =>
            Assert.Throws<InvalidDataException>(() => ResolvedSuite.Resolve(RepositoryPaths.Root,
                suite.Definition with { Tasks = [.. suite.Definition.Tasks.Select(t => t.Id == Task ? change(t) : t)] }));
        Reject(t => t with { Scenario = "missing" });
        Reject(t => t with { Scenario = "interruption", DurationSeconds = 90 });
        Reject(t => t with { DurationSeconds = 120 });
        Reject(t => t with { Network = "wifi" });
        Reject(t => t with { Seeds = [7] });
        Reject(t => t with { WarmupSeconds = 2 });
        Reject(t => t with { Activity = [.. t.Activity, "leaves"] });
    }

    [Fact]
    public void OnlyTheNamedComputerGivesOfficialResults()
    {
        var hardware = suite.Definition.Hardware;
        var stamp = Stamp() with { Machine = new(hardware.Cpu! + " ", 24, 34359738368, "Windows", ".NET 10") };
        Assert.True(hardware.Matches(stamp));
        Assert.True(hardware.Matches(stamp with { Client = new("player", "inputs", hardware.Graphics + " 32.0.1") }));
        Assert.False(hardware.Matches(stamp with { Client = new("player", "inputs", hardware.Graphics + " Ti 32.0.1") }));
        Assert.False(hardware.Matches(Stamp()));

        Execution.Open(PathOf("run"), suite, Stamp() with { SuiteHash = Files.Fingerprint(suite) }, "quick", false);
        Assert.Contains(Benchmark.Report.OtherHost, Benchmark.Report.FromRun(PathOf("run")).Warnings);
    }
}
