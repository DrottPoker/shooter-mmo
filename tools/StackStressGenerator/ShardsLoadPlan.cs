using System.Globalization;
using System.Text.Json;
using Mmorpg.Tools.NetworkImpairmentProxy;

namespace Mmorpg.Tools.StackStressGenerator;

// The plan of a game-service scenario: the containers, DirectoryService, GameService with one more
// topology entry per synthetic Shard, and the generator, which is every worker and every player.
// Nothing here raises a limit of a service.
public static class ShardsLoadPlan
{
    public const string QualityBoundaryPath = "tools/load/shards-quality-boundary.json";

    // The rules of the one above and those of a run with two groups.
    public const string GroupsQualityBoundaryPath = "tools/load/groups-quality-boundary.json";

    private const string FleetId = "local-fleet";
    private const string NodeId = "local-node-1";
    private const string RuleSet = "mvp-open-risk";

    internal static StressLoadPlan Create(StressLoadScenario scenario, StressLoadPlanRequest request, string workingDirectory)
    {
        var shards = scenario.Shards!;
        if (request.Bots is not null)
        {
            throw new StressGeneratorOptionException(
                $"The scenario '{scenario.Name}' sets its players with 'shards' and 'playersPerShard', so the bot count cannot be overridden.");
        }

        if (request.Network is not (null or NetworkProfile.None))
        {
            throw new StressGeneratorOptionException(
                $"The scenario '{scenario.Name}' has no UDP traffic, so it runs under no network profile.");
        }

        var repositoryRoot = Mmorpg.WorldData.Content.ContentLayout.FindRepositoryRoot(workingDirectory);
        ShardsWorkerSettings.RequirePlayersFit(
            shards,
            ShardsWorkerSettings.ReadMaximumPlayers(ShardsWorkerSettings.RepositoryPath(repositoryRoot)));

        var generator = new Dictionary<string, int>(scenario.Generator, StringComparer.Ordinal);
        if (request.DurationSeconds is { } duration)
        {
            generator["duration-seconds"] = duration;
        }

        if (request.Seed is { } seed)
        {
            generator["seed"] = seed;
        }

        StressGameServicePlan.Require(request, scenario, generator["duration-seconds"]);
        ShardsMoves.RequireWithinLimit(shards, generator["duration-seconds"]);
        var gameServiceEnvironment = new Dictionary<string, string>(StringComparer.Ordinal);
        StressLoadPlan.AddDisposableGameService(gameServiceEnvironment);
        gameServiceEnvironment["ASPNETCORE_URLS"] = StressLoadPlan.FullStackGameServiceUrl;
        gameServiceEnvironment["StackStressFixtures__Enabled"] = "true";
        gameServiceEnvironment[StressGeneratorOptions.FixtureSecretEnvironmentVariable] = StressLoadPlan.FixtureSecret;
        StressLoadPlan.Merge(gameServiceEnvironment, scenario.GameServiceSettings, "historySeconds", scenario.Name);
        var directoryServiceEnvironment = StressDirectoryServicePlan.CreateEnvironment(request.GameServices, shards.HasSecondGroup);
        StressLoadPlan.Merge(directoryServiceEnvironment, scenario.DirectoryServiceSettings, "historySeconds", scenario.Name);
        StressSecondGroupPlan? secondGroup = null;
        if (shards.HasSecondGroup)
        {
            secondGroup = StressSecondGroupPlan.Create(gameServiceEnvironment);
            secondGroup = secondGroup with
            {
                GameServiceEnvironment = WithTopology(secondGroup.GameServiceEnvironment, shards, 2, repositoryRoot)
            };
            gameServiceEnvironment = WithTopology(gameServiceEnvironment, shards, 1, repositoryRoot);
        }
        else
        {
            AddTopology(gameServiceEnvironment, shards.Shards, repositoryRoot);
        }

        var generatorEnvironment = new Dictionary<string, string>(StringComparer.Ordinal)
        {
            [StressGeneratorOptions.PostgresConnectionEnvironmentVariable] = StressLoadPlan.PostgresConnection,
            [StressGeneratorOptions.DirectoryPostgresConnectionEnvironmentVariable] = StressLoadPlan.DirectoryPostgresConnection,
            [StressGeneratorOptions.FixtureSecretEnvironmentVariable] = StressLoadPlan.FixtureSecret,
            [StressGeneratorOptions.WorkerSecretEnvironmentVariable] = StressLoadPlan.FullStackWorkerSecret
        };
        if (secondGroup is not null)
        {
            generatorEnvironment[StressGeneratorOptions.SecondGroupPostgresConnectionEnvironmentVariable] =
                StressSecondGroupPlan.PostgresConnection;
        }

        var runFolder = Path.GetFullPath(request.RunFolder, workingDirectory);
        var reportPath = Path.Combine(runFolder, "generator-report.json");
        var summaryPath = Path.Combine(runFolder, "summary.json");
        // The default file judges the other modes, so asking for it means this mode's own file.
        var boundaryPath = Path.GetFullPath(request.QualityBoundaryPath, workingDirectory);
        if (boundaryPath == Path.GetFullPath(StressLoadPlanRequest.DefaultQualityBoundaryPath, workingDirectory))
        {
            boundaryPath = Path.GetFullPath(
                shards.HasSecondGroup ? GroupsQualityBoundaryPath : QualityBoundaryPath,
                workingDirectory);
        }

        var limits = StressLoadPlan.GameServiceLimits(scenario, workingDirectory);
        var arguments = new List<string>
        {
            "--mode", ShardsScenario.Mode,
            "--workload", ShardsScenario.Workload,
            "--game-service-url", StressGameServicePlan.Addresses(request.GameServices),
            "--confirm-disposable-database", StressLoadPlan.Database,
            "--scenario-file", scenario.SourcePath
                ?? throw new StressGeneratorOptionException(
                    $"The {ShardsScenario.Workload} scenario '{scenario.Name}' must be loaded from a file."),
            "--redis-endpoint", StressLoadPlan.RedisConnection,
            // Every process has a pool of its own.
            "--database-pool-size", (limits.PoolSize * request.GameServices).ToString(CultureInfo.InvariantCulture),
            "--worker-heartbeat-timeout-seconds", limits.HeartbeatTimeoutSeconds.ToString(CultureInfo.InvariantCulture),
            "--fleet-id", FleetId,
            "--node-id", NodeId,
            "--worker-id", ShardsScenario.WorkerId(1),
            "--shard-id", scenario.ShardId,
            "--world-id", scenario.WorldId
        };
        arguments.AddRange(StressDirectoryServicePlan.GeneratorArguments);
        if (secondGroup is not null)
        {
            arguments.AddRange(StressSecondGroupPlan.GeneratorArguments);
        }

        foreach (var option in generator.OrderBy(pair => pair.Key, StringComparer.Ordinal))
        {
            arguments.Add("--" + option.Key);
            arguments.Add(option.Value.ToString(CultureInfo.InvariantCulture));
        }

        var stop = StressGameServicePlan.AddStop(request, runFolder, workingDirectory, arguments, gameServiceEnvironment);
        arguments.AddRange(
        [
            "--output", reportPath,
            "--quality-boundary", boundaryPath,
            "--summary-output", summaryPath,
            "--scenario-name", scenario.Name
        ]);
        if (!string.IsNullOrWhiteSpace(request.SourceCommit))
        {
            arguments.AddRange(["--source-commit", request.SourceCommit]);
        }

        if (request.SourceTreeDirty is { } dirty)
        {
            arguments.AddRange(["--source-tree-dirty", dirty ? "true" : "false"]);
        }

        // As for every other scenario, the generator validates what it will be started with.
        StressGeneratorOptions.Parse(
            arguments.ToArray(),
            workingDirectory,
            name => generatorEnvironment.GetValueOrDefault(name));
        StressQualityBoundary.Load(boundaryPath).RequireMode(StressRunMode.GameService, shards.ShardGroups);

        return new StressLoadPlan(
            scenario.Name,
            scenario.Description,
            ShardsScenario.Mode,
            ShardsScenario.Workload,
            NeedsContainers: true,
            NeedsGameService: true,
            StressLoadPlan.FullStackGameServiceUrl,
            StressLoadPlan.FullStackGameServiceUrl,
            scenario.ShardId,
            WorkerUdpPort: 0,
            TcpPorts: [StressLoadPlan.FullStackDirectoryServicePort, .. Enumerable.Range(1, request.GameServices).Select(StressGameServicePlan.Port), .. OfSecondGroup(StressSecondGroupPlan.GameServicePort)],
            ContainerTcpPorts: [StressLoadPlan.PostgresPort, StressLoadPlan.RedisPort, .. OfSecondGroup(StressSecondGroupPlan.PostgresPort)],
            UdpPorts: [],
            gameServiceEnvironment,
            WorkerEnvironment: new Dictionary<string, string>(),
            generatorEnvironment,
            arguments,
            secondGroup is null ? StressLoadPlan.SensitiveNames : [.. StressLoadPlan.SensitiveNames, .. StressSecondGroupPlan.SensitiveNames],
            reportPath,
            summaryPath,
            WorkerPerformancePath: string.Empty)
        {
            NeedsWorker = false,
            DirectoryServiceUrl = StressLoadPlan.FullStackDirectoryServiceUrl,
            DirectoryServiceEnvironment = directoryServiceEnvironment,
            GameServices = StressGameServicePlan.Processes(request.GameServices),
            GameServiceStop = stop,
            SecondGroup = secondGroup,
            QualityBoundaryPath = boundaryPath
        };

        int[] OfSecondGroup(int port) => secondGroup is null ? [] : [port];
    }

    // The Shards of one of two groups, from the first index of GameService's settings file. A Shard
    // belongs to one group, so an entry of the file that is left over gets a name of the group.
    private static Dictionary<string, string> WithTopology(
        IReadOnlyDictionary<string, string> environment,
        ShardsScenario scenario,
        int group,
        string repositoryRoot)
    {
        var result = new Dictionary<string, string>(environment, StringComparer.Ordinal);
        for (var index = 0; index < scenario.ShardsPerGroup; index++)
        {
            AddShard(result, index, ((group - 1) * scenario.ShardsPerGroup) + index + 1);
        }

        for (var index = scenario.ShardsPerGroup; index < CountShardsOfTheSettings(repositoryRoot); index++)
        {
            result[string.Create(CultureInfo.InvariantCulture, $"Simulation__Topology__Shards__{index}__Id")] =
                string.Create(CultureInfo.InvariantCulture, $"stress-unused-shard-{group}-{index}");
        }

        return result;
    }

    // Adds the synthetic Shards after the Shards of GameService's settings file; its fleet and
    // node stay the ones they belong to.
    private static void AddTopology(Dictionary<string, string> environment, int shards, string repositoryRoot)
    {
        var existing = CountShardsOfTheSettings(repositoryRoot);
        for (var number = 1; number <= shards; number++)
        {
            AddShard(environment, existing + number - 1, number);
        }
    }

    private static void AddShard(Dictionary<string, string> environment, int index, int number)
    {
        var entry = string.Create(CultureInfo.InvariantCulture, $"Simulation__Topology__Shards__{index}__");
        environment[entry + "Id"] = ShardsScenario.ShardId(number);
        environment[entry + "FleetId"] = FleetId;
        environment[entry + "DisplayName"] = $"Stress Shard {number}";
        environment[entry + "RuleSet"] = RuleSet;
    }

    private static int CountShardsOfTheSettings(string repositoryRoot)
    {
        using var settings = JsonDocument.Parse(File.ReadAllText(
            Path.Combine(repositoryRoot, "src", "Server", "GameService", "Config", "appsettings.json")));
        return settings.RootElement
            .GetProperty("Simulation")
            .GetProperty("Topology")
            .GetProperty("Shards")
            .GetArrayLength();
    }
}
