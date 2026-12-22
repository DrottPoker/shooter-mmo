using System.Diagnostics;
using System.Text.Json;
using Mmorpg.Testing;
using Mmorpg.Tools.Benchmark;
using Mmorpg.Tools.StackStressGenerator;

namespace Mmorpg.Tools.Tests;

public sealed class BenchmarkStudyTests : IDisposable
{
    private readonly DirectoryInfo folder = Directory.CreateTempSubdirectory();
    private readonly DateTime start = new(2026, 12, 20, 1, 0, 0, DateTimeKind.Utc);

    public void Dispose() => folder.Delete(true);

    [Fact]
    public void StudyOrderIsIndependentOfTheScoredLadder()
    {
        var suite = BenchmarkSuiteTests.Draft();
        var definition = suite.Definition;
        Assert.Equal([100, 250, 500, 750, 1000, 1500, 2000],
            Execution.Select(definition, "study.scaling").Select(t => suite.Workloads[t.Id].Bots));
        Assert.Equal([1800, 7200], Execution.Select(definition, "study.endurance").Select(t => t.DurationSeconds));
        Assert.All(Execution.Select(definition, "study.endurance"), t => Assert.Equal(60, t.RecoverySeconds));
        Assert.True(suite.Workloads["server.chat-500"].WorkerOnly);
        Assert.All(Execution.Select(definition, "full"), t => Assert.True(t.Weight > 0));
        Assert.Contains(Execution.Select(definition, "study.extremes"), t => t.Activity.Contains("volley"));
        Assert.Throws<InvalidDataException>(() => Execution.Select(definition, "study.missing"));
        var studies = definition.Studies!;
        studies.Groups["scaling"] = ["server.invalid"];
        Assert.Throws<InvalidDataException>(() => ResolvedSuite.Resolve(RepositoryPaths.Root, definition));
        studies.Groups["scaling"] = ["server.playing-100"];
        studies.Diagnostics[0] = studies.Diagnostics[0] with { Weight = 1 };
        Assert.Throws<InvalidDataException>(() => ResolvedSuite.Resolve(RepositoryPaths.Root, definition));
    }

    [Fact]
    public void VolleysRequireDistinctFightersOnOneTargetInBothWindows()
    {
        var metrics = new PlayingMetrics(123);
        long now = Stopwatch.GetTimestamp();
        metrics.BeginSteadyMeasurement(now);
        metrics.RecordAcceptedStrike(1, 20, 46, now);
        metrics.RecordAcceptedStrike(1, 20, 47, now);
        metrics.RecordAcceptedStrike(2, 20, 48, now - 1);
        metrics.RecordAcceptedStrike(3, 21, 49, now);
        metrics.RecordAcceptedStrike(4, 20, 90, now);
        metrics.RecordAcceptedStrike(5, 20, 57, now);
        metrics.RecordAcceptedStrike(6, 20, 50, now + Stopwatch.Frequency);
        Assert.Equal(1, metrics.Capture().PeakVolley);
        metrics.RecordAcceptedStrike(7, 20, 51, now + Stopwatch.Frequency / 4);
        metrics.EndSteadyMeasurement(now + 2 * Stopwatch.Frequency);
        metrics.RecordAcceptedStrike(8, 20, 52, now);
        Assert.Equal(2, metrics.Capture().PeakVolley);
    }

    [Theory]
    [InlineData(0, 30, 30, null)]
    [InlineData(1, 30, 30, "Failed")]
    [InlineData(0, 27, 30, "Incomplete")]
    [InlineData(0, 30, 60, "Incomplete")]
    public void OnlySteadyWindowsContributeAndRecoveryRequiresTwoIdleReports(int queue, int duration,
        int requestedSeconds, string? expected)
    {
        string Interval(int second, int players, int cpu, double sample) => JsonSerializer.Serialize(new
        {
            intervalStart = start.AddSeconds(second),
            intervalEnd = start.AddSeconds(second + 10),
            intervalSeconds = 10,
            players,
            cpuSingleCorePercent = cpu,
            bytesOut = 102400,
            completedOperationBacklog = second == 50 ? queue : 0,
            tick = new { samples = 300, p99Ms = 33.34, sampleP99Ms = sample },
            phases = new { move = new { samples = 300, averageMs = 2 } }
        });
        File.WriteAllLines(Path.Combine(folder.FullName, "worker-performance.jsonl"),
        [
            Interval(-10, 500, 800, 30), Interval(0, 10, 100, 18), Interval(10, 30, 200, 21),
            Interval(30, 0, 20, 6), Interval(40, 0, 15, 5), Interval(50, 0, 10, 5)
        ]);
        Files.Write(Path.Combine(folder.FullName, "recovery.json"), new[] { 0, duration }.Select(seconds => new
        {
            seconds,
            requestedSeconds,
            utc = start.AddSeconds(30 + seconds),
            workerBytes = 1048576,
            gameServiceBytes = 2097152,
            ready = true,
            online = true
        }).ToArray());
        var report = JsonSerializer.SerializeToElement(new { steadyStartedAt = start, steadyEndedAt = start.AddSeconds(20) });
        Dictionary<string, decimal> values = [];
        Assert.Equal(expected, ServerMeasurements.Collect(folder.FullName, report, values, 30)?.Status.ToString());
        Assert.Equal(20, values["detail.players"]);
        Assert.Equal(75, values["detail.cpuMsPerPlayerSecond"]);
        Assert.Equal(0.5m, values["detail.outKiBPerPlayerSecond"]);
        Assert.Equal(21, values["detail.tickSampleP99Ms"]);
        Assert.Equal(33.34m, values["detail.tickP99BoundMs"]);
        Assert.Equal(60, values["detail.phaseMsPerSecond.move"]);
        Assert.False(values.ContainsKey("detail.mobQueuePeak"));
    }

    [Fact]
    public void WorkerOnlyChatCountsSyntheticClientsWithoutCountingUnauthenticatedPeers()
    {
        var interval = new
        {
            intervalStart = start,
            intervalEnd = start.AddSeconds(10),
            intervalSeconds = 10,
            players = 0,
            bots = 500,
            peers = 501,
            unauthenticatedPeers = 1,
            cpuSingleCorePercent = 100,
            tick = new { samples = 300, p99Ms = 8 }
        };
        string path = Path.Combine(folder.FullName, "worker-performance.jsonl");
        File.WriteAllText(path, JsonSerializer.Serialize(interval));
        var report = JsonSerializer.SerializeToElement(new { steadyStartedAt = start, steadyEndedAt = start.AddSeconds(10) });
        Dictionary<string, decimal> values = [];
        Assert.Null(ServerMeasurements.Collect(folder.FullName, report, values, 0));
        Assert.Equal(500, values["detail.players"]);
        Assert.Equal(500, values["detail.syntheticBots"]);
        Assert.Equal(2, values["detail.cpuMsPerPlayerSecond"]);
        File.WriteAllText(path, JsonSerializer.Serialize(interval with { bots = 0 }));
        Assert.Equal(Verdict.Failed, ServerMeasurements.Collect(folder.FullName, report, [], 0)?.Status);
    }

    [Fact]
    public void LiveAndReplayRequireFullPresentationAndOmitUnavailableMeasurements()
    {
        string path = Path.Combine(folder.FullName, "route.json");
        var frames = new { count = 10, p99 = 24 };
        var missing = new { count = 0, p99 = 0 };
        var result = new
        {
            expectedBots = 12,
            summary = new { },
            diagnosticOnly = true,
            replayVersion = 1,
            effects = new[] { 4, 4, 4 },
            shownPlayers = new[] { 12, 12, 12 },
            shownMobs = new[] { 3, 3, 3 },
            phases = new[] { "combat-live", "combat-replay-1", "combat-replay-2" }
                .Select(phase => new { phase, framesMs = frames, cpuMs = frames, gpuMs = missing }).ToArray()
        };
        Files.Write(path, result);
        var rows = StudyReport.Read(path).ToArray();
        Assert.Equal(4, rows.Length);
        Assert.All(rows.Skip(1), row =>
        {
            Assert.Equal(24, row.Metrics["framesMs.p99"]);
            Assert.False(row.Metrics.ContainsKey("gpuMs.p99"));
        });
        foreach (var counts in new[] { result.shownMobs, result.shownPlayers, result.effects })
        {
            counts[1]--;
            Files.Write(path, result);
            Assert.Throws<InvalidDataException>(() => Import.Read(path));
            counts[1]++;
        }
    }

    [Fact]
    public void ChartEscapesLabelsAndDistinguishesZeroFromMissing()
    {
        StudyReport.Write(folder.FullName, "Study", [
            new("<strong>", "abc", "Passed", ["<test>"], new() { ["detail.cost"] = 0 }),
            new("test", "abc", "Failed", [], new() { ["detail.growth"] = -2 })
        ]);
        var html = File.ReadAllText(Path.Combine(folder.FullName, "report.html"));
        Assert.Contains("&lt;strong&gt;", html);
        Assert.Contains("&lt;test&gt;", html);
        Assert.Contains("0%'>0</td><td></td>", html);
        Assert.Contains("100%'>-2</td>", html);
    }
}
