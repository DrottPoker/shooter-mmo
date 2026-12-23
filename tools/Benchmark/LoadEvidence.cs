using System.Text.Json;
using Mmorpg.Tools.StackStressGenerator;

namespace Mmorpg.Tools.Benchmark;

internal static class LoadEvidence
{
    // Cancellation can arrive after the measurement, while the child is judging or cleaning up.
    internal static Attempt Recover(string folder, Attempt attempt)
    {
        if (attempt.Status is "measured" or "critical" or "invalid" or Execution.Disturbed)
        {
            return attempt;
        }
        string directory = Path.Combine(folder, Guid.ParseExact(attempt.Id, "N").ToString("N"));
        if (File.Exists(Path.Combine(directory, "crash")))
        {
            return attempt with { Status = "critical", ExitCode = 3 };
        }
        if (File.Exists(Path.Combine(directory, "session.json")))
        {
            return LiveEvidence.Recover(directory, attempt);
        }
        // The client writes its marker last, after every check.
        if (File.Exists(Path.Combine(directory, ClientEvidence.Completed)))
        {
            return attempt with { Status = "measured", ExitCode = 0 };
        }
        if (File.Exists(Path.Combine(directory, ClientEvidence.Failure)))
        {
            return attempt with { Status = "measured", ExitCode = 1 };
        }
        string path = Path.Combine(directory, "summary.json");
        if (!File.Exists(path))
        {
            return attempt;
        }
        try
        {
            using var summary = JsonDocument.Parse(File.ReadAllText(path));
            var data = summary.RootElement;
            var evidence = Judge(attempt.Sample, data.GetProperty("verdict"), Network(data), shards: ShardsEvidence.Is(data));
            if (evidence.Verdict == Verdict.Critical)
            {
                return attempt with { Status = "measured", ExitCode = 1 };
            }
            // A preliminary generator summary alone cannot establish a completed trial.
            using var generator = JsonDocument.Parse(File.ReadAllText(Path.Combine(directory, "generator-report.json")));
            if (generator.RootElement.GetProperty("serviceLogs").ValueKind == JsonValueKind.Object)
            {
                return data.GetProperty("result").GetString() switch
                {
                    "passed" => attempt with { Status = "measured", ExitCode = 0 },
                    "failed" => attempt with { Status = "measured", ExitCode = 1 },
                    "could not measure" => attempt with { Status = "invalid", ExitCode = 4 },
                    _ => attempt
                };
            }
        }
        catch (Exception ex) when (Missing(ex))
        {
            return attempt;
        }
        return attempt;
    }

    internal static string Disturbance(string folder, Attempt attempt) =>
        Report.LoadWarning(Path.Combine(folder, attempt.Id, "background.json")) == Report.HighLoad
            ? "disturbed by other programs" : "what other programs used is unknown";

    // Whatever else used the computer, a critical error is the game's own and stays measured.
    internal static bool WasDisturbed(string folder, Attempt attempt)
    {
        string directory = Path.Combine(folder, attempt.Id);
        bool relevant = Report.LoadWarning(Path.Combine(directory, "background.json")) switch
        {
            Report.HighLoad => attempt.Status is "measured" or "invalid" or "setup-failed",
            // A setup that failed early has no samples and nothing to do with other programs.
            Report.MissingLoad => attempt.Status is "measured" or "invalid",
            _ => false
        };
        if (!relevant)
        {
            return false;
        }
        string live = Path.Combine(directory, LiveEvidence.Result);
        if (File.Exists(live))
        {
            return Files.Read<LiveReport>(live).Status != Verdict.Critical;
        }
        string path = Path.Combine(directory, "summary.json");
        if (!File.Exists(path))
        {
            return true;
        }
        try
        {
            using var summary = JsonDocument.Parse(File.ReadAllText(path));
            return Judge(attempt.Sample, summary.RootElement.GetProperty("verdict"), Network(summary.RootElement),
                shards: ShardsEvidence.Is(summary.RootElement)).Verdict != Verdict.Critical;
        }
        catch (Exception ex) when (Missing(ex))
        {
            return true;
        }
    }

    internal static Observation Read(string directory, Attempt attempt, BenchmarkTask task, Workload workload,
        EnvironmentStamp stamp)
    {
        string crash = Path.Combine(directory, "crash");
        if (attempt.Status is "critical" || File.Exists(crash))
        {
            string cause = File.Exists(crash) ? File.ReadAllText(crash).Trim() : "";
            return new(attempt.Sample, Verdict.Critical, [], [], [cause.Length == 0 ? "Service crashed." : $"Service crashed. {cause}."]);
        }
        try
        {
            using var summary = JsonDocument.Parse(File.ReadAllText(Path.Combine(directory, "summary.json")));
            var data = summary.RootElement;
            bool shards = workload.Shards > 0;
            var evidence = Judge(attempt.Sample, data.GetProperty("verdict"), task.Network, workload.WorkerOnly, shards);
            try
            {
                if (data.GetProperty("scenario").GetString() != task.Scenario ||
                    data.GetProperty("workload").GetString() != workload.Profile ||
                    data.GetProperty("mode").GetString() != (shards ? ShardsScenario.Mode : workload.WorkerOnly ? "worker-only" : "full-stack") ||
                    data.GetProperty("bots").GetInt32() != workload.Bots ||
                    data.GetProperty("steadySeconds").GetDouble() != task.DurationSeconds ||
                    data.GetProperty("commit").GetString() != stamp.Commit ||
                    data.GetProperty("treeDirty").GetBoolean() != stamp.Dirty ||
                    Network(data) != task.Network)
                {
                    return Flag(evidence, Verdict.Invalid, "Summary differs from the planned run.");
                }
                using var generator = JsonDocument.Parse(File.ReadAllText(Path.Combine(directory, "generator-report.json")));
                var report = generator.RootElement;
                var config = report.GetProperty("configuration");
                if (report.GetProperty("serviceLogs").ValueKind != JsonValueKind.Object ||
                    config.GetProperty("seed").GetInt32() != attempt.Sample.Seed ||
                    config.GetProperty("workload").GetString() != workload.Profile ||
                    config.GetProperty("steadyDurationSeconds").GetDouble() != task.DurationSeconds ||
                    report.GetProperty("bots").GetProperty("requestedBots").GetInt32() != workload.Bots ||
                    !shards && new FileInfo(Path.Combine(directory, "worker-performance.jsonl")).Length == 0)
                {
                    return Flag(evidence, Verdict.Incomplete, "Missing final judgment or mismatched workload.");
                }
                Activity(report, data, evidence.Activity);
                bool finished = Burst(data, evidence.Values);
                if (shards)
                {
                    finished = ShardsEvidence.Collect(report, workload, evidence.Values, evidence.Activity);
                }
                else if (report.TryGetProperty("steadyStartedAt", out var start) && start.ValueKind == JsonValueKind.String)
                {
                    var issue = ServerMeasurements.Collect(directory, report, evidence.Values, task.RecoverySeconds);
                    if (issue != null)
                    {
                        evidence = Flag(evidence, issue.Value.Status, issue.Value.Reason);
                    }
                }
                else if (task.RecoverySeconds > 0)
                {
                    evidence = Flag(evidence, Verdict.Incomplete, "Missing measurement window.");
                }
                if (attempt.Status == "invalid" || data.GetProperty("result").GetString() == "could not measure")
                {
                    return Flag(evidence, Verdict.Invalid, "Load tool could not measure.");
                }
                if (attempt.ExitCode != 0 || data.GetProperty("result").GetString() != "passed")
                {
                    return Flag(evidence, Verdict.Failed, "Load tool failed the workload.") with { Unfinished = !finished };
                }
                return evidence;
            }
            catch (Exception ex) when (Missing(ex))
            {
                return Flag(evidence, Verdict.Incomplete, "Missing or malformed load evidence.");
            }
        }
        catch (Exception ex) when (Missing(ex))
        {
            return new(attempt.Sample, Verdict.Incomplete, [], [], ["Missing or malformed summary."]);
        }
    }

    // The generator writes a preliminary summary first. Only the judge that runs once everything has
    // stopped sees the service logs and the counts of the proxy.
    internal static bool Judged(string directory)
    {
        try
        {
            using var report = JsonDocument.Parse(File.ReadAllText(Path.Combine(directory, "generator-report.json")));
            return report.RootElement.GetProperty("serviceLogs").ValueKind == JsonValueKind.Object;
        }
        catch (Exception ex) when (Missing(ex))
        {
            return false;
        }
    }

    internal static bool Missing(Exception ex) =>
        ex is IOException or JsonException or KeyNotFoundException or InvalidOperationException or FormatException or OverflowException;

    // How long the accounts of a login or logout burst waited, which no quality rule measures.
    internal static readonly IReadOnlyDictionary<string, string> BurstMetrics = new Dictionary<string, string>
    {
        ["burst_median_seconds"] = "seconds",
        ["burst_longest_seconds"] = "seconds"
    };

    // False when an account never came through. Its wait has no length, and the waits of the others
    // would make turning players away look faster than serving them all.
    internal static bool Burst(JsonElement summary, Dictionary<string, decimal> values)
    {
        if (!summary.TryGetProperty("burst", out var burst) || burst.ValueKind != JsonValueKind.Object)
        {
            return true;
        }
        if (burst.GetProperty("completed").GetInt32() < burst.GetProperty("accounts").GetInt32())
        {
            return false;
        }
        values["burst_median_seconds"] = burst.GetProperty("medianSeconds").GetDecimal();
        values["burst_longest_seconds"] = burst.GetProperty("longestSeconds").GetDecimal();
        return true;
    }

    internal static string Network(JsonElement root) =>
        root.TryGetProperty("network", out var network) && network.ValueKind == JsonValueKind.Object
            ? network.GetProperty("profile").GetString() ?? "" : "none";

    private static Observation Flag(Observation evidence, Verdict verdict, string reason) =>
        evidence with
        {
            Verdict = verdict > evidence.Verdict ? verdict : evidence.Verdict,
            Reasons = [.. evidence.Reasons, reason]
        };

    internal static Observation Judge(Sample sample, JsonElement entries, string network, bool workerOnly = false, bool shards = false)
    {
        var result = new Observation(sample, Verdict.Passed, [], [], []);
        HashSet<string> seen = [];
        var rules = shards ? ShardsQualityRules.KnownRules : StressQualityBoundary.KnownRules;
        foreach (var entry in entries.EnumerateArray())
        {
            try
            {
                JudgeEntry(entry);
            }
            catch (Exception ex) when (Missing(ex))
            {
                result = Flag(result, Verdict.Incomplete, "Malformed quality measurement.");
            }
        }
        return seen.Count == rules.Count
            ? result : Flag(result, Verdict.Incomplete, "Incomplete quality boundary.");

        void JudgeEntry(JsonElement entry)
        {
            string key = entry.GetProperty("rule").GetString() ?? "";
            if (!rules.TryGetValue(key, out var rule) || !seen.Add(key) ||
                entry.GetProperty("unit").GetString() != rule.Unit)
            {
                result = Flag(result, Verdict.Invalid, "Duplicate or unknown rule or invalid unit.");
                return;
            }

            var measured = entry.GetProperty("measured");
            bool validity = StressQualityBoundary.ValidityRules.Contains(key) || key == ShardsQualityRules.SendLateness;
            bool passed = entry.GetProperty("passed").GetBoolean();
            if (measured.ValueKind == JsonValueKind.Number)
            {
                decimal value = measured.GetDecimal();
                result.Values.Add(key, value);
                decimal limit = entry.GetProperty("limit").GetDecimal();
                if (key is "item_invariant_violations" or "outage_kill_corpses_missing" && value > 0)
                {
                    result = Flag(result, Verdict.Critical, $"{key} detected.");
                }
                if (!passed || (rule.Kind == StressRuleKind.Maximum ? value > limit : value < limit))
                {
                    result = Flag(result, validity ? Verdict.Invalid : Verdict.Failed,
                        FormattableString.Invariant($"{key} {value:0.####} misses {limit} {rule.Unit}."));
                }
            }
            else if (!passed || key == "generator_poll_lateness_p99_ms" || key == "item_invariant_violations" && !workerOnly ||
                key == "network_proxy_lateness_p99_ms" && network != "none")
            {
                result = Flag(result, validity ? Verdict.Invalid : Verdict.Incomplete, $"Missing {key} measurement.");
            }
        }
    }

    internal static void Activity(JsonElement report, JsonElement summary, Dictionary<string, int> activity)
    {
        var bots = report.GetProperty("bots");
        activity["joined"] = bots.GetProperty("joinedBots").GetInt32();
        activity["completed"] = bots.GetProperty("completedBots").GetInt32();
        var operations = report.GetProperty("gameplay").GetProperty("operations");
        activity["operations"] = operations.EnumerateObject().Sum(o => o.Value.GetProperty("successes").GetInt32());
        int Successes(string name) => operations.TryGetProperty(name, out var action)
            ? action.GetProperty("successes").GetInt32() : 0;
        activity["inventory"] = Successes("item_relocate");
        activity["deposits"] = Successes("corpse_deposit");
        activity["loot"] = Successes("corpse_loot_partial");
        activity["equip"] = Successes("equip");
        activity["chat"] = Successes("shard_chat");
        if (report.GetProperty("gameplay").TryGetProperty("chatDeliveries", out var deliveries))
        {
            activity["deliveries"] = deliveries.GetInt32();
        }
        if (report.TryGetProperty("outage", out var outage) && outage.ValueKind == JsonValueKind.Object)
        {
            activity["recovery"] = outage.GetProperty("firstDurableSuccessAfterReadySeconds").ValueKind == JsonValueKind.Number &&
                outage.GetProperty("botsWithOneNoticeEach").GetInt32() == activity["joined"] ? 1 : 0;
        }
        if (report.TryGetProperty("playing", out var playing) && playing.ValueKind == JsonValueKind.Object)
        {
            var moves = playing.GetProperty("steadyCounters");
            // Reports from before the steady counters only have totals for the whole run.
            int Steady(string counter, string operation) =>
                moves.TryGetProperty(counter, out var count) ? count.GetInt32() : Successes(operation);
            activity["strike"] = Steady("heavyStrikes", "ability.heavy_strike");
            activity["mend"] = Steady("mends", "ability.mend");
            if (playing.TryGetProperty("peakVolley", out var volley))
            {
                activity["volley"] = volley.GetInt32();
            }
            if (moves.TryGetProperty("walkerRepositions", out var steps))
            {
                activity["steps"] = steps.GetInt32();
            }
            activity["yields"] = moves.GetProperty("gatherYields").GetInt32();
            activity["sales"] = moves.GetProperty("vendorSales").GetInt32();
            if (playing.TryGetProperty("roles", out var roles))
            {
                foreach (var role in roles.EnumerateObject())
                {
                    activity["roles." + role.Name] = role.Value.GetInt32();
                }
            }
            foreach (string key in new[] { "leaves", "rejoinsBody", "rejoinsSaved", "kills", "botDeaths",
                "rejoinChecksFailed", "traderItemMoves", "lootRefusedOwned", "walkerExplorations", "mobDamageTaken" })
            {
                if (moves.TryGetProperty(key, out var value))
                {
                    activity[key] = value.GetInt32();
                }
            }
        }
        if (summary.TryGetProperty("burst", out var burst) && burst.ValueKind == JsonValueKind.Object)
        {
            activity["burst"] = burst.GetProperty("completedInTime").GetInt32();
        }
    }
}
