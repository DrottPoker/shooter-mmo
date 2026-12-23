using System.Globalization;

namespace Mmorpg.Tools.StackStressGenerator;

// The rules of the game-service mode, a set of its own: no worker runs, so nothing that a worker
// measures has a rule here, and the other modes' boundary file keeps naming every rule of theirs.
public static class ShardsQualityRules
{
    public const string UnexpectedCallFailures = "unexpected_call_failures";
    public const string LostSessionLeases = "lost_session_leases";
    public const string SendLateness = "generator_send_lateness_p99_ms";

    public static readonly IReadOnlyDictionary<string, (string Unit, StressRuleKind Kind)> KnownRules =
        new Dictionary<string, (string Unit, StressRuleKind Kind)>(StringComparer.Ordinal)
        {
            [UnexpectedCallFailures] = ("count", StressRuleKind.Maximum),
            [LostSessionLeases] = ("count", StressRuleKind.Maximum),
            ["deadlocks"] = StressQualityBoundary.KnownRules["deadlocks"],
            ["item_invariant_violations"] = StressQualityBoundary.KnownRules["item_invariant_violations"],
            ["service_log_errors"] = StressQualityBoundary.KnownRules["service_log_errors"],
            [SendLateness] = ("ms", StressRuleKind.Maximum)
        };

    // Null for a rule that the other modes share.
    internal static StressQualityBoundary.Measurement? Measure(string rule, ShardsRunSummary? shards)
    {
        if (rule is not (UnexpectedCallFailures or LostSessionLeases or SendLateness))
        {
            return null;
        }

        if (shards is null)
        {
            return StressQualityBoundary.Measurement.Missing("the report has no calls of synthetic Shards.");
        }

        return rule switch
        {
            UnexpectedCallFailures => MeasureFailures(shards),
            LostSessionLeases => StressQualityBoundary.Measurement.Of(
                shards.LostLeases,
                string.Create(CultureInfo.InvariantCulture, $"of {shards.JoinedPlayers} joined sessions; {shards.LeasesRefused} ended by a heartbeat or comparison answer, {shards.LeasesNotRenewed} not renewed in PostgreSQL when the steady interval ended")),
            _ => MeasureLateness(shards)
        };
    }

    private static StressQualityBoundary.Measurement MeasureFailures(ShardsRunSummary shards)
    {
        var failed = shards.Calls.Where(call => call.Value.Failures > 0).ToArray();
        return StressQualityBoundary.Measurement.Of(
            failed.Sum(call => call.Value.Failures),
            failed.Length == 0
                ? string.Create(CultureInfo.InvariantCulture, $"{shards.Calls.Values.Sum(call => call.Calls)} calls of the whole run")
                : string.Join(
                    ", ",
                    failed.Select(call => $"{call.Key} {string.Join(" ", call.Value.FailureCodes.Select(code => $"{code.Key} {code.Value}"))}")));
    }

    // A call that was never sent has no lateness to put among the others: the generator did not
    // offer the planned load, so the run measured something else.
    private static StressQualityBoundary.Measurement MeasureLateness(ShardsRunSummary shards)
    {
        // GameService let nobody in, so nothing was due. The run failed; the generator did not.
        if (shards.JoinedPlayers == 0 && shards.NeverSentCalls == 0)
        {
            return StressQualityBoundary.Measurement.Skip("no player joined, so there was no steady interval");
        }

        if (shards.NeverSentCalls > 0)
        {
            return StressQualityBoundary.Measurement.Missing(string.Create(
                CultureInfo.InvariantCulture,
                $"the generator fell behind and never sent {shards.NeverSentCalls} calls that were due."));
        }

        return shards.SendLateness is { } lateness
            ? StressQualityBoundary.Measurement.Of(
                lateness.P99Ms,
                string.Create(CultureInfo.InvariantCulture, $"{lateness.Samples} calls due in the steady interval, worst {lateness.MaximumMs:0.0} ms"))
            : StressQualityBoundary.Measurement.Missing("no call was due in the steady interval.");
    }
}
