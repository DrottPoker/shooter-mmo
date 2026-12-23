using System.Text.Json;
using Mmorpg.Testing;
using Mmorpg.Tools.Benchmark;
using Mmorpg.Tools.StackStressGenerator;

namespace Mmorpg.Tools.Tests;

public sealed class BenchmarkSuiteTests
{
    internal static ResolvedSuite Draft() => ResolvedSuite.Load(RepositoryPaths.Root, "v1");

    // Values that earn every performance point of a task.
    internal static Dictionary<string, decimal> Best(ResolvedSuite suite, BenchmarkTask task) =>
        suite.Definition.MetricsFor(task).ToDictionary(m => m.Name, m => m.Curve.MaxBy(p => p.Points)!.Value);

    [Fact]
    public void TheDraftResolvesInheritedScenariosAndKeepsTheCeilingSeparateFromCapacity()
    {
        using var schema = JsonDocument.Parse(Files.Schema<Suite>());
        Assert.False(schema.RootElement.GetProperty("additionalProperties").GetBoolean());
        var draft = Draft();
        Assert.False(draft.Definition.Released);
        Assert.Equal(1000, draft.Workloads["server.playing-1000"].Bots);
        Assert.Equal(ResolvedSuite.MaximumPlayers, draft.Workloads["server.playing-2000"].Bots);
        Assert.Equal(2000, draft.Workloads["server.login-burst-2000"].BurstAccounts);
        Assert.Equal(400, draft.Workloads["server.login-burst"].BurstAccounts);
        Assert.Equal(500, draft.Workloads["server.logout-burst"].BurstAccounts);
        Assert.Equal((10, 20_000), (draft.Workloads["server.shards-10x2000"].Shards, draft.Workloads["server.shards-10x2000"].Bots));
        Assert.NotNull(draft.ShardsBoundaryHash);
        Assert.NotEqual(draft.BoundaryHash, draft.ShardsBoundaryHash);
        Assert.Equal(Files.Fingerprint(draft), Files.Fingerprint(Draft()));
    }

    [Fact]
    public void TheLargestPopulationIsTheConnectionCeilingOfTheWorker()
    {
        using var settings = JsonDocument.Parse(File.ReadAllText(Path.Combine(
            RepositoryPaths.Root, "src", "Server", "SimulationWorker", "Config", "appsettings.json")));
        Assert.Equal(ResolvedSuite.MaximumPlayers,
            settings.RootElement.GetProperty("SimulationWorker").GetProperty("MaxConnections").GetInt32());
    }

    [Fact]
    public void IndependentSuiteFilesAndResolvedInputsDoNotShareMutableDefinitions()
    {
        var root = Directory.CreateTempSubdirectory();
        try
        {
            ResolvedSuite Load(string version) => ResolvedSuite.Load(RepositoryPaths.Root, version, root.FullName);
            var draft = Draft().Definition;
            foreach (string version in new[] { "v1", "v2" })
            {
                string directory = Path.Combine(root.FullName, version);
                Directory.CreateDirectory(directory);
                Files.Write(Path.Combine(directory, "manifest.json"), draft with { Version = version });
                Files.Write(Path.Combine(directory, "end-to-end.json"), LiveSuite.Load(RepositoryPaths.Root, "v1") with { Version = version });
            }
            string original = Files.Fingerprint(Load("v1"));
            var next = Load("v2");
            next.Definition.Tasks[0] = next.Definition.Tasks[0] with { Repetitions = 2 };
            Files.Write(Path.Combine(root.FullName, "v2", "manifest.json"), next.Definition);
            Assert.Equal(2, Load("v2").Definition.Tasks[0].Repetitions);
            Assert.Equal(original, Files.Fingerprint(Load("v1")));
        }
        finally
        {
            root.Delete(true);
        }
    }

    [Fact]
    public void ACallThatFailsEarnsNoPoints()
    {
        var metrics = Draft().Definition.Metrics.Where(m => m.Category == "shards").ToArray();
        Assert.Equal(ShardsEvidence.Metrics.Keys, metrics.Select(m => m.Name));
        Assert.All(metrics, m => Assert.Equal(0, Scoring.Points(m, (decimal)ShardsCalls.FailedCallMilliseconds)));
    }

    [Fact]
    public void RejectsUnknownInputsAndInvalidWeights()
    {
        var suite = Draft().Definition;
        void Reject(Suite invalid) =>
            Assert.Throws<InvalidDataException>(() => ResolvedSuite.Resolve(RepositoryPaths.Root, invalid));

        Reject(suite with { Tasks = [.. suite.Tasks, suite.Tasks[0]] });
        Reject(suite with { Tasks = [suite.Tasks[0] with { DependsOn = ["missing"] }] });
        Reject(suite with { Metrics = [suite.Metrics[0] with { Unit = "Hz" }] });
        Reject(suite with { Categories = [suite.Categories[0] with { Weight = 99 }] });
        Reject(suite with { DifficultyWeights = [10, 5, 15, 35, 20, 15] });
        // A release has fixed areas.
        Reject(suite with { Released = true, Areas = new() { ["server"] = 40, ["client"] = 20, ["end-to-end"] = 40 } });
        // Every area has its own metrics and its own part of the hardware.
        var frames = suite.Metrics.Where(m => m.Area == "client").ToArray();
        Reject(suite with { Metrics = [.. suite.Metrics.Except(frames)] });
        Reject(suite with { Metrics = [.. suite.Metrics.Except(frames), .. frames.Select(m => m with { Area = null })] });
        Reject(suite with { Metrics = [.. suite.Metrics.Select(m => m == frames[0] ? m with { Weight = m.Weight - 1 } : m)] });
        Reject(suite with { Hardware = suite.Hardware with { Roles = ["server", "generator"] } });
        // A category with metrics of its own needs all of their weight and an area that owns it.
        var burst = suite.Metrics.Where(m => m.Category == "accounts").ToArray();
        Assert.Equal(["burst_median_seconds", "burst_longest_seconds"], burst.Select(m => m.Name));
        Reject(suite with { Metrics = [.. suite.Metrics.Except(burst[..1])] });
        Reject(suite with { Metrics = [.. suite.Metrics.Except(burst), .. burst.Select(m => m with { Category = null })] });
        Reject(suite with { Metrics = [.. suite.Metrics.Except(burst), .. burst.Select(m => m with { Category = "missing" })] });
        Reject(suite with { Metrics = [.. suite.Metrics.Except(burst), .. burst.Select(m => m with { Category = "rendering" })] });
        // Synthetic Shards run no worker, and only they time the calls to GameService.
        BenchmarkTask[] Move(string id, string category) => [.. suite.Tasks.Select(t => t.Id == id ? t with { Category = category } : t)];
        Reject(suite with { Tasks = Move("server.shards-5x2000", "simulation") });
        Reject(suite with { Tasks = Move("server.playing-1500", "shards") });
        Reject(suite with { Tasks = [.. suite.Tasks.Select(t => t.Category == "shards" ? t with { RecoverySeconds = 30 } : t)] });
        Reject(suite with { Tasks = [suite.Tasks[0] with { Seeds = [] }] });
        Reject(suite with { Metrics = [suite.Metrics[0] with { Curve = [new(0, 0), new(1, 100)] }] });
        // Meeting a limit is worth half of the points, so a curve cannot hand out more there.
        Reject(suite with { Metrics = [.. suite.Metrics.Select(m => m == suite.Metrics[0] ? m with { Limit = 24 } : m)] });
        Assert.Throws<InvalidDataException>(() => Files.Id("../outside"));
        Assert.Throws<JsonException>(() => JsonSerializer.Deserialize<Point>("""{"value":1,"value":2,"points":0}""", Files.Json));
        Assert.Throws<JsonException>(() => JsonSerializer.Deserialize<Point>("""{"value":1,"points":0,"typo":1}""", Files.Json));
    }
}
