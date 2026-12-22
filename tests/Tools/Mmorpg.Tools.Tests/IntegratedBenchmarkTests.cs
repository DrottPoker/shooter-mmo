using Mmorpg.GameProtocol;
using Mmorpg.Testing;
using Mmorpg.Tools.Benchmark;

namespace Mmorpg.Tools.Tests;

public sealed class IntegratedBenchmarkTests
{
    private static LiveSuite Draft() => LiveSuite.Load(RepositoryPaths.Root, "v1");

    [Fact]
    public void ThePlayersTakeOneFighterAndOneWalkerSlotInEveryTargetCase()
    {
        var suite = Draft();
        Assert.Equal(64, Integrated.Configuration(RepositoryPaths.Root, suite).Length);
        Assert.Equal(3, suite.Repetitions);
        Assert.Equal(["five", "thirty", "churn"], suite.Target);
        Assert.Equal([300, 1800, 300], suite.Target.Select(name => suite.Cases[name].Seconds));
        foreach (var name in suite.Target)
        {
            var trial = suite.Cases[name];
            Assert.Equal(998, trial.Bots);
            var expected = new Dictionary<string, int>
            {
                ["fighter"] = 400,
                ["gatherer"] = 200,
                ["walker"] = 300,
                ["trader"] = 100
            };
            Assert.Equal(expected, trial.Roster(RepositoryPaths.Root));
            var activity = new Dictionary<string, int>
            {
                ["joined"] = 998,
                ["completed"] = 998,
                ["roles.fighter"] = 399,
                ["roles.gatherer"] = 200,
                ["roles.walker"] = 299,
                ["roles.trader"] = 100,
                ["kills"] = 399 * trial.Seconds / 60,
                ["yields"] = 200 * 4 * trial.Seconds / 60,
                ["steps"] = 299 * trial.Seconds / 60,
                ["sales"] = 100 * trial.Seconds / 60
            };
            string[] Failed(bool churn)
            {
                var checks = new List<Requirement>();
                LiveReport.ActivityChecks(expected, activity, churn, trial.Seconds, checks);
                return checks.Where(c => !c.Met).Select(c => c.Name).ToArray();
            }
            Assert.Empty(Failed(churn: false));
            Assert.Equal(["leaves", "rejoinsBody", "rejoinsSaved", "rejoinChecksFailed"], Failed(churn: true));
            activity["roles.walker"]++;
            Assert.Equal(["roles.walker"], Failed(churn: false));
            activity["roles.walker"]--;
            // One bot at work never stands in for a whole role.
            activity["kills"] = activity["yields"] = activity["steps"] = activity["sales"] = 1;
            Assert.Equal(4, Failed(churn: false).Length);
        }
    }

    [Fact]
    public void TheReceiptBindsTheOutcomeAndBothPlayersToTheOriginalFiles()
    {
        var folder = Directory.CreateTempSubdirectory();
        try
        {
            var path = folder.FullName;
            var receipt = Receipt.Capture(path, 0);
            Assert.NotEqual(receipt, Receipt.Capture(path, 1));
            File.WriteAllText(Path.Combine(path, "BenchB.trace"), "late");
            Assert.NotEqual(receipt, Receipt.Capture(path, 0));
            var collected = Receipt.Capture(path, 0);
            File.WriteAllText(Path.Combine(path, "BenchB.trace"), "edit");
            Assert.NotEqual(collected, Receipt.Capture(path, 0));
        }
        finally
        {
            folder.Delete(true);
        }
    }

    [Fact]
    public void CapacityRequiresEveryDistinctReferenceCaseEvenWithHighScores()
    {
        var suite = Draft();
        var reports = suite.Target.SelectMany(name => Enumerable.Range(1, 3).Select(i =>
            new LiveReport(Guid.NewGuid().ToString("N"), name, "normal", "same", true, Verdict.Passed,
                Enumerable.Range(0, 99).Select(n => new Requirement("server", $"test{n}", n, 0, 100, "evidence")).ToList(),
                null, []))).ToArray();
        Assert.Null(LiveReport.Blocker(suite, reports));
        Assert.NotNull(LiveReport.Blocker(suite, reports[..^1]));
        Assert.NotNull(LiveReport.Blocker(suite, [.. reports[..^1], reports[0]]));
        Assert.NotNull(LiveReport.Blocker(suite, [.. reports[..^1], reports[^1] with { Identity = "other" }]));
        Assert.NotNull(LiveReport.Blocker(suite, [.. reports[..^1], reports[^1] with { Reference = false }]));
        reports[0].Checks.Add(new("server", "players", 999, 1000, 1000, "worker-performance.jsonl"));
        Assert.Equal(99m, reports[0].Scores["server"]);
        Assert.Contains("999", LiveReport.Blocker(suite, reports));
    }

    internal static List<Mark> Evidence()
    {
        var evidence = new List<Mark>();
        void Add(string player, string stage, string action, string key, long time) =>
            evidence.Add(Mark.Parse($"{time * 10000} {player} {stage} {action} {key}"));
        foreach (string role in new[] { "BenchA", "BenchB" })
        {
            string actor = role == "BenchA" ? "1" : "2";
            void Trace(string action, string key, long time)
            {
                string request = action == "rejoin" ? "login" : action;
                string result = action == "move" ? "ack" : request;
                string response = action == "move" ? "14" : key;
                Add(role, "input", action, action == "ability" ? "7" : "-", time);
                Add(role, "sent", request, key, time + 1);
                if (action == "move")
                {
                    Add(role, "prediction", action, "-", time + 2);
                }
                Add(role, "received", request, key, time + 50);
                Add(role, "result", result, response, time + 55);
                Add(role, "delivered", result, response, time + 25);
                Add(role, "frame", action, response, time + 32);
            }
            Trace("login", actor, 10);
            Trace("rejoin", actor, 900);
            Trace("move", "12", 200);
            if (role == "BenchA")
            {
                Trace("inventory", "equip", 100);
                Trace("ability", "ability", 300);
                Trace("loot", "take", 500);
            }
            const string hit = "1/7/0/19/31/";
            Add(role, "result", "damage", hit, 355);
            Add(role, "delivered", "damage", hit, 325);
            Add(role, "frame", "damage", hit, 332);
        }
        return evidence;
    }

    [Fact]
    public void MovementAfterSixLostBatchesStillIncludesTheWaitFromTheOriginalInput()
    {
        var evidence = Evidence();
        evidence.RemoveAll(m => m.Role == "BenchA" && m.Action == "move" && m.Stage is "sent" or "received");
        long sent = 201;
        var client = new BenchmarkPacketTrace((action, key) => evidence.Add(new(sent * 10000, "BenchA", "sent", action, key)));
        var worker = new BenchmarkPacketTrace((action, key) => evidence.Add(new(2500000, "BenchA", "received", action, key)));
        for (int first = 6; first <= 12; first++, sent++)
        {
            var inputs = Enumerable.Range(first, 4)
                .Select(i => new RealtimeMovementInput((uint)i, (uint)i, 1)).ToArray();
            var packet = RealtimeProtocol.EncodeMovementInputBatch(new RealtimeMovementInputBatch(inputs,
                new RealtimeMovementPath(1, [new RealtimeMovementPathWaypoint(2, 0, 3)])));
            client.Request(packet);
            if (first == 12)
            {
                worker.Request(packet);
            }
        }
        var movement = ActionTimeline.Read(evidence).Actions.Single(a => a.Player == "BenchA" && a.Action == "move");
        Assert.Equal(32, movement.FrameMs);
        Assert.Equal(2, movement.PredictionMs);
        Assert.Equal(5, movement.WorkerMs);
        Assert.Throws<InvalidDataException>(() => ActionTimeline.Read(evidence.Where(m =>
            m.Role != "BenchA" || m.Stage != "sent" || m.Key != "12")));
        Assert.Throws<InvalidDataException>(() => ActionTimeline.Read(evidence.Select(m =>
            m.Role == "BenchA" && m.Key == "14" ? m with { Key = "11" } : m)));
    }

    [Fact]
    public void CumulativeAcksSurviveInAnyFileOrderButMissingResultsNeverCountAsAnOutage()
    {
        var evidence = Evidence();
        evidence.Reverse();
        var result = ActionTimeline.Read(evidence);
        Assert.Equal(11, result.Actions.Count);
        Assert.Equal(new ClockWindow(30, 49), result.Clock);
        result.Clock.RequirePrecision(10);
        Assert.Throws<InvalidDataException>(() => result.Clock.RequirePrecision(1));
        Assert.Throws<InvalidDataException>(() => new ClockWindow(5, 1).RequirePrecision(100));
        Assert.Equal(3000, Draft().Profiles["terrible"].OutageMs);
        var gap = new SnapshotGap("BenchA", 10_000_000, 41_000_000);
        Assert.True(gap.Expected(Draft().Profiles["terrible"], 30));
        Assert.False(gap.Expected(Draft().Profiles["normal"], 30));
        Assert.False(gap.Expected(Draft().Profiles["terrible"], 0));
        Assert.False(new SnapshotGap("BenchA", 10_000_000, 26_000_000).Expected(Draft().Profiles["terrible"], 30));
        evidence.Add(new(gap.Until, gap.Role, "resumed", "snapshots", gap.From.ToString()));
        Assert.Throws<InvalidDataException>(() => ActionTimeline.Read([.. evidence,
            new(3_540_000, "BenchB", "result", "damage", "1/9/0/10/40/")]));
        foreach (var mark in evidence.Where(m => m.Stage is "received" or "delivered" or "frame"))
        {
            Assert.Throws<InvalidDataException>(() => ActionTimeline.Read(evidence.Where(m => m != mark)));
        }
    }

    [Fact]
    public void OvertakenPacketsUseTheTimesOfTheOneThatArrivedFirst()
    {
        var evidence = Evidence();
        evidence.RemoveAll(m => m.Role == "BenchA" && (m.Action == "ack" || m.Action == "move" && m.Stage is not ("input" or "prediction")));
        void Add(long ms, string stage, string action, string key) =>
            evidence.Add(new(ms * 10_000, "BenchA", stage, action, key));
        Add(201, "sent", "move", "12");
        Add(202, "sent", "move", "13");
        Add(250, "received", "move", "13");
        Add(251, "received", "move", "12");
        Add(255, "result", "ack", "13");
        Add(257, "result", "ack", "14");
        Add(225, "delivered", "ack", "14");
        Add(226, "delivered", "ack", "13");
        Add(232, "frame", "move", "14");
        var movement = ActionTimeline.Read(evidence).Actions.Single(a => a.Player == "BenchA" && a.Action == "move");
        Assert.Equal(32, movement.FrameMs);
        Assert.Equal(7, movement.WorkerMs);
        Assert.Equal(7, movement.AfterDeliveryMs);
    }

    [Fact]
    public void OnlyGapsInsideTheLiveWindowAreNetworkGaps()
    {
        var gap = new SnapshotGap("BenchA", 100, 200);
        Assert.True(gap.Within(100, 200));
        Assert.False(gap.Within(101, 200));
        Assert.False(gap.Within(100, 199));
    }

    [Theory]
    [InlineData(20, true)]
    [InlineData(0.001, false)]
    public async Task ClockMeasurementKeepsTheBestRoundAndRefusesAnImpreciseClock(double limitMs, bool accepted)
    {
        var folder = Directory.CreateTempSubdirectory();
        try
        {
            using var stop = CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);
            var answers = new ClockAnswers(folder.FullName, "client");
            var server = Task.Run(async () =>
            {
                while (!answers.Finished)
                {
                    answers.Answer();
                    await Task.Delay(1, stop.Token);
                }
            }, stop.Token);
            var measure = ClockProbe.Measure(folder.FullName, "client", limitMs, () => { }, stop.Token);
            var saved = Path.Combine(folder.FullName, "client.clock");
            if (accepted)
            {
                await measure;
                var best = Files.Read<ClockProbe>(saved);
                Assert.True(best.Window().UncertaintyMs <= limitMs);
            }
            else
            {
                var error = await Assert.ThrowsAsync<InvalidDataException>(() => measure);
                Assert.Contains("SMB", error.Message);
                Assert.False(File.Exists(saved));
            }
            await server;
        }
        finally
        {
            folder.Delete(true);
        }
    }

    [Fact]
    public void ClockProbesCannotClaimMorePrecisionThanTheRoundTripAllows()
    {
        var probe = new ClockProbe(10_000, 70_000, 50_000).Window();
        Assert.Equal(new ClockWindow(2, 6), probe);
        Assert.Throws<InvalidDataException>(() => probe.RequirePrecision(1));
        Assert.Throws<InvalidDataException>(() => probe.Intersect(new(8, 12)).RequirePrecision(10));
        Assert.Throws<InvalidDataException>(() => new ClockProbe(5, 6, 4).Window());
    }

    private sealed class Clock : TimeProvider
    {
        internal long Now;
        public override long GetTimestamp() => Now;
        public override long TimestampFrequency => 1;
    }

    [Fact]
    public void ADeadHostExpiresDespiteAStaleHeartbeatAndNoWallClockSynchronization()
    {
        var folder = Directory.CreateTempSubdirectory();
        try
        {
            var clock = new Clock();
            var lease = new Lease(clock);
            void Check() => lease.Check(folder.FullName, "server", TimeSpan.FromMinutes(5));
            Lease.Pulse(folder.FullName, "server");
            Check();
            clock.Now = 12;
            Lease.Pulse(folder.FullName, "server");
            Check();
            clock.Now = 28;
            Assert.Throws<TimeoutException>(Check);
        }
        finally
        {
            folder.Delete(true);
        }
    }
}
