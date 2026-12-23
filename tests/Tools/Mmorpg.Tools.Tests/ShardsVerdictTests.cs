using System.Text.Json;
using Mmorpg.Testing;
using Mmorpg.Tools.StackStressGenerator;

namespace Mmorpg.Tools.Tests;

// The rules, the verdict, and the evidence of a game-service run.
public sealed class ShardsVerdictTests
{
    private static readonly DateTime Start = new(2026, 12, 1, 12, 0, 0, DateTimeKind.Utc);
    private static readonly StressLatencySummary Latency = new(100, 1, 2, 5, 9, 12, 3);

    private static string LoadDirectory => Path.Combine(RepositoryPaths.Root, "tools", "load");

    [Fact]
    public void ACleanRunPassesTheRulesOfItsModeAndNamesNoneThatNeedsAWorker()
    {
        var report = Report(Shards());

        var verdict = Boundary().Evaluate(report);

        Assert.True(verdict.Passed);
        Assert.True(verdict.Valid);
        Assert.True(report.PassedOwnChecks());
        Assert.Equal(ShardsQualityRules.KnownRules.Keys.Order(), verdict.Rules.Select(rule => rule.Rule).Order());
        Assert.DoesNotContain(verdict.Rules, rule => rule.Rule is "simulation_tick_p99_ms"
            or "input_acknowledgement_p99_ms"
            or "remote_update_rate_p5_hz"
            or "snapshot_drops");
        // Only the logs wait for the services to stop.
        Assert.All(verdict.Rules, rule => Assert.True(rule.Measured is not null || rule.Rule == "service_log_errors"));
    }

    [Fact]
    public void TheReportAlwaysNamesTheNumberOfGameServiceProcesses()
    {
        var one = Report(Shards());

        Assert.Equal(1, one.GameServiceProcesses);
        Assert.Null(one.GameServiceStop);
        Assert.Equal(3, Report(Shards(), "--game-services", "3").GameServiceProcesses);
    }

    [Fact]
    public void ACallThatTookTooLongAroundTheStopOfAProcessFailsTheRun()
    {
        var operations = new StressGameServiceStopOperations(40, 0, new Dictionary<string, long>(), 5001);
        var stop = new StressGameServiceStopSummary(
            "kill", 20, 20, Start, Start, Start, Start.AddSeconds(20), Start.AddSeconds(24), null, operations,
            new Dictionary<string, StressGameServiceStopOperations> { [ShardsCallKind.ItemMove] = operations });

        var slow = Boundary().Evaluate(Report(Shards()) with { GameServiceStop = stop });
        var held = Boundary().Evaluate(Report(Shards()) with
        {
            GameServiceStop = stop with { Operations = operations with { LongestMs = 5000 } }
        });

        Assert.Equal(
            [StressQualityBoundary.GameServiceStopLongest],
            slow.Rules.Where(entry => !entry.Passed).Select(entry => entry.Rule));
        Assert.True(held.Passed);
    }

    [Fact]
    public void AFailedCallFailsTheRun()
    {
        var shards = Shards();
        var calls = shards.Calls.ToDictionary(call => call.Key, call => call.Value);
        calls[ShardsCallKind.Checkpoint] = calls[ShardsCallKind.Checkpoint] with
        {
            Failures = 2,
            Unanswered = 2,
            FailureCodes = new Dictionary<string, long> { [ShardsCalls.UnansweredCode] = 2 }
        };

        AssertFails(ShardsQualityRules.UnexpectedCallFailures, 2, shards with { Calls = calls });
    }

    [Fact]
    public void ALostLeaseFailsTheRun()
    {
        AssertFails(ShardsQualityRules.LostSessionLeases, 50, Shards() with { LostLeases = 50, LeasesNotRenewed = 50 });
    }

    [Fact]
    public void ADeadlockOrAnItemViolationFailsTheRun()
    {
        var report = Report(Shards());
        var postgres = report.Postgres!;
        var deadlocked = Boundary().Evaluate(report with { Postgres = postgres with { Deadlocks = 1 } });
        var notChecked = Boundary().Evaluate(report with { Postgres = postgres with { ItemInvariants = null } });

        Assert.False(Rule(deadlocked, "deadlocks").Passed);
        Assert.False(Rule(notChecked, "item_invariant_violations").Passed);
        Assert.False((report with { Postgres = postgres with { ItemInvariants = null } }).PassedOwnChecks());
    }

    [Fact]
    public void AGeneratorThatFellBehindCouldNotMeasure()
    {
        var late = Boundary().Evaluate(Report(Shards() with { SendLateness = Latency with { P99Ms = 16.7 } }));
        var neverSent = Boundary().Evaluate(Report(Shards() with { NeverSentCalls = 3 }));

        Assert.False(late.Valid);
        Assert.False(neverSent.Valid);
        Assert.True(late.Passed);
        Assert.Contains("never sent 3 calls", Rule(neverSent, ShardsQualityRules.SendLateness).Note, StringComparison.Ordinal);
    }

    [Fact]
    public void ABoundaryJudgesOnlyItsOwnMode()
    {
        var others = StressQualityBoundary.Load(Path.Combine(LoadDirectory, "quality-boundary.json"));

        Assert.Throws<StressGeneratorOptionException>(() => others.Evaluate(Report(Shards())));
        Assert.Throws<StressGeneratorOptionException>(() => others.RequireMode(StressRunMode.GameService));
        Assert.Throws<StressGeneratorOptionException>(() => Boundary().RequireMode(StressRunMode.FullStack));
        others.RequireMode(StressRunMode.WorkerOnly);
    }

    [Fact]
    public void TheBoundaryMustNameEveryRuleOfTheMode()
    {
        var text = File.ReadAllText(BoundaryPath).Replace(ShardsQualityRules.LostSessionLeases, "lost_leases", StringComparison.Ordinal);

        Assert.Throws<StressGeneratorOptionException>(() => StressQualityBoundary.Parse(text, "changed"));
    }

    [Fact]
    public void ARunThatNobodyJoinedOrLeftFailsItsOwnChecks()
    {
        Assert.False(Report(Shards() with { JoinedPlayers = 99 }).PassedOwnChecks());
        Assert.False(Report(Shards() with { ReleasedPlayers = 99 }).PassedOwnChecks());
    }

    // Refusing everybody is GameService's failure, not a run that could not measure.
    [Fact]
    public void ARunThatNobodyCouldJoinFailsAndIsValid()
    {
        var report = Report(Shards() with { JoinedPlayers = 0, ReleasedPlayers = 0, SendLateness = null });
        var verdict = Boundary().Evaluate(report);

        Assert.True(verdict.Valid);
        Assert.False(report.PassedOwnChecks());
        Assert.Null(Rule(verdict, ShardsQualityRules.SendLateness).Measured);
        // With players in the World a missing measurement still says that nothing was measured.
        Assert.False(Boundary().Evaluate(Report(Shards() with { SendLateness = null })).Valid);
        Assert.False(Boundary().Evaluate(Report(Shards() with { JoinedPlayers = 0, NeverSentCalls = 1 })).Valid);
    }

    [Fact]
    public void TheSummaryHoldsEveryCallAndItsKeyNumbers()
    {
        var summary = StressRunSummary.Create(Report(Shards()), "shards-smoke", "commit", false, 0, StressMachine.Current());
        var parsed = StressRunSummary.Parse(JsonSerializer.Serialize(summary, new JsonSerializerOptions(JsonSerializerDefaults.Web)));

        Assert.Equal(ShardsCallKind.All, parsed.Shards!.Calls.Keys);
        Assert.Equal(100, parsed.Bots);
        Assert.Equal(5, parsed.KeyNumbers["callP95Ms.checkpoint"]);
        Assert.Equal(9, parsed.KeyNumbers["generatorSendLatenessP99Ms"]);
        // Numbers that only a worker or a bot gives are left out, not zero.
        Assert.DoesNotContain("inputAckP99Ms", parsed.KeyNumbers.Keys);
        Assert.DoesNotContain("generatorPollLatenessP99Ms", parsed.KeyNumbers.Keys);
    }

    // A single missed round is not lost, because the next one renews the lease.
    [Fact]
    public void ALeaseIsLostAfterTwoRoundsWithoutARenewal()
    {
        Assert.Equal(
            TimeSpan.FromSeconds(25),
            ShardsRunCoordinator.LongestWithoutRenewal(TimeSpan.FromSeconds(10), TimeSpan.FromSeconds(5)));
    }

    private static string BoundaryPath => Path.Combine(LoadDirectory, "shards-quality-boundary.json");

    private static StressQualityBoundary Boundary() => StressQualityBoundary.Load(BoundaryPath);

    private static StressVerdictEntry Rule(StressVerdict verdict, string name) => verdict.Rules.Single(rule => rule.Rule == name);

    private static void AssertFails(string rule, double measured, ShardsRunSummary shards)
    {
        var report = Report(shards);
        var verdict = Boundary().Evaluate(report);

        Assert.False(verdict.Passed);
        Assert.True(verdict.Valid);
        Assert.False(report.PassedOwnChecks());
        Assert.Equal(measured, Rule(verdict, rule).Measured);
        Assert.Equal([rule], verdict.Rules.Where(entry => !entry.Passed).Select(entry => entry.Rule));
    }

    private static ShardsRunSummary Shards()
    {
        return new ShardsRunSummary(
            2,
            50,
            10,
            new ShardsPlayRates(3.45, 0.67, 0.007),
            100,
            100,
            ShardsCallKind.All.ToDictionary(
                kind => kind,
                _ => new ShardsCallSummary(100, 100, 0, 0, new Dictionary<string, long>(), Latency)))
        {
            SendLateness = Latency
        };
    }

    private static StressRunReport Report(ShardsRunSummary shards, params string[] arguments)
    {
        var scenario = Path.Combine(LoadDirectory, "scenarios", "shards-smoke.json");
        var (path, request) = StressLoadPlanRequest.Parse(["--scenario", scenario, "--run-folder", Path.GetTempPath(), .. arguments]);
        var plan = StressLoadPlan.Create(StressLoadScenario.Load(path), request, RepositoryPaths.Root);
        var options = StressGeneratorOptions.Parse(
            plan.GeneratorArguments.ToArray(),
            RepositoryPaths.Root,
            name => plan.GeneratorEnvironment.GetValueOrDefault(name));
        var audit = new StressEconomyAuditSummary("clean", 0, 100, null, []);
        return StressRunReport.CreateShards(
            Start,
            Start.AddSeconds(60),
            options,
            null,
            null,
            new StressPostgresSummary(
                "db", 10, 1, 13, 1, 5, 3, 0, 10, 0, 1000, 10, 40, 1000, 0, 100, 100, 0, 0, 0, 0, 0, 0,
                new StressItemInvariantSummary(0, 0, 0, 0, audit)),
            shards);
    }
}
