using System.Text.Json;
using Mmorpg.Testing;
using Mmorpg.Tools.Benchmark;

namespace Mmorpg.Tools.Tests;

public sealed class BenchmarkSuiteTests
{
    internal static ResolvedSuite Draft() => ResolvedSuite.Load(RepositoryPaths.Root, "v1");

    [Fact]
    public void TheDraftResolvesInheritedScenariosAndKeepsTheCeilingSeparateFromCapacity()
    {
        using var schema = JsonDocument.Parse(Files.Schema<Suite>());
        Assert.False(schema.RootElement.GetProperty("additionalProperties").GetBoolean());
        var draft = Draft();
        Assert.False(draft.Definition.Released);
        Assert.Equal(1000, draft.Workloads["server.playing-1000"].Bots);
        Assert.Equal(400, draft.Workloads["server.login-burst"].BurstAccounts);
        Assert.Equal(500, draft.Workloads["server.logout-burst"].BurstAccounts);
        Assert.Equal(Files.Fingerprint(draft), Files.Fingerprint(Draft()));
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
        Reject(suite with { Released = true });
        Reject(suite with { Tasks = [suite.Tasks[0] with { Seeds = [] }] });
        Reject(suite with { Metrics = [suite.Metrics[0] with { Curve = [new(0, 0), new(1, 100)] }] });
        Assert.Throws<InvalidDataException>(() => Files.Id("../outside"));
        Assert.Throws<JsonException>(() => JsonSerializer.Deserialize<Point>("""{"value":1,"value":2,"points":0}""", Files.Json));
        Assert.Throws<JsonException>(() => JsonSerializer.Deserialize<Point>("""{"value":1,"points":0,"typo":1}""", Files.Json));
    }
}
