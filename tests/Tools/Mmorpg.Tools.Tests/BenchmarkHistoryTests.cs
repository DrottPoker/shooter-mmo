using System.Text.Json;
using Mmorpg.Testing;
using Mmorpg.Tools.Benchmark;

namespace Mmorpg.Tools.Tests;

public sealed class BenchmarkHistoryTests : IDisposable
{
    private readonly DirectoryInfo root = Directory.CreateTempSubdirectory();
    private string Runs => Path.Combine(root.FullName, "runs");

    public void Dispose() => root.Delete(true);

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
            lines = history.Compare(before.Id, after.Id);
            Assert.Contains(lines, line => line.Contains("workerTickP99Ms"));
            Assert.Contains(lines, line => line.Contains("abcdef01"));
            Assert.Contains(lines, line => line.Contains("Partial evidence"));
        }

        File.Delete(Path.Combine(root.FullName, "history.sqlite"));
        using var rebuilt = new History(Runs);
        Assert.Empty(rebuilt.List());
        rebuilt.Rebuild();
        Assert.Equal(lines, rebuilt.Compare(before.Id, after.Id));
        rebuilt.Store(after with { Profile = "different" });
        Assert.Throws<InvalidDataException>(() => rebuilt.Compare(before.Id, after.Id));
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
