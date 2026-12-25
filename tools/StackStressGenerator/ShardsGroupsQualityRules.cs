using System.Globalization;

namespace Mmorpg.Tools.StackStressGenerator;

// The rules that a game-service run with two Shard Groups adds to those of ShardsQualityRules. They
// have a boundary file of their own, because a benchmark holds the file of the others as it is.
public static class ShardsGroupsQualityRules
{
    public const string GroupMove = "group_move_p99_ms";
    public const string UnfinishedMoves = "unfinished_character_moves";
    public const string MisplacedCharacters = "misplaced_characters";
    public const string ItemDifference = "group_item_difference";
    public const string GoldDifference = "group_gold_difference";
    public const string OpeningCheckFindings = "opening_check_findings";

    // Below this many moves the p99 is one of the slowest few.
    public const int EnoughMoves = 100;

    public static readonly IReadOnlyDictionary<string, (string Unit, StressRuleKind Kind)> KnownRules =
        new Dictionary<string, (string Unit, StressRuleKind Kind)>(StringComparer.Ordinal)
        {
            [GroupMove] = ("ms", StressRuleKind.Maximum),
            [UnfinishedMoves] = ("count", StressRuleKind.Maximum),
            [MisplacedCharacters] = ("count", StressRuleKind.Maximum),
            [ItemDifference] = ("count", StressRuleKind.Maximum),
            [GoldDifference] = ("count", StressRuleKind.Maximum),
            [OpeningCheckFindings] = ("count", StressRuleKind.Maximum)
        };

    internal static StressQualityBoundary.Measurement Measure(string rule, StressRunReport report)
    {
        if (report.Shards is not { } shards)
        {
            return StressQualityBoundary.Measurement.Missing("the report has no calls of synthetic Shards.");
        }

        if (rule == GroupMove)
        {
            return MeasureMoves(shards);
        }

        var check = shards.GroupsCheck ?? ShardsGroupsCheck.NotEvaluated("the end of the run was not checked");
        return rule switch
        {
            UnfinishedMoves => Of(check.UnfinishedMoves, check.MovesNote),
            MisplacedCharacters => Of(check.MisplacedCharacters, check.CharactersNote),
            ItemDifference => Of(check.ItemDifference, check.ItemsNote),
            GoldDifference => Of(check.GoldDifference, check.GoldNote),
            OpeningCheckFindings => report.ServiceLogs is null
                ? StressQualityBoundary.Measurement.Skip("the opening check runs after the generator and is judged by StackStressGenerator judge, which tools/Test-Load.ps1 runs")
                : Of(check.OpeningCheckFindings, check.OpeningCheckNote),
            _ => throw new InvalidOperationException($"The rule '{rule}' has no measurement.")
        };

        static StressQualityBoundary.Measurement Of(long? value, string? note)
        {
            return value is { } measured
                ? StressQualityBoundary.Measurement.Of(measured, note)
                : StressQualityBoundary.Measurement.Missing((note ?? "it was not checked") + ".");
        }
    }

    private static StressQualityBoundary.Measurement MeasureMoves(ShardsRunSummary shards)
    {
        if (shards.PerPlayer.GroupMovesPerMinute is null)
        {
            return StressQualityBoundary.Measurement.Skip("nobody moves between the groups in this scenario");
        }

        if (!shards.Calls.TryGetValue(ShardsCallKind.GroupMove, out var moves) || moves.Latency is not { } latency)
        {
            return StressQualityBoundary.Measurement.Missing("no move was due in the steady interval.");
        }

        var measured = string.Create(
            CultureInfo.InvariantCulture,
            $"{moves.SteadyCalls} moves due in the steady interval, p50 {latency.P50Ms:0.0} ms, p95 {latency.P95Ms:0.0} ms, worst {latency.MaximumMs:0.0} ms");
        if (shards.IsSmoke)
        {
            // Its p99 is its slowest move, which one hiccup of the computer decides.
            return StressQualityBoundary.Measurement.Skip($"the smoke proves that moves work, not how fast they are; {measured}");
        }

        return StressQualityBoundary.Measurement.Of(
            latency.P99Ms,
            moves.SteadyCalls < EnoughMoves
                ? string.Create(CultureInfo.InvariantCulture, $"{measured}; fewer than {EnoughMoves} moves, so the p99 is only one of the slowest few")
                : measured);
    }
}
