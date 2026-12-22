using System.Text.Json;
using System.Text.Json.Serialization;
using Mmorpg.Tools.StackStressGenerator;

namespace Mmorpg.Tools.Benchmark;

internal sealed record Requirement(string Area, string Name, double Actual, double Minimum, double Maximum, string Source)
{
    public bool Met => Actual >= Minimum && Actual <= Maximum;
}

internal sealed record TargetReport(bool Provisional, bool Passed, string? Blocker, LiveReport[] Reports)
{
    public DateTime? Evaluated { get; init; }
}

internal sealed record LiveReport(string Id, string Case, string Profile, string Identity, bool Reference,
    Verdict Status, List<Requirement> Checks, ActionTimeline? Timeline, string[] Issues)
{
    // The integrated runs record these for both players. Unlike settings never share an identity.
    private static readonly string[] Graphics = ["graphicsDevice", "graphicsApi", "screenWidth", "screenHeight", "qualityLevel",
        "targetFrameRate", "vSyncCount", "renderScale", "msaaSamples", "shadowDistance", "shadowResolution", "textureLimit"];

    // Missing in reports from before the dashboard.
    public DateTime? Started { get; init; }
    public string? Suite { get; init; }
    public string? Commit { get; init; }
    public bool? Dirty { get; init; }
    public string? Machine { get; init; }
    public string? LoadWarning { get; init; }

    // Missing in reports from before the scored live tasks.
    public Dictionary<string, decimal>? Metrics { get; init; }
    public Dictionary<string, int>? Activity { get; init; }

    // A player could not go on after the steady load began, so nothing else was judged.
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public bool Unfinished { get; init; }

    // Equal for runs of different builds on the same hosts, settings, load tools and case.
    public string? Comparable { get; init; }

    // Missing in reports from before it left Comparable.
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? Content { get; init; }

    public bool Passed => Status == Verdict.Passed && Checks.Count != 0 && Checks.All(c => c.Met);
    internal int ExitCode => Passed ? 0 : Status == Verdict.Passed ? 2 : Scoring.ExitCode(Status);
    public string? FirstFailure => Status is Verdict.Incomplete or Verdict.Invalid or Verdict.Critical
        ? Issues.FirstOrDefault() : Checks.Where(c => !c.Met)
            .Select(c => FormattableString.Invariant($"{c.Name} measured {c.Actual:F3}, expected {c.Minimum} to {c.Maximum} in {c.Source}"))
            .FirstOrDefault() ?? Issues.FirstOrDefault();

    // The percent of met requirements per area. Saved runs hold this name, but it says nothing of how
    // hard or how well, so no output calls it a score.
    public Dictionary<string, decimal> Scores => Checks.GroupBy(c => c.Area).ToDictionary(g => g.Key,
        g => Math.Round(100m * g.Count(c => c.Met) / g.Count(), 1));

    internal string Description()
    {
        string met = string.Join(", ", Checks.GroupBy(c => c.Area).Select(g => $"{g.Key} {g.Count(c => c.Met)} of {g.Count()}"));
        return $"{Case} {Profile}, provisional {Status}. {(met.Length == 0 ? "" : $"Requirements met: {met}. ")}{FirstFailure}".TrimEnd();
    }

    internal MeasurementRow Row()
    {
        var metrics = Checks.ToDictionary(c => c.Name, c => (decimal)c.Actual);
        foreach (var (name, value) in Metrics ?? [])
        {
            metrics[name] = value;
        }
        foreach (var (area, percent) in Scores)
        {
            metrics[area + " requirements met (percent)"] = percent;
        }
        if (Timeline != null)
        {
            metrics["clock uncertainty (ms)"] = (decimal)Timeline.Clock.UncertaintyMs;
            foreach (var action in Timeline.Actions)
            {
                string key = action.Player + "." + action.Action;
                metrics[key + ".workerMs"] = (decimal)action.WorkerMs;
                metrics[key + ".afterDeliveryMs"] = (decimal)action.AfterDeliveryMs;
                if (action.PredictionMs.HasValue)
                {
                    metrics[key + ".predictionMs"] = (decimal)action.PredictionMs.Value;
                }
            }
            foreach (var gaps in Timeline.Gaps.GroupBy(g => g.Role))
            {
                metrics[gaps.Key + ".longestGapMs"] = (decimal)gaps.Max(g => g.Milliseconds);
            }
        }
        return new(Case + " " + Profile + " " + Id[..8], Id, Status.ToString(),
            FirstFailure == null ? [] : [FirstFailure], metrics);
    }

    internal static LiveReport Read(string root, LiveSuite suite, string raw, int code)
    {
        string PathOf(string name) => Path.Combine(raw, name);
        JsonElement Document(string file) => JsonSerializer.Deserialize<JsonElement>(File.ReadAllText(PathOf(file)));
        var session = Files.Read<LiveSession>(PathOf("session.json"));
        var trial = suite.Cases[session.Case];
        var limits = suite.Limits;
        var link = suite.Profiles[session.Profile];
        var stamp = session.Stamp;
        var task = session.Task(trial);
        var attempt = new Attempt(new(task.Id, Integrated.Seed, 1), session.Id, code == 4 ? "invalid" : "measured", code);
        var observation = LoadEvidence.Read(raw, attempt, task, new(trial.Bots, "playing", 0, "", null), stamp);
        if (observation.Verdict != Verdict.Critical && !LoadEvidence.Judged(raw))
        {
            observation = LiveEvidence.GeneratorFellBehind(root, observation.Values)
                ? observation with { Verdict = Verdict.Invalid, Reasons = ["The load generator fell behind."] }
                : observation with { Verdict = Verdict.Incomplete, Reasons = ["The run ended before its final judgment."] };
        }
        var checks = new List<Requirement>();
        void Check(string area, string key, double actual, double min, double max, string file) =>
            checks.Add(new(area, key, actual, min, max, file));
        var issues = observation.Reasons.ToList();
        var status = observation.Verdict;
        var identity = "";
        bool reference = false;
        var started = session.Started;
        string? comparable = null;
        ActionTimeline? timeline = null;
        Dictionary<string, decimal>? metrics = null;
        void Flag(Verdict verdict, string issue)
        {
            status = verdict > status ? verdict : status;
            issues.Add(issue);
        }
        if (status is not (Verdict.Critical or Verdict.Invalid) && stamp.Engine == LoadRunner.Version && LiveEvidence.Failure(raw) is { } failure)
        {
            // What the stopped stack left behind says nothing more.
            return LiveEvidence.ProxyFellBehind(root, raw, session.Profile)
                ? Finish() with { Status = Verdict.Invalid, Issues = ["Nothing shows that the network proxy kept up. " + failure] }
                : Finish() with { Status = Verdict.Failed, Issues = [failure], Unfinished = true };
        }
        try
        {
            if (stamp.Engine != LoadRunner.Version)
            {
                throw new InvalidDataException($"Measured by engine {stamp.Engine}. Engine {LoadRunner.Version} cannot judge it.");
            }
            if (session.Suite != suite.Version || session.Configuration != Integrated.Configuration(root, suite) ||
                !Guid.TryParseExact(session.Id, "N", out _) || Path.GetFileName(Path.TrimEndingDirectorySeparator(raw)) != "benchmark-" + session.Id ||
                !File.Exists(PathOf("social.checked")) || !File.Exists(PathOf("client.done")) || !File.Exists(PathOf("generator.done")))
            {
                throw new InvalidDataException("Unfinished stack or incompatible configuration.");
            }
            var client = Files.Read<Participant>(PathOf("client.json"));
            var generator = Files.Read<Participant>(PathOf("generator.json"));
            var clientClock = Files.Read<ClockProbe>(PathOf("client.clock")).Window();
            var generatorClock = Files.Read<ClockProbe>(PathOf("generator.clock")).Window();
            clientClock.RequirePrecision(limits.ClockErrorMs);
            generatorClock.RequirePrecision(limits.ClockErrorMs);
            // Worker samples and generator windows already use UTC. Reject excessive skew.
            if (Math.Max(Math.Abs(generatorClock.EarliestMs), Math.Abs(generatorClock.LatestMs)) > limits.ClockErrorMs)
            {
                throw new InvalidDataException("Synchronize the generator and server clocks.");
            }
            var hosts = new[] { session.Server, client.Host, generator.Host };
            reference = session.Distributed && !stamp.Dirty && session.Profile == "normal" &&
                hosts.Distinct(StringComparer.OrdinalIgnoreCase).Count() == 3;
            if (reference)
            {
                var background = Document("machine-before.json");
                Check("server", "background processors", background.GetProperty("processors").GetDouble(),
                    0, 2.5, "machine-before.json");
                Check("server", "largest background process", background.GetProperty("largest").GetDouble(),
                    0, 0.75, "machine-before.json");
            }
            var summary = Document("summary.json");
            var report = Document("generator-report.json");
            long outageDrops = 0;
            if (session.Profile != "none")
            {
                var proxy = Document("network-proxy.json");
                if (proxy.GetProperty("profile").GetString() != session.Profile ||
                    proxy.GetProperty("seed").GetInt32() != Integrated.Seed)
                {
                    throw new InvalidDataException("Network proxy profile or seed differs from the plan.");
                }
                Check("endToEnd", "proxy clients", proxy.GetProperty("clientsSeen").GetInt32(), trial.Bots + 2,
                    int.MaxValue, "network-proxy.json");
                outageDrops = proxy.GetProperty("serverToClient").GetProperty("droppedOutage").GetInt64();
            }
            foreach (var item in summary.GetProperty("verdict").EnumerateArray())
            {
                var value = item.GetProperty("measured");
                var key = item.GetProperty("rule").GetString()!;
                if (value.ValueKind == JsonValueKind.Number && StressQualityBoundary.KnownRules.TryGetValue(key, out var rule))
                {
                    bool maximum = rule.Kind == StressRuleKind.Maximum;
                    double limit = item.GetProperty("limit").GetDouble();
                    // Memory and tables may shrink.
                    double floor = key is "process_memory_growth" or "retained_table_growth" ? long.MinValue : 0;
                    Check("server", key, value.GetDouble(), maximum ? floor : limit, maximum ? limit : long.MaxValue, "summary.json");
                }
            }
            var start = report.GetProperty("steadyStartedAt").GetDateTime();
            var end = report.GetProperty("steadyEndedAt").GetDateTime();
            started ??= start;
            const string worker = "worker-performance.jsonl";
            var intervals = StressWorkerPerformance.Parse(File.ReadLines(PathOf(worker))).OrderBy(i => i.IntervalEnd).ToArray();
            var steady = intervals.Where(i => i.IntervalStart >= start && i.IntervalEnd <= end).ToArray();
            if (steady.Length < StressLoadPlan.MinimumSteadyWorkerIntervals || intervals[^1].IntervalEnd <= end)
            {
                throw new InvalidDataException("Missing steady or post-departure worker intervals.");
            }
            double margin = StressLoadPlan.MetricsIntervalSeconds(trial.Seconds) + 1;
            if ((steady[0].IntervalStart - start).TotalSeconds > margin ||
                (end - steady[^1].IntervalEnd).TotalSeconds > margin ||
                steady.Zip(steady.Skip(1)).Any(pair => Math.Abs((pair.Second.IntervalStart - pair.First.IntervalEnd).TotalSeconds) > 1))
            {
                throw new InvalidDataException("Incomplete worker population coverage.");
            }
            int total = trial.Bots + 2;
            bool churn = StressLoadScenario.Load(Path.Combine(root, "tools/load/scenarios",
                trial.Scenario + ".json")).Playing?.Churn != null;
            Check("server", "steady seconds", (end - start).TotalSeconds, trial.Seconds - 0.1, trial.Seconds + 10, "generator-report.json");
            Check("server", "active minimum", steady.Min(i => i.Players), churn ? suite.MinimumChurnPlayers : total, total, worker);
            Check("server", "active peak", steady.Max(i => i.Players), churn ? suite.MinimumChurnPlayers : total, total, worker);
            Check("server", "remaining players", intervals[^1].Players, 0, 0, worker);
            Check("server", "remaining peers", intervals[^1].Peers, 0, 0, worker);
            Check("server", "synthetic players", steady.Max(i => i.Bots), 0, 0, worker);
            ActivityChecks(trial.Roster(root), observation.Activity, churn, trial.Seconds, checks);

            var bounds = JsonSerializer.Deserialize<JsonElement>(File.ReadAllText(Path.Combine(root,
                "tools/load/network-client-bounds.json"))).GetProperty("profiles").EnumerateArray()
                .Single(x => x.GetProperty("profile").GetString() == session.Profile);
            var graphics = new List<object>();
            var windows = new Dictionary<string, (long From, long Until)>();
            foreach (string role in LiveEvidence.Players)
            {
                string source = role + ".json";
                var data = Document(source);
                if (data.GetProperty("developmentBuild").GetBoolean() || data.GetProperty("runtime").GetString() != "IL2CPP" ||
                    data.GetProperty("platform").GetString() != "standalone release" ||
                    data.GetProperty("commit").GetString() != stamp.Commit || data.GetProperty("treeDirty").GetBoolean() != stamp.Dirty ||
                    !File.Exists(PathOf(role + ".played")))
                {
                    throw new InvalidDataException($"Missing or incompatible {role} release.");
                }
                if (!ClientEvidence.Rendered(data, LiveEvidence.FrameLimit, stamp.Client))
                {
                    Flag(Verdict.Invalid, $"{role} did not render 1920x1080 with the planned frame limit on the expected graphics card.");
                }
                var began = data.GetProperty("recordingStartUtc").GetDateTime();
                var ended = data.GetProperty("recordingEndUtc").GetDateTime();
                if (Math.Abs((began - start).TotalMilliseconds + clientClock.EarliestMs - generatorClock.EarliestMs) > 1500 ||
                    (ended - end).TotalMilliseconds + clientClock.LatestMs - generatorClock.EarliestMs < -100)
                {
                    throw new InvalidDataException($"The live window for {role} differs from the steady load.");
                }
                windows[role] = (began.Ticks, ended.Ticks);
                graphics.Add(Graphics.Select(k => data.GetProperty(k)).ToArray());
                var live = data.GetProperty("phases")[0];
                var frames = live.GetProperty("framesMs");
                var played = data.GetProperty("summary");
                void Limit(string name, double value, double max, double min = 0) =>
                    Check("client", role + "." + name, value, min, max, source);
                Limit("windowSeconds", live.GetProperty("seconds").GetDouble(), trial.Seconds + 5, trial.Seconds - 1);
                Limit("p95Ms", frames.GetProperty("p95").GetDouble(), limits.FrameP95, 0.01);
                Limit("p99Ms", frames.GetProperty("p99").GetDouble(), limits.FrameP99, 0.01);
                Limit("stallsOver50Ms", live.GetProperty("stallsOver50Ms").GetInt32(), Math.Ceiling(trial.Seconds / 60d));
                Limit("remoteStarvedPercent", played.GetProperty("remoteStarvedPercent").GetDouble(), limits.RemoteStarvedPercent);
                Limit("snapshots", played.GetProperty("ownerSnapshotFrames").GetDouble(), long.MaxValue, 1);
                foreach (var key in new[] { "hardSnapsPerMinute", "largestUnexplainedJumpMeters", "correctionP95Meters" })
                {
                    var value = key == "correctionP95Meters" ? played.GetProperty("correctionMeters").GetProperty("p95")
                        : played.GetProperty(key);
                    Limit(key, value.GetDouble(), bounds.GetProperty(key).GetDouble());
                }
                // The client only calls a gap over a second a silence. The snapshot age covers shorter ones.
                var silence = Math.Max(played.GetProperty("longestSilenceSeconds").GetDouble(),
                    played.GetProperty("largestSnapshotAgeSeconds").GetDouble()) * 1000;
                Check("endToEnd", role + ".silenceMs", silence, 0, link.OutageMs + link.ResponseMs, source);
                Check("endToEnd", role + ".remoteStallMs", played.GetProperty("longestRemoteStarvationSeconds").GetDouble() * 1000,
                    0, link.OutageMs + link.ResponseMs, source);
            }
            identity = Files.Fingerprint(new { stamp, session.Configuration, session.Server, client, generator, graphics });
            var hardware = new[] { client, generator }.Select(p => new { p.Host, p.Machine });
            comparable = Files.Fingerprint(new
            {
                session.Case,
                session.Profile,
                session.Configuration,
                session.Server,
                hardware,
                graphics,
                stamp.Machine,
                stamp.Workload,
                stamp.Engine
            });
            timeline = ActionTimeline.Read(new[] { "worker.trace", "BenchA.trace", "BenchB.trace" }
                .SelectMany(name => File.ReadLines(PathOf(name))).Select(Mark.Parse));
            // World loads block the client for seconds. Only gaps inside the live window are network gaps.
            timeline = timeline with
            {
                Clock = timeline.Clock.Intersect(clientClock),
                Gaps = timeline.Gaps.Where(g => g.Within(windows[g.Role].From, windows[g.Role].Until)).ToList()
            };
            timeline.Clock.RequirePrecision(limits.ClockErrorMs);
            if (link.OutageMs > 0 && trial.Seconds >= 90)
            {
                foreach (string role in LiveEvidence.Players)
                {
                    var recovered = timeline.Gaps.Where(g => g.Role == role && g.Expected(link, outageDrops)).ToArray();
                    Check("endToEnd", role + ".recoveredOutages", recovered.Length, 1, int.MaxValue, role + ".trace");
                }
            }
            foreach (var action in timeline.Actions)
            {
                int budget = action.Action switch
                {
                    "login" => limits.LoginMs,
                    "rejoin" => limits.RejoinMs,
                    _ => link.ResponseMs
                };
                Check("endToEnd", action.Player + "." + action.Action + "Ms", action.FrameMs, 0, budget, action.Player + ".trace");
            }
            // An answer after the load ended came from a server without its players.
            metrics = LiveEvidence.Measure([.. timeline.Responses.Where(r => r.Within(windows[r.Player].From, windows[r.Player].Until))],
                link, trial.Seconds, LiveEvidence.Players.Max(role => checks.Single(c => c.Name == role + ".remoteStarvedPercent").Actual), checks);
        }
        catch (Exception ex) when (ex is IOException or InvalidDataException or JsonException or KeyNotFoundException
            or InvalidOperationException or FormatException or OverflowException or IndexOutOfRangeException or ArgumentException)
        {
            Flag(Verdict.Incomplete, ex.Message);
        }
        if (status == Verdict.Passed && checks.Any(c => !c.Met))
        {
            status = Verdict.Failed;
        }
        return Finish();

        LiveReport Finish() => new(session.Id, session.Case, session.Profile, identity, reference, status, checks, timeline, issues.ToArray())
        {
            Started = started,
            Suite = session.Suite,
            Commit = stamp.Commit,
            Dirty = stamp.Dirty,
            Machine = SavedRun.Describe(stamp.Machine.Cpu, stamp.Machine.LogicalCores, stamp.Machine.MemoryBytes),
            LoadWarning = Report.LoadWarning(PathOf("background.json")),
            Comparable = comparable,
            Content = stamp.Load == null ? null : stamp.Content,
            Metrics = metrics,
            Activity = observation.Activity
        };
    }

    internal static void ActivityChecks(Dictionary<string, int> roster, Dictionary<string, int> activity,
        bool churn, int seconds, List<Requirement> checks)
    {
        void Require(string name, int min, int max = int.MaxValue) => checks.Add(new("server", name,
            activity.GetValueOrDefault(name, -1), min, max, "generator-report.json"));
        int bots = roster.Values.Sum() - 2;
        Require("joined", bots, bots);
        Require("completed", bots, bots);
        foreach (var (role, players) in roster)
        {
            int count = players - (role is "fighter" or "walker" ? 1 : 0);
            Require("roles." + role, count, count);
        }
        checks.Add(new("server", "walker actions",
            activity.GetValueOrDefault("steps") + activity.GetValueOrDefault("walkerExplorations"),
            ActivityFloor.For("steps", bots, activity, seconds), int.MaxValue, "generator-report.json"));
        foreach (var action in new[] { "kills", "yields", "sales" })
        {
            Require(action, ActivityFloor.For(action, bots, activity, seconds));
        }
        if (churn)
        {
            foreach (var action in new[] { "leaves", "rejoinsBody", "rejoinsSaved" })
            {
                Require(action, ActivityFloor.For(action, bots, activity, seconds));
            }
            Require("rejoinChecksFailed", 0, 0);
        }
    }

    internal static string? Blocker(LiveSuite suite, LiveReport[] reports)
    {
        var failed = reports.FirstOrDefault(r => !r.Passed);
        if (failed != null)
        {
            return $"{failed.Id} {failed.FirstFailure ?? failed.Status.ToString()}";
        }
        if (reports.Any(r => !r.Reference || r.Identity.Length == 0 || !suite.Target.Contains(r.Case)) ||
            reports.Select(r => r.Identity).Distinct().Count() != 1)
        {
            return "Expected distributed normal-profile runs with matching clean builds, hosts and settings.";
        }
        if (reports.DistinctBy(r => r.Id).Count() != reports.Length)
        {
            return "A run was reused.";
        }
        foreach (string name in suite.Target)
        {
            int count = reports.Count(r => r.Case == name);
            if (count != suite.Repetitions)
            {
                return $"{name} has {count} qualifying runs, expected {suite.Repetitions}.";
            }
        }
        return null;
    }

    internal static LiveReport Reopen(string root, LiveSuite suite, string path)
    {
        var receipt = Files.Read<Receipt>(Path.Combine(path, "receipt.json"));
        // Another engine recorded other files, which Read reports.
        if (Files.Read<LiveSession>(Path.Combine(path, "session.json")).Stamp.Engine == LoadRunner.Version &&
            receipt != Receipt.Capture(path, receipt.ExitCode))
        {
            throw new InvalidDataException($"Run changed after collection in {path}.");
        }
        return Read(root, suite, path, receipt.ExitCode);
    }

    internal static int Target(string root, LiveSuite suite, string[] paths)
    {
        var reports = paths.Select(path => Reopen(root, suite, path)).ToArray();
        var blocker = Blocker(suite, reports);
        string directory = Directory.CreateDirectory(Path.Combine(root, "artifacts/benchmarks/integrated",
            "target-" + Guid.NewGuid().ToString("N"))).FullName;
        Files.Write(Path.Combine(directory, "target.json"), new TargetReport(true, blocker == null, blocker, reports)
        {
            Evaluated = DateTime.UtcNow
        });
        StudyReport.Write(directory, "Target-1000 - provisional", reports.Select(r => r.Row()).ToArray());
        Console.WriteLine($"Target-1000 {(blocker == null ? "passed." : "not verified. " + blocker)} Evidence in {directory}");
        // Missing or untrustworthy evidence is not a measured failure.
        return blocker == null ? 0 : reports.Any(r => r.ExitCode == 1) ? 1 : 2;
    }
}
