using System.Text.Json;
using Mmorpg.Tools.StackStressGenerator;

namespace Mmorpg.Tools.Benchmark;

internal static class ServerMeasurements
{
    internal static void Copy(Dictionary<string, decimal> values, JsonElement element, string prefix, params string[] names)
    {
        foreach (string name in names)
        {
            if (element.TryGetProperty(name, out var item) && item.ValueKind == JsonValueKind.Number)
            {
                values["detail." + prefix + name] = (decimal)item.GetDouble();
            }
        }
    }

    // Database counters cover the whole run, including ramp and drain.
    internal static void CopyDatabase(Dictionary<string, decimal> values, JsonElement report)
    {
        if (report.TryGetProperty("postgres", out var database) && database.ValueKind == JsonValueKind.Object)
        {
            Copy(values, database, "db.", "committedTransactions", "rolledBackTransactions", "maximumWaitingConnections",
                "rowsInserted", "rowsUpdated", "rowsDeleted", "deadlocks");
        }
    }

    internal static (Verdict Status, string Reason)? Collect(string directory, JsonElement report,
        Dictionary<string, decimal> values, int recoverySeconds)
    {
        var all = StressWorkerPerformance.Parse(File.ReadLines(Path.Combine(directory, "worker-performance.jsonl")));
        var start = report.GetProperty("steadyStartedAt").GetDateTime();
        var end = report.GetProperty("steadyEndedAt").GetDateTime();
        var rows = all.Where(r => r.IntervalStart >= start && r.IntervalEnd <= end).ToArray();
        if (rows.Length == 0 || rows.Any(r => r.Tick == null || r.Tick.Samples <= 0 || r.IntervalSeconds <= 0))
        {
            return (Verdict.Incomplete, "No complete steady tick intervals.");
        }
        double seconds = rows.Sum(r => r.IntervalSeconds);
        // Full-stack accounts and synthetic worker-only clients use separate gauges.
        static long Population(StressWorkerInterval row) => row.Players + row.Bots;
        double playerSeconds = rows.Sum(r => Population(r) * r.IntervalSeconds);
        if (playerSeconds <= 0)
        {
            return (Verdict.Failed, "No active players during measurement.");
        }

        void Add(string name, double value) => values["detail." + name] = (decimal)value;
        void Copy(JsonElement element, string prefix, params string[] names) => ServerMeasurements.Copy(values, element, prefix, names);

        Add("players", playerSeconds / seconds);
        Add("syntheticBots", rows.Sum(r => r.Bots * r.IntervalSeconds) / seconds);
        Add("seconds", seconds);
        Add("cpuCores", rows.Sum(r => r.CpuSingleCorePercent * r.IntervalSeconds) / seconds / 100);
        Add("cpuMsPerPlayerSecond", rows.Sum(r => r.CpuSingleCorePercent * r.IntervalSeconds) * 10 / playerSeconds);
        Add("workerPeakMiB", rows.Max(r => r.WorkingSetBytes) / 1048576d);
        Add("outKiBPerPlayerSecond", rows.Sum(r => r.BytesOut) / playerSeconds / 1024);
        Add("inKiBPerPlayerSecond", rows.Sum(r => r.BytesIn) / playerSeconds / 1024);
        Add("completionQueuePeak", rows.Max(r => r.MaximumCompletedOperationBacklog));
        Add("corpseQueuePeak", rows.Max(r => r.MaximumCorpseMutationBacklog));
        if (rows.All(r => r.MobPathQueue.HasValue))
        {
            Add("mobQueuePeak", rows.Max(r => r.MobPathQueue!.Value));
        }
        Add("tickP99BoundMs", rows.Max(r => r.Tick!.P99Ms));
        if (rows.All(r => r.Tick!.SampleP99Ms.HasValue))
        {
            Add("tickSampleP99Ms", rows.Max(r => r.Tick!.SampleP99Ms!.Value));
        }
        foreach (var phase in rows.Where(r => r.Phases != null).SelectMany(r => r.Phases!).GroupBy(p => p.Key))
        {
            Add("phaseMsPerSecond." + phase.Key, phase.Sum(p => p.Value.AverageMs * p.Value.Samples) / seconds);
        }
        CopyDatabase(values, report);
        if (report.TryGetProperty("outage", out var outage) && outage.ValueKind == JsonValueKind.Object)
        {
            Copy(outage, "outage.", "firstDurableSuccessAfterReadySeconds", "measuredSeconds", "botsWithOneNoticeEach");
        }
        if (report.TryGetProperty("soak", out var soak) && soak.ValueKind == JsonValueKind.Object)
        {
            foreach (var process in soak.GetProperty("memory").EnumerateArray())
            {
                Copy(process, process.GetProperty("process").GetString() + ".", "workingSetGrowthMiB",
                    "managedHeapGrowthMiB", "workingSetSlopeMiBPerHour", "managedHeapSlopeMiBPerHour");
            }
            if (soak.TryGetProperty("storage", out var storage) && storage.ValueKind == JsonValueKind.Object)
            {
                var tables = storage.GetProperty("tables").EnumerateArray();
                Add("storageMiBPerHour", tables.Sum(t => t.GetProperty("bytesPerHour").GetDouble()) / 1048576d);
                Add("rowsPerHour", tables.Sum(t => t.GetProperty("rowsPerHour").GetDouble()));
                if (storage.TryGetProperty("redis", out var redis) && redis.ValueKind == JsonValueKind.Object)
                {
                    Copy(redis, "redis.", "usedMemoryBytesPerHour", "keysPerHour");
                }
            }
            if (soak.TryGetProperty("drift", out var drift) && drift.ValueKind == JsonValueKind.Object)
            {
                Copy(drift, "drift.", "maximumSessionsWithoutBot", "maximumBotsWithoutSession", "maximumPendingItemOperations",
                    "minimumSessionLeaseHeadroomSeconds", "maximumRetentionLagSeconds");
            }
        }
        if (recoverySeconds == 0)
        {
            return null;
        }
        using var recovery = JsonDocument.Parse(File.ReadAllText(Path.Combine(directory, "recovery.json")));
        var samples = recovery.RootElement.EnumerateArray().ToArray();
        if (samples.Length > 0 && samples[0].TryGetProperty("requestedSeconds", out var requested))
        {
            recoverySeconds = Math.Max(recoverySeconds, requested.GetInt32());
        }
        if (samples.Length < 2 || samples[^1].GetProperty("seconds").GetDouble() < recoverySeconds)
        {
            return (Verdict.Incomplete, "Recovery observation ended early.");
        }
        DateTime after = samples[0].GetProperty("utc").GetDateTime();
        DateTime until = samples[^1].GetProperty("utc").GetDateTime();
        var idle = all.Where(r => r.IntervalStart >= after && r.IntervalEnd <= until).ToArray();
        if (after < end || (until - after).TotalSeconds < recoverySeconds - 1 || idle.Length < 2 ||
            (until - idle[^1].IntervalEnd).TotalSeconds > 12)
        {
            return (Verdict.Incomplete, "Missing post-load worker intervals.");
        }
        // A run from before the directory had a service of its own has no samples of it.
        string[] services = samples.All(s => s.TryGetProperty("directoryServiceBytes", out _))
            ? ["worker", "gameService", "directoryService"]
            : ["worker", "gameService"];
        foreach (string service in services)
        {
            double Memory(JsonElement sample) => sample.GetProperty(service + "Bytes").GetDouble() / 1048576d;
            Add(service + ".idleMiB", Memory(samples[^1]));
            Add(service + ".recoveryDeltaMiB", Memory(samples[^1]) - Memory(samples[0]));
        }
        Add("recoverySeconds", (until - after).TotalSeconds);
        Add("idleCpuCores", idle[^1].CpuSingleCorePercent / 100);
        Add("idlePlayers", Population(idle[^1]));
        Add("idleBacklog", idle[^1].CompletedOperationBacklog + idle[^1].CorpseMutationBacklog);
        if (samples.TakeLast(2).Any(s => !s.GetProperty("ready").GetBoolean() || !s.GetProperty("online").GetBoolean()) ||
            idle.TakeLast(2).Any(r => Population(r) != 0 || r.Peers != 0 || r.CompletedOperationBacklog != 0 ||
                r.CorpseMutationBacklog != 0 || r.ActiveCorpseMutations != 0 || r.Tick is not { Samples: > 0 }))
        {
            return (Verdict.Failed, "Services, peers or pending work did not recover.");
        }
        return null;
    }
}
