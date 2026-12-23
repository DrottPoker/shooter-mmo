using Mmorpg.Testing;
using Mmorpg.Tools.Benchmark;

namespace Mmorpg.Tools.Tests;

public sealed class BenchmarkFreezeTests : IDisposable
{
    private readonly DirectoryInfo root = Directory.CreateTempSubdirectory();

    public BenchmarkFreezeTests()
    {
        foreach (string folder in new[] { "tools/load", "tools/benchmarks" })
        {
            string source = Path.Combine(RepositoryPaths.Root, folder);
            foreach (string file in Directory.EnumerateFiles(source, "*.json", SearchOption.AllDirectories))
            {
                string copy = Path.Combine(root.FullName, folder, Path.GetRelativePath(source, file));
                Directory.CreateDirectory(Path.GetDirectoryName(copy)!);
                File.Copy(file, copy);
            }
        }
        // The load planner finds the repository by its solution and reads the service limits.
        File.WriteAllText(PathOf("Mmorpg.slnx"), "");
        foreach (string service in new[] { "GameService", "SimulationWorker" })
        {
            string settings = $"src/Server/{service}/Config/appsettings.json";
            Directory.CreateDirectory(Path.GetDirectoryName(PathOf(settings))!);
            File.Copy(Path.Combine(RepositoryPaths.Root, settings), PathOf(settings));
        }
    }

    public void Dispose() => root.Delete(true);

    private string PathOf(string relative) => Path.Combine(root.FullName, relative);

    private void Replace(string relative, string old, string value)
    {
        string text = File.ReadAllText(PathOf(relative));
        Assert.Contains(old, text);
        File.WriteAllText(PathOf(relative), text.Replace(old, value, StringComparison.Ordinal));
    }

    private SuiteLock Freeze(string version)
    {
        var pinned = SuiteLock.Create(root.FullName, ResolvedSuite.Load(root.FullName, version), LiveSuite.Load(root.FullName, version));
        Files.Write(PathOf($"tools/benchmarks/suites/{version}/lock.json"), pinned);
        return pinned;
    }

    [Fact]
    public void EverySuiteInTheRepositoryResolvesAndMatchesItsLock()
    {
        foreach (string directory in Directory.EnumerateDirectories(Path.Combine(RepositoryPaths.Root, "tools", "benchmarks", "suites")))
        {
            string version = Path.GetFileName(directory);
            Assert.Equal(version, ResolvedSuite.Load(RepositoryPaths.Root, version).Definition.Version);
            Assert.Equal(version, LiveSuite.Load(RepositoryPaths.Root, version).Version);
        }
    }

    [Theory]
    [InlineData("tools/load/scenarios/playing-1000.json", "\"bots\": 1000", "\"bots\": 999")]
    [InlineData("tools/load/shards-quality-boundary.json", "\"limit\": 16.67", "\"limit\": 20")]
    [InlineData("tools/benchmarks/suites/v1/manifest.json", "\"value\": 16, \"points\": 65", "\"value\": 17, \"points\": 65")]
    public void AChangedInputCannotChangeAFrozenSuite(string file, string old, string value)
    {
        Freeze("v1");
        Assert.Equal("v1", ResolvedSuite.Load(root.FullName, "v1").Definition.Version);
        Replace(file, old, value);
        Assert.Contains("Frozen suite v1", Assert.Throws<InvalidDataException>(() => ResolvedSuite.Load(root.FullName, "v1")).Message);
    }

    [Fact]
    public void FingerprintsAreEqualOnWindowsAndLinux() =>
        Assert.Equal("2e2951732892002dca4e001a818f509328496e29b581bb8cd66e293db31668ac", Files.Fingerprint(new { a = 1, b = new[] { 2 } }));

    [Fact]
    public void AReleasedSuiteNeedsItsLockForLiveRunsToo()
    {
        Replace("tools/benchmarks/suites/v1/manifest.json", "\"released\": false", "\"released\": true");
        Assert.Contains("lock.json", Assert.Throws<InvalidDataException>(() => LiveSuite.Load(root.FullName, "v1")).Message);
    }

    [Fact]
    public void ChangedLiveCasesScoringOrEngineAreDriftToo()
    {
        var pinned = Freeze("v1");
        string path = PathOf("tools/benchmarks/suites/v1/lock.json");
        foreach (var other in new[] { pinned with { Engine = "0.9" }, pinned with { Scoring = "other" }, pinned with { Suite = "other" } })
        {
            Files.Write(path, other);
            Assert.Throws<InvalidDataException>(() => ResolvedSuite.Load(root.FullName, "v1"));
        }
        Files.Write(path, pinned);
        Replace("tools/benchmarks/suites/v1/end-to-end.json", "\"loginMs\": 30000", "\"loginMs\": 40000");
        Assert.Throws<InvalidDataException>(() => LiveSuite.Load(root.FullName, "v1"));
    }

    [Fact]
    public void AV2DraftLeavesV1AndItsScoreAlone()
    {
        Freeze("v1");
        var first = ResolvedSuite.Load(root.FullName, "v1");
        const string Tick = "simulation_tick_p99_ms";
        Dictionary<string, decimal> Values(BenchmarkTask task)
        {
            var values = BenchmarkSuiteTests.Best(first, task);
            if (values.ContainsKey(Tick))
            {
                values[Tick] = 24;
            }
            return values;
        }
        Observation[] observations = [.. first.Definition.Tasks.SelectMany(t => Execution.Samples(t).Select(s => new Observation(s, Verdict.Passed, Values(t),
            t.Activity.ToDictionary(a => a, _ => 1_000_000), [])))];
        string archive = PathOf("archived.json");
        Files.Write(archive, first);
        string score = Files.Fingerprint(Scoring.Evaluate(first, "full", observations, true));

        string source = PathOf("tools/benchmarks/suites/v1");
        string target = Directory.CreateDirectory(PathOf("tools/benchmarks/suites/v2")).FullName;
        foreach (string name in new[] { "manifest.json", "end-to-end.json" })
        {
            File.Copy(Path.Combine(source, name), Path.Combine(target, name));
            Replace($"tools/benchmarks/suites/v2/{name}", "\"version\": \"v1\"", "\"version\": \"v2\"");
        }
        Replace("tools/benchmarks/suites/v2/manifest.json", "{ \"value\": 24, \"points\": 57 }", "{ \"value\": 24, \"points\": 55 }");
        var second = ResolvedSuite.Load(root.FullName, "v2");
        Assert.NotEqual(score, Files.Fingerprint(Scoring.Evaluate(second, "full", observations, true)));
        Assert.Equal(Files.Fingerprint(first), Files.Fingerprint(ResolvedSuite.Load(root.FullName, "v1")));
        Assert.Equal(score, Files.Fingerprint(Scoring.Evaluate(Files.Read<ResolvedSuite>(archive), "full", observations, true)));
    }

    [Fact]
    public void TheDraftNamesWhatStillBlocksItsRelease()
    {
        var definition = BenchmarkSuiteTests.Draft().Definition;
        Assert.Contains("draft", Assert.Single(SuiteLock.Blockers(definition)));
        Dictionary<string, int> two = new() { ["server"] = 60, ["client"] = 40 };
        Assert.Contains(SuiteLock.Blockers(definition with { Areas = two }), b => b.Contains("end-to-end", StringComparison.Ordinal));
        Assert.Contains(SuiteLock.Blockers(definition with { Studies = null }), b => b.Contains("reserved", StringComparison.Ordinal));
        definition.Tasks[0] = definition.Tasks[0] with { Repetitions = 1 };
        Assert.Contains(SuiteLock.Blockers(definition), b => b.Contains("samples", StringComparison.Ordinal));
        Assert.Equal(2, SuiteLock.Freeze(root.FullName, "v1"));
        Assert.False(File.Exists(PathOf("tools/benchmarks/suites/v1/lock.json")));
    }

    [Fact]
    public void StandardRunsTheScoredMixOnceAndAreasSelectOnlyScoredTasks()
    {
        var definition = BenchmarkSuiteTests.Draft().Definition;
        var standard = Execution.Select(definition, "standard");
        Assert.Equal(definition.Tasks.Select(t => t.Id), standard.Select(t => t.Id));
        Assert.All(standard, t => Assert.Single(Execution.Samples(t)));
        Assert.All(Execution.Select(definition, "full"), t => Assert.Equal(3, Execution.Samples(t).Count()));
        var server = Execution.Select(definition, "area.server");
        var client = Execution.Select(definition, "area.client");
        var live = Execution.Select(definition, "area.end-to-end");
        Assert.Equal(definition.Tasks, server.Concat(client).Concat(live));
        Assert.Equal(server, new[] { "simulation", "accounts", "shards" }.SelectMany(c => Execution.Select(definition, "category." + c)));
        Assert.All(client, t => Assert.StartsWith("client.", t.Id));
        // A quick run never needs a player build.
        Assert.DoesNotContain(client.Concat(live), t => t.Quick);
        Assert.Contains("missing", Assert.Throws<InvalidDataException>(() => Execution.Select(definition, "area.missing")).Message);
        Assert.Contains("simulation", Assert.Throws<InvalidDataException>(() => Execution.Select(definition, "category.missing")).Message);
        // Three samples of 40, five times 300, 90 and twice 180 seconds with two seconds of warmup.
        Assert.Equal(3 * (1990 + 18), Execution.MeasuredTime(server).TotalSeconds);
    }
}
