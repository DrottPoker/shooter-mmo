using System.Text.Json.Nodes;
using Mmorpg.Testing;
using Mmorpg.Tools.Benchmark;

namespace Mmorpg.Tools.Tests;

public sealed class BenchmarkClientTests : IDisposable
{
    private const string Card = "Test Graphics 1";
    private readonly DirectoryInfo folder = Directory.CreateTempSubdirectory();
    private readonly ResolvedSuite suite = BenchmarkSuiteTests.Draft();

    public void Dispose() => folder.Delete(true);

    private string PathOf(string name) => Path.Combine(folder.FullName, name);

    private BenchmarkTask Task(string id) => suite.Definition.Tasks.Single(t => t.Id == id);

    private static EnvironmentStamp Stamp() =>
        new("abc", false, "tree", "build", "content", new("cpu", 8, 17179869184, "Windows", ".NET 10"), LoadRunner.Version, "")
        { Client = new("player", "inputs", Card + " 32.0.1") };

    private static JsonObject Phase(string name, double seconds = 60, double p95 = 12, int stalls = 0, double average = 10)
    {
        JsonObject Series(double value) => new()
        {
            ["count"] = (int)(seconds * 1000 / average),
            ["average"] = average,
            ["p50"] = 10,
            ["p95"] = value,
            ["p99"] = value + 2,
            ["maximum"] = 60
        };
        return new()
        {
            ["phase"] = name,
            ["seconds"] = seconds,
            ["framesMs"] = Series(p95),
            ["cpuMs"] = Series(p95 - 1),
            ["gpuMs"] = Series(p95 - 2),
            ["low1Fps"] = 60,
            ["stallsOver50Ms"] = stalls,
            ["collections"] = 1,
            ["heapBytes"] = 1048576,
            ["graphicsDriverBytes"] = 2097152
        };
    }

    private static JsonObject Result(int bots, params JsonObject[] phases) => new()
    {
        ["runtime"] = "IL2CPP",
        ["developmentBuild"] = false,
        ["diagnosticOnly"] = false,
        ["commit"] = "abc",
        ["treeDirty"] = false,
        ["scene"] = "DevelopmentWorld1",
        ["expectedBots"] = bots,
        ["fewestShownBots"] = bots,
        ["fewestShownMobs"] = 0,
        ["screenWidth"] = 1920,
        ["screenHeight"] = 1080,
        ["vSyncCount"] = 0,
        ["targetFrameRate"] = -1,
        ["graphicsDevice"] = Card,
        ["worldLoadSeconds"] = 2,
        ["crowdShownSeconds"] = 3,
        ["worldReloadSeconds"] = 4,
        ["renderScale"] = 1,
        ["msaaSamples"] = 4,
        ["shadowDistance"] = 50,
        ["shadowResolution"] = 2048,
        ["textureLimit"] = 0,
        ["phases"] = new JsonArray([.. phases])
    };

    private static JsonObject Route(int bots, int mobs)
    {
        var result = Result(bots, [Phase("standing", 30, 16), Phase("route", 45, 14, stalls: 1),
            .. new[] { "inventory", "exploration", "town-entry", "fast-turns", "combat-approach", "combat-live", "combat-replay-1", "combat-replay-2" }
                .Select(p => Phase(p, 5))]);
        result["scene"] = "DevelopmentWorld2";
        result["shownPlayers"] = new JsonArray(bots, bots, bots);
        result["shownMobs"] = new JsonArray(mobs, mobs, mobs);
        result["effects"] = new JsonArray(3, 3, 3);
        return result;
    }

    private Observation Read(string id, JsonObject result, string status = "measured")
    {
        Files.Write(PathOf(ClientEvidence.Result), result);
        File.WriteAllText(PathOf(ClientEvidence.Completed), "Passed");
        var task = Task(id);
        return ClientEvidence.Read(folder.FullName, new(new(id, 1337, 1), "id", status, 0), task, suite.Workloads[id], Stamp());
    }

    private Verdict Judge(Observation observation) => Evaluate(observation).Verdict;

    private ScoreCard Evaluate(Observation observation)
    {
        var task = Task(observation.Sample.TaskId);
        Observation[] samples = [.. Execution.Samples(task).Select(s => observation with { Sample = s })];
        return Scoring.Evaluate(suite, task.Id, samples, true);
    }

    [Fact]
    public void ClientTasksResolveTheCrowdAndItsMobs()
    {
        var crowd = suite.Workloads["client.crowd-1000"];
        Assert.Equal((1000, 0, ClientEvidence.Standing), (crowd.Bots, crowd.Mobs, crowd.Profile));
        Assert.Equal(1500, suite.Workloads["client.crowd-1500"].Bots);
        var mobs = suite.Workloads["client.crowd-mobs-1000"];
        Assert.Equal((1000, 200, ClientEvidence.Standing), (mobs.Bots, mobs.Mobs, mobs.Profile));
        var route = suite.Workloads["client.route-1000"];
        Assert.Equal((1000, 4, ClientEvidence.Route), (route.Bots, route.Mobs, route.Profile));

        void Reject(string id, Func<BenchmarkTask, BenchmarkTask> change) =>
            Assert.Throws<InvalidDataException>(() => ResolvedSuite.Resolve(RepositoryPaths.Root,
                suite.Definition with { Tasks = [.. suite.Definition.Tasks.Select(t => t.Id == id ? change(t) : t)] }));
        Reject("client.crowd-250", t => t with { WarmupSeconds = 2 });
        Reject("client.crowd-250", t => t with { Network = "wifi" });
        Reject("client.crowd-250", t => t with { Scenario = "smoke" });
        Reject("client.crowd-250", t => t with { Activity = ["shown", "mobs"] });
        Reject("client.crowd-mobs-1000", t => t with { Activity = ["shown"] });
    }

    [Fact]
    public void AStandingClientIsScoredByItsFrames()
    {
        Files.Write(PathOf("background.json"), new { processors = 0.2, graphicsPercent = 1.0, playerMiB = 4096 });
        var observation = Read("client.crowd-1000", Result(1000, Phase("arrival", 8, 40), Phase("standing")));
        Assert.Equal(Verdict.Passed, Judge(observation));
        Assert.Equal((12m, 14m, 0m), (observation.Values["frame_p95_ms"], observation.Values["frame_p99_ms"], observation.Values["frame_stalls_per_minute"]));
        Assert.Equal((10m, 4096m, 3000m), (observation.Values["detail.gpuP95Ms"], observation.Values["detail.privatePeakMiB"], observation.Values["detail.crowdShownMs"]));

        Assert.Equal(Verdict.Failed, Judge(Read("client.crowd-1000", Result(1000, Phase("standing", p95: 17)))));
        // One stall is the most a minute may have.
        Assert.Equal(Verdict.Passed, Judge(Read("client.crowd-1000", Result(1000, Phase("standing", stalls: 1)))));
        Assert.Equal(Verdict.Failed, Judge(Read("client.crowd-1000", Result(1000, Phase("standing", stalls: 2)))));
        // A recording never lasts exactly a minute.
        var uneven = Evaluate(Read("client.crowd-1000", Result(1000, Phase("standing", 60.01, stalls: 3))));
        Assert.Equal(["frame_stalls_per_minute 2.9995 misses 1 per minute."], Assert.Single(uneven.Tasks).Reasons);
        var fewer = Result(1000, Phase("standing"));
        fewer["fewestShownBots"] = 999;
        Assert.Equal(Verdict.Failed, Judge(Read("client.crowd-1000", fewer)));
        var graphics = Result(1000, Phase("standing"));
        graphics["phases"]![0]!["gpuMs"]!["count"] = 0;
        Assert.DoesNotContain("detail.gpuP95Ms", Read("client.crowd-1000", graphics).Values.Keys);
    }

    [Fact]
    public void ARouteScoresWhatIsPlayedLiveAndNeedsEveryStep()
    {
        var observation = Read("client.route-1000", Route(1000, 4));
        Assert.Equal(Verdict.Passed, Judge(observation));
        // Not the standing recording or a replay.
        Assert.Equal((14m, 1m), (observation.Values["frame_p95_ms"], observation.Values["frame_stalls_per_minute"]));
        Assert.Equal((16m, 4000m, 6m), (observation.Values["detail.standing.p95Ms"], observation.Values["detail.worldReloadMs"],
            observation.Values["detail.collections"]));
        Assert.Equal((1000, 4, 3, 2), (observation.Activity["shown"], observation.Activity["mobs"], observation.Activity["effects"], observation.Activity["replays"]));

        var missing = Route(1000, 4);
        missing["phases"]!.AsArray().RemoveAt(missing["phases"]!.AsArray().Count - 1);
        Assert.Equal(Verdict.Incomplete, Read("client.route-1000", missing).Verdict);
        var gone = Route(1000, 4);
        gone["shownMobs"]![2] = 3;
        Assert.Equal(Verdict.Failed, Judge(Read("client.route-1000", gone)));
    }

    [Theory]
    [InlineData("runtime", "Mono")]
    [InlineData("developmentBuild", true)]
    [InlineData("diagnosticOnly", true)]
    [InlineData("commit", "other")]
    [InlineData("treeDirty", true)]
    [InlineData("expectedBots", 999)]
    [InlineData("scene", "DevelopmentWorld2")]
    [InlineData("screenWidth", 1280)]
    [InlineData("vSyncCount", 1)]
    [InlineData("targetFrameRate", 60)]
    [InlineData("graphicsDevice", "Another card")]
    public void ADifferentClientProvesNothing(string field, object value)
    {
        var result = Result(1000, Phase("standing"));
        result[field] = JsonValue.Create(value);
        Assert.Equal(Verdict.Invalid, Read("client.crowd-1000", result).Verdict);
    }

    [Fact]
    public void MissingEvidenceIsIncompleteAndAnEndedClientIsCritical()
    {
        Assert.Equal(Verdict.Incomplete, Read("client.crowd-1000", Result(1000, Phase("standing", 59))).Verdict);
        Assert.Equal(Verdict.Incomplete, Read("client.crowd-1000", Result(1000)).Verdict);
        Assert.Equal(Verdict.Passed, Read("client.crowd-1000", Result(1000, Phase("standing"))).Verdict);
        // An engine that ended after the client did keeps the measurement.
        var attempt = new Attempt(new("client.crowd-1000", 1337, 1), Guid.NewGuid().ToString("N"), "timeout", null);
        var archived = folder.CreateSubdirectory(attempt.Id);
        Assert.Equal(attempt, LoadEvidence.Recover(folder.FullName, attempt));
        File.WriteAllText(Path.Combine(archived.FullName, ClientEvidence.Completed), "Passed");
        Assert.Equal(attempt with { Status = "measured", ExitCode = 0 }, LoadEvidence.Recover(folder.FullName, attempt));
        File.Delete(PathOf(ClientEvidence.Completed));
        var task = Task("client.crowd-1000");
        Observation Again() => ClientEvidence.Read(folder.FullName, attempt, task, suite.Workloads[task.Id], Stamp());
        Assert.Equal(Verdict.Incomplete, Again().Verdict);
        File.WriteAllText(PathOf("crash"), "The client crashed with exit code -1073741819");
        Assert.Equal(["Client run crashed. The client crashed with exit code -1073741819."], Again().Reasons);
        Assert.Equal(Verdict.Critical, Again().Verdict);
    }

    [Theory]
    [InlineData(ClientEvidence.Completed)]
    [InlineData(ClientEvidence.Failure)]
    public void AChangedServiceConfigurationInvalidatesWhateverTheClientWrote(string outcome)
    {
        var task = Task("client.crowd-1000");
        var attempt = new Attempt(new(task.Id, 1337, 1), Guid.NewGuid().ToString("N"), "invalid", 4);
        var archived = folder.CreateSubdirectory(attempt.Id);
        File.WriteAllText(Path.Combine(archived.FullName, outcome), "");
        Assert.Equal(Verdict.Invalid, ClientEvidence.Read(archived.FullName, attempt, task, suite.Workloads[task.Id], Stamp()).Verdict);
    }

    [Fact]
    public void AClientThatTheGameStoppedFailsWithoutPoints()
    {
        var task = Task("client.crowd-1000");
        var attempt = new Attempt(new(task.Id, 1337, 1), Guid.NewGuid().ToString("N"), "timeout", null);
        var archived = folder.CreateSubdirectory(attempt.Id);
        File.WriteAllText(Path.Combine(archived.FullName, ClientEvidence.Failure), "Incomplete crowd.");
        Assert.Equal(attempt with { Status = "measured", ExitCode = 1 }, LoadEvidence.Recover(folder.FullName, attempt));

        var stopped = ClientEvidence.Read(archived.FullName, attempt, task, suite.Workloads[task.Id], Stamp());
        Assert.Equal((Verdict.Failed, true), (stopped.Verdict, stopped.Unfinished));
        Assert.Contains("Incomplete crowd.", Assert.Single(stopped.Reasons));
        // The frames of the other repetitions do not hide it.
        var measured = Read(task.Id, Result(1000, Phase("standing")));
        Observation[] samples = [.. Execution.Samples(task).Select(s => (s.Repetition == 1 ? stopped : measured) with { Sample = s })];
        var score = Assert.Single(Scoring.Evaluate(suite, task.Id, samples, true).Tasks);
        Assert.Equal((Verdict.Failed, 0m), (score.Verdict, score.Score));
        Assert.Empty(score.Metrics);

        // The services ended first, so the client had to stop.
        File.WriteAllText(Path.Combine(archived.FullName, "crash"), "SimulationWorker ended during the run");
        Assert.Equal(Verdict.Critical, ClientEvidence.Read(archived.FullName, attempt, task, suite.Workloads[task.Id], Stamp()).Verdict);
    }

    [Fact]
    public async Task TheRunnerKeepsTheFramesAndTheLoadDuringTheRecording()
    {
        var raw = folder.CreateSubdirectory("raw");
        var archive = folder.CreateSubdirectory("archive");
        string[] kept = ["background.json", "load.csv", "processors.json", ClientEvidence.Result, ClientEvidence.Completed, ClientEvidence.Failure];
        foreach (string name in kept.Append("player.log").Append("cleanup-complete"))
        {
            File.WriteAllText(Path.Combine(raw.FullName, name), "{}");
        }
        await LoadRunner.ArchiveAndCleanup(raw.FullName, archive.FullName, () => throw new InvalidOperationException("Already clean."));
        Assert.Equal(kept.Order(), archive.GetFiles().Select(f => f.Name).Order());
    }

    [Theory]
    [InlineData(0.2, 1, false)]
    [InlineData(1.1, 1, true)]
    [InlineData(0.2, 6, true)]
    public void OtherProgramsOnTheGraphicsCardAreBackgroundLoadToo(double processors, double graphicsPercent, bool warns)
    {
        Files.Write(PathOf("background.json"), new { processors, graphicsPercent });
        Assert.Equal(warns, Report.LoadWarning(PathOf("background.json")) != null);
    }

    [Fact]
    public void ThePlayerHashCoversWhatShips()
    {
        folder.CreateSubdirectory("MMORPG_Data");
        folder.CreateSubdirectory("MMORPG_BurstDebugInformation_DoNotShip");
        File.WriteAllText(PathOf("GameAssembly.dll"), "code");
        File.WriteAllText(PathOf("MMORPG_Data/level0"), "scene");
        string hash = ClientPlayer.Hash(folder.FullName);
        File.WriteAllText(PathOf("MMORPG_BurstDebugInformation_DoNotShip/info.txt"), "debug");
        Assert.Equal(hash, ClientPlayer.Hash(folder.FullName));
        File.WriteAllText(PathOf("MMORPG_Data/level0"), "changed");
        Assert.NotEqual(hash, ClientPlayer.Hash(folder.FullName));
    }
}
