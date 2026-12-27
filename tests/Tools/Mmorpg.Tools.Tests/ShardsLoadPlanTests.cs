using System.Text.Json.Nodes;
using Mmorpg.Testing;
using Mmorpg.Tools.StackStressGenerator;

namespace Mmorpg.Tools.Tests;

// The scenarios, options, and plan of the game-service mode.
public sealed class ShardsLoadPlanTests : IDisposable
{
    private readonly DirectoryInfo folder = Directory.CreateTempSubdirectory("shards-load-plan-");

    private static string SmokePath => Path.Combine(RepositoryPaths.Root, "tools", "load", "scenarios", "shards-smoke.json");

    [Fact]
    public void TheSmokeScenarioPlansGameServiceWithOneTopologyEntryPerShardAndNoWorker()
    {
        var plan = Plan(SmokePath);

        Assert.Equal("game-service", plan.Mode);
        Assert.True(plan.NeedsContainers);
        Assert.True(plan.NeedsGameService);
        Assert.False(plan.NeedsWorker);
        Assert.Equal(0, plan.WorkerUdpPort);
        Assert.Empty(plan.UdpPorts);
        Assert.Empty(plan.WorkerEnvironment);
        Assert.Equal("100", Argument(plan, "--bots"));
        Assert.Equal("30", Argument(plan, "--duration-seconds"));
        Assert.Equal(StressLoadPlan.Database, Argument(plan, "--confirm-disposable-database"));
        Assert.EndsWith("shards-quality-boundary.json", plan.QualityBoundaryPath, StringComparison.Ordinal);
        Assert.Equal(plan.QualityBoundaryPath, Argument(plan, "--quality-boundary"));

        // The two Shards of the settings file keep the indexes 0 and 1.
        var topology = plan.GameServiceEnvironment
            .Where(entry => entry.Key.StartsWith("Simulation__", StringComparison.Ordinal))
            .ToDictionary(entry => entry.Key, entry => entry.Value);
        Assert.Equal(8, topology.Count);
        Assert.Equal("stress-shard-1", topology["Simulation__Topology__Shards__2__Id"]);
        Assert.Equal("stress-shard-2", topology["Simulation__Topology__Shards__3__Id"]);
        Assert.Equal("local-fleet", topology["Simulation__Topology__Shards__3__FleetId"]);
    }

    // The mode measures GameService with its own limits, so the plan sets nothing but the
    // disposable stack, the fixtures, and the Shards.
    [Fact]
    public void ThePlanChangesNoLimitOfTheServices()
    {
        var others = Plan(SmokePath).GameServiceEnvironment.Keys
            .Where(name => !name.StartsWith("Simulation__Topology__Shards__", StringComparison.Ordinal));

        Assert.Equal(
            [
                "ASPNETCORE_URLS",
                "ConnectionStrings__Postgres",
                "DOTNET_ENVIRONMENT",
                "Database__RunMigrationsOnStartup",
                "DevelopmentSimulationBots__Enabled",
                "Directory__Secret",
                "Directory__ServiceAddresses",
                "SIMULATION_WORKER_SERVICE_SECRET",
                "STACK_STRESS_FIXTURE_SECRET",
                "StackStressFixtures__Enabled"
            ],
            others.Order(StringComparer.Ordinal));
        Assert.DoesNotContain(
            Plan(SmokePath).DirectoryServiceEnvironment.Keys,
            name => name.StartsWith("RateLimiting__", StringComparison.Ordinal));
    }

    [Fact]
    public void ThePlanMasksEverySecretOfTheGenerator()
    {
        var plan = Plan(SmokePath);

        Assert.Subset(plan.Sensitive.ToHashSet(), plan.GeneratorEnvironment.Keys.ToHashSet());
        Assert.DoesNotContain(plan.GeneratorArguments, plan.GeneratorEnvironment.Values.Contains);
    }

    [Fact]
    public void SeveralFullShardsMayHoldMorePlayersThanTheBotsOfOneRun()
    {
        var plan = Plan(Write(scenario =>
        {
            scenario["shards"] = 10;
            scenario["playersPerShard"] = 2000;
        }));

        Assert.Equal("20000", Argument(plan, "--bots"));
        Assert.Equal("stress-shard-10", plan.GameServiceEnvironment["Simulation__Topology__Shards__11__Id"]);
    }

    // The ceiling is the worker's own setting, SimulationWorker:MaxConnections.
    [Fact]
    public void AShardHoldsNoMorePlayersThanAWorker()
    {
        var maximum = ShardsWorkerSettings.ReadMaximumPlayers(ShardsWorkerSettings.RepositoryPath(RepositoryPaths.Root));
        var exception = Assert.Throws<StressGeneratorOptionException>(
            () => Plan(Write(scenario => scenario["playersPerShard"] = maximum + 1)));

        Assert.Contains($"at most {maximum} players", exception.Message, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("shards", "0", "'shards' must be an integer between 1 and 20")]
    [InlineData("shards", "21", "'shards' must be an integer between 1 and 20")]
    [InlineData("playersPerShard", "0", "'playersPerShard' must be an integer")]
    [InlineData("historySeconds", "179", "'historySeconds' must be an integer")]
    [InlineData("rampSeconds", "0", "'rampSeconds' must be an integer")]
    [InlineData("workload", "\"playing\"", "runs only the shards workload")]
    [InlineData("shardId", "\"local-shard-2\"", "shardId")]
    [InlineData("network", "\"normal\"", "network")]
    [InlineData("gameServiceSettings", "{}", "gameServiceSettings")]
    [InlineData("perPlayer", "{}", "'itemOperationsPerMinute' must be a number")]
    [InlineData("generator", "{\"bots\": 100, \"duration-seconds\": 30}", "bots")]
    [InlineData("generator", "{\"seed\": 1}", "duration-seconds")]
    public void AnInvalidScenarioIsRefused(string property, string json, string message)
    {
        var path = Write(scenario => scenario[property] = JsonNode.Parse(json));

        var exception = Assert.Throws<StressGeneratorOptionException>(() => StressLoadScenario.Load(path));

        Assert.Contains(message, exception.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void AShortHistoryReachesBothServices()
    {
        var plan = Plan(Write(scenario => scenario["historySeconds"] = 240));

        Assert.Equal("00:04:00", plan.GameServiceEnvironment["Retention__ItemHistory"]);
        Assert.Equal("00:03:00", plan.GameServiceEnvironment["Retention__ItemResult"]);
        Assert.Equal("00:04:00", plan.GameServiceEnvironment["Retention__SessionHistory"]);
        Assert.Equal("00:04:00", plan.DirectoryServiceEnvironment["Retention__SessionHistory"]);
        Assert.DoesNotContain("Retention__ItemHistory", plan.DirectoryServiceEnvironment.Keys);
        Assert.DoesNotContain("Retention__ItemResult", plan.DirectoryServiceEnvironment.Keys);
        Assert.DoesNotContain("Retention__ItemHistory", Plan(SmokePath).GameServiceEnvironment.Keys);
    }

    [Fact]
    public void TheLootGrantsAreAPartOfTheItemOperations()
    {
        var path = Write(scenario => scenario["perPlayer"]!["mobLootGrantsPerMinute"] = 3.45);

        Assert.Contains(
            "must be below it",
            Assert.Throws<StressGeneratorOptionException>(() => StressLoadScenario.Load(path)).Message,
            StringComparison.Ordinal);
        Assert.Equal(2.78, StressLoadScenario.Load(SmokePath).Shards!.PerPlayer.ItemMovesPerMinute, 6);
    }

    [Theory]
    [InlineData("--bots", "10")]
    [InlineData("--network", "normal")]
    public void TheOverridesOfUdpBotsAreRefused(string option, string value)
    {
        Assert.Throws<StressGeneratorOptionException>(() => Plan(SmokePath, option, value));
    }

    [Fact]
    public void TheDurationAndTheSeedCanBeOverridden()
    {
        var plan = Plan(SmokePath, "--duration-seconds", "45", "--seed", "817");

        Assert.Equal("45", Argument(plan, "--duration-seconds"));
        Assert.Equal("817", Argument(plan, "--seed"));
    }

    [Theory]
    [InlineData("--workload", "lifecycle", "go together")]
    [InlineData("--mode", "full-stack", "go together")]
    [InlineData("--bots", "99", "--bots")]
    [InlineData("--confirm-disposable-database", "", "disposable")]
    public void TheGeneratorRefusesOptionsThatDoNotBelongToTheMode(string option, string value, string message)
    {
        var plan = Plan(SmokePath);
        var arguments = plan.GeneratorArguments.ToArray();
        arguments[Array.IndexOf(arguments, option) + 1] = value;

        var exception = Assert.Throws<StressGeneratorOptionException>(() => StressGeneratorOptions.Parse(
            arguments,
            RepositoryPaths.Root,
            name => plan.GeneratorEnvironment.GetValueOrDefault(name)));

        Assert.Contains(message, exception.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void TheGeneratorNeedsTheWorkerSecret()
    {
        var plan = Plan(SmokePath);

        Assert.Contains(
            StressGeneratorOptions.WorkerSecretEnvironmentVariable,
            Assert.Throws<StressGeneratorOptionException>(() => StressGeneratorOptions.Parse(
                plan.GeneratorArguments.ToArray(),
                RepositoryPaths.Root,
                name => name == StressGeneratorOptions.WorkerSecretEnvironmentVariable
                    ? "short"
                    : plan.GeneratorEnvironment.GetValueOrDefault(name))).Message,
            StringComparison.Ordinal);
    }

    // The intervals come from the worker's file, so a synthetic Shard follows them.
    [Fact]
    public void ASyntheticShardUsesTheSettingsOfTheWorker()
    {
        var plan = Plan(SmokePath);
        var options = StressGeneratorOptions.Parse(
            plan.GeneratorArguments.ToArray(),
            RepositoryPaths.Root,
            name => plan.GeneratorEnvironment.GetValueOrDefault(name));
        var path = Path.Combine(folder.FullName, "worker.json");
        var settings = JsonNode.Parse(File.ReadAllText(ShardsWorkerSettings.RepositoryPath(RepositoryPaths.Root)))!;
        settings["SimulationWorker"]!["RegistryHeartbeatSeconds"] = 7;
        settings["SimulationWorker"]!["SessionComparisonSeconds"] = 43;
        File.WriteAllText(path, settings.ToJsonString());

        var config = ShardsWorkerSettings.Create(path, 2, options);

        Assert.Equal("stress-shard-2", config.ShardId);
        Assert.Equal("stress-shard-worker-2", config.SimulationWorkerId);
        Assert.Equal(TimeSpan.FromSeconds(7), config.RegistryHeartbeatInterval);
        Assert.Equal(TimeSpan.FromSeconds(43), config.SessionComparisonInterval);
    }

    public void Dispose() => folder.Delete(true);

    private string Write(Action<JsonNode> change)
    {
        var scenario = JsonNode.Parse(File.ReadAllText(SmokePath))!;
        change(scenario);
        var path = Path.Combine(folder.FullName, "shards-changed.json");
        File.WriteAllText(path, scenario.ToJsonString());
        return path;
    }

    private StressLoadPlan Plan(string scenarioPath, params string[] overrides)
    {
        var (path, request) = StressLoadPlanRequest.Parse(
            ["--scenario", scenarioPath, "--run-folder", folder.FullName, .. overrides]);
        return StressLoadPlan.Create(StressLoadScenario.Load(path), request, RepositoryPaths.Root);
    }

    private static string Argument(StressLoadPlan plan, string name)
    {
        return plan.GeneratorArguments.SkipWhile(argument => argument != name).Skip(1).First();
    }
}
