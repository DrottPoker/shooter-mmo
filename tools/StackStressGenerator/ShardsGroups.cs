using System.Globalization;
using System.Text.Json.Serialization;

namespace Mmorpg.Tools.StackStressGenerator;

// What one Shard Group did in a game-service run, and what that cost its GameService and its
// PostgreSQL server in the steady interval. A run with one group has one, so a run with two compares
// with it.
public sealed record ShardsGroupSummary(
    string GroupId,
    int Shards,
    // The calls that this group's GameService did the work of. A join ticket counts for the group of
    // the Shard, and a move for the group that takes the player.
    IReadOnlyDictionary<string, ShardsCallSummary> Calls,
    StressProcessSummary? GameServiceProcess,
    double? GameServiceSteadyCpuSeconds,
    ShardsServerCost? PostgresSteadyCost)
{
    // The group's own database over the whole run. Null for the first group, whose database the
    // report's own postgres describes.
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public StressPostgresSummary? Postgres { get; init; }

    public long SteadyCalls => ShardsRunSummary.CountSteadyCalls(Calls);

    // Null when the processor time is unknown, never zero.
    public double? GameServiceCpuSecondsPerThousandCalls => SteadyCalls == 0
        ? null
        : GameServiceSteadyCpuSeconds / SteadyCalls * 1_000d;

    public double? PostgresCpuSecondsPerThousandCalls => SteadyCalls == 0
        ? null
        : PostgresSteadyCost?.CpuSeconds / SteadyCalls * 1_000d;

    public double? WalBytesPerCall => SteadyCalls == 0 ? null : PostgresSteadyCost?.WalBytes / (double)SteadyCalls;

    internal void Write(TextWriter output)
    {
        output.WriteLine(string.Create(
            CultureInfo.InvariantCulture,
            $"Shard Group {GroupId}: {SteadyCalls} calls in the steady interval on {Shards} Shards; GameService {Seconds(GameServiceSteadyCpuSeconds)} of processor time, {Seconds(GameServiceCpuSecondsPerThousandCalls)} per 1,000 calls, {(GameServiceProcess is { } process ? $"{process.MaximumWorkingSetBytes / 1024d / 1024d:0} MiB at most" : "memory unknown")}."));
        output.WriteLine(PostgresSteadyCost is { } cost
            ? string.Create(
                CultureInfo.InvariantCulture,
                $"  PostgreSQL {Seconds(cost.CpuSeconds)} of processor time, {Seconds(PostgresCpuSecondsPerThousandCalls)} per 1,000 calls, {cost.Transactions} transactions, {cost.WalBytes / 1024d / 1024d:0.0} MiB of WAL{(WalBytesPerCall is { } bytes ? $", {bytes:0} bytes per call" : string.Empty)}.")
            : "  PostgreSQL was not measured.");
        foreach (var kind in new[] { ShardsCallKind.ItemMove, ShardsCallKind.MobLootGrant })
        {
            if (Calls.TryGetValue(kind, out var call) && call.Latency is { } latency)
            {
                output.WriteLine(string.Create(
                    CultureInfo.InvariantCulture,
                    $"  {kind}: p50 {latency.P50Ms:0.0} ms, p95 {latency.P95Ms:0.0} ms, p99 {latency.P99Ms:0.0} ms over {call.SteadyCalls} calls."));
            }
        }
    }

    private static string Seconds(double? value)
    {
        return value is { } seconds ? string.Create(CultureInfo.InvariantCulture, $"{seconds:0.000} s") : "an unknown time";
    }
}

// What a PostgreSQL server did between two readings. WAL and processor time are the whole server's,
// so the first group's hold DirectoryService's database too; the transactions are the group's own.
public sealed record ShardsServerCost(double Seconds, long Transactions, long WalBytes, double? CpuSeconds);

// One reading of a server's running totals.
internal sealed record ShardsServerReading(DateTime TakenAt, long Transactions, long WalBytes, double? CpuSeconds)
{
    public ShardsServerCost Since(ShardsServerReading before)
    {
        return new ShardsServerCost(
            (TakenAt - before.TakenAt).TotalSeconds,
            Transactions - before.Transactions,
            WalBytes - before.WalBytes,
            CpuSeconds - before.CpuSeconds);
    }
}

// What the databases held after everybody left a run with two groups.
public sealed record ShardsGroupHoldings(
    IReadOnlyCollection<Guid> Characters,
    IReadOnlyList<ShardsHeldItem> Items,
    long Gold);

public sealed record ShardsHeldItem(Guid Id, string DefinitionId, long Quantity);

// The end state of a run with two groups, against what the players were given. A number that could not
// be found is null, and its note says why.
public sealed record ShardsGroupsCheck
{
    // The output of DirectoryService's opening-check --audit, which tools/Test-Load.ps1 runs once the
    // generator ended.
    public const string OpeningCheckLogFile = "opening-check.log";

    private const string NothingFound = "The audit found nothing.";
    private const string FindingsPrefix = "Findings:";

    // The moves that had not ended, or whose source did not know it, when the wait for them ended.
    public int? UnfinishedMoves { get; init; }

    public string? MovesNote { get; init; }

    // Characters that do not live in exactly the one group that the directory names.
    public int? MisplacedCharacters { get; init; }

    public string? CharactersNote { get; init; }

    // The pieces too many or too few over both databases, and the items that both hold.
    public long? ItemDifference { get; init; }

    public string? ItemsNote { get; init; }

    public long? GoldDifference { get; init; }

    public string? GoldNote { get; init; }

    public int? OpeningCheckFindings { get; init; }

    public string? OpeningCheckNote { get; init; }

    // Without its opening check, which the judge reads.
    [JsonIgnore]
    public bool Holds => UnfinishedMoves == 0 && MisplacedCharacters == 0 && ItemDifference == 0 && GoldDifference == 0;

    public static ShardsGroupsCheck NotEvaluated(string why) => new()
    {
        MovesNote = why,
        CharactersNote = why,
        ItemsNote = why,
        GoldNote = why
    };

    // The homes are the directory's, by character. Items given is null when the outcome of a grant is
    // unknown, because then no sum can be right.
    public static ShardsGroupsCheck Create(
        (int Unfinished, long Finished) moves,
        IReadOnlyDictionary<Guid, string?> homes,
        IReadOnlyDictionary<string, ShardsGroupHoldings> groups,
        IReadOnlyDictionary<string, long>? itemsGiven,
        long goldGiven)
    {
        var living = groups
            .SelectMany(group => group.Value.Characters.Select(character => (character, group.Key)))
            .ToLookup(entry => entry.character, entry => entry.Key);
        var misplaced = homes.Count(home => living[home.Key].ToArray() is not [var only] || only != home.Value)
            + living.Count(character => !homes.ContainsKey(character.Key));
        var items = groups.Values.SelectMany(group => group.Items).ToArray();
        var gold = groups.Values.Sum(group => group.Gold);
        var check = new ShardsGroupsCheck
        {
            UnfinishedMoves = moves.Unfinished,
            MovesNote = string.Create(CultureInfo.InvariantCulture, $"{moves.Finished} finished moves between the groups"),
            MisplacedCharacters = misplaced,
            CharactersNote = string.Create(
                CultureInfo.InvariantCulture,
                $"{homes.Count} characters, {string.Join(" and ", groups.Select(group => $"{group.Value.Characters.Count} in {group.Key}"))}"),
            GoldDifference = Math.Abs(gold - goldGiven),
            GoldNote = string.Create(CultureInfo.InvariantCulture, $"{gold} of the {goldGiven} given")
        };
        if (itemsGiven is null)
        {
            return check with { ItemsNote = "the outcome of a kit or a loot grant is unknown, so the sum that the players should hold is too" };
        }

        var held = items
            .GroupBy(item => item.DefinitionId, StringComparer.Ordinal)
            .ToDictionary(definition => definition.Key, definition => definition.Sum(item => item.Quantity), StringComparer.Ordinal);
        var twice = items.Length - items.Select(item => item.Id).Distinct().Count();
        var difference = held.Keys.Union(itemsGiven.Keys)
            .Sum(definition => Math.Abs(held.GetValueOrDefault(definition) - itemsGiven.GetValueOrDefault(definition)));
        return check with
        {
            ItemDifference = difference + twice,
            ItemsNote = string.Create(
                CultureInfo.InvariantCulture,
                $"{string.Join(", ", itemsGiven.Select(given => $"{given.Key} {held.GetValueOrDefault(given.Key)}/{given.Value}"))}; {twice} item ids in both databases")
        };
    }

    // The audit's last line is its result; without one it did not finish.
    internal ShardsGroupsCheck WithOpeningCheck(string runFolder)
    {
        var path = Path.Combine(runFolder, OpeningCheckLogFile);
        if (!File.Exists(path))
        {
            return this with { OpeningCheckNote = $"{OpeningCheckLogFile} is missing" };
        }

        var result = File.ReadLines(path)
            .Select(line => line.Trim())
            .LastOrDefault(line => line == NothingFound || line.StartsWith(FindingsPrefix, StringComparison.Ordinal));
        if (result == NothingFound)
        {
            return this with { OpeningCheckFindings = 0, OpeningCheckNote = null };
        }

        return result is not null && int.TryParse(result[FindingsPrefix.Length..], NumberStyles.Integer, CultureInfo.InvariantCulture, out var findings)
            ? this with { OpeningCheckFindings = findings, OpeningCheckNote = $"{OpeningCheckLogFile} lists them" }
            : this with { OpeningCheckNote = $"{OpeningCheckLogFile} has no result, so the audit did not finish" };
    }
}
