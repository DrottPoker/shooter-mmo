using System.Diagnostics;
using System.Globalization;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using Mmorpg.SimulationWorker.Realtime;
using Mmorpg.Testing;

namespace Mmorpg.SimulationWorker.Tests.Realtime;

// What one benchmark run measured, as tools/Measure-Replication.ps1 writes it to result.json and
// checks in its baseline. The fingerprint covers the deterministic numbers of every layout.
internal sealed record ReplicationRunResult(
    string? Commit,
    string? SourceState,
    bool? TreeDirty,
    DateTime Date,
    ReplicationMachine Machine,
    string DeterministicFingerprint,
    IReadOnlyList<ReplicationLayoutResult> Layouts)
{
    public TickSamplingCost? TickSampling { get; init; }
}

internal sealed record TickSamplingCost(double[] HistogramOnlyNs, double[] HistogramAndSamplesNs)
{
    public double ExtraNsPerTick => HistogramAndSamplesNs.Average() - HistogramOnlyNs.Average();
}

internal sealed record ReplicationMachine(
    string Cpu,
    int LogicalCores,
    string OperatingSystem,
    string DotNet,
    double? LoadPercentBefore);

public sealed class ReplicationBenchmarkTests
{
    private static readonly JsonSerializerOptions SerializerOptions = new(JsonSerializerDefaults.Web)
    {
        WriteIndented = true,
        DictionaryKeyPolicy = null,
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping
    };

    // The replication layouts. tools/Measure-Replication.ps1 runs this test alone,
    // with MMORPG_REPLICATION_RESULT naming the result file; CI and tools/Test-Changes.ps1 leave
    // the category out.
    [Fact]
    [Trait(TestCategories.Category, TestCategories.Benchmark)]
    public void MeasureTheReplicationLayouts()
    {
        var results = new List<ReplicationLayoutResult>();
        bool scaling = Environment.GetEnvironmentVariable("MMORPG_REPLICATION_SCALING") == "1";
        foreach (var layout in scaling ? ReplicationLayout.Scaling() : ReplicationLayout.Measured)
        {
            // Every layout runs twice and the second run counts. The ticks follow each other
            // without a pause, so in a first run the runtime is still compiling the optimized
            // code of the paths the layout uses while its first snapshots are measured.
            ReplicationLayoutResult warmUp;
            using (var benchmark = new ReplicationBenchmark(layout))
            {
                warmUp = benchmark.Run();
            }

            using var measured = new ReplicationBenchmark(layout);
            var result = measured.Run();
            Assert.Equal(warmUp.Deterministic, result.Deterministic);
            results.Add(result);
        }

        var run = new ReplicationRunResult(
            Environment.GetEnvironmentVariable("MMORPG_REPLICATION_COMMIT"),
            Environment.GetEnvironmentVariable("MMORPG_REPLICATION_SOURCE_STATE"),
            bool.TryParse(Environment.GetEnvironmentVariable("MMORPG_REPLICATION_TREE_DIRTY"), out var dirty) ? dirty : null,
            DateTime.UtcNow,
            new ReplicationMachine(
                Environment.GetEnvironmentVariable("MMORPG_REPLICATION_CPU") ?? RuntimeInformation.ProcessArchitecture.ToString(),
                Environment.ProcessorCount,
                RuntimeInformation.OSDescription,
                RuntimeInformation.FrameworkDescription,
                double.TryParse(
                    Environment.GetEnvironmentVariable("MMORPG_REPLICATION_MACHINE_LOAD"),
                    NumberStyles.Float,
                    CultureInfo.InvariantCulture,
                    out var load)
                    ? load
                    : null),
            Fingerprint(results),
            results)
        {
            TickSampling = scaling ? MeasureTickSampling() : null
        };
        var json = JsonSerializer.Serialize(run, SerializerOptions);
        var path = Environment.GetEnvironmentVariable("MMORPG_REPLICATION_RESULT");
        if (!string.IsNullOrWhiteSpace(path))
        {
            var directory = Path.GetDirectoryName(path);
            if (!string.IsNullOrEmpty(directory))
            {
                Directory.CreateDirectory(directory);
            }

            File.WriteAllText(path, json + "\n", new UTF8Encoding(false));
        }

        TestContext.Current.TestOutputHelper?.WriteLine(json);
        Assert.All(results, result => Assert.Equal(0, result.Deterministic.DroppedSnapshotPackets));
    }

    [Fact]
    public void ScalingKeepsPopulationAndMovementPaired()
    {
        var groups = ReplicationLayout.Scaling().GroupBy(layout => layout.PlayerCount).ToArray();
        Assert.Equal([100, 250, 500, 750, 1000], groups.Select(group => group.Key));
        foreach (var group in groups)
        {
            var pair = group.ToArray();
            Assert.Equal(2, pair.Length);
            Assert.Equal(pair[0].Seed, pair[1].Seed);
            Assert.Equal(pair[0].MovingPlayerShare, pair[1].MovingPlayerShare);
            Assert.True(pair[0].Players[0].Start.HalfSizeX > pair[1].Players[0].Start.HalfSizeX);
        }
    }

    private static TickSamplingCost MeasureTickSampling()
    {
        // Same 300-sample intervals and capture cost in both arms. Alternate order after warmup.
        var ticks = Enumerable.Range(0, 300).Select(i => TimeSpan.FromTicks(70000 + i * 1193 % 320000)).ToArray();
        var budget = TimeSpan.FromMilliseconds(33.34);
        double Cost(bool enabled)
        {
            using var metrics = new RealtimePerformanceMetrics(null, captureTickSamples: enabled);
            var watch = Stopwatch.StartNew();
            for (int window = 0; window < 200; window++)
            {
                foreach (var sample in ticks)
                {
                    metrics.RecordSimulationTick(sample, budget);
                }
                metrics.CaptureAndReset();
            }
            return watch.Elapsed.TotalNanoseconds / (ticks.Length * 200);
        }
        Cost(false);
        Cost(true);
        double[] off = new double[8], on = new double[8];
        for (int i = 0; i < off.Length; i++)
        {
            if (i % 2 == 0)
            {
                off[i] = Cost(false);
                on[i] = Cost(true);
            }
            else
            {
                on[i] = Cost(true);
                off[i] = Cost(false);
            }
        }
        return new(off, on);
    }

    [Fact]
    public void ParallelPlanningKeepsTheSerialNumbersAcrossBatchAndRotationBoundaries()
    {
        var layout = ReplicationLayout.Crowd500 with { WarmUpTicks = 30, MeasuredTicks = 18 };
        using var serial = new ReplicationBenchmark(layout, maxPlanningWorkers: 1);
        using var concurrent = new ReplicationBenchmark(layout);
        var expected = serial.Run().Deterministic;
        Assert.True(expected.DeferredUpdates > 0);
        Assert.Equal(0, expected.DroppedSnapshotPackets);
        Assert.Equal(expected, concurrent.Run().Deterministic);
    }

    // The small layout pins every deterministic number, so the harness cannot rot unnoticed, and
    // two runs in one process give the same numbers.
    [Fact]
    public void ASmallLayoutKeepsItsDeterministicNumbers()
    {
        ReplicationLayoutResult first;
        ReplicationLayoutResult second;
        using (var benchmark = new ReplicationBenchmark(ReplicationLayout.Small))
        {
            first = benchmark.Run();
        }

        using (var benchmark = new ReplicationBenchmark(ReplicationLayout.Small))
        {
            second = benchmark.Run();
        }

        Assert.Equal(first.Deterministic, second.Deterministic);
        Assert.Equal(40, first.Players);
        Assert.Equal(12, first.Mobs);
        Assert.Equal(24, first.MovingPlayers);
        Assert.Equal(6, first.MovingMobs);
        // After an intended change of replication, take the new numbers from this line.
        var numbers = first.Deterministic;
        TestContext.Current.TestOutputHelper?.WriteLine(JsonSerializer.Serialize(numbers, SerializerOptions));
        Assert.Equal(
            [45L, 410_400L, 3_049L, 413_449L, 3_600L, 39L, 21_600L, 1_800L, 19_800L, 19_546L, 1_800L, 3_600L, 17L, 22L, 0L, 25_470L, 18_234L],
            [
                numbers.Snapshots, numbers.SnapshotBytes, numbers.ReliableBytes, numbers.AllBytes, numbers.UnreliablePackets,
                numbers.ReliablePackets, numbers.SnapshotRecords, numbers.OwnerRecords, numbers.RemoteRecords,
                numbers.DeferredUpdates, numbers.RemoteRecipients, numbers.PacketsEncoded, numbers.SpawnPackets,
                numbers.DespawnPackets, numbers.DroppedSnapshotPackets, numbers.NearMovingSightings, numbers.NearMovingRecords
            ]);
        Assert.Equal(3_420d, numbers.SnapshotBytesPerPlayerPerSecond, 9);
        Assert.Equal(3_445.4083333333338, numbers.AllBytesPerPlayerPerSecond, 9);
        Assert.Equal(1_213d, numbers.PacketsPerSecond, 9);
        Assert.Equal(12d, numbers.RecordsPerPlayerPerSnapshot, 9);
        Assert.Equal(19d, numbers.BytesPerRecord, 9);
        Assert.Equal(0.4967722258933564, numbers.DeferredShare, 9);
        // The budget holds eleven remote records per snapshot: the walkers near a player come
        // at about two thirds of the snapshot rate, the nearest more often, and the far ones
        // least.
        Assert.Equal(10.790977564102569, numbers.UpdateRateAverageHz, 9);
        Assert.Equal(9.533333333333333, numbers.UpdateRateP5Hz, 9);
        Assert.Equal(9.488888888888889, numbers.UpdateRateMinimumHz, 9);
        Assert.Equal(6.225165196718739, numbers.AllEntitiesUpdateRateAverageHz, 9);
        Assert.Equal(4.714285714285714, numbers.AllEntitiesUpdateRateP5Hz, 9);
        Assert.Equal(4.634831460674157, numbers.AllEntitiesUpdateRateMinimumHz, 9);
        Assert.Equal(12.371201292648065, numbers.NearestMovingUpdateRateHz, 9);
        Assert.Equal(1.1814601635867918, numbers.FarMovingUpdateRateHz, 9);
        Assert.Contains("interest", first.Timing.PhaseAverageMs.Keys);
        Assert.Contains("snapshots", first.Timing.PhaseAverageMs.Keys);
        Assert.Contains("benchmark motion", first.Timing.PhaseAverageMs.Keys);
        // Every part of the interest and snapshot phases is timed in every measured run of them;
        // the first tick is the interest refresh's.
        Assert.Equal(
            [
                "interest: index",
                "interest: refresh",
                "interest: spawns and despawns",
                "snapshots: records",
                "snapshots: owner snapshots",
                "snapshots: remote plans",
                "snapshots: remote encoding",
                "snapshots: remote sends"
            ],
            first.Timing.PhasePartAverageMs.Keys);
        Assert.Equal(first.Timing.PhasePartAverageMs.Keys, first.Timing.PhasePartP99Ms.Keys);
    }

    internal static string Fingerprint(IReadOnlyList<ReplicationLayoutResult> results)
    {
        var deterministic = JsonSerializer.Serialize(
            results.Select(result => new { result.Name, result.Deterministic }),
            SerializerOptions);
        return Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(deterministic)));
    }
}
