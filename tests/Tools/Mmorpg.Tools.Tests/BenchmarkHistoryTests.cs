using System.Text.Json;
using Mmorpg.Testing;
using Mmorpg.Tools.Benchmark;

namespace Mmorpg.Tools.Tests;

public sealed class BenchmarkHistoryTests : IDisposable
{
    private readonly DirectoryInfo root = Directory.CreateTempSubdirectory();
    private string Runs => Path.Combine(root.FullName, "runs");

    public void Dispose() => root.Delete(true);

    private string[] Compare(string before, string after) => [.. Comparison.Create(SavedRun.Find(root.FullName, before),
        SavedRun.Find(root.FullName, after), SavedRun.ReadAll(root.FullName, [])).Lines()];

    private static Report Baseline(string name) =>
        Import.Read(Path.Combine(RepositoryPaths.Root, "tools", "load", "baselines", name + ".json"));

    [Fact]
    public void RebuildFromReportsPreservesTheComparisonAndRejectsMismatchedProfiles()
    {
        var before = Baseline("playing-500");
        var after = before with
        {
            Id = Guid.NewGuid().ToString("N"),
            Commit = "abcdef01",
            Values = new(before.Values) { ["workerTickP99Ms"] = 24 }
        };
        string[] lines;
        using (var history = new History(Runs))
        {
            history.Store(before);
            history.Store(after);
            history.Store(after);
            Assert.Equal(2, history.List().Count());
            lines = Compare(before.Id, after.Id);
            Assert.Contains(lines, line => line.Contains("workerTickP99Ms"));
            Assert.Contains(lines, line => line.Contains("abcdef01"));
            Assert.Contains(lines, line => line.Contains("Partial evidence"));
        }

        File.Delete(Path.Combine(root.FullName, "history.sqlite"));
        using var rebuilt = new History(Runs);
        Assert.Empty(rebuilt.List());
        rebuilt.Rebuild();
        Assert.Equal(2, rebuilt.List().Count());
        Assert.Equal(lines, Compare(before.Id, after.Id));
        rebuilt.Store(after with { Profile = "different" });
        Assert.Throws<InvalidDataException>(() => Compare(before.Id, after.Id));
        Assert.Null(Assert.Single(rebuilt.List(before.Id)).Scores);
    }

    [Theory]
    [InlineData("playing-250", "workerTickP99Ms")]
    [InlineData("playing-500", "inputAckP99Ms")]
    [InlineData("login-burst", "burst.completedInTime")]
    [InlineData("logout-burst", "burst.longestSeconds")]
    [InlineData("replication", "spread-500.tickP99Ms")]
    public void LegacySummariesKeepMeasurementsWithoutInventingAScore(string name, string key)
    {
        var result = Baseline(name);
        Assert.Contains(key, result.Values.Keys);
        Assert.NotEmpty(result.Warnings);
        Assert.Null(result.Scores);
    }

    [Fact]
    public void ReplayRequiresTheJudgedReportForTheRightBuildSeedAndPopulation()
    {
        var suite = BenchmarkSuiteTests.Draft();
        var task = Execution.Select(suite.Definition, "quick")[0];
        var sample = Assert.Single(Execution.Samples(task));
        var baseline = Path.Combine(RepositoryPaths.Root, "tools", "load", "baselines", "smoke.json");
        var summary = System.Text.Json.Nodes.JsonNode.Parse(File.ReadAllText(baseline))!;
        summary["commit"] = "abc";
        summary["treeDirty"] = false;
        var stamp = new EnvironmentStamp("abc", false, "tree", "build", "content",
            Mmorpg.Tools.StackStressGenerator.StressMachine.Current(), LoadRunner.Version, Files.Fingerprint(suite));
        var execution = Execution.Open(root.FullName, suite, stamp, "quick", false);
        string id = Guid.NewGuid().ToString("N");
        var raw = root.CreateSubdirectory(id);
        execution.Attempts.Add(new(sample, id, "measured", 0));
        Files.Write(Path.Combine(root.FullName, "execution.json"), execution);
        Files.Write(Path.Combine(raw.FullName, "summary.json"), summary);
        File.WriteAllText(Path.Combine(raw.FullName, "worker-performance.jsonl"), "{}\n");
        string path = Path.Combine(raw.FullName, "generator-report.json");
        void Write(int seed, int bots, int operations = 200) => Files.Write(path, new
        {
            serviceLogs = new { },
            configuration = new { seed, workload = "mixed-gameplay", steadyDurationSeconds = task.DurationSeconds },
            bots = new { requestedBots = bots, joinedBots = 10, completedBots = 10 },
            gameplay = new { operations = new { equip = new { successes = operations } } }
        });
        Verdict Read() => Report.FromRun(root.FullName).Scores!.Verdict;
        Assert.Equal(Verdict.Incomplete, Read());
        Write(123, 10);
        Assert.Equal(Verdict.Incomplete, Read());
        Write(sample.Seed, 9);
        Assert.Equal(Verdict.Incomplete, Read());
        // One operation from ten bots in 40 seconds is an idle population.
        Write(sample.Seed, 10, operations: 1);
        Assert.Equal(Verdict.Failed, Read());
        Write(sample.Seed, 10);
        Assert.Equal(Verdict.Passed, Read());
        summary["commit"] = "def";
        Files.Write(Path.Combine(raw.FullName, "summary.json"), summary);
        Assert.Equal(Verdict.Invalid, Read());
    }

    [Fact]
    public void CrowdComparisonRequiresMatchingRecordedGraphicsAndHostSettings()
    {
        string file = Path.Combine(root.FullName, "crowd.json");
        using var index = new History(Runs);
        Report Store(string? graphicsApi, int processorCount, int shown)
        {
            Files.Write(file, new
            {
                expectedBots = 1000,
                fewestShownBots = shown,
                graphicsDevice = "same GPU",
                graphicsApi,
                processorCount,
                systemMemoryMegabytes = 16384,
                standing = true,
                summary = new { }
            });
            var report = Import.Read(file);
            index.Store(report);
            return report;
        }

        var first = Store("Direct3D 12", 8, 999);
        Assert.Equal("Direct3D 12", first.Metadata!["graphicsApi"]);
        Assert.Contains(Compare(first.Id, Store("Direct3D 12", 8, 1000).Id),
            line => line.Contains("fewestShownBots"));
        var unknown = Store(null, 8, 1000);
        Assert.Contains("Graphics API not recorded.", unknown.Warnings);
        foreach (var other in new[] { Store("Vulkan", 8, 1000), Store("Direct3D 12", 4, 1000), unknown })
        {
            Assert.Throws<InvalidDataException>(() => Compare(first.Id, other.Id));
        }
    }

    [Fact]
    public void NetworkInputsSeparateLoadProfiles()
    {
        string file = Path.Combine(root.FullName, "load.json");
        string Profile(int seed, int roundTripMs)
        {
            Files.Write(file, new
            {
                scenario = "smoke",
                keyNumbers = new { workerTickP99Ms = 1 },
                network = new { profile = "normal", seed, roundTripMs, roundTripJitterMs = 15 }
            });
            return Import.Read(file).Profile;
        }
        Assert.NotEqual(Profile(1337, 80), Profile(1338, 80));
        Assert.NotEqual(Profile(1337, 80), Profile(1337, 200));
    }

    [Fact]
    public void ImportsStandaloneCrowdAndSocialWithoutCopyingArbitraryFields()
    {
        string file = Path.Combine(root.FullName, "result.json");
        File.WriteAllText(file, """
            {"players":50,"friends":9,"phases":[{"name":"mail","samples":25,"p95Ms":34}],"extra":"private"}
            """);
        var social = Import.Read(file);
        Assert.Equal(34m, social.Values["mail.p95Ms"]);
        Assert.Null(social.Commit);
        Assert.DoesNotContain("private", JsonSerializer.Serialize(social, Files.Json));
        File.WriteAllText(file, """
            {"expectedBots":1000,"fewestShownBots":999,"qualityLevel":"PC","screenWidth":1920,
             "summary":{"frameMilliseconds":{"p99":17.63}},"recording":"private"}
            """);
        var crowd = Import.Read(file);
        Assert.Equal(17.63m, crowd.Values["frameMs.p99"]);
        Assert.Equal("PC", crowd.Metadata!["qualityLevel"]);
        Assert.Equal(999m, crowd.Values["fewestShownBots"]);
        Assert.DoesNotContain("private", JsonSerializer.Serialize(crowd, Files.Json));
        File.WriteAllText(file, "{}");
        Assert.Throws<InvalidDataException>(() => Import.Read(file));
    }
}
