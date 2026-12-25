using System.Globalization;
using System.Text.Json;

namespace Mmorpg.Tools.StackStressGenerator;

public enum StressRuleKind
{
    // Passes when the measured value is at most the limit.
    Maximum,

    // Passes when the measured value is at least the limit.
    Minimum
}

public sealed record StressQualityRule(string Rule, double Limit, string Unit, string Description);

// One judged rule. Measured is null when the rule could not be evaluated, which fails it, or
// when it does not apply to the mode or workload, which the note says and which passes. A
// validity rule judges the generator, not the stack: when one fails, the run measured nothing.
public sealed record StressVerdictEntry(
    string Rule,
    string Comparison,
    double Limit,
    string Unit,
    double? Measured,
    bool Passed,
    string? Note)
{
    public bool Validity { get; init; }
}

// Passed judges the quality rules and Valid the validity rules; a run that is not valid could
// not measure, whatever the quality rules say.
public sealed record StressVerdict(bool Passed, IReadOnlyList<StressVerdictEntry> Rules)
{
    public bool Valid { get; init; } = true;
}

// The quality boundary of tools/load/quality-boundary.json: every rule that the code knows, with
// its limit and unit. The file must name each known rule exactly once with the rule's unit and
// nothing else, so a rule can neither be dropped nor misspelled silently.
public sealed class StressQualityBoundary
{
    public static readonly IReadOnlyDictionary<string, (string Unit, StressRuleKind Kind)> KnownRules =
        new Dictionary<string, (string Unit, StressRuleKind Kind)>(StringComparer.Ordinal)
        {
            ["simulation_tick_p99_ms"] = ("ms", StressRuleKind.Maximum),
            ["fixed_tick_resynchronizations"] = ("count", StressRuleKind.Maximum),
            ["input_acknowledgement_p99_ms"] = ("ms", StressRuleKind.Maximum),
            ["remote_update_rate_p5_hz"] = ("Hz", StressRuleKind.Minimum),
            ["gameplay_operation_p95_ms"] = ("ms", StressRuleKind.Maximum),
            ["bot_failures"] = ("count", StressRuleKind.Maximum),
            ["gameplay_unexpected_failures"] = ("count", StressRuleKind.Maximum),
            ["http_unexpected_failures"] = ("count", StressRuleKind.Maximum),
            ["quota_rejections"] = ("count", StressRuleKind.Maximum),
            ["snapshot_drops"] = ("count", StressRuleKind.Maximum),
            ["owner_snapshot_gaps"] = ("count", StressRuleKind.Maximum),
            ["expired_unreleased_sessions"] = ("count", StressRuleKind.Maximum),
            ["deadlocks"] = ("count", StressRuleKind.Maximum),
            ["item_invariant_violations"] = ("count", StressRuleKind.Maximum),
            ["process_memory_growth"] = ("MiB", StressRuleKind.Maximum),
            ["retained_table_growth"] = ("percent", StressRuleKind.Maximum),
            ["retention_lag"] = ("s", StressRuleKind.Maximum),
            ["service_log_errors"] = ("count", StressRuleKind.Maximum),
            ["worker_heartbeat_failures"] = ("count", StressRuleKind.Maximum),
            ["auth_service_timeouts"] = ("count", StressRuleKind.Maximum),
            ["burst_incomplete_accounts"] = ("count", StressRuleKind.Maximum),
            ["worker_loop_failures"] = ("count", StressRuleKind.Maximum),
            ["outage_notice_mismatches"] = ("count", StressRuleKind.Maximum),
            ["outage_kill_corpses_missing"] = ("count", StressRuleKind.Maximum),
            ["outage_return_seconds"] = ("s", StressRuleKind.Maximum),
            ["outage_durable_recovery_seconds"] = ("s", StressRuleKind.Maximum),
            ["generator_poll_lateness_p99_ms"] = ("ms", StressRuleKind.Maximum),
            ["generator_route_queue_p99_ms"] = ("ms", StressRuleKind.Maximum),
            ["network_proxy_lateness_p99_ms"] = ("ms", StressRuleKind.Maximum)
        };

    // The rule of a run that stopped one of several GameService processes, in every mode. The
    // boundary files name it, and only the verdict of such a run does: a benchmark expects exactly
    // the known rules in a verdict, also in the runs that were saved before this rule existed.
    public const string GameServiceStopLongest = "game_service_stop_longest_ms";

    private static readonly (string Unit, StressRuleKind Kind) GameServiceStopRule = ("ms", StressRuleKind.Maximum);

    // The rules that judge whether the generator and the network proxy kept up, so that the run
    // measured anything.
    public static readonly IReadOnlySet<string> ValidityRules = new HashSet<string>(StringComparer.Ordinal)
    {
        "generator_poll_lateness_p99_ms",
        "generator_route_queue_p99_ms",
        "network_proxy_lateness_p99_ms"
    };

    // The process name of the generator's own memory trend.
    private const string GeneratorProcess = "generator";

    // The memory rule judges only a steady interval at least this long; a shorter one is too
    // short for its fifths to tell growth from warm-up and garbage collection.
    public static readonly TimeSpan MemoryRuleMinimumSteady = TimeSpan.FromMinutes(10);

    private readonly bool forShards;

    // How many Shard Groups the runs that it judges have.
    private readonly int shardGroups;

    private StressQualityBoundary(
        IReadOnlyList<StressQualityRule> rules,
        IReadOnlyList<StressLogAllowance> logAllowances,
        bool forShards,
        int shardGroups)
    {
        this.forShards = forShards;
        this.shardGroups = shardGroups;
        Rules = rules;
        LogAllowances = logAllowances;
    }

    public IReadOnlyList<StressQualityRule> Rules { get; }

    // The error and critical message classes that service_log_errors accepts, each with its reason.
    public IReadOnlyList<StressLogAllowance> LogAllowances { get; }

    // How long after GameService was ready the worker may notice the return; the outage's log
    // window ends there. The game-service mode has no outage and no such rule.
    public double OutageReturnLimitSeconds => forShards ? 0d : Rules.Single(rule => rule.Rule == "outage_return_seconds").Limit;

    // A boundary judges the modes it was written for: the game-service mode has rules of its own.
    // A run with two Shard Groups has more rules, so its boundary is another file.
    public void RequireMode(StressRunMode mode, int shardGroups = 1) => RequireMode(StressGeneratorOptions.FormatMode(mode), shardGroups);

    private void RequireMode(string mode, int groups)
    {
        if (forShards && mode == ShardsScenario.Mode && shardGroups != groups)
        {
            throw new StressGeneratorOptionException(
                $"The quality boundary is for a run with {shardGroups} Shard Group{(shardGroups == 1 ? string.Empty : "s")}, so it cannot judge one with {groups}.");
        }

        if (forShards != (mode == ShardsScenario.Mode))
        {
            throw new StressGeneratorOptionException(
                $"The quality boundary {(forShards ? $"is for {ShardsScenario.Mode} mode" : $"has no rules for {ShardsScenario.Mode} mode")}, so it cannot judge a {mode} run.");
        }
    }

    public static StressQualityBoundary Load(string path)
    {
        string text;
        try
        {
            text = File.ReadAllText(path);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            throw new StressGeneratorOptionException(
                $"The quality boundary '{path}' cannot be read: {exception.Message}");
        }

        return Parse(text, path);
    }

    // The file of a run with two Shard Groups holds only the rules that it adds and names the file
    // beside it with the others, so every limit stays in one place.
    private static StressQualityBoundary ParseWithGroups(JsonElement root, string source)
    {
        StrictJson.RequireOnly(root, source, "the file", "description", "mode", "extends", "rules");
        var extended = StrictJson.RequireString(root, "extends", source, "the file");
        if (Path.GetFileName(extended) != extended)
        {
            throw Invalid(source, "'extends' names a file of the same folder.");
        }

        var shared = Load(Path.Combine(Path.GetDirectoryName(source) ?? string.Empty, extended));
        if (!shared.forShards || shared.shardGroups != 1)
        {
            throw Invalid(source, $"'{extended}' is not the boundary of {ShardsScenario.Mode} mode.");
        }

        var (rules, allowances) = ParseRules(root, source, ShardsGroupsQualityRules.KnownRules);
        return new StressQualityBoundary([.. shared.Rules, .. rules], [.. shared.LogAllowances, .. allowances], true, 2);
    }

    public static StressQualityBoundary Parse(string json, string source)
    {
        JsonDocument document;
        try
        {
            document = JsonDocument.Parse(json);
        }
        catch (JsonException exception)
        {
            throw Invalid(source, $"it is not valid JSON: {exception.Message}");
        }

        using (document)
        {
            var root = document.RootElement;
            StrictJson.RequireObject(root, source, "the file");
            StrictJson.RequireOnly(root, source, "the file", "description", "mode", "extends", "rules");
            StrictJson.RequireString(root, "description", source, "the file");
            var forShards = root.TryGetProperty("mode", out _);
            if (forShards && StrictJson.RequireString(root, "mode", source, "the file") != ShardsScenario.Mode)
            {
                throw Invalid(source, $"only {ShardsScenario.Mode} mode has a quality boundary of its own.");
            }

            if (root.TryGetProperty("extends", out _))
            {
                return forShards
                    ? ParseWithGroups(root, source)
                    : throw Invalid(source, $"only a boundary of {ShardsScenario.Mode} mode extends another.");
            }

            var knownRules = new Dictionary<string, (string Unit, StressRuleKind Kind)>(
                forShards ? ShardsQualityRules.KnownRules : KnownRules,
                StringComparer.Ordinal)
            {
                [GameServiceStopLongest] = GameServiceStopRule
            };
            var (rules, allowances) = ParseRules(root, source, knownRules);
            return new StressQualityBoundary(rules, allowances, forShards, 1);
        }
    }

    // Every known rule exactly once, and nothing else.
    private static (IReadOnlyList<StressQualityRule> Rules, IReadOnlyList<StressLogAllowance> Allowances) ParseRules(
        JsonElement root,
        string source,
        IReadOnlyDictionary<string, (string Unit, StressRuleKind Kind)> knownRules)
    {
        if (!root.TryGetProperty("rules", out var rulesElement)
            || rulesElement.ValueKind != JsonValueKind.Array)
        {
            throw Invalid(source, "'rules' must be an array.");
        }

        var rules = new List<StressQualityRule>();
        var allowances = new List<StressLogAllowance>();
        foreach (var element in rulesElement.EnumerateArray())
        {
            StrictJson.RequireObject(element, source, "a rule");
            var name = StrictJson.RequireString(element, "rule", source, "a rule");
            if (name == "service_log_errors")
            {
                StrictJson.RequireOnly(element, source, "a rule", "rule", "limit", "unit", "description", "allow");
                allowances.AddRange(ParseAllowances(element, source));
            }
            else
            {
                StrictJson.RequireOnly(element, source, "a rule", "rule", "limit", "unit", "description");
            }

            if (!knownRules.TryGetValue(name, out var known))
            {
                throw Invalid(source, $"the rule '{name}' is unknown.");
            }

            if (rules.Any(rule => rule.Rule == name))
            {
                throw Invalid(source, $"the rule '{name}' appears twice.");
            }

            if (!element.TryGetProperty("limit", out var limitElement)
                || limitElement.ValueKind != JsonValueKind.Number
                || !double.IsFinite(limitElement.GetDouble()))
            {
                throw Invalid(source, $"the rule '{name}' needs a numeric limit.");
            }

            var unit = StrictJson.RequireString(element, "unit", source, $"the rule '{name}'");
            if (!string.Equals(unit, known.Unit, StringComparison.Ordinal))
            {
                throw Invalid(source, $"the rule '{name}' is measured in '{known.Unit}', not '{unit}'.");
            }

            rules.Add(new StressQualityRule(
                name,
                limitElement.GetDouble(),
                unit,
                StrictJson.RequireString(element, "description", source, $"the rule '{name}'")));
        }

        var missing = knownRules.Keys.Where(name => rules.All(rule => rule.Rule != name)).ToArray();
        if (missing.Length > 0)
        {
            throw Invalid(source, $"the rules {string.Join(", ", missing)} are missing.");
        }

        return (rules, allowances);
    }

    // The allow list of service_log_errors: every entry names the service, the level, the logger
    // category, the start of the message class, and the reason it is expected in every run. An
    // entry with duringOutage holds only inside a GameService outage and may name warning lines.
    private static IEnumerable<StressLogAllowance> ParseAllowances(JsonElement rule, string source)
    {
        if (!rule.TryGetProperty("allow", out var allow))
        {
            yield break;
        }

        if (allow.ValueKind != JsonValueKind.Array)
        {
            throw Invalid(source, "'allow' of the rule 'service_log_errors' must be an array.");
        }

        foreach (var entry in allow.EnumerateArray())
        {
            StrictJson.RequireObject(entry, source, "an allowed log class");
            StrictJson.RequireOnly(entry, source, "an allowed log class", "service", "level", "category", "message", "reason", "duringOutage");
            var level = StrictJson.RequireString(entry, "level", source, "an allowed log class");
            var duringOutage = false;
            if (entry.TryGetProperty("duringOutage", out var outageElement))
            {
                duringOutage = outageElement.ValueKind switch
                {
                    JsonValueKind.True => true,
                    JsonValueKind.False => false,
                    _ => throw Invalid(source, "'duringOutage' of an allowed log class must be true or false.")
                };
            }

            if (level is not (StressServiceLogs.Error or StressServiceLogs.Critical)
                && !(duringOutage && level == StressServiceLogs.Warning))
            {
                throw Invalid(source, $"an allowed log class has the level '{level}'; only error and critical lines are judged, and warning lines only during an outage.");
            }

            yield return new StressLogAllowance(
                StrictJson.RequireString(entry, "service", source, "an allowed log class"),
                level,
                StrictJson.RequireString(entry, "category", source, "an allowed log class"),
                StrictJson.RequireString(entry, "message", source, "an allowed log class"),
                StrictJson.RequireString(entry, "reason", source, "an allowed log class"))
            {
                DuringOutage = duringOutage
            };
        }
    }

    public StressVerdict Evaluate(StressRunReport report)
    {
        ArgumentNullException.ThrowIfNull(report);
        RequireMode(report.Configuration.Mode, report.Shards?.ShardGroups ?? shardGroups);
        var entries = Rules
            .Where(rule => rule.Rule != GameServiceStopLongest || report.GameServiceStop is not null)
            .Select(rule => JudgeUnderNetwork(rule, Measure(rule.Rule, report), report.Network) with
            {
                Validity = ValidityRules.Contains(rule.Rule) || rule.Rule == ShardsQualityRules.SendLateness
            })
            .ToArray();
        return new StressVerdict(
            entries.Where(entry => !entry.Validity).All(entry => entry.Passed),
            entries)
        {
            Valid = entries.Where(entry => entry.Validity).All(entry => entry.Passed)
        };
    }

    // A network profile moves a rule's limit by its allowance, or takes a rule out that its
    // impairment decides by itself; the note says which, and a rule taken out keeps its measured
    // value in the note.
    private static StressVerdictEntry JudgeUnderNetwork(
        StressQualityRule rule,
        Measurement measurement,
        StressNetworkSummary? network)
    {
        if (network?.NotApplicable.FirstOrDefault(entry => entry.Rule == rule.Rule) is { } notApplicable)
        {
            var measured = measurement.NotApplicable || measurement.Value is not { } value
                ? string.Empty
                : Invariant($" Measured {value:0.##} {rule.Unit}{(measurement.Note is null ? string.Empty : "; " + measurement.Note.TrimEnd('.'))}.");
            return Judge(rule, new Measurement(
                null,
                $"Not applicable under the network profile {network.Profile}: {notApplicable.Reason}.{measured}",
                true));
        }

        if (network?.Allowances.FirstOrDefault(entry => entry.Rule == rule.Rule) is { } allowance)
        {
            var entry = Judge(rule with { Limit = rule.Limit + allowance.Add }, measurement);
            var reason = Invariant($"the limit of {rule.Limit:0.##} {rule.Unit} plus {allowance.Add:0.##} {rule.Unit} under the network profile {network.Profile}, {allowance.Reason}");
            return entry with
            {
                Note = entry.Note is null ? char.ToUpperInvariant(reason[0]) + reason[1..] : entry.Note + "; " + reason
            };
        }

        return Judge(rule, measurement);
    }

    private static StressVerdictEntry Judge(StressQualityRule rule, Measurement measurement)
    {
        var kind = (rule.Rule == GameServiceStopLongest
            ? GameServiceStopRule
            : KnownRules.TryGetValue(rule.Rule, out var known)
                ? known
                : ShardsQualityRules.KnownRules.TryGetValue(rule.Rule, out var shardsRule)
                    ? shardsRule
                    : ShardsGroupsQualityRules.KnownRules[rule.Rule]).Kind;
        var comparison = kind == StressRuleKind.Maximum ? "<=" : ">=";
        if (measurement.NotApplicable)
        {
            return new StressVerdictEntry(rule.Rule, comparison, rule.Limit, rule.Unit, null, true, measurement.Note);
        }

        if (measurement.Value is not { } value)
        {
            return new StressVerdictEntry(
                rule.Rule,
                comparison,
                rule.Limit,
                rule.Unit,
                null,
                false,
                "Could not be evaluated: " + (measurement.Note ?? "no measurement."));
        }

        var passed = kind == StressRuleKind.Maximum ? value <= rule.Limit : value >= rule.Limit;
        return new StressVerdictEntry(rule.Rule, comparison, rule.Limit, rule.Unit, value, passed, measurement.Note);
    }

    private static Measurement Measure(string rule, StressRunReport report)
    {
        if (ShardsQualityRules.Measure(rule, report.Shards) is { } shardsMeasurement)
        {
            return shardsMeasurement;
        }

        if (ShardsGroupsQualityRules.KnownRules.ContainsKey(rule))
        {
            return ShardsGroupsQualityRules.Measure(rule, report);
        }

        var worker = report.WorkerPerformance;
        var fullStack = report.Configuration.Mode == "full-stack";
        var hasDatabase = fullStack || report.Configuration.Mode == ShardsScenario.Mode;
        return rule switch
        {
            "simulation_tick_p99_ms" => worker is null
                ? Measurement.Missing("no worker performance file was read.")
                : worker.SteadyCoverageGap is { } tickGap
                    ? Measurement.Missing(tickGap)
                    : worker.Durations.TryGetValue("tick", out var tick)
                        ? Measurement.Of(tick.WorstP99Ms, $"worst of {worker.SteadyIntervals} steady worker intervals; the worker's p99 is a bucket upper bound")
                        : Measurement.Missing(worker.Note ?? "no steady worker interval has tick samples."),
            "fixed_tick_resynchronizations" => worker is null
                ? Measurement.Missing("no worker performance file was read.")
                : worker.SteadyIntervals == 0
                    ? Measurement.Missing(worker.Note ?? "no steady worker interval.")
                    : worker.SteadyCoverageGap is { } resynchronizationGap
                        ? Measurement.Missing(resynchronizationGap)
                        : Measurement.Of(worker.Counters["tickResynchronizations"].Total, $"{worker.SteadyIntervals} steady worker intervals"),
            "input_acknowledgement_p99_ms" => report.Bots.InputAcknowledgementLatency is { } ack
                ? Measurement.Of(ack.P99Ms, "the whole run")
                : Measurement.Missing("no input was acknowledged."),
            "remote_update_rate_p5_hz" => report.Bots.RemoteCadence is { P5Hz: { } p5 } cadence
                ? Measurement.Of(p5, Invariant($"p5 over {cadence.Bots} bots, average {cadence.AverageHz:0.0} Hz, minimum {cadence.MinimumHz:0.0} Hz"))
                : Measurement.Missing("no bot saw a remote player walk near it during the steady interval."),
            "gameplay_operation_p95_ms" => MeasureGameplayP95(report),
            "bot_failures" => MeasureBotFailures(report),
            "gameplay_unexpected_failures" => MeasureGameplayFailures(report),
            "http_unexpected_failures" => report.FullStack is null
                ? fullStack
                    ? Measurement.Missing("the full-stack summary is missing.")
                    : Measurement.Skip("no HTTP in worker-only mode")
                : MeasureHttpFailures(report.FullStack, report.Outage),
            "quota_rejections" => worker is null
                ? Measurement.Missing("no worker performance file was read.")
                : worker.RunCoverageGap is { } quotaGap
                    ? Measurement.Missing(quotaGap)
                    : Measurement.Of(worker.RunQuotaRejections, $"{worker.RunIntervals} worker intervals of the run"),
            "snapshot_drops" => worker is null
                ? Measurement.Missing("no worker performance file was read.")
                : worker.RunCoverageGap is { } dropGap
                    ? Measurement.Missing(dropGap)
                    : Measurement.Of(worker.RunSnapshotDrops, $"{worker.RunIntervals} worker intervals of the run"),
            "owner_snapshot_gaps" => Measurement.Of(report.Bots.EstimatedMissingSnapshots, null),
            "expired_unreleased_sessions" => !fullStack
                ? Measurement.Skip("no sessions in PostgreSQL in worker-only mode")
                : report.Postgres is { } postgres
                    ? Measurement.Of(postgres.MaximumExpiredUnreleasedSimulationSessions, "the most seen in one sample")
                    : Measurement.Missing("no PostgreSQL samples."),
            "deadlocks" => !hasDatabase
                ? Measurement.Skip("no PostgreSQL in worker-only mode")
                : report.Postgres is { } deadlockSource && report.Shards?.OtherDatabases.Contains(null) is not true
                    ? Measurement.Of(
                        deadlockSource.DeadlocksOfBoth + (report.Shards?.OtherDatabases.Sum(other => other!.Deadlocks) ?? 0),
                        report.PostgresLog is { } log
                            ? Invariant($"both statements of every deadlock and every lock wait longer than the deadlock timeout are in {log.Path}, which reports {log.DeadlockReports} deadlocks and {log.LockWaitReports} lock waits")
                            : null)
                    : Measurement.Missing("no PostgreSQL samples."),
            "process_memory_growth" => MeasureMemoryGrowth(report),
            "retained_table_growth" => MeasureRetainedTableGrowth(report),
            "retention_lag" => MeasureRetentionLag(report),
            "service_log_errors" => report.ServiceLogs is not { } logs
                ? Measurement.Skip("the service logs are judged once the services stopped, by StackStressGenerator judge, which tools/Test-Load.ps1 runs")
                : Measurement.Of(
                    logs.UnallowedErrors,
                    string.Join(
                        "; ",
                        logs.Classes
                            .Where(entry => !entry.Allowed && entry.Level is StressServiceLogs.Error or StressServiceLogs.Critical)
                            .Take(5)
                            .Select(entry => Invariant($"{entry.Count} {entry.Level} {entry.Service} {entry.Category}: {entry.Message}"))) is { Length: > 0 } classes
                        ? classes
                        : null),
            "worker_heartbeat_failures" => report.ServiceLogs is not { } heartbeatLogs
                ? Measurement.Skip("the service logs are judged once the services stopped, by StackStressGenerator judge, which tools/Test-Load.ps1 runs")
                : Measurement.Of(
                    heartbeatLogs.WorkerHeartbeatFailures,
                    "warning lines of the worker's registry heartbeat over the run"
                        + (report.Outage is null ? string.Empty : Invariant($" outside the outage window; {heartbeatLogs.WorkerHeartbeatFailuresDuringOutage} more inside it are the outage's own"))),
            "auth_service_timeouts" => report.ServiceLogs is not { } timeoutLogs
                ? Measurement.Skip("the service logs are judged once the services stopped, by StackStressGenerator judge, which tools/Test-Load.ps1 runs")
                : Measurement.Of(
                    timeoutLogs.AuthServiceTimeouts,
                    "worker log lines that name auth_service_timeout over the run"
                        + (report.Outage is null ? string.Empty : Invariant($" outside the outage window; {timeoutLogs.AuthServiceTimeoutsDuringOutage} more inside it are the outage's own"))),
            "burst_incomplete_accounts" => MeasureBurst(report),
            "worker_loop_failures" => worker is null
                ? Measurement.Missing("no worker performance file was read.")
                : worker.RunCoverageGap is { } loopGap
                    ? Measurement.Missing(loopGap)
                    : Measurement.Of(
                        worker.RunLoopStepFailures + worker.RunLoopIsolatedFailures,
                        Invariant($"{worker.RunLoopStepFailures} failed loop steps and {worker.RunLoopIsolatedFailures} failures of single players or peers in {worker.RunIntervals} worker intervals of the run")),
            "outage_notice_mismatches" => MeasureOutage(report, outage => outage.BotsAcrossOutage == 0
                ? Measurement.Missing("no bot was joined across the outage.")
                : Measurement.Of(
                    outage.BotsAcrossOutage - outage.BotsWithOneNoticeEach,
                    Invariant($"{outage.BotsWithOneNoticeEach} of {outage.BotsAcrossOutage} bots joined across the outage heard one unavailable and one available notice; {outage.UnavailableNotices} and {outage.AvailableNotices} in all")
                        + (outage.OtherNotices.Count == 0 ? string.Empty : "; " + string.Join(", ", outage.OtherNotices)))),
            "outage_kill_corpses_missing" => MeasureOutage(report, outage => Measurement.Of(
                outage.KillCorpsesMissing,
                Invariant($"{outage.KillsWhileSavingPaused} kills while saving was paused, {outage.KillCorpsesSeen} of their corpses seen within {StressOutageBot.KillCorpseWait.TotalSeconds:0} s"))),
            "outage_return_seconds" => MeasureOutage(report, outage => report.ServiceLogs is null
                ? Measurement.Skip("the worker's log is judged once the services stopped, by StackStressGenerator judge, which tools/Test-Load.ps1 runs")
                : outage.WorkerNoticedReturnSeconds is { } returned
                    ? Measurement.Of(
                        returned,
                        Invariant($"GameService was down {outage.MeasuredSeconds:0.0} s; the worker noticed the outage {outage.WorkerNoticedOutageSeconds:0.0} s after the stop and the return {returned:0.0} s after GameService was ready"))
                    : Measurement.Missing(outage.WorkerLogNote ?? "the worker logged no return.")),
            "outage_durable_recovery_seconds" => MeasureOutage(report, outage => outage.FirstDurableSuccessAfterReadySeconds is { } recovery
                ? Measurement.Of(
                    recovery,
                    Invariant($"{outage.BotsWithDurableSuccessAfterReturn} bots committed a durable action after their available notice"))
                : Measurement.Missing("no durable action committed after GameService was ready.")),
            GameServiceStopLongest => MeasureGameServiceStop(report.GameServiceStop!),
            "item_invariant_violations" => !hasDatabase
                ? Measurement.Skip("no durable items in worker-only mode")
                : report.Postgres?.ItemInvariants is { } invariants
                    ? MeasureItemInvariants(invariants, report.Shards?.OtherDatabases ?? [])
                    : Measurement.Missing("the item invariants were not checked."),
            "generator_poll_lateness_p99_ms" => report.GeneratorTiming?.PollLateness is { } lateness
                ? Measurement.Of(lateness.P99Ms, Invariant($"{lateness.Samples} poll rounds of the steady interval, worst {lateness.MaximumMs:0.0} ms"))
                : Measurement.Skip("no steady interval was measured"),
            "generator_route_queue_p99_ms" => report.GeneratorTiming is not { PlansRoutes: true }
                ? Measurement.Skip("the workload plans no routes")
                : report.GeneratorTiming.RouteQueue is { } queue
                    ? Measurement.Of(queue.P99Ms, Invariant($"{queue.Samples} route plans of the steady interval, worst {queue.MaximumMs:0.0} ms"))
                    : Measurement.Skip("no route was planned in the steady interval"),
            "network_proxy_lateness_p99_ms" => report.Network is not { } network
                ? Measurement.Skip("the run went through no network proxy")
                : network.Proxy is { } proxy
                    ? MeasureProxyLateness(proxy)
                    : network.ProxyNote is { } missing
                        ? Measurement.Missing(missing)
                        : Measurement.Skip("the proxy's counts are read once it stopped, by StackStressGenerator judge, which tools/Test-Load.ps1 runs"),
            _ => throw new InvalidOperationException($"The rule '{rule}' has no measurement.")
        };
    }

    // Over the database of the first group and those of the others, each with its own note.
    private static Measurement MeasureItemInvariants(StressItemInvariantSummary invariants, IReadOnlyList<StressPostgresSummary?> others)
    {
        var first = MeasureItemInvariants(invariants);
        return others.Aggregate(first, (sum, other) =>
        {
            var next = other?.ItemInvariants is { } held
                ? MeasureItemInvariants(held)
                : Measurement.Missing("the item invariants were not checked.");
            return new Measurement(sum.Value + next.Value, $"{sum.Note}; {other?.Database}: {next.Note}", false);
        });
    }

    // The fixture quantities and every violation of GameService's economy audit. A violation fails
    // the rule with its count; an audit that could not run every check measured nothing.
    private static Measurement MeasureItemInvariants(StressItemInvariantSummary invariants)
    {
        var note = Invariant($"fixture loot {invariants.ActualLootQuantity}/{invariants.ExpectedLootQuantity}, inventory item {invariants.ActualInventoryItemQuantity}/{invariants.ExpectedInventoryItemQuantity}; {invariants.Audit.Describe()}");
        return invariants.Violations > 0 || invariants.Audit.Ran
            ? Measurement.Of(invariants.Violations, note)
            : Measurement.Missing(note);
    }

    // The last fifth's average over the second fifth's, of the worst process; only a planned
    // steady interval of ten minutes or more is judged. The plan decides, not the measured
    // interval, so scheduling jitter at either end cannot take the rule away from a run. The
    // worker and the services are judged by their working set, which a host pays for. The generator
    // runs with server GC, whose working set follows the collector's commit decisions on a flat
    // heap, so it is judged by its managed heap, which it samples itself in every mode.
    private static Measurement MeasureMemoryGrowth(StressRunReport report)
    {
        var planned = TimeSpan.FromSeconds(report.Configuration.SteadyDurationSeconds);
        if (planned < MemoryRuleMinimumSteady)
        {
            return Measurement.Skip(Invariant($"a planned steady interval of {planned.TotalMinutes:0.0} minutes is shorter than the {MemoryRuleMinimumSteady.TotalMinutes:0} minutes the rule needs"));
        }

        var required = report.Configuration.Mode == "full-stack"
            ? new[] { "worker", "gameService", "directoryService", "generator" }
            : ["worker", "generator"];
        var trends = report.Soak?.Memory ?? [];
        var missing = required
            .Where(process => trends.All(trend => trend.Process != process || JudgedMemoryGrowth(trend) is null))
            .Select(process => (process == GeneratorProcess ? "the managed heap of " : "the working set of ") + process)
            .ToArray();
        if (missing.Length > 0)
        {
            return Measurement.Missing($"{string.Join(", ", missing)} was not sampled in every fifth of the steady interval.");
        }

        var measured = trends.Where(trend => JudgedMemoryGrowth(trend) is not null).ToArray();
        var worst = measured.MaxBy(trend => JudgedMemoryGrowth(trend)!.Value)!;
        return Measurement.Of(
            JudgedMemoryGrowth(worst)!.Value,
            "worst " + worst.Process + "; " + string.Join(
                ", ",
                measured.Select(trend => trend.Process == GeneratorProcess
                    ? Invariant($"{trend.Process} managed heap {trend.ManagedHeapGrowthMiB:+0.0;-0.0} MiB, slope {trend.ManagedHeapSlopeMiBPerHour:+0.0;-0.0} MiB/h, working set {trend.WorkingSetGrowthMiB:+0.0;-0.0} MiB, slope {trend.WorkingSetSlopeMiBPerHour:+0.0;-0.0} MiB/h")
                    : Invariant($"{trend.Process} {trend.WorkingSetGrowthMiB:+0.0;-0.0} MiB, slope {trend.WorkingSetSlopeMiBPerHour:+0.0;-0.0} MiB/h"))));
    }

    private static double? JudgedMemoryGrowth(StressMemoryTrend trend)
    {
        return trend.Process == GeneratorProcess ? trend.ManagedHeapGrowthMiB : trend.WorkingSetGrowthMiB;
    }

    // How much the two operation tables grew from the retention sample, taken once GameService's
    // retention window passed in the steady interval, to its end; the worse table is judged.
    private static Measurement MeasureRetainedTableGrowth(StressRunReport report)
    {
        if (RetentionNotApplicable(report) is { } skip)
        {
            return skip;
        }

        if (report.Soak?.Retention is not { } retention)
        {
            return Measurement.Missing("the retention sample or the count at the end of the steady interval was not taken.");
        }

        return Measurement.Of(
            Math.Max(retention.OperationGrowthPercent, retention.ChangeGrowthPercent),
            Invariant($"item_operations {retention.OperationsAtSample} to {retention.OperationsAtEnd} rows ({retention.OperationGrowthPercent:+0.0;-0.0} %), item_operation_changes {retention.ChangesAtSample} to {retention.ChangesAtEnd} ({retention.ChangeGrowthPercent:+0.0;-0.0} %), from {retention.SampleOffsetSeconds:0} s into the steady interval to its end"));
    }

    // The longest that a drift check of the steady interval saw an item operation due.
    private static Measurement MeasureRetentionLag(StressRunReport report)
    {
        if (RetentionNotApplicable(report) is { } skip)
        {
            return skip;
        }

        var drift = report.Soak?.Drift;
        return drift?.MaximumRetentionLagSeconds is { } lag
            ? Measurement.Of(lag, Invariant($"the worst of {drift.Samples} drift checks, with a retention window of {report.Configuration.Retention!.ItemHistorySeconds:0} s and passes every {report.Configuration.Retention.IntervalSeconds:0} s"))
            : Measurement.Missing("no drift check of the steady interval measured the retention lag.");
    }

    // Retention is judged only when the plan gave GameService's retention settings and the window
    // passes early enough in the planned steady interval to compare two samples after it.
    private static Measurement? RetentionNotApplicable(StressRunReport report)
    {
        if (report.Configuration.Mode != "full-stack")
        {
            return Measurement.Skip("no database in worker-only mode");
        }

        if (report.Configuration.Retention is not { } plan)
        {
            return Measurement.Skip("the plan passed no retention settings of GameService");
        }

        return plan.SampleOffsetSeconds is null
            ? Measurement.Skip(Invariant($"a retention window of {plan.ItemHistorySeconds:0} s and two passes of {plan.IntervalSeconds:0} s leave less than {StressRetentionPlan.MinimumComparison.TotalMinutes:0} minutes of the planned steady interval of {report.Configuration.SteadyDurationSeconds:0} s"))
            : null;
    }

    // The worse direction's lateness against the due time; a proxy that dropped packets because
    // it fell behind measured itself, whatever its lateness.
    private static Measurement MeasureProxyLateness(Mmorpg.Tools.NetworkImpairmentProxy.ProxyCountsReport proxy)
    {
        var overflow = proxy.ClientToServer.DroppedOverflow + proxy.ServerToClient.DroppedOverflow;
        if (overflow > 0)
        {
            return Measurement.Missing(Invariant($"the proxy fell behind and dropped {overflow} packets that its profile would have forwarded."));
        }

        if (proxy.ClientToServer.LatenessMs is not { } up || proxy.ServerToClient.LatenessMs is not { } down)
        {
            return Measurement.Missing("the proxy forwarded no packet in one direction.");
        }

        return Measurement.Of(
            Math.Max(up.P99, down.P99),
            Invariant($"client to server p99 {up.P99:0.000} ms, worst {up.Maximum:0.0} ms; server to client p99 {down.P99:0.000} ms, worst {down.Maximum:0.0} ms; the profile dropped {proxy.ClientToServer.DroppedPercent:0.00} % and {proxy.ServerToClient.DroppedPercent:0.00} %"));
    }

    private static Measurement MeasureGameplayP95(StressRunReport report)
    {
        if (report.Configuration.Workload == "lifecycle")
        {
            return Measurement.Skip("the lifecycle workload has no gameplay operations");
        }

        var operations = report.Gameplay.Operations
            .Where(operation => operation.Value.Requests > 0)
            .ToArray();
        if (operations.Length == 0)
        {
            return Measurement.Missing("no gameplay operation was sent.");
        }

        var unmeasured = operations.Where(operation => operation.Value.Latency is null).Select(operation => operation.Key).ToArray();
        if (unmeasured.Length > 0)
        {
            return Measurement.Missing($"no latency for {string.Join(", ", unmeasured)}.");
        }

        var worst = operations.MaxBy(operation => operation.Value.Latency!.P95Ms);
        return Measurement.Of(
            worst.Value.Latency!.P95Ms,
            "worst kind " + worst.Key + "; " + string.Join(
                ", ",
                operations.Select(operation => Invariant($"{operation.Key} {operation.Value.Latency!.P95Ms:0}"))));
    }

    private static Measurement MeasureBotFailures(StressRunReport report)
    {
        var bots = report.Bots;
        var notCompleted = Math.Max(0, bots.RequestedBots - bots.CompletedBots);
        var notLoggedOut = report.FullStack is { } fullStack
            ? Math.Max(0, fullStack.AdmittedBots - fullStack.LoggedOutBots)
            : 0;
        var codes = bots.FailureCodes.Count == 0
            ? null
            : string.Join(", ", bots.FailureCodes.Select(code => $"{code.Key} {code.Value}"));
        var note = $"{bots.CompletedBots}/{bots.RequestedBots} completed"
            + (report.FullStack is null ? string.Empty : $", {notLoggedOut} not logged out")
            + (codes is null ? string.Empty : $"; {codes}");
        return Measurement.Of(notCompleted + notLoggedOut, note);
    }

    // The burst accounts that did not end logged in or out within the burst's deadline, after
    // their waits for auth_busy; a refusal is counted, never a failure.
    private static Measurement MeasureBurst(StressRunReport report)
    {
        if (report.Configuration.Burst is not { } plan)
        {
            return Measurement.Skip("the run has no login or logout burst");
        }

        if (report.FullStack?.Burst is not { } burst)
        {
            return Measurement.Missing($"the {plan.Kind} burst of {plan.Accounts} accounts did not run.");
        }

        var failures = burst.FailureCodes.Count == 0
            ? string.Empty
            : "; failed " + string.Join(", ", burst.FailureCodes.Select(code => $"{code.Key} {code.Value}"));
        return Measurement.Of(
            burst.Incomplete,
            Invariant($"{burst.Kind} burst of {burst.Accounts} accounts, {burst.CompletedInTime} within {burst.DeadlineSeconds:0} s; {burst.Refusals} auth_busy refusals of {burst.RefusedAccounts} accounts and {burst.Retries} retries; median {burst.MedianSeconds:0.0} s, longest {burst.LongestSeconds:0.0} s; first requests within {burst.SendSpreadMilliseconds:0} ms{failures}"));
    }

    // Inside a GameService outage the failed requests are its own; the rule counts the others.
    private static Measurement MeasureHttpFailures(StressFullStackSummary fullStack, StressOutageSummary? outage)
    {
        var failures = fullStack.Operations.Where(operation => operation.Value.Failures > 0).ToArray();
        var explained = outage?.ExplainedHttpFailures ?? 0;
        var note = failures.Length == 0
            ? null
            : string.Join(", ", failures.Select(operation => $"{operation.Key} {operation.Value.Failures}"));
        if (outage is not null)
        {
            note = Invariant($"{explained} failed requests inside the outage window are its own") + (note is null ? string.Empty : "; all failures: " + note);
        }

        return Measurement.Of(failures.Sum(operation => operation.Value.Failures) - explained, note);
    }

    // Inside a GameService outage its refusals and the failures of the calls it cut off are
    // expected; the same answers outside it fail the rule like any other.
    private static Measurement MeasureGameplayFailures(StressRunReport report)
    {
        if (report.Outage is not { } outage)
        {
            return Measurement.Of(report.Gameplay.UnexpectedFailures, null);
        }

        var unexplained = outage.UnexplainedCodes.Count == 0
            ? string.Empty
            : "; outside the outage window: " + string.Join(", ", outage.UnexplainedCodes.Select(code => Invariant($"{code.Key} {code.Value}")));
        var others = report.Gameplay.Operations
            .Where(operation => operation.Value.UnexpectedRejections + operation.Value.Timeouts + operation.Value.IncompleteRequests > 0)
            .Select(operation => Invariant($"{operation.Key} {operation.Value.UnexpectedRejections} unexpected, {operation.Value.Timeouts} timed out, {operation.Value.IncompleteRequests} incomplete"))
            .ToArray();
        return Measurement.Of(
            report.Gameplay.UnexpectedFailures + outage.UnexplainedFailures,
            Invariant($"inside the outage window {outage.ExpectedRefusals} refusals with {StressOutageCodes.Unavailable}, {outage.ExpectedInFlightFailures} failures of calls it cut off, and {outage.ExplainedInventoryRefreshFailures} failed item reads are expected{unexplained}")
                + (others.Length == 0 ? string.Empty : "; other failures: " + string.Join(", ", others)));
    }

    // A rule of the GameService outage: not applicable without one, and missing without the
    // window that the script measured.
    private static Measurement MeasureOutage(StressRunReport report, Func<StressOutageSummary, Measurement> measure)
    {
        if (report.Outage is not { } outage)
        {
            return Measurement.Skip("the run has no GameService outage");
        }

        return outage.WindowProblem is { } problem
            ? Measurement.Missing(problem)
            : measure(outage);
    }

    // Without the window nothing says which operations met the stop, so nothing was measured.
    private static Measurement MeasureGameServiceStop(StressGameServiceStopSummary stop)
    {
        if (stop.WindowProblem is { } problem)
        {
            return Measurement.Missing(problem);
        }

        return stop.Operations.Count == 0
            ? Measurement.Skip("no operation was under way or due around the stop")
            : Measurement.Of(stop.Operations.LongestMs, stop.DescribeOperations());
    }

    private static string Invariant(FormattableString text)
    {
        return text.ToString(CultureInfo.InvariantCulture);
    }

    private static StressGeneratorOptionException Invalid(string source, string problem)
    {
        return new StressGeneratorOptionException($"The quality boundary '{source}' is invalid: {problem}");
    }

    internal sealed record Measurement(double? Value, string? Note, bool NotApplicable)
    {
        public static Measurement Of(double value, string? note) => new(value, note, false);

        public static Measurement Missing(string note) => new(null, note, false);

        public static Measurement Skip(string why) => new(null, "Not applicable: " + why + ".", true);
    }
}

// Strict JSON reading for the load files: an unknown property is an error.
public static class StrictJson
{
    public static void RequireObject(JsonElement element, string source, string what)
    {
        if (element.ValueKind != JsonValueKind.Object)
        {
            throw new StressGeneratorOptionException($"'{source}': {what} must be a JSON object.");
        }
    }

    public static void RequireOnly(JsonElement element, string source, string what, params string[] allowed)
    {
        foreach (var property in element.EnumerateObject())
        {
            if (!allowed.Contains(property.Name, StringComparer.Ordinal))
            {
                throw new StressGeneratorOptionException(
                    $"'{source}': {what} has the unknown property '{property.Name}'.");
            }
        }
    }

    public static string RequireString(JsonElement element, string name, string source, string what)
    {
        if (!element.TryGetProperty(name, out var value)
            || value.ValueKind != JsonValueKind.String
            || string.IsNullOrWhiteSpace(value.GetString()))
        {
            throw new StressGeneratorOptionException($"'{source}': {what} needs the text '{name}'.");
        }

        return value.GetString()!;
    }
}
