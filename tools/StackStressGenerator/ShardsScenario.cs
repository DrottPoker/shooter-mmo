using System.Text.Json;

namespace Mmorpg.Tools.StackStressGenerator;

// What a player of the shards workload does, as rates of its own. MobLootGrantsPerMinute is the
// part of ItemOperationsPerMinute that grants a Mob's loot; the rest moves an item.
public sealed record ShardsPlayRates(
    double SessionCheckIntervalSeconds,
    double ItemOperationsPerMinute,
    double MobLootGrantsPerMinute,
    double ItemStateReadsPerMinute)
{
    public double ItemMovesPerMinute => ItemOperationsPerMinute - MobLootGrantsPerMinute;
}

// The game-service mode's part of a load scenario: Shards synthetic Shards with PlayersPerShard
// players each, who join evenly over RampSeconds and then play at the rates of PerPlayer.
public sealed record ShardsScenario(int Shards, int PlayersPerShard, int RampSeconds, ShardsPlayRates PerPlayer)
{
    public const string Mode = "game-service";
    public const string Workload = "shards";
    public const int MaximumShards = 10;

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

    // It takes no gameServiceSettings: the run measures GameService with its own limits.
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
            "playersPerShard",
            "rampSeconds",
            "perPlayer",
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
            ParseRates(root, source));
        var generator = StressLoadScenario.ReadGenerator(root, source, GeneratorOptions, ["duration-seconds"]);
        generator["bots"] = shards.Players;
        return new StressLoadScenario(
            name,
            StrictJson.RequireString(root, "description", source, "the scenario"),
            StressRunMode.GameService,
            StressWorkloadProfile.Shards,
            ShardId(1),
            StrictJson.RequireString(root, "worldId", source, "the scenario"),
            generator,
            new Dictionary<string, string>(),
            new Dictionary<string, string>())
        {
            Shards = shards
        };
    }

    // The ids of the synthetic Shards and their workers, counted from 1.
    public static string ShardId(int number) => $"stress-shard-{number}";

    public static string WorkerId(int number) => $"stress-shard-worker-{number}";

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
            "sessionCheckIntervalSeconds",
            "itemOperationsPerMinute",
            "mobLootGrantsPerMinute",
            "itemStateReadsPerMinute");
        var rates = new ShardsPlayRates(
            RequireRate(element, "sessionCheckIntervalSeconds", source),
            RequireRate(element, "itemOperationsPerMinute", source),
            RequireRate(element, "mobLootGrantsPerMinute", source),
            RequireRate(element, "itemStateReadsPerMinute", source));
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
