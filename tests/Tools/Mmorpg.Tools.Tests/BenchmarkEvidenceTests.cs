using System.Diagnostics;
using System.Globalization;
using System.Text.Json;
using System.Text.Json.Nodes;
using Mmorpg.Testing;
using Mmorpg.Tools.Benchmark;
using Mmorpg.Tools.StackStressGenerator;

namespace Mmorpg.Tools.Tests;

public sealed class BenchmarkEvidenceTests : IDisposable
{
    private readonly DirectoryInfo folder = Directory.CreateTempSubdirectory();
    private readonly ResolvedSuite suite = BenchmarkSuiteTests.Draft();
    private readonly EnvironmentStamp stamp;

    public BenchmarkEvidenceTests()
    {
        stamp = new("abc", false, "tree", "build", "content", StressMachine.Current(), LoadRunner.Version, Files.Fingerprint(suite));
    }

    public void Dispose() => folder.Delete(true);

    [Fact]
    public void TheActivityFloorGrowsWithTheRolePlayersAndTheTime()
    {
        var activity = new Dictionary<string, int> { ["roles.fighter"] = 400, ["roles.trader"] = 1 };
        Assert.Equal(375, ActivityFloor.For("kills", 1000, activity, 300));
        Assert.Equal(750, ActivityFloor.For("kills", 1000, activity, 600));
        // The Mobs, not the fighters, limit the fights of a large population.
        activity["roles.fighter"] = 800;
        Assert.Equal(375, ActivityFloor.For("kills", 2000, activity, 300));
        activity["roles.fighter"] = 100;
        Assert.Equal(150, ActivityFloor.For("kills", 250, activity, 300));
        Assert.Equal(1, ActivityFloor.For("sales", 1000, activity, 60));
        Assert.Equal(1, ActivityFloor.For("yields", 1000, activity, 300));
        Assert.Equal(50_000, ActivityFloor.For("deliveries", 500, activity, 60));
        Assert.Equal(1, ActivityFloor.For("equip", 8, activity, 120));
    }

    [Theory]
    [InlineData("GameService ended during the run", "Service crashed. GameService ended during the run.")]
    [InlineData("", "Service crashed.")]
    public void ACrashNamesItsCause(string marker, string reason)
    {
        File.WriteAllText(Path.Combine(folder.FullName, "crash"), marker);
        var task = suite.Definition.Tasks[0];
        var attempt = new Attempt(new(task.Id, 1337, 1), "id", "setup-failed", null);
        var observation = LoadEvidence.Read(folder.FullName, attempt, task, suite.Workloads[task.Id], stamp);
        Assert.Equal(Verdict.Critical, observation.Verdict);
        Assert.Equal([reason], observation.Reasons);
    }

    [Fact]
    public async Task UnmeasuredAttemptsStayInTheSavedReport()
    {
        var run = Execution.Open(folder.FullName, suite, stamp, "quick", false);
        await Assert.ThrowsAsync<IOException>(() => run.Run(folder.FullName, suite.Definition,
            (_, _, _) => throw new IOException("Setup failed."), TestContext.Current.CancellationToken));
        var warning = Assert.Single(Report.FromRun(folder.FullName).Warnings, w => w.Contains("not measured", StringComparison.Ordinal));
        Assert.Contains("setup-failed", warning);
        Assert.Contains(run.Attempts[0].Id, warning);
    }

    [Fact]
    public void ExitCodesSeparateMeasuredFailuresFromMissingEvidence()
    {
        int[] codes = [.. new[] { Verdict.Passed, Verdict.Failed, Verdict.Critical, Verdict.Incomplete, Verdict.Invalid }.Select(Scoring.ExitCode)];
        Assert.Equal([0, 1, 1, 2, 2], codes);
        LiveReport Live(Verdict verdict, params Requirement[] checks) =>
            new("id", "five", "normal", "same", true, verdict, [.. checks], null, []);
        Assert.Equal(0, Live(Verdict.Passed, new Requirement("server", "tick", 1, 0, 2, "summary.json")).ExitCode);
        Assert.Equal(2, Live(Verdict.Passed).ExitCode);
        Assert.Equal(1, Live(Verdict.Failed).ExitCode);
        Assert.Equal(2, Live(Verdict.Incomplete).ExitCode);
    }

    [Fact]
    public void SocialServiceSettingsOnlySeparateRunsThatStartIt()
    {
        string load = LoadRunner.ServiceSettings(folder.FullName);
        string live = LoadRunner.ServiceSettings(folder.FullName, social: true);
        var config = folder.CreateSubdirectory("src/Server/SocialService/bin/Release/net10.0");
        File.WriteAllText(Path.Combine(config.FullName, "appsettings.json"), "{}");
        Assert.Equal(load, LoadRunner.ServiceSettings(folder.FullName));
        Assert.NotEqual(live, LoadRunner.ServiceSettings(folder.FullName, social: true));
    }

    [Fact]
    public void ErrorsInTheSocialServiceLogAreJudged()
    {
        foreach (string log in new[] { "social-service.log", "social-service.err.log" })
        {
            Assert.Contains(StressRunJudge.ServiceLogFiles, file => file.Service == "social-service" && file.File == log);
        }
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task AProcessTreeEndsWhatAnEndedParentLeftBehind(bool endWithOwner)
    {
        // The engine and its players only run on Windows.
        if (!OperatingSystem.IsWindows())
        {
            return;
        }
        var info = new ProcessStartInfo("powershell.exe", "-NoProfile -Command \"$null = [Console]::ReadLine(); " +
            "(Start-Process ping -ArgumentList '-n','60','127.0.0.1' -WindowStyle Hidden -PassThru).Id\"")
        {
            RedirectStandardInput = true,
            RedirectStandardOutput = true,
            CreateNoWindow = true
        };
        using var tree = new ProcessTree(endWithOwner);
        using var parent = Process.Start(info)!;
        tree.Add(parent);
        await parent.StandardInput.WriteLineAsync();
        string? id = await parent.StandardOutput.ReadLineAsync(TestContext.Current.CancellationToken);
        using var child = Process.GetProcessById(int.Parse(id!, CultureInfo.InvariantCulture));
        await parent.WaitForExitAsync(TestContext.Current.CancellationToken);
        Assert.False(child.HasExited);
        if (endWithOwner)
        {
            // Windows closes the handle in the same way when the engine is killed.
            tree.Dispose();
        }
        else
        {
            tree.Kill();
        }
        Assert.True(child.WaitForExit(10_000));
    }

    [Fact]
    public void ABurstIsScoredByHowLongItsAccountsWaited()
    {
        var burst = JsonNode.Parse(File.ReadAllText(Path.Combine(RepositoryPaths.Root, "tools", "load", "baselines", "login-burst.json")))!["burst"]!;
        Dictionary<string, decimal> values = [];
        bool Finished()
        {
            values.Clear();
            return LoadEvidence.Burst(JsonSerializer.SerializeToElement(new { burst }), values);
        }
        Assert.True(Finished());
        Assert.Equal(LoadEvidence.BurstMetrics.Keys, values.Keys);
        Assert.Equal(burst["longestSeconds"]!.GetValue<decimal>(), values["burst_longest_seconds"]);
        // Accounts that came through after the deadline still waited a known time.
        burst["incomplete"] = 1;
        burst["longestSeconds"] = 90;
        Assert.True(Finished());
        Assert.Equal(90, values["burst_longest_seconds"]);
        // Accounts that never came through must not make the burst look fast.
        burst["completed"] = burst["accounts"]!.GetValue<int>() - 1;
        Assert.False(Finished());
        Assert.Empty(values);

        Assert.True(LoadEvidence.Burst(JsonSerializer.SerializeToElement(new { }), values));
        Assert.Empty(values);
    }

    [Fact]
    public void SyntheticShardsAreScoredByHowLongGameServiceTookToAnswer()
    {
        var passed = ReadShards();
        Assert.Equal((Verdict.Passed, false), (passed.Verdict, passed.Unfinished));
        Assert.Equal((120m, 250m, 10m),
            (passed.Values["item_move_p95_ms"], passed.Values["item_move_p99_ms"], passed.Values["registry_heartbeat_p95_ms"]));
        Assert.Equal(2.5m, passed.Values["detail.gameService.cpuCores"]);
        Assert.Equal(54, passed.Values["detail.db.maximumIdleInTransactionConnections"]);
        Assert.Equal(1_000_000, passed.Activity["itemMoves"]);
        Assert.Equal(1_000_000, passed.Activity["leaseRenewals"]);
        Assert.Equal(Verdict.Passed, ScoreShards(passed).Verdict);

        // Lost work fails, and the answers still show how far away the goal is.
        var lost = ReadShards(measured: new() { [ShardsQualityRules.UnexpectedCallFailures] = 3 }, failures: 3);
        Assert.Equal((Verdict.Failed, false), (lost.Verdict, lost.Unfinished));
        Assert.InRange(ScoreShards(lost).Score!.Value, 1, 50);
    }

    [Fact]
    public void PlayersThatNeverJoinedLeaveNoScore()
    {
        var fewer = ReadShards(measured: new() { [ShardsQualityRules.UnexpectedCallFailures] = 1 }, failures: 1, missing: 1);
        Assert.Equal((Verdict.Failed, true), (fewer.Verdict, fewer.Unfinished));
        Assert.DoesNotContain("item_move_p95_ms", fewer.Values.Keys);
        Assert.Equal(0, ScoreShards(fewer).Score);

        // Nobody in at all is the same failure, not a sample to measure again.
        var nobody = ReadShards(measured: new() { [ShardsQualityRules.UnexpectedCallFailures] = 10_000 }, failures: 10_000,
            missing: ShardsWorkload.Bots, unmeasured: ShardsQualityRules.SendLateness);
        Assert.Equal((Verdict.Failed, true), (nobody.Verdict, nobody.Unfinished));
        Assert.Equal(0, ScoreShards(nobody).Score);
    }

    [Theory]
    [InlineData(ShardsQualityRules.SendLateness, "Invalid")]
    [InlineData(ShardsQualityRules.LostSessionLeases, "Failed")]
    [InlineData("item_invariant_violations", "Critical")]
    public void TheRulesOfSyntheticShardsKeepTheirMeaning(string rule, string expected)
    {
        Assert.Equal(expected, ReadShards(measured: new() { [rule] = 100 }, failures: 1).Verdict.ToString());
    }

    private BenchmarkTask ShardsTask => suite.Definition.Tasks.Single(t => t.Id == "server.shards-5x2000") with { Repetitions = 1 };

    private Workload ShardsWorkload => suite.Workloads[ShardsTask.Id];

    private TaskScore ScoreShards(Observation observation)
    {
        var one = suite with { Definition = suite.Definition with { Tasks = [ShardsTask] } };
        return Scoring.Evaluate(one, ShardsTask.Id, [observation], true).Tasks.Single();
    }

    // Reads the files that a run of the task leaves. The rules that are not named measured 0.
    private Observation ReadShards(Dictionary<string, double>? measured = null, int failures = 0, int missing = 0,
        string? unmeasured = null)
    {
        var task = ShardsTask;
        var workload = ShardsWorkload;
        double Value(string rule) => measured?.GetValueOrDefault(rule) ?? 0;
        double Limit(string rule) => rule == ShardsQualityRules.SendLateness ? 16.67 : 0;
        object Call(double p95, double p99) => new
        {
            calls = 1_000_000 + failures,
            steadyCalls = 900_000,
            failures,
            latency = new { p95Ms = p95, p99Ms = p99 }
        };
        Files.Write(Path.Combine(folder.FullName, "summary.json"), new
        {
            scenario = task.Scenario,
            workload = workload.Profile,
            mode = ShardsScenario.Mode,
            bots = workload.Bots,
            steadySeconds = task.DurationSeconds,
            commit = stamp.Commit,
            treeDirty = stamp.Dirty,
            result = failures == 0 ? "passed" : "failed",
            verdict = ShardsQualityRules.KnownRules.Select(r => new
            {
                rule = r.Key,
                unit = r.Value.Unit,
                limit = Limit(r.Key),
                measured = r.Key == unmeasured ? (double?)null : Value(r.Key),
                passed = Value(r.Key) <= Limit(r.Key)
            })
        });
        Files.Write(Path.Combine(folder.FullName, "generator-report.json"), new
        {
            serviceLogs = new { },
            configuration = new { seed = 1337, workload = workload.Profile, steadyDurationSeconds = (double)task.DurationSeconds },
            bots = new { requestedBots = workload.Bots, joinedBots = workload.Bots - missing, completedBots = workload.Bots - missing },
            gameplay = new { operations = new { } },
            gameServiceProcess = new { averageSingleCoreCpuPercent = 250 },
            postgres = new { committedTransactions = 1, maximumIdleInTransactionConnections = 54 },
            shards = new
            {
                joinedPlayers = workload.Bots - missing,
                calls = new { item_move = Call(120, 250), registry_heartbeat = Call(10, 40), checkpoint = new { calls = 0, steadyCalls = 0, failures = 0, latency = (object?)null } }
            }
        });
        var attempt = new Attempt(new(task.Id, 1337, 1), "id", "measured", failures == 0 ? 0 : 1);
        return LoadEvidence.Read(folder.FullName, attempt, task, workload, stamp);
    }
}
