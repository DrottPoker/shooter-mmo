using System.Text.Json;
using Mmorpg.Tools.StackStressGenerator;

namespace Mmorpg.Tools.Benchmark;

// The evidence of a run whose synthetic Shards load GameService without a worker.
internal static class ShardsEvidence
{
    // How long GameService took to answer, from when each call was due.
    internal static readonly IReadOnlyDictionary<string, string> Metrics = new Dictionary<string, string>
    {
        ["item_move_p95_ms"] = "ms",
        ["item_move_p99_ms"] = "ms",
        ["registry_heartbeat_p95_ms"] = "ms"
    };

    internal static bool Is(JsonElement summary) =>
        summary.TryGetProperty("mode", out var mode) && mode.GetString() == ShardsScenario.Mode;

    // False when a player never joined. The others then met a lighter load than the task's, so their
    // response times would make turning players away look faster than serving them all.
    internal static bool Collect(JsonElement report, Workload workload, Dictionary<string, decimal> values,
        Dictionary<string, int> activity)
    {
        var shards = report.GetProperty("shards");
        var calls = shards.GetProperty("calls");
        activity["itemMoves"] = Successes(calls, ShardsCallKind.ItemMove);
        activity["leaseRenewals"] = Successes(calls, ShardsCallKind.RegistryHeartbeat);
        foreach (var call in calls.EnumerateObject())
        {
            if (call.Value.GetProperty("latency") is { ValueKind: JsonValueKind.Object } latency)
            {
                values["detail.callP95Ms." + call.Name] = latency.GetProperty("p95Ms").GetDecimal();
                values["detail.callP99Ms." + call.Name] = latency.GetProperty("p99Ms").GetDecimal();
            }
        }
        double seconds = report.GetProperty("configuration").GetProperty("steadyDurationSeconds").GetDouble();
        values["detail.callsPerSecond"] = (decimal)(calls.EnumerateObject().Sum(c => c.Value.GetProperty("steadyCalls").GetInt64()) / seconds);
        foreach (string process in new[] { "gameService", "directoryService", "generator" })
        {
            if (report.TryGetProperty(process + "Process", out var usage) && usage.ValueKind == JsonValueKind.Object)
            {
                values[$"detail.{process}.cpuCores"] = usage.GetProperty("averageSingleCoreCpuPercent").GetDecimal() / 100;
            }
        }
        ServerMeasurements.CopyDatabase(values, report);
        if (report.TryGetProperty("postgres", out var database) && database.ValueKind == JsonValueKind.Object)
        {
            ServerMeasurements.Copy(values, database, "db.", "maximumConnections", "maximumIdleInTransactionConnections");
        }
        if (shards.GetProperty("joinedPlayers").GetInt32() < workload.Bots)
        {
            return false;
        }
        foreach (string metric in Metrics.Keys)
        {
            // item_move_p95_ms is the p95Ms of the call item_move. A Shard renews its lease only
            // six times a minute, too seldom for a p99.
            string kind = metric[..^"_p95_ms".Length];
            if (values.TryGetValue($"detail.call{(metric.EndsWith("_p95_ms", StringComparison.Ordinal) ? "P95" : "P99")}Ms.{kind}", out decimal value))
            {
                values[metric] = value;
            }
        }
        return true;
    }

    private static int Successes(JsonElement calls, string kind)
    {
        var call = calls.GetProperty(kind);
        return checked((int)(call.GetProperty("calls").GetInt64() - call.GetProperty("failures").GetInt64()));
    }
}
