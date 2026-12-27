using System.Globalization;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace Mmorpg.Tools.StackStressGenerator;

// What a player of the shards workload does, as rates of its own. MobLootGrantsPerMinute is the
// part of ItemOperationsPerMinute that grants a Mob's loot; the rest moves an item.
public sealed record ShardsPlayRates(
    double ItemOperationsPerMinute,
    double MobLootGrantsPerMinute,
    double ItemStateReadsPerMinute)
{
    public double ItemMovesPerMinute => ItemOperationsPerMinute - MobLootGrantsPerMinute;

    // How often a player leaves for a Shard of the other group, or null in a scenario without moves.
    // Left out when it is null, because a benchmark names its scenario by this text.
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public double? GroupMovesPerMinute { get; init; }
}

// The game-service mode's part of a load scenario: Shards synthetic Shards with PlayersPerShard
// players each, who join evenly over RampSeconds and then play at the rates of PerPlayer.
public sealed record ShardsScenario(int Shards, int PlayersPerShard, int RampSeconds, ShardsPlayRates PerPlayer)
{
    public const string Mode = "game-service";
    public const string Workload = "shards";
    public const int MaximumShards = 20;

    // The scenario that only proves that the mode with two groups works.
    public const string GroupsSmokeName = "groups-smoke";

    // A Shard whose players come and go keeps room for those who come.
    public const double MaximumFillWithMoves = 0.9;

    // The generator options that mean something without a worker and UDP bots. The player count
    // is the product of the scenario's own two numbers.
    public static readonly IReadOnlySet<string> GeneratorOptions = new HashSet<string>(StringComparer.Ordinal)
    {
        "duration-seconds",
        "worker-wait-seconds",
        "http-timeout-seconds",
        "http-concurrency",
        "report-interval-seconds",
        "seed"
    };

    public int Players => Shards * PlayersPerShard;

    // Whether the second half of the Shards belongs to a Shard Group of its own. Left out when it is
    // false, for the same reason as the moves.
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public bool HasSecondGroup { get; init; }

    [JsonIgnore]
    public int ShardGroups => HasSecondGroup ? 2 : 1;

    [JsonIgnore]
    public int ShardsPerGroup => Shards / ShardGroups;

    // The group of a Shard, both counted from 1.
    public int GroupOf(int shard) => ((shard - 1) / ShardsPerGroup) + 1;

    // It takes no gameServiceSettings: the run measures GameService with its own limits. Only the
    // time that both services keep their history can be shorter, so a run deletes as much as it writes.
    internal static StressLoadScenario ParseScenario(string name, JsonElement root, string source)
    {
        StrictJson.RequireOnly(
            root,
            source,
            $"a {Mode} scenario",
            "description",
            "mode",
            "workload",
            "worldId",
            "shards",
            "shardGroups",
            "playersPerShard",
            "rampSeconds",
            "perPlayer",
            "historySeconds",
            "generator");
        var workload = StrictJson.RequireString(root, "workload", source, "the scenario");
        if (workload != Workload)
        {
            throw new StressGeneratorOptionException(
                $"'{source}': {Mode} mode runs only the {Workload} workload, not '{workload}'.");
        }

        var shards = new ShardsScenario(
            RequireInt(root, "shards", 1, MaximumShards, source),
            RequireInt(root, "playersPerShard", 1, int.MaxValue / MaximumShards, source),
            RequireInt(root, "rampSeconds", 1, 3600, source),
            ParseRates(root, source))
        {
            HasSecondGroup = root.TryGetProperty("shardGroups", out _) && RequireInt(root, "shardGroups", 1, 2, source) == 2
        };
        RequireGroupsFit(shards, source);
        var generator = StressLoadScenario.ReadGenerator(root, source, GeneratorOptions, ["duration-seconds"]);
        generator["bots"] = shards.Players;
        var history = root.TryGetProperty("historySeconds", out _)
            ? HistorySettings(RequireInt(root, "historySeconds", 180, 3600, source))
            : [];
        return new StressLoadScenario(
            name,
            StrictJson.RequireString(root, "description", source, "the scenario"),
            StressRunMode.GameService,
            StressWorkloadProfile.Shards,
            ShardId(1),
            StrictJson.RequireString(root, "worldId", source, "the scenario"),
            generator,
            new Dictionary<string, string>(),
            history)
        {
            DirectoryServiceSettings = history
                .Where(setting => setting.Key is not ("Retention__ItemHistory" or "Retention__ItemResult"))
                .ToDictionary(StringComparer.Ordinal),
            Shards = shards
        };
    }

    private static Dictionary<string, string> HistorySettings(int seconds)
    {
        // The results of item operations go before the operations, so both kinds of deleting run.
        var window = TimeSpan.FromSeconds(seconds).ToString("c", CultureInfo.InvariantCulture);
        var result = TimeSpan.FromSeconds(Math.Max(180, seconds * 3 / 4)).ToString("c", CultureInfo.InvariantCulture);
        return new(StringComparer.Ordinal)
        {
            ["Retention__ItemHistory"] = window,
            ["Retention__ItemResult"] = result,
            ["Retention__SessionHistory"] = window,
            ["Retention__IntervalSeconds"] = "15"
        };
    }

    // The ids of the synthetic Shards and their workers, counted from 1.
    public static string ShardId(int number) => $"stress-shard-{number}";

    public static string WorkerId(int number) => $"stress-shard-worker-{number}";

    private static void RequireGroupsFit(ShardsScenario shards, string source)
    {
        if (shards.Shards % shards.ShardGroups != 0)
        {
            throw new StressGeneratorOptionException(
                $"'{source}': {shards.Shards} Shards do not divide evenly between two groups.");
        }

        if (shards.PerPlayer.GroupMovesPerMinute is not null && !shards.HasSecondGroup)
        {
            throw new StressGeneratorOptionException(
                $"'{source}': 'groupMovesPerMinute' needs 'shardGroups' 2, because a move goes to the other group.");
        }
    }

    private static ShardsPlayRates ParseRates(JsonElement root, string source)
    {
        const string what = "'perPlayer'";
        if (!root.TryGetProperty("perPlayer", out var element))
        {
            throw new StressGeneratorOptionException($"'{source}': the {Workload} workload needs a 'perPlayer' section.");
        }

        StrictJson.RequireObject(element, source, what);
        StrictJson.RequireOnly(
            element,
            source,
            what,
            "itemOperationsPerMinute",
            "mobLootGrantsPerMinute",
            "itemStateReadsPerMinute",
            "groupMovesPerMinute");
        var rates = new ShardsPlayRates(
            RequireRate(element, "itemOperationsPerMinute", source),
            RequireRate(element, "mobLootGrantsPerMinute", source),
            RequireRate(element, "itemStateReadsPerMinute", source))
        {
            GroupMovesPerMinute = element.TryGetProperty("groupMovesPerMinute", out _)
                ? RequireRate(element, "groupMovesPerMinute", source)
                : null
        };
        return rates.ItemMovesPerMinute > 0
            ? rates
            : throw new StressGeneratorOptionException(
                $"'{source}': 'mobLootGrantsPerMinute' is a part of 'itemOperationsPerMinute' and must be below it.");
    }

    private static int RequireInt(JsonElement element, string name, int minimum, int maximum, string source)
    {
        return element.TryGetProperty(name, out var value)
            && value.ValueKind == JsonValueKind.Number
            && value.TryGetInt32(out var number)
            && number >= minimum
            && number <= maximum
                ? number
                : throw new StressGeneratorOptionException(
                    $"'{source}': '{name}' must be an integer between {minimum} and {maximum}.");
    }

    // Every kind of call is part of the load, so none may be turned off.
    private static double RequireRate(JsonElement element, string name, string source)
    {
        return element.TryGetProperty(name, out var value)
            && value.ValueKind == JsonValueKind.Number
            && value.GetDouble() is > 0 and <= 3600 and var rate
                ? rate
                : throw new StressGeneratorOptionException(
                    $"'{source}': '{name}' must be a number above 0 and at most 3600.");
    }
}
