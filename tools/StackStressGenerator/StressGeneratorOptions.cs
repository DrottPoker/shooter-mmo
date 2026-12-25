using System.Globalization;
using System.Security.Cryptography;
using Mmorpg.Server.Common.Networking;

namespace Mmorpg.Tools.StackStressGenerator;

public enum StressRunMode
{
    WorkerOnly,
    FullStack,

    // GameService, PostgreSQL, and Redis under the calls of synthetic Shards and their players,
    // without a SimulationWorker or UDP.
    GameService
}

public enum StressWorkloadProfile
{
    Lifecycle,
    Inventory,
    LootHotspot,
    MixedGameplay,
    Chat,
    Playing,
    Shards
}

public sealed record StressGeneratorOptions(
    StressRunMode Mode,
    StressWorkloadProfile Workload,
    Uri AuthorityUrl,
    string WorkerHost,
    int WorkerUdpPort,
    string WorkerId,
    string FleetId,
    string NodeId,
    string ShardId,
    string WorldId,
    string? WorkerSecret,
    string? PostgresConnectionString,
    string? ConfirmedDisposableDatabase,
    string? FixtureSecret,
    string RunId,
    TimeSpan HttpTimeout,
    int HttpConcurrency,
    int SessionValidationRequestsPerBot,
    int BotCount,
    int BotStartIndex,
    int RampStep,
    TimeSpan RampInterval,
    TimeSpan SteadyDuration,
    TimeSpan WorkerWaitTimeout,
    TimeSpan JoinTimeout,
    TimeSpan InventoryOperationInterval,
    TimeSpan LootOperationInterval,
    TimeSpan GameplayOperationTimeout,
    int LootHotspotX,
    int LootHotspotY,
    int LootHotspotZ,
    TimeSpan ReportInterval,
    int Seed,
    string OutputPath)
{
    public const int MaximumBotCount = 10_000;

    // The quality boundary file that judges the run, or null for no verdict.
    public string? QualityBoundaryPath { get; init; }

    // The worker's performance file, SimulationWorker:PerformanceReportPath, or null.
    public string? WorkerPerformanceFilePath { get; init; }

    // Where the small summary of tools/Test-Load.ps1 goes, or null for none.
    public string? SummaryPath { get; init; }

    public string? ScenarioName { get; init; }

    public string? SourceCommit { get; init; }

    public bool? SourceTreeDirty { get; init; }

    // Worker-only: true when the generator generated the worker secret itself, false when the
    // caller gave it with --worker-secret, so the caller's secret is never printed.
    public bool WorkerSecretGenerated { get; init; }

    // Integrated runs without server process IDs have a remote server.
    internal string? LiveDirectory { get; init; }

    // DirectoryService, which every player logs in at. Worker-only has none.
    public Uri DirectoryServiceUrl { get; init; } = new(DefaultDirectoryServiceUrl);

    public string? DirectoryPostgresConnectionString { get; init; }

    public string? ConfirmedDisposableDirectoryDatabase { get; init; }

    public int? DirectoryServiceProcessId { get; init; }

    // Game-service: the second Shard Group of a scenario with two, or null. The other options are
    // those of the first.
    public StressSecondGroupOptions? SecondGroup { get; init; }

    // The addresses that a worker of this group calls.
    public IReadOnlyList<Uri> GameServiceAddressesOf(int group)
    {
        return group == 1 ? GameServiceAddresses : [SecondGroup!.GameServiceUrl];
    }

    // Every GameService process of the run; AuthorityUrl is the first. Worker-only: the authority.
    public IReadOnlyList<Uri> GameServiceAddresses { get; init; } = [AuthorityUrl];

    // The GameService processes to measure as one, or none to find the only one by its name.
    public IReadOnlyList<int> GameServiceProcessIds { get; init; } = [];

    public int? WorkerProcessId { get; init; }

    // Worker-only: after the report, how long the in-memory authority stays up at most, until
    // Ctrl+C, so the worker can stop against it; 0 stops it at once.
    public int AuthorityHoldSeconds { get; init; }

    // The playing workload: the scenario file whose playing section it reads.
    public string? ScenarioFilePath { get; init; }

    // The playing section of that scenario.
    public PlayingScenario? Playing { get; init; }

    // The shards workload: the synthetic Shards and players of that scenario.
    public ShardsScenario? Shards { get; init; }

    // Where the bots read the World's collision, laid out as the worker's World data folder.
    public string WorldDataPath { get; init; } = DefaultWorldDataPath;

    // The compiled item catalog the bots read like a client, for equipment slots and ranges.
    public string ItemCatalogPath { get; init; } = DefaultItemCatalogPath;

    // The compiled actor catalog the bots read like a client, for the tool a node needs.
    public string ActorCatalogPath { get; init; } = DefaultActorCatalogPath;

    // The threads that share the bots and poll them; every thread polls its bots every 3 ms.
    public int PollThreads { get; init; } = 1;

    // The combat rules the worker loads, for how fast a churning bot's body regenerates.
    public string CombatRulesPath { get; init; } = DefaultCombatRulesPath;

    // Full-stack: the disposable Redis, whose keys and memory the soak reads at both ends of the
    // steady interval, or null for none.
    public string? RedisEndpoint { get; init; }

    // Full-stack: GameService's database pool and the time after which it takes a silent worker
    // offline, which the drift checks compare with; null when unknown.
    public int? DatabasePoolSize { get; init; }

    public int? WorkerHeartbeatTimeoutSeconds { get; init; }

    // Full-stack: GameService's Retention:ItemHistory window and Retention:IntervalSeconds, which
    // the soak's retention rules judge against; null when unknown.
    public int? RetentionItemHistorySeconds { get; init; }

    public int? RetentionIntervalSeconds { get; init; }

    // The network profile of tools/load/network-profiles that the bots' traffic goes through, by
    // the impairment proxy that tools/Test-Load.ps1 starts, or null for a direct connection.
    public string? NetworkProfilePath { get; init; }

    public Mmorpg.Tools.NetworkImpairmentProxy.NetworkProfile? Network { get; init; }

    // Full-stack: the login or logout burst of the run, or null for none.
    public StressBurstOptions? Burst { get; init; }

    // Full-stack playing: the GameService outage that tools/Test-Load.ps1 makes, or null for none.
    public StressOutageOptions? Outage { get; init; }

    // The stop of one of several GameService processes that tools/Test-Load.ps1 makes, or null for
    // none.
    public StressGameServiceStopOptions? GameServiceStop { get; init; }

    public const int DefaultBurstAtSeconds = 10;
    public const int DefaultBurstDeadlineSeconds = 60;

    public static string DefaultActorCatalogPath =>
        Path.Combine(AppContext.BaseDirectory, "WorldData", "Actors", "core.actor-catalog.json");

    public static string DefaultCombatRulesPath =>
        Path.Combine(AppContext.BaseDirectory, "WorldData", "Combat", "combat-rules.json");

    // The build copies the compiled World collision and item catalog below the output.
    public static string DefaultWorldDataPath => Path.Combine(AppContext.BaseDirectory, "WorldData", "Worlds");

    public static string DefaultItemCatalogPath =>
        Path.Combine(AppContext.BaseDirectory, "WorldData", "Items", "core.item-catalog.json");

    public const string DefaultDirectoryServiceUrl = "http://127.0.0.1:5000";
    public const string PostgresConnectionEnvironmentVariable = "STACK_STRESS_POSTGRES";
    public const string DirectoryPostgresConnectionEnvironmentVariable = "STACK_STRESS_DIRECTORY_POSTGRES";
    public const string SecondGroupPostgresConnectionEnvironmentVariable = "STACK_STRESS_SECOND_GROUP_POSTGRES";
    public const string FixtureSecretEnvironmentVariable = "STACK_STRESS_FIXTURE_SECRET";

    // The game-service mode's worker secret, by the name that GameService and the worker read.
    public const string WorkerSecretEnvironmentVariable = "SIMULATION_WORKER_SERVICE_SECRET";

    public static StressGeneratorOptions Parse(string[] args, string workingDirectory)
    {
        return Parse(args, workingDirectory, Environment.GetEnvironmentVariable);
    }

    // The environment lookup lets the load plan validate generator arguments against the
    // environment it will start the generator with.
    public static StressGeneratorOptions Parse(
        string[] args,
        string workingDirectory,
        Func<string, string?> environment)
    {
        ArgumentNullException.ThrowIfNull(args);
        ArgumentException.ThrowIfNullOrWhiteSpace(workingDirectory);
        ArgumentNullException.ThrowIfNull(environment);

        var values = ParseValues(args);
        var mode = ParseMode(Get(values, "mode", "worker-only"));
        var workload = ParseWorkload(Get(values, "workload", "lifecycle"));
        if (mode == StressRunMode.WorkerOnly
            && workload is not (StressWorkloadProfile.Lifecycle or StressWorkloadProfile.Chat))
        {
            throw new StressGeneratorOptionException(
                "Inventory, loot, and playing workload profiles require --mode full-stack because synthetic worker-only sessions cannot mutate durable items or fight.");
        }

        if ((mode == StressRunMode.GameService) != (workload == StressWorkloadProfile.Shards))
        {
            throw new StressGeneratorOptionException(
                $"--mode {ShardsScenario.Mode} and --workload {ShardsScenario.Workload} go together.");
        }

        var scenarioFile = OptionalPath(values, "scenario-file", workingDirectory);
        PlayingScenario? playing = null;
        ShardsScenario? shards = null;
        if (workload == StressWorkloadProfile.Playing)
        {
            if (scenarioFile is null)
            {
                throw new StressGeneratorOptionException(
                    "The playing workload requires --scenario-file with the scenario's playing section.");
            }

            playing = StressLoadScenario.Load(scenarioFile).Playing
                ?? throw new StressGeneratorOptionException(
                    $"The scenario '{scenarioFile}' has no playing section.");
        }
        else if (workload == StressWorkloadProfile.Shards)
        {
            shards = (scenarioFile is null ? null : StressLoadScenario.Load(scenarioFile).Shards)
                ?? throw new StressGeneratorOptionException(
                    $"The {ShardsScenario.Workload} workload requires --scenario-file with a {ShardsScenario.Mode} scenario.");
        }
        else if (scenarioFile is not null)
        {
            throw new StressGeneratorOptionException("--scenario-file requires the playing workload.");
        }
        var authorityKey = mode == StressRunMode.WorkerOnly
            ? "authority-url"
            : "game-service-url";
        var addresses = mode == StressRunMode.WorkerOnly
            ? [ParseHttpUri(Get(values, authorityKey, "http://127.0.0.1:5099"), authorityKey)]
            : ParseGameServiceAddresses(Get(values, authorityKey, "http://127.0.0.1:5020"), authorityKey);
        RequireLoopback(addresses, authorityKey);
        var directoryServiceUrl = ParseHttpUri(
            Get(values, "directory-service-url", DefaultDirectoryServiceUrl),
            "directory-service-url");
        RequireLoopback([directoryServiceUrl], "directory-service-url");

        string? workerSecret = null;
        string? postgresConnectionString = null;
        string? confirmedDisposableDatabase = null;
        string? directoryPostgresConnectionString = null;
        string? confirmedDisposableDirectoryDatabase = null;
        string? fixtureSecret = null;
        var workerSecretGenerated = false;
        if (mode == StressRunMode.WorkerOnly)
        {
            workerSecretGenerated = !values.ContainsKey("worker-secret");
            workerSecret = Get(values, "worker-secret", CreateSecret());
            if (workerSecret.Length < 32)
            {
                throw new StressGeneratorOptionException(
                    "--worker-secret must contain at least 32 characters.");
            }
        }
        else
        {
            var modeName = mode == StressRunMode.FullStack ? "Full-stack" : "Game-service";
            postgresConnectionString = GetOptional(values, "postgres-connection-string")
                ?? environment(PostgresConnectionEnvironmentVariable);
            if (string.IsNullOrWhiteSpace(postgresConnectionString))
            {
                throw new StressGeneratorOptionException(
                    $"{modeName} mode requires --postgres-connection-string or {PostgresConnectionEnvironmentVariable}.");
            }

            confirmedDisposableDatabase = GetOptional(values, "confirm-disposable-database");
            if (string.IsNullOrWhiteSpace(confirmedDisposableDatabase))
            {
                throw new StressGeneratorOptionException(
                    $"{modeName} mode requires --confirm-disposable-database with the exact stress database name.");
            }

            directoryPostgresConnectionString = environment(DirectoryPostgresConnectionEnvironmentVariable);
            if (string.IsNullOrWhiteSpace(directoryPostgresConnectionString))
            {
                throw new StressGeneratorOptionException(
                    $"{modeName} mode requires {DirectoryPostgresConnectionEnvironmentVariable}, the database of DirectoryService.");
            }

            confirmedDisposableDirectoryDatabase = GetOptional(values, "confirm-disposable-directory-database");
            if (string.IsNullOrWhiteSpace(confirmedDisposableDirectoryDatabase))
            {
                throw new StressGeneratorOptionException(
                    $"{modeName} mode requires --confirm-disposable-directory-database with the exact name of DirectoryService's stress database.");
            }

            if (workload is not (StressWorkloadProfile.Lifecycle or StressWorkloadProfile.Chat))
            {
                fixtureSecret = environment(FixtureSecretEnvironmentVariable)?.Trim();
                if (string.IsNullOrWhiteSpace(fixtureSecret)
                    || fixtureSecret.Length < 32)
                {
                    throw new StressGeneratorOptionException(
                        $"The {FormatWorkload(workload)} workload requires {FixtureSecretEnvironmentVariable} with at least 32 characters.");
                }
            }
        }

        if (mode == StressRunMode.GameService)
        {
            workerSecret = environment(WorkerSecretEnvironmentVariable)?.Trim();
            if (workerSecret is not { Length: >= 32 })
            {
                throw new StressGeneratorOptionException(
                    $"Game-service mode requires {WorkerSecretEnvironmentVariable} with at least 32 characters.");
            }
        }

        var secondGroup = ParseSecondGroup(values, environment, shards);
        // The players of the synthetic Shards are the scenario's, however many bots a worker takes.
        var botCount = shards is null
            ? ParseInt(values, "bots", 100, 1, MaximumBotCount)
            : ParseInt(values, "bots", shards.Players, shards.Players, shards.Players);
        var sessionValidationRequestsPerBot = ParseInt(
            values,
            "session-validation-requests-per-bot",
            0,
            0,
            1_000);
        if (mode == StressRunMode.WorkerOnly && sessionValidationRequestsPerBot > 0)
        {
            throw new StressGeneratorOptionException(
                "--session-validation-requests-per-bot requires --mode full-stack.");
        }

        var botStartIndex = ParseInt(values, "bot-start-index", 1, 1, int.MaxValue - botCount);
        var rampStep = ParseInt(values, "ramp-step", Math.Min(25, botCount), 1, botCount);
        var output = Get(
            values,
            "output",
            Path.Combine(
                workingDirectory,
                "artifacts",
                "stress",
                $"stack-stress-{FormatMode(mode)}-{FormatWorkload(workload)}-{DateTime.UtcNow:yyyyMMdd-HHmmss}.json"));
        var runId = ValidateRunId(Get(values, "run-id", CreateRunId()));
        var networkProfilePath = OptionalPath(values, "network-profile", workingDirectory);
        var steadySeconds = ParseInt(values, "duration-seconds", 300, 1, 86_400);
        var burst = ParseBurst(values, mode, steadySeconds);
        var outage = ParseOutage(values, mode, playing, steadySeconds, workingDirectory);
        var outputPath = Path.GetFullPath(output, workingDirectory);
        var gameServiceStop = ParseGameServiceStop(values, addresses.Count, outage, steadySeconds, outputPath);
        foreach (var key in new[] { "game-service-process-id", "directory-service-process-id" })
        {
            if (mode == StressRunMode.WorkerOnly && values.ContainsKey(key))
            {
                throw new StressGeneratorOptionException($"--{key} requires --mode full-stack.");
            }
        }

        return new StressGeneratorOptions(
            mode,
            workload,
            addresses[0],
            Require(Get(values, "worker-host", "127.0.0.1"), "worker-host"),
            ParseInt(values, "worker-udp-port", 27016, 1, ushort.MaxValue),
            Require(Get(values, "worker-id", "local-simulation-worker-2"), "worker-id"),
            Require(Get(values, "fleet-id", "local-fleet"), "fleet-id"),
            Require(Get(values, "node-id", "local-node-1"), "node-id"),
            Require(Get(values, "shard-id", "local-shard-2"), "shard-id"),
            Require(Get(values, "world-id", "development-world-1"), "world-id"),
            workerSecret,
            postgresConnectionString?.Trim(),
            confirmedDisposableDatabase?.Trim(),
            fixtureSecret,
            runId,
            TimeSpan.FromSeconds(ParseInt(values, "http-timeout-seconds", 30, 1, 300)),
            ParseInt(values, "http-concurrency", 32, 1, 512),
            sessionValidationRequestsPerBot,
            botCount,
            botStartIndex,
            rampStep,
            TimeSpan.FromSeconds(ParseInt(values, "ramp-interval-seconds", 10, 1, 3600)),
            TimeSpan.FromSeconds(steadySeconds),
            TimeSpan.FromSeconds(ParseInt(values, "worker-wait-seconds", 120, 1, 3600)),
            TimeSpan.FromSeconds(ParseInt(values, "join-timeout-seconds", 10, 1, 300)),
            TimeSpan.FromSeconds(ParseInt(
                values,
                "inventory-operation-interval-seconds",
                8,
                1,
                3600)),
            TimeSpan.FromSeconds(ParseInt(
                values,
                "loot-operation-interval-seconds",
                3,
                1,
                3600)),
            TimeSpan.FromSeconds(ParseInt(
                values,
                "gameplay-operation-timeout-seconds",
                30,
                1,
                300)),
            ParseInt(values, "loot-hotspot-x", 0, -1_000_000, 1_000_000),
            ParseInt(values, "loot-hotspot-y", 0, -1_000_000, 1_000_000),
            ParseInt(values, "loot-hotspot-z", 0, -1_000_000, 1_000_000),
            TimeSpan.FromSeconds(ParseInt(values, "report-interval-seconds", 10, 1, 3600)),
            ParseInt(values, "seed", 1337, int.MinValue, int.MaxValue),
            outputPath)
        {
            DirectoryServiceUrl = directoryServiceUrl,
            DirectoryPostgresConnectionString = directoryPostgresConnectionString?.Trim(),
            ConfirmedDisposableDirectoryDatabase = confirmedDisposableDirectoryDatabase?.Trim(),
            DirectoryServiceProcessId = values.ContainsKey("directory-service-process-id")
                ? ParseInt(values, "directory-service-process-id", 0, 1, int.MaxValue)
                : null,
            GameServiceAddresses = addresses,
            SecondGroup = secondGroup,
            QualityBoundaryPath = OptionalPath(values, "quality-boundary", workingDirectory),
            WorkerPerformanceFilePath = OptionalPath(values, "worker-performance-file", workingDirectory),
            SummaryPath = OptionalPath(values, "summary-output", workingDirectory),
            ScenarioName = GetOptional(values, "scenario-name")?.Trim(),
            SourceCommit = GetOptional(values, "source-commit")?.Trim(),
            SourceTreeDirty = ParseOptionalBool(values, "source-tree-dirty"),
            WorkerSecretGenerated = workerSecretGenerated,
            LiveDirectory = Environment.GetEnvironmentVariable("MMORPG_BENCHMARK_PLAYERS"),
            GameServiceProcessIds = ParseProcessIds(values, "game-service-process-id"),
            WorkerProcessId = values.ContainsKey("worker-process-id")
                ? ParseInt(values, "worker-process-id", 0, 1, int.MaxValue)
                : null,
            AuthorityHoldSeconds = ParseInt(values, "authority-hold-seconds", 0, 0, 3600),
            ScenarioFilePath = scenarioFile,
            Playing = playing,
            Shards = shards,
            WorldDataPath = OptionalPath(values, "world-data-path", workingDirectory) ?? DefaultWorldDataPath,
            ItemCatalogPath = OptionalPath(values, "item-catalog-path", workingDirectory) ?? DefaultItemCatalogPath,
            ActorCatalogPath = OptionalPath(values, "actor-catalog-path", workingDirectory) ?? DefaultActorCatalogPath,
            PollThreads = ParseInt(values, "poll-threads", 1, 1, 16),
            CombatRulesPath = OptionalPath(values, "combat-rules-path", workingDirectory) ?? DefaultCombatRulesPath,
            RedisEndpoint = GetOptional(values, "redis-endpoint") is { } redis
                ? StressRedisSampler.ParseEndpoint(redis.Trim()).ToString()
                : null,
            DatabasePoolSize = values.ContainsKey("database-pool-size")
                ? ParseInt(values, "database-pool-size", 0, 1, 10_000)
                : null,
            WorkerHeartbeatTimeoutSeconds = values.ContainsKey("worker-heartbeat-timeout-seconds")
                ? ParseInt(values, "worker-heartbeat-timeout-seconds", 0, 1, 3600)
                : null,
            RetentionItemHistorySeconds = values.ContainsKey("retention-item-history-seconds")
                ? ParseInt(values, "retention-item-history-seconds", 0, 60, int.MaxValue)
                : null,
            RetentionIntervalSeconds = values.ContainsKey("retention-interval-seconds")
                ? ParseInt(values, "retention-interval-seconds", 0, 1, 3600)
                : null,
            NetworkProfilePath = networkProfilePath,
            Network = networkProfilePath is null ? null : StressNetworkProfiles.Load(networkProfilePath),
            Burst = burst,
            Outage = outage,
            GameServiceStop = gameServiceStop
        };
    }

    // The second group of a scenario that has one, and of no other.
    private static StressSecondGroupOptions? ParseSecondGroup(
        IReadOnlyDictionary<string, string> values,
        Func<string, string?> environment,
        ShardsScenario? shards)
    {
        const string urlKey = "second-group-url";
        const string confirmationKey = "confirm-disposable-second-group-database";
        if (shards is not { HasSecondGroup: true })
        {
            return values.ContainsKey(urlKey) || values.ContainsKey(confirmationKey)
                ? throw new StressGeneratorOptionException($"--{urlKey} and --{confirmationKey} need a scenario with two Shard Groups.")
                : null;
        }

        var url = ParseHttpUri(
            GetOptional(values, urlKey) ?? throw new StressGeneratorOptionException($"A scenario with two Shard Groups requires --{urlKey}."),
            urlKey);
        RequireLoopback([url], urlKey);
        var connection = environment(SecondGroupPostgresConnectionEnvironmentVariable)?.Trim();
        if (string.IsNullOrEmpty(connection))
        {
            throw new StressGeneratorOptionException(
                $"A scenario with two Shard Groups requires {SecondGroupPostgresConnectionEnvironmentVariable}, the database of the second one.");
        }

        if (GetOptional(values, "game-service-process-id") is { } processIds && processIds.Split(ServiceAddresses.Separator).Length != 2)
        {
            throw new StressGeneratorOptionException(
                "A scenario with two Shard Groups takes two --game-service-process-id, the first group's before the second's.");
        }

        var confirmed = GetOptional(values, confirmationKey)?.Trim();
        return string.IsNullOrEmpty(confirmed)
            ? throw new StressGeneratorOptionException(
                $"A scenario with two Shard Groups requires --{confirmationKey} with the exact name of the second group's stress database.")
            : new StressSecondGroupOptions(url, connection, confirmed);
    }

    // A GameService outage that the script makes in a full-stack playing run without churn: the
    // churn's way back needs GameService. It is shorter than the worker's outage tolerance and
    // leaves a minute of the steady interval after it.
    private static StressOutageOptions? ParseOutage(
        IReadOnlyDictionary<string, string> values,
        StressRunMode mode,
        PlayingScenario? playing,
        int steadySeconds,
        string workingDirectory)
    {
        if (!values.ContainsKey("outage-at-seconds") && !values.ContainsKey("outage-seconds") && !values.ContainsKey("outage-folder"))
        {
            return null;
        }

        if (!values.ContainsKey("outage-at-seconds") || !values.ContainsKey("outage-seconds") || !values.ContainsKey("outage-folder"))
        {
            throw new StressGeneratorOptionException(
                "A GameService outage needs --outage-at-seconds, --outage-seconds, and --outage-folder.");
        }

        if (mode != StressRunMode.FullStack || playing is null)
        {
            throw new StressGeneratorOptionException(
                "A GameService outage needs --mode full-stack and the playing workload.");
        }

        if (playing.Churn is not null)
        {
            throw new StressGeneratorOptionException(
                "A GameService outage cannot run with churn, whose way back needs GameService.");
        }

        var at = ParseInt(values, "outage-at-seconds", 0, 1, 86_400);
        var seconds = ParseInt(values, "outage-seconds", 0, StressOutageOptions.MinimumSeconds, StressOutageOptions.MaximumSeconds);
        if (at + seconds + StressOutageOptions.MinimumSecondsAfter > steadySeconds)
        {
            throw new StressGeneratorOptionException(
                $"The outage starts {at} s into the steady interval and lasts {seconds} s, which leaves less than {StressOutageOptions.MinimumSecondsAfter} s of the steady interval of {steadySeconds} s after it.");
        }

        return new StressOutageOptions(
            TimeSpan.FromSeconds(at),
            TimeSpan.FromSeconds(seconds),
            OptionalPath(values, "outage-folder", workingDirectory)!);
    }

    // The stop of one of several GameService processes, which leaves enough of the steady interval
    // after it to measure the return. Its files lie beside the report.
    private static StressGameServiceStopOptions? ParseGameServiceStop(
        IReadOnlyDictionary<string, string> values,
        int processes,
        StressOutageOptions? outage,
        int steadySeconds,
        string outputPath)
    {
        string[] keys = ["game-service-stop-at-seconds", "game-service-stop-seconds", "game-service-stop-kind"];
        var given = keys.Count(values.ContainsKey);
        if (given == 0)
        {
            return null;
        }

        if (given != keys.Length)
        {
            throw new StressGeneratorOptionException(
                "The stop of a GameService process needs --game-service-stop-at-seconds, --game-service-stop-seconds, and --game-service-stop-kind.");
        }

        if (processes < 2)
        {
            throw new StressGeneratorOptionException(
                "The stop of a GameService process needs another one that answers meanwhile, so --game-service-url must name several.");
        }

        if (outage is not null)
        {
            throw new StressGeneratorOptionException(
                "A run has the stop of one GameService process or an outage of GameService, not both.");
        }

        var kind = StressGameServiceStopOptions.ParseKind(values["game-service-stop-kind"])
            ?? throw new StressGeneratorOptionException("--game-service-stop-kind must be orderly or kill.");
        var at = ParseInt(values, "game-service-stop-at-seconds", 0, 1, 86_400);
        var seconds = ParseInt(values, "game-service-stop-seconds", 0, 1, 3_600);
        if (at + seconds + StressGameServiceStopOptions.MinimumSecondsAfter > steadySeconds)
        {
            throw new StressGeneratorOptionException(
                $"The GameService process stops {at} s into the steady interval for {seconds} s, which leaves less than {StressGameServiceStopOptions.MinimumSecondsAfter} s of the steady interval of {steadySeconds} s after it.");
        }

        return new StressGameServiceStopOptions(
            kind,
            TimeSpan.FromSeconds(at),
            TimeSpan.FromSeconds(seconds),
            Path.GetDirectoryName(outputPath)!);
    }

    // A login or a logout burst, never both; its start and its deadline lie inside the steady
    // interval, so the burst is measured with the stack's steady numbers.
    private static StressBurstOptions? ParseBurst(
        IReadOnlyDictionary<string, string> values,
        StressRunMode mode,
        int steadySeconds)
    {
        var logins = ParseInt(values, "login-burst-accounts", 0, 0, MaximumBotCount);
        var logouts = ParseInt(values, "logout-burst-accounts", 0, 0, MaximumBotCount);
        if (logins == 0 && logouts == 0)
        {
            if (values.ContainsKey("burst-at-seconds") || values.ContainsKey("burst-deadline-seconds"))
            {
                throw new StressGeneratorOptionException(
                    "--burst-at-seconds and --burst-deadline-seconds need --login-burst-accounts or --logout-burst-accounts.");
            }

            return null;
        }

        if (logins > 0 && logouts > 0)
        {
            throw new StressGeneratorOptionException(
                "A run has a login burst or a logout burst, not both.");
        }

        if (mode != StressRunMode.FullStack)
        {
            throw new StressGeneratorOptionException(
                "A login or logout burst needs --mode full-stack, because it goes through GameService.");
        }

        var at = ParseInt(values, "burst-at-seconds", DefaultBurstAtSeconds, 0, 86_400);
        var deadline = ParseInt(values, "burst-deadline-seconds", DefaultBurstDeadlineSeconds, 1, 3_600);
        if (at + deadline > steadySeconds)
        {
            throw new StressGeneratorOptionException(
                $"The burst starts {at} s into the steady interval and has {deadline} s to complete, which does not fit the steady interval of {steadySeconds} s.");
        }

        return new StressBurstOptions(
            logins > 0 ? StressBurstKind.Login : StressBurstKind.Logout,
            Math.Max(logins, logouts),
            TimeSpan.FromSeconds(at),
            TimeSpan.FromSeconds(deadline));
    }

    private static string? OptionalPath(
        IReadOnlyDictionary<string, string> values,
        string key,
        string workingDirectory)
    {
        var value = GetOptional(values, key);
        return value is null ? null : Path.GetFullPath(Require(value, key), workingDirectory);
    }

    private static bool? ParseOptionalBool(IReadOnlyDictionary<string, string> values, string key)
    {
        var value = GetOptional(values, key);
        if (value is null)
        {
            return null;
        }

        return bool.TryParse(value, out var parsed)
            ? parsed
            : throw new StressGeneratorOptionException($"--{key} must be true or false.");
    }

    public static bool IsHelpRequested(string[] args)
    {
        return args.Any(argument => argument is "--help" or "-h" or "/?");
    }

    public static string HelpText =>
        """
        StackStressGenerator

        Drives headless LiteNetLib bots through worker-only or full-stack account,
        placement, session, join, movement, item, loot, and leave flows, or DirectoryService and
        GameService alone with the calls of several full Shards.

        Options:
          --mode <worker-only|full-stack|game-service> Run mode. Default: worker-only
          --workload <profile>              lifecycle, chat, inventory, loot-hotspot, mixed-gameplay, playing, or, with
                                            game-service only, shards. Default: lifecycle
          --authority-url <url>             Loopback authority URL. Default: http://127.0.0.1:5099
          --directory-service-url <url>     Full-stack DirectoryService URL. Default: http://127.0.0.1:5000
          --game-service-url <url>          Full-stack GameService URL, or the URLs of several processes on one
                                            database, separated by ';'. Default: http://127.0.0.1:5020
          --postgres-connection-string <cs> Full-stack metrics and safety connection. Prefer STACK_STRESS_POSTGRES.
          --confirm-disposable-database <n> Exact disposable database name required by full-stack mode.
          --confirm-disposable-directory-database <n> The same for DirectoryService's database, whose connection
                                            is always taken from STACK_STRESS_DIRECTORY_POSTGRES.
          --second-group-url <url>          Shards: GameService of the second Shard Group of a scenario with two.
          --confirm-disposable-second-group-database <n> The same for its database, whose connection
                                            is always taken from STACK_STRESS_SECOND_GROUP_POSTGRES.
          --run-id <id>                     Short identifier used in durable stress identities.
          --http-timeout-seconds <seconds>  Full-stack HTTP timeout. Default: 30
          --http-concurrency <count>        Maximum concurrent full-stack lifecycles. Default: 32
          --session-validation-requests-per-bot <count> Repeated authenticated session checks after login. Default: 0
          --worker-host <host>              UDP host used by bots. Default: 127.0.0.1
          --worker-udp-port <port>          UDP port used by bots. Default: 27016, the stress arena worker
          --worker-id <id>                  Expected worker id. Default: local-simulation-worker-2
          --fleet-id <id>                   Expected fleet id. Default: local-fleet
          --node-id <id>                    Expected node id. Default: local-node-1
          --shard-id <id>                   Expected shard id. Default: local-shard-2
          --world-id <id>                   Expected World. Default: development-world-1, the stress arena
          --worker-secret <secret>          Ephemeral worker secret. A random value is generated by default.
          --game-service-process-id <pid>   Full-stack: measure exactly this Mmorpg.GameService process, or the sum
                                            of several separated by ';', or fail the run. Default: the one
                                            GameService process found by name
          --directory-service-process-id <pid> Full-stack: measure exactly this Mmorpg.DirectoryService process, or
                                            fail the run. Default: the one found by name
          --worker-process-id <pid>         Measure exactly this Mmorpg.SimulationWorker process, or fail the run.
                                            Default: the worker process found by name and start time
          --bots <count>                    Total bots. Default: 100
          --bot-start-index <index>         First bot display index. Default: 1
          --ramp-step <count>               Bots added per ramp interval. Default: 25
          --ramp-interval-seconds <seconds> Delay between ramp steps. Default: 10
          --duration-seconds <seconds>      Steady-load duration after the ramp. Default: 300
          --worker-wait-seconds <seconds>   Worker registration timeout. Default: 120
          --join-timeout-seconds <seconds>  Per-bot join timeout. Default: 10
          --inventory-operation-interval-seconds <seconds> Inventory mutation cadence. Default: 8
          --loot-operation-interval-seconds <seconds> Corpse mutation cadence. Default: 3
          --gameplay-operation-timeout-seconds <seconds> Realtime operation timeout. Default: 30
          --loot-hotspot-x|y|z <coordinate> Corpse position. Default: 0, 0, 0, the stress arena spawn
          --report-interval-seconds <sec>   Console report interval. Default: 10
          --seed <number>                   Deterministic movement seed. Default: 1337
          --output <path>                   JSON result path under artifacts/stress by default.
          --quality-boundary <path>         Judge the run against this limits file and add a verdict.
          --worker-performance-file <path>  The worker's SimulationWorker:PerformanceReportPath file to fold in.
          --summary-output <path>           Also write the small summary that tools/Test-Load.ps1 keeps.
          --scenario-name <name>            Scenario name for the summary.
          --source-commit <sha>             Commit for the summary.
          --source-tree-dirty <true|false>  Whether the tree had changes, for the summary.
          --authority-hold-seconds <s>      Worker-only: keep the authority up after the report for
                                            at most this long, until Ctrl+C. Default: 0
          --scenario-file <path>            Playing: the load scenario whose playing section the bots play.
                                            Shards: the load scenario with the Shards, players, and rates.
          --world-data-path <dir>           Playing: the World data folder whose collision the bots plan on.
                                            Default: the copy below the generator's output
          --item-catalog-path <path>        Playing: the compiled item catalog. Default: the copy below the output
          --actor-catalog-path <path>       Playing: the compiled actor catalog. Default: the copy below the output
          --poll-threads <count>            Threads that share the bots and poll them every 3 ms, 1 to 16. Default: 1
          --combat-rules-path <path>        Playing: the combat rules, for the churn's rejoin check. Default: the copy below the output
          --redis-endpoint <host:port>      Full-stack: the loopback Redis whose keys and memory the soak reads.
          --database-pool-size <count>      Full-stack: GameService's database pool, which the drift checks compare with.
          --worker-heartbeat-timeout-seconds <s> Full-stack: when GameService takes a silent worker offline, for the drift checks.
          --retention-item-history-seconds <s> Full-stack: GameService's Retention:ItemHistory, for the retention rules.
          --retention-interval-seconds <s>  Full-stack: GameService's Retention:IntervalSeconds, for the retention rules.
          --network-profile <file>          The network profile the bots' traffic goes through, by the impairment proxy
                                            that tools/Test-Load.ps1 starts; it names the profile in the report and
                                            applies its allowances to the verdict. Default: none, a direct connection
          --login-burst-accounts <count>    Full-stack: accounts registered before the ramp that all log in again at once
                                            during the steady interval. Default: 0, no burst
          --logout-burst-accounts <count>   Full-stack: accounts registered before the ramp that all log out at once
                                            during the steady interval. Default: 0, no burst
          --burst-at-seconds <seconds>      How far into the steady interval the burst starts. Default: 10
          --burst-deadline-seconds <s>      How long every burst account has to end logged in or out. Default: 60
          --outage-at-seconds <seconds>     Full-stack playing: how far into the steady interval the generator asks
                                            tools/Test-Load.ps1 to stop GameService. Default: no outage
          --outage-seconds <seconds>        How long GameService stays stopped, 10 to 100
          --outage-folder <dir>             Where the generator writes its request and reads the script's window
          --game-service-stop-at-seconds <s> With several GameService processes: how far into the steady interval the
                                            generator asks tools/Test-Load.ps1 to stop the first one. The request and
                                            the script's window lie beside --output. Default: no stop
          --game-service-stop-seconds <s>   How long that process stays stopped
          --game-service-stop-kind <kind>   orderly, after its drain, or kill, at once

        Exit codes: 0 passed, 1 a bot, account, gameplay, or invariant check failed or the run
        failed, 2 invalid options, 3 the run passed its own checks but failed the quality
        boundary, 4 the run could not measure because the generator itself fell behind,
        130 cancelled.

        StackStressGenerator plan --scenario <file> --run-folder <dir> [--bots <n>] [--duration-seconds <n>]
          Prints the run plan of a tools/load scenario as JSON for tools/Test-Load.ps1.

        StackStressGenerator world-variant --scenario <file> --run-folder <dir>
          Writes the scenario's load variant of its World into the run folder with the content
          compilers and checks that every added actor stands on walkable ground.

        StackStressGenerator judge --run-folder <dir> [--quality-boundary <file>]
          Once the services of a run stopped, counts their log lines by message class, notes the
          kept PostgreSQL log, judges the run again, and rewrites its report and summary.
        """;

    private static Dictionary<string, string> ParseValues(string[] args)
    {
        var values = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        for (var index = 0; index < args.Length; index++)
        {
            var argument = args[index];
            if (argument is "--help" or "-h" or "/?")
            {
                continue;
            }

            if (!argument.StartsWith("--", StringComparison.Ordinal)
                || argument.Length <= 2)
            {
                throw new StressGeneratorOptionException(
                    $"Unknown argument '{argument}'. Use --help to list supported options.");
            }

            var key = argument[2..];
            if (index + 1 >= args.Length
                || args[index + 1].StartsWith("--", StringComparison.Ordinal))
            {
                throw new StressGeneratorOptionException($"Option '--{key}' requires a value.");
            }

            if (!values.TryAdd(key, args[++index]))
            {
                throw new StressGeneratorOptionException($"Option '--{key}' was provided more than once.");
            }
        }

        var supported = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            "mode",
            "workload",
            "authority-url",
            "directory-service-url",
            "game-service-url",
            "second-group-url",
            "confirm-disposable-second-group-database",
            "postgres-connection-string",
            "confirm-disposable-database",
            "confirm-disposable-directory-database",
            "run-id",
            "http-timeout-seconds",
            "http-concurrency",
            "session-validation-requests-per-bot",
            "worker-host",
            "worker-udp-port",
            "worker-id",
            "fleet-id",
            "node-id",
            "shard-id",
            "world-id",
            "worker-secret",
            "directory-service-process-id",
            "game-service-process-id",
            "worker-process-id",
            "bots",
            "bot-start-index",
            "ramp-step",
            "ramp-interval-seconds",
            "duration-seconds",
            "worker-wait-seconds",
            "join-timeout-seconds",
            "inventory-operation-interval-seconds",
            "loot-operation-interval-seconds",
            "gameplay-operation-timeout-seconds",
            "loot-hotspot-x",
            "loot-hotspot-y",
            "loot-hotspot-z",
            "report-interval-seconds",
            "seed",
            "output",
            "quality-boundary",
            "worker-performance-file",
            "summary-output",
            "scenario-name",
            "source-commit",
            "source-tree-dirty",
            "authority-hold-seconds",
            "scenario-file",
            "world-data-path",
            "item-catalog-path",
            "actor-catalog-path",
            "poll-threads",
            "combat-rules-path",
            "redis-endpoint",
            "database-pool-size",
            "worker-heartbeat-timeout-seconds",
            "retention-item-history-seconds",
            "retention-interval-seconds",
            "network-profile",
            "login-burst-accounts",
            "logout-burst-accounts",
            "burst-at-seconds",
            "burst-deadline-seconds",
            "outage-at-seconds",
            "outage-seconds",
            "outage-folder",
            "game-service-stop-at-seconds",
            "game-service-stop-seconds",
            "game-service-stop-kind"
        };
        var unsupported = values.Keys.FirstOrDefault(key => !supported.Contains(key));
        if (unsupported is not null)
        {
            throw new StressGeneratorOptionException(
                $"Unknown option '--{unsupported}'. Use --help to list supported options.");
        }

        return values;
    }

    private static StressRunMode ParseMode(string value)
    {
        return value.Trim().ToLowerInvariant() switch
        {
            "worker-only" => StressRunMode.WorkerOnly,
            "full-stack" => StressRunMode.FullStack,
            ShardsScenario.Mode => StressRunMode.GameService,
            _ => throw new StressGeneratorOptionException(
                $"--mode must be worker-only, full-stack, or {ShardsScenario.Mode}.")
        };
    }

    private static StressWorkloadProfile ParseWorkload(string value)
    {
        return value.Trim().ToLowerInvariant() switch
        {
            "lifecycle" => StressWorkloadProfile.Lifecycle,
            "chat" => StressWorkloadProfile.Chat,
            "inventory" => StressWorkloadProfile.Inventory,
            "loot-hotspot" => StressWorkloadProfile.LootHotspot,
            "mixed-gameplay" => StressWorkloadProfile.MixedGameplay,
            "playing" => StressWorkloadProfile.Playing,
            ShardsScenario.Workload => StressWorkloadProfile.Shards,
            _ => throw new StressGeneratorOptionException(
                $"--workload must be lifecycle, chat, inventory, loot-hotspot, mixed-gameplay, playing, or {ShardsScenario.Workload}.")
        };
    }

    public static string FormatMode(StressRunMode mode)
    {
        return mode switch
        {
            StressRunMode.WorkerOnly => "worker-only",
            StressRunMode.FullStack => "full-stack",
            StressRunMode.GameService => ShardsScenario.Mode,
            _ => throw new ArgumentOutOfRangeException(nameof(mode))
        };
    }

    public static string FormatWorkload(StressWorkloadProfile workload)
    {
        return workload switch
        {
            StressWorkloadProfile.Lifecycle => "lifecycle",
            StressWorkloadProfile.Chat => "chat",
            StressWorkloadProfile.Inventory => "inventory",
            StressWorkloadProfile.LootHotspot => "loot-hotspot",
            StressWorkloadProfile.MixedGameplay => "mixed-gameplay",
            StressWorkloadProfile.Playing => "playing",
            StressWorkloadProfile.Shards => ShardsScenario.Workload,
            _ => throw new ArgumentOutOfRangeException(nameof(workload))
        };
    }

    private static string ValidateRunId(string value)
    {
        var runId = Require(value, "run-id");
        if (runId.Length > 12
            || !runId.All(character => char.IsAsciiLetterOrDigit(character)))
        {
            throw new StressGeneratorOptionException(
                "--run-id must contain 1 to 12 ASCII letters or numbers.");
        }

        return runId.ToLowerInvariant();
    }

    private static string Get(
        IReadOnlyDictionary<string, string> values,
        string key,
        string fallback)
    {
        return values.TryGetValue(key, out var value) ? value : fallback;
    }

    private static string? GetOptional(
        IReadOnlyDictionary<string, string> values,
        string key)
    {
        return values.TryGetValue(key, out var value)
            ? value
            : null;
    }

    private static int ParseInt(
        IReadOnlyDictionary<string, string> values,
        string key,
        int fallback,
        int minimum,
        int maximum)
    {
        if (!values.TryGetValue(key, out var raw))
        {
            return fallback;
        }

        if (!int.TryParse(raw, NumberStyles.Integer, CultureInfo.InvariantCulture, out var value)
            || value < minimum
            || value > maximum)
        {
            throw new StressGeneratorOptionException(
                $"--{key} must be an integer between {minimum} and {maximum}.");
        }

        return value;
    }

    // Process ids separated by semicolons, or none without the option.
    private static int[] ParseProcessIds(IReadOnlyDictionary<string, string> values, string key)
    {
        if (!values.TryGetValue(key, out var raw))
        {
            return [];
        }

        var ids = raw.Split(ServiceAddresses.Separator)
            .Select(part => int.TryParse(part, NumberStyles.None, CultureInfo.InvariantCulture, out var id) ? id : 0)
            .ToArray();
        return ids.All(id => id > 0) && ids.Distinct().Count() == ids.Length
            ? ids
            : throw new StressGeneratorOptionException(
                $"--{key} must be a process id between 1 and {int.MaxValue}, or several different ones separated by semicolons.");
    }

    private static IReadOnlyList<Uri> ParseGameServiceAddresses(string value, string key)
    {
        if (!ServiceAddresses.TryParse(value, out var addresses, out var problem))
        {
            throw new StressGeneratorOptionException($"--{key} {problem}");
        }

        return addresses.All(address => address.Scheme == Uri.UriSchemeHttp)
            ? addresses
            : throw new StressGeneratorOptionException($"--{key} must be an absolute HTTP URL.");
    }

    private static void RequireLoopback(IReadOnlyList<Uri> addresses, string key)
    {
        if (addresses.Any(address => !address.IsLoopback))
        {
            throw new StressGeneratorOptionException(
                $"--{key} must use a loopback address so stress traffic is not sent to a remote environment.");
        }
    }

    private static Uri ParseHttpUri(string value, string key)
    {
        if (!Uri.TryCreate(value, UriKind.Absolute, out var uri)
            || uri.Scheme != Uri.UriSchemeHttp)
        {
            throw new StressGeneratorOptionException(
                $"--{key} must be an absolute HTTP URL.");
        }

        return uri;
    }

    private static string Require(string value, string key)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            throw new StressGeneratorOptionException($"--{key} cannot be empty.");
        }

        return value.Trim();
    }

    private static string CreateSecret()
    {
        return Convert.ToHexString(RandomNumberGenerator.GetBytes(32));
    }

    private static string CreateRunId()
    {
        return $"{DateTime.UtcNow:MMddHHmm}{RandomNumberGenerator.GetInt32(0, 10_000):D4}";
    }
}

public sealed class StressGeneratorOptionException(string message) : Exception(message);
