using System.Security.Cryptography;
using System.Text.Json;
using System.Text.Json.Schema;
using System.Text.Json.Serialization;
using System.Text.RegularExpressions;
using Mmorpg.Tools.StackStressGenerator;

namespace Mmorpg.Tools.Benchmark;

internal static class Files
{
    internal static readonly JsonSerializerOptions Json = new()
    {
        TypeInfoResolver = new System.Text.Json.Serialization.Metadata.DefaultJsonTypeInfoResolver(),
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow,
        RespectRequiredConstructorParameters = true,
        RespectNullableAnnotations = true,
        AllowDuplicateProperties = false,
        WriteIndented = true,
        Converters = { new JsonStringEnumConverter(allowIntegerValues: false) }
    };

    // Fixed line ends, so a lock from Windows also verifies on Linux.
    private static readonly JsonSerializerOptions Canonical = new(Json) { NewLine = "\r\n" };

    internal static T Read<T>(string path) where T : class =>
        JsonSerializer.Deserialize<T>(File.ReadAllText(path), Json) ?? throw new InvalidDataException($"Empty {path}.");

    internal static void Write<T>(string path, T value)
    {
        string temporary = path + ".tmp";
        File.WriteAllText(temporary, JsonSerializer.Serialize(value, Json) + "\n");
        MoveNew(() => File.Move(temporary, path, overwrite: true));
    }

    // Moves a file or folder that was just written. On Windows a virus scanner or an indexer
    // holds a new file open for a moment, so a refused move is tried again for two seconds.
    internal static void MoveNew(Action move)
    {
        for (int attempt = 1; ; attempt++)
        {
            try
            {
                move();
                return;
            }
            catch (Exception held) when (attempt < 40 && held is IOException or UnauthorizedAccessException)
            {
                Thread.Sleep(50);
            }
        }
    }

    internal static string Hash(string path)
    {
        using var stream = File.OpenRead(path);
        return Convert.ToHexStringLower(SHA256.HashData(stream));
    }

    internal static string Fingerprint<T>(T value) =>
        Convert.ToHexStringLower(SHA256.HashData(JsonSerializer.SerializeToUtf8Bytes(value, Canonical)));

    internal static string Id(string name) =>
        Regex.IsMatch(name, @"\A[a-z0-9][a-z0-9-]{0,62}\z", RegexOptions.CultureInvariant)
            ? name : throw new InvalidDataException("Expected a lowercase identifier.");

    internal static string Schema<T>() => Json.GetJsonSchemaAsNode(typeof(T),
        new JsonSchemaExporterOptions { TreatNullObliviousAsNonNullable = true }).ToJsonString(Json);
}

internal sealed record Hardware(string Id, string[] Roles, int MinimumCores, int MinimumMemoryGiB)
{
    // The computer whose results are official. Any other one still measures, with a warning.
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? Cpu { get; init; }

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? Graphics { get; init; }

    // Only runs with a client know the graphics card.
    internal bool Matches(EnvironmentStamp stamp) =>
        (Cpu == null || stamp.Machine.Cpu.Trim() == Cpu) &&
        (Graphics == null || stamp.Client == null || stamp.Client.Cards.Contains(Graphics));
}
internal sealed record Point(decimal Value, decimal Points);
internal sealed record Metric(string Name, string Unit, int Weight, bool LowerIsBetter, decimal Limit, Point[] Curve)
{
    // The server when missing.
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? Area { get; init; }

    // Scores only this category. Without one it scores every category of its area that has no metrics of its own.
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? Category { get; init; }
}
internal sealed record Category(string Name, string Area, int Weight);
internal sealed record BenchmarkTask(string Id, string Category, int Difficulty, int Weight,
    string Scenario, string Network, int[] Seeds, int WarmupSeconds, int DurationSeconds,
    int Repetitions, int TimeoutSeconds, string[] DependsOn, string[] Activity, bool Quick)
{
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public int RecoverySeconds { get; init; }
}

internal sealed record Studies(BenchmarkTask[] Diagnostics, Dictionary<string, string[]> Groups);

internal sealed record Suite(int Schema, string Version, bool Released, Hardware Hardware,
    Dictionary<string, int> Areas, int[] DifficultyWeights, Category[] Categories,
    Metric[] Metrics, BenchmarkTask[] Tasks)
{
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public Studies? Studies { get; init; }

    internal string AreaOf(BenchmarkTask task) => Categories.Single(c => c.Name == task.Category).Area;

    internal Metric[] MetricsFor(Category category)
    {
        Metric[] own = [.. Metrics.Where(m => m.Category == category.Name)];
        return own.Length != 0 ? own : [.. Metrics.Where(m => m.Category == null && (m.Area ?? "server") == category.Area)];
    }

    internal Metric[] MetricsFor(BenchmarkTask task) => MetricsFor(Categories.Single(c => c.Name == task.Category));
}

internal sealed record Workload(int Bots, string Profile, int BurstAccounts, string ScenarioHash, string? NetworkHash)
{
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public bool WorkerOnly { get; init; }

    // The synthetic Shards that share the players, when no worker runs.
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public int Shards { get; init; }

    // The Mobs a client must show.
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public int Mobs { get; init; }
}
internal sealed record ResolvedSuite(Suite Definition, string BoundaryHash, Dictionary<string, Workload> Workloads)
{
    // The cases, budgets and limits of the live tasks, when the suite has any.
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? Live { get; init; }

    // The limits of the tasks with synthetic Shards, when the suite has any.
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? ShardsBoundaryHash { get; init; }

    internal static ResolvedSuite Load(string root, string version, string? suiteDirectory = null)
    {
        string path = Path.Combine(suiteDirectory ?? Path.Combine(root, "tools", "benchmarks", "suites"),
            Files.Id(version), "manifest.json");
        var suite = Files.Read<Suite>(path);
        Require(suite.Version == version, "Suite version must match its directory.");
        var resolved = Resolve(root, suite, suiteDirectory);
        SuiteLock.Verify(Path.GetDirectoryName(path)!, resolved);
        return resolved;
    }

    internal static ResolvedSuite Resolve(string root, Suite suite, string? suiteDirectory = null)
    {
        Require(suite.Schema == 1, "Unsupported manifest schema.");
        Files.Id(suite.Version);
        var hardware = suite.Hardware;
        Files.Id(hardware.Id);
        string[] roles = suite.Areas.ContainsKey("client") ? ["server", "generator", "client"] : ["server", "generator"];
        Require(hardware.MinimumCores > 0 && hardware.MinimumMemoryGiB > 0 && hardware.Roles.SequenceEqual(roles),
            $"Expected a local profile for {string.Join(", ", roles)}.");
        CheckWeights(suite.Areas.Values, "areas");
        Require(suite.Areas.Keys.All(a => a is "server" or "client" or "end-to-end"), "Unknown area.");
        if (suite.Released)
        {
            Require(suite.Areas.Count == 3 && suite.Areas["server"] == 35 && suite.Areas["client"] == 25 &&
                suite.Areas["end-to-end"] == 40, "A release needs all three benchmark areas.");
        }

        Require(suite.DifficultyWeights.Length == 6, "Expected six levels.");
        CheckWeights(suite.DifficultyWeights, "difficulties");
        var categories = new Dictionary<string, Category>();
        foreach (var category in suite.Categories)
        {
            Require(category != null && categories.TryAdd(Files.Id(category.Name), category) &&
                suite.Areas.ContainsKey(category.Area), "Duplicate category or missing area.");
        }
        foreach (var area in suite.Areas.Keys)
        {
            CheckWeights(suite.Categories.Where(c => c.Area == area).Select(c => c.Weight), area);
        }

        string boundary = Path.Combine(root, StressLoadPlanRequest.DefaultQualityBoundaryPath);
        var rules = StressQualityBoundary.Load(boundary).Rules.ToDictionary(r => r.Rule);
        var metrics = new HashSet<string>();
        foreach (var metric in suite.Metrics)
        {
            Require(metric != null && metrics.Add(metric.Name) && suite.Areas.ContainsKey(metric.Area ?? "server") &&
                (metric.Category == null || categories.TryGetValue(metric.Category, out var owner) && owner.Area == (metric.Area ?? "server")) &&
                (metric.Area == "client" ? ClientEvidence.Metrics.GetValueOrDefault(metric.Name) == metric.Unit && metric.LowerIsBetter
                : metric.Area == LiveEvidence.Area ? LiveEvidence.Metrics.GetValueOrDefault(metric.Name) == metric.Unit && metric.LowerIsBetter
                : LoadEvidence.BurstMetrics.TryGetValue(metric.Name, out string? unit)
                    || ShardsEvidence.Metrics.TryGetValue(metric.Name, out unit)
                    ? metric.Category != null && unit == metric.Unit && metric.LowerIsBetter
                : rules.TryGetValue(metric.Name, out var rule) &&
                metric.Unit == rule.Unit && !StressQualityBoundary.ValidityRules.Contains(metric.Name) &&
                metric.LowerIsBetter == (StressQualityBoundary.KnownRules[metric.Name].Kind == StressRuleKind.Maximum)),
                "Unknown or duplicate metric, validity metric or wrong unit.");
            Require(metric!.Curve.Length >= 2 && metric.Curve.All(p => p != null && p.Value >= 0 &&
                p.Points is >= 0 and <= 100) && metric.Limit >= 0, $"Invalid points in {metric.Name}.");
            int direction = metric.LowerIsBetter ? -1 : 1;
            Require(metric.Curve[^1].Points - metric.Curve[0].Points == direction * 100 &&
                metric.Curve.Zip(metric.Curve.Skip(1)).All(pair => pair.First.Value < pair.Second.Value &&
                    (pair.Second.Points - pair.First.Points) * direction >= 0), $"Invalid curve for {metric.Name}.");
            // So a task that passes scores at least this, and one that fails at most this.
            Require(Scoring.Points(metric, metric.Limit) == Scoring.PassPoints,
                $"The curve of {metric.Name} must give {Scoring.PassPoints} points at its limit.");
        }
        foreach (var category in suite.Categories)
        {
            CheckWeights(suite.MetricsFor(category).Select(m => m.Weight), category.Name + " metrics");
        }

        var live = suite.Areas.ContainsKey(LiveEvidence.Area) ? LiveSuite.Read(root, suite.Version, suiteDirectory) : null;
        var workloads = new Dictionary<string, Workload>();
        var levels = new long[6];
        var all = suite.Tasks.Concat(suite.Studies?.Diagnostics ?? []).ToArray();
        foreach (var task in all)
        {
            bool diagnostic = workloads.Count >= suite.Tasks.Length;
            Require(task != null && task.Id is not ("quick" or "standard" or "full") &&
                !Regex.IsMatch(task.Id, @"\A(study|category|area)\.") &&
                Regex.IsMatch(task.Id, @"\A[a-z][a-z0-9.-]{0,95}\z") &&
                !workloads.ContainsKey(task.Id), "Invalid or duplicate task ID.");
            Require(categories.ContainsKey(task!.Category) && task.Difficulty is >= 1 and <= 6 &&
                (diagnostic ? task.Weight == 0 && !task.Quick : task.Weight is > 0 and <= 100),
                $"Unknown category, difficulty or weight for {task.Id}.");
            Require(task.DependsOn.Distinct().Count() == task.DependsOn.Length &&
                task.DependsOn.All(workloads.ContainsKey), $"{task.Id} needs an earlier, distinct dependency.");
            Require(task.Seeds.Length > 0 && task.Seeds.All(s => s > 0) &&
                task.Seeds.Distinct().Count() == task.Seeds.Length && task.Repetitions is >= 1 and <= 100 &&
                task.WarmupSeconds is >= 0 and <= 3600 && task.DurationSeconds is > 0 and <= 86400 &&
                task.RecoverySeconds is 0 or >= 30 and <= 600 &&
                task.TimeoutSeconds > task.WarmupSeconds + task.DurationSeconds + task.RecoverySeconds && task.TimeoutSeconds <= 172800,
                $"Invalid seeds or timings for {task.Id}.");
            var category = categories[task.Category];
            Require(suite.MetricsFor(task).All(m => !LoadEvidence.BurstMetrics.ContainsKey(m.Name)) || task.Activity.Contains("burst"),
                $"{task.Id} has no burst to measure.");
            levels[task.Difficulty - 1] += task.Weight * category.Weight * suite.Areas[category.Area];
            workloads.Add(task.Id, category.Area switch
            {
                "client" => ResolveClient(root, task),
                LiveEvidence.Area => ResolveLive(root, live!, task),
                _ => ResolveWorkload(root, task)
            });
            // Synthetic Shards have no worker to measure, and nothing else measures their calls.
            Require(suite.MetricsFor(task).All(m => ShardsEvidence.Metrics.ContainsKey(m.Name) == workloads[task.Id].Shards > 0),
                $"{task.Id} does not measure the metrics of its category.");
        }
        if (suite.Studies is { } studies)
        {
            foreach (var (group, ids) in studies.Groups)
            {
                Files.Id(group);
                Require(ids.Length > 0 && ids.Distinct().Count() == ids.Length && ids.All(workloads.ContainsKey),
                    $"Invalid study {group}.");
            }
        }
        foreach (var category in categories.Keys)
        {
            CheckWeights(suite.Tasks.Where(t => t.Category == category).Select(t => t.Weight), category);
        }
        Require(levels.SequenceEqual(suite.DifficultyWeights.Select(w => w * 10000L)), "Difficulty shares do not match.");
        return new(suite, Files.Hash(boundary), workloads)
        {
            Live = live == null ? null : Integrated.Configuration(root, live),
            ShardsBoundaryHash = workloads.Values.Any(w => w.Shards > 0) ? Files.Hash(Path.Combine(root, ShardsLoadPlan.QualityBoundaryPath)) : null
        };
    }

    // The connection ceiling of the worker's checked-in settings.
    internal const int MaximumPlayers = 2000;

    private static Workload ResolveWorkload(string root, BenchmarkTask task)
    {
        string scenarioPath = Path.Combine(root, "tools", "load", "scenarios", Files.Id(task.Scenario) + ".json");
        var scenario = StressLoadScenario.Load(scenarioPath);
        var plan = StressLoadPlan.Create(scenario, new("artifacts/benchmarks/validation",
            StressLoadPlanRequest.DefaultQualityBoundaryPath, DurationSeconds: task.DurationSeconds,
            Network: Files.Id(task.Network)), root);
        int bots = scenario.Generator["bots"];
        int shards = scenario.Shards?.Shards ?? 0;
        Require(shards == 0 || task.RecoverySeconds == 0, $"{task.Id} has no worker that could recover.");
        Require(bots >= 1 && bots <= MaximumPlayers * Math.Max(1, shards) && (plan.NeedsGameService ||
            task.Weight == 0 && plan.Workload == "chat" && task.RecoverySeconds == 0 && task.WarmupSeconds == 0),
            "Expected a full-stack load or isolated chat within the connection ceiling.");
        int burst = BurstAccounts(scenario);
        Require(task.Activity.Order().SequenceEqual(RequiredActivity(scenario, plan, task.Weight).Order()), $"Wrong activity for {task.Id}.");
        // The resolved scenario includes the inherited generator, playing fields and World variant.
        return new(bots, plan.Workload, burst, Files.Fingerprint(scenario with { SourcePath = null }),
            plan.NetworkProfilePath == null ? null : Files.Hash(plan.NetworkProfilePath))
        { WorkerOnly = !plan.NeedsGameService, Shards = shards };
    }

    // The work that a delivered load must show.
    private static List<string> RequiredActivity(StressLoadScenario scenario, StressLoadPlan plan, int weight)
    {
        List<string> required = ["joined", "completed"];
        if (scenario.Shards != null)
        {
            required.AddRange(["itemMoves", "leaseRenewals"]);
        }
        else if (scenario.Playing is { } playing)
        {
            if (playing.FocusFire)
            {
                required.AddRange(["strike", "equip", "volley", "kills"]);
            }
            else if (playing.RoleShares.GetValueOrDefault(PlayingRole.Fighter) > 0)
            {
                required.AddRange(["strike", "mend"]);
            }
            if (playing.RoleShares.GetValueOrDefault(PlayingRole.Walker) > 0)
            {
                required.Add("steps");
            }
            if (playing.RoleShares.GetValueOrDefault(PlayingRole.Gatherer) > 0)
            {
                required.Add("yields");
            }
            if (playing.RoleShares.GetValueOrDefault(PlayingRole.Trader) > 0)
            {
                required.Add("sales");
            }
            if (playing.Churn != null)
            {
                required.AddRange(["leaves", "rejoinsBody", "rejoinsSaved"]);
            }
            if (scenario.Outage != null)
            {
                required.Add("recovery");
            }
        }
        else if (plan.Workload == "chat")
        {
            required.AddRange(["chat", "deliveries"]);
        }
        else if (plan.Workload == "mixed-gameplay" && weight == 0)
        {
            required.AddRange(["inventory", "deposits", "loot"]);
        }
        else
        {
            required.Add(BurstAccounts(scenario) > 0 ? "burst" : "operations");
        }
        return required;
    }

    private static int BurstAccounts(StressLoadScenario scenario) =>
        scenario.Generator.GetValueOrDefault("login-burst-accounts") + scenario.Generator.GetValueOrDefault("logout-burst-accounts");

    // Two release clients play among the bots of a live case, which the scenario of the task names.
    private static Workload ResolveLive(string root, LiveSuite live, BenchmarkTask task)
    {
        Require(live.Cases.TryGetValue(task.Scenario, out var trial) && live.Profiles.ContainsKey(task.Network) &&
            task.DurationSeconds == trial.Seconds && trial.Seconds >= LiveEvidence.MinimumSeconds && task.Seeds.SequenceEqual([Integrated.Seed]) &&
            task.WarmupSeconds == 0 && task.RecoverySeconds == 0,
            $"{task.Id} needs a live case of at least {LiveEvidence.MinimumSeconds} seconds with its duration and seed, and a known network profile.");
        var scenario = StressLoadScenario.Load(Path.Combine(root, "tools", "load", "scenarios", trial!.Scenario + ".json"));
        var plan = StressLoadPlan.Create(scenario, new("artifacts/benchmarks/validation", StressLoadPlanRequest.DefaultQualityBoundaryPath,
            trial.Bots, trial.Seconds, Network: task.Network), root);
        Require(task.Activity.Order().SequenceEqual(RequiredActivity(scenario, plan, task.Weight).Order()), $"Wrong activity for {task.Id}.");
        return new(trial.Bots, plan.Workload, 0, Files.Fingerprint(scenario with { SourcePath = null }),
            plan.NetworkProfilePath == null ? null : Files.Hash(plan.NetworkProfilePath));
    }

    // A real client joins the bots of a scenario beside the server scenarios. The World decides what it plays.
    private static Workload ResolveClient(string root, BenchmarkTask task)
    {
        Require(task.Scenario.StartsWith("client-", StringComparison.Ordinal) && task.Network == "none" &&
            task.WarmupSeconds == 0 && task.RecoverySeconds == 0,
            $"{task.Id} needs a client scenario without a network profile, warmup or recovery.");
        var scenario = StressLoadScenario.Load(Path.Combine(root, "tools", "load", Files.Id(task.Scenario) + ".json"));
        _ = StressLoadPlan.Create(scenario, new("artifacts/benchmarks/validation",
            StressLoadPlanRequest.DefaultQualityBoundaryPath, DurationSeconds: task.DurationSeconds), root);
        bool route = (scenario.WorldId, scenario.ShardId) == ("development-world-2", "local-shard-1");
        int bots = scenario.Generator["bots"];
        // The client itself and the slots that GameService keeps free of these bots.
        const int Reserved = 9;
        Require(bots is >= 1 and <= MaximumPlayers - Reserved && scenario.Mode == StressRunMode.FullStack && scenario.Network == null &&
            scenario.Workload == StressWorkloadProfile.Lifecycle &&
            (route || (scenario.WorldId, scenario.ShardId) == ("development-world-1", "local-shard-2")),
            $"{task.Id} needs the stress arena or the town route and at most {MaximumPlayers - Reserved} bots.");
        int mobs = scenario.WorldVariant?.Areas.Sum(a => a.Count) ?? 0;
        List<string> required = ["shown"];
        if (mobs > 0)
        {
            required.Add("mobs");
        }
        if (route)
        {
            required.AddRange(["effects", "replays"]);
        }
        Require(task.Activity.Order().SequenceEqual(required.Order()), $"Wrong activity for {task.Id}.");
        return new(bots, route ? ClientEvidence.Route : ClientEvidence.Standing, 0,
            Files.Fingerprint(scenario with { SourcePath = null }), null)
        { Mobs = mobs };
    }

    private static void CheckWeights(IEnumerable<int> weights, string group)
    {
        int[] values = weights.ToArray();
        Require(values.All(n => n is > 0 and <= 100) && values.Sum() == 100, $"Weights for {group} must total 100.");
    }

    private static void Require(bool condition, string message)
    {
        if (!condition)
        {
            throw new InvalidDataException(message);
        }
    }
}
