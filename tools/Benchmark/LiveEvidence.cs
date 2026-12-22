using System.Text.RegularExpressions;
using Mmorpg.Tools.NetworkImpairmentProxy;
using Mmorpg.Tools.StackStressGenerator;

namespace Mmorpg.Tools.Benchmark;

// Turns a judged live run into a scored sample: two release clients among the bots of one case.
internal static class LiveEvidence
{
    internal const string Area = "end-to-end";
    internal const string Result = "integrated.json";
    internal static readonly string[] Players = ["BenchA", "BenchB"];

    // The scored metrics with their units. Response times count in percent of what the network
    // profile allows, so one curve fits every profile. Lower is better for all of them.
    internal static readonly IReadOnlyDictionary<string, string> Metrics = new Dictionary<string, string>
    {
        ["world_response_p95_percent"] = "percent",
        ["item_response_p95_percent"] = "percent",
        ["remote_starved_percent"] = "percent"
    };

    // Two players without a limit would take what the server and the bots on the same computer need.
    internal const int FrameLimit = 120;

    // The stack writes this before it stops anything, when a player failed while the load still worked.
    internal const string PlayerFailed = "player.failed";

    // The encounter takes up to half a minute, and the rest must hold enough repetitions.
    internal const int MinimumSeconds = 120;

    // What the players repeat until the load ends, with the fewest that prove a full measurement.
    private static readonly Dictionary<string, double> PerMinute = new() { ["turn"] = 10, ["swap"] = 5, ["mend"] = 1 };

    // Why a player could not go on after the steady load began, or null.
    internal static string? Failure(string raw) => Path.Combine(raw, PlayerFailed) is var path && File.Exists(path)
        ? File.ReadAllText(path).Trim() : null;

    internal static Dictionary<string, decimal> Measure(IReadOnlyCollection<Response> responses, Link link, int seconds,
        double starvedPercent, List<Requirement> checks)
    {
        Dictionary<string, decimal> values = new() { ["remote_starved_percent"] = (decimal)starvedPercent };
        void Percent(string metric, params string[] actions)
        {
            double[] times = [.. responses.Where(r => actions.Contains(r.Action)).Select(r => r.Milliseconds).Order()];
            if (times.Length != 0)
            {
                values[metric] = Math.Round((decimal)(Percentile(times, 95) / link.ResponseMs * 100), 2);
            }
        }
        Percent("world_response_p95_percent", "turn", "mend");
        Percent("item_response_p95_percent", "swap");
        foreach (var (action, rate) in PerMinute)
        {
            double[] times = [.. responses.Where(r => r.Action == action).Select(r => r.Milliseconds).Order()];
            if (seconds >= MinimumSeconds)
            {
                checks.Add(new("endToEnd", $"measured {action}s", times.Length, Math.Ceiling(rate * seconds / 60), int.MaxValue, "BenchA.trace"));
            }
            if (times.Length != 0)
            {
                values[$"detail.{action}P50Ms"] = Math.Round((decimal)Percentile(times, 50), 1);
                values[$"detail.{action}P95Ms"] = Math.Round((decimal)Percentile(times, 95), 1);
                values[$"detail.{action}MaximumMs"] = Math.Round((decimal)times[^1], 1);
            }
        }
        return values;
    }

    // Measures fixed responses, so that a frozen suite notices other rules.
    internal static object Probe()
    {
        List<Requirement> checks = [];
        Response[] responses = [.. PerMinute.Keys.SelectMany((action, i) => Enumerable.Range(1, 90)
            .Select(n => new Response(Players[n % 2], action, 0, n * n * (i + 1) * TimeSpan.TicksPerMillisecond)))];
        return new
        {
            FrameLimit,
            measured = new[] { MinimumSeconds - 1, MinimumSeconds, 300 }
                .Select(seconds => Measure(responses, new(1000, 0), seconds, 1, checks)).ToArray(),
            checks
        };
    }

    // The load tool judges the instruments only after a complete load, not when a player stopped it. What
    // they had measured by then still counts.
    internal static bool GeneratorFellBehind(string root, IReadOnlyDictionary<string, decimal> values) =>
        new[] { "generator_poll_lateness_p99_ms", "generator_route_queue_p99_ms" }
            .Any(rule => values.TryGetValue(rule, out decimal value) && (double)value > Limit(root, rule));

    // Without its counts nothing shows that the proxy kept up.
    internal static bool ProxyFellBehind(string root, string raw, string profile)
    {
        if (profile == "none")
        {
            return false;
        }
        double limit = Limit(root, "network_proxy_lateness_p99_ms");
        try
        {
            var proxy = ProxyCountsReport.Parse(File.ReadAllText(Path.Combine(raw, "network-proxy.json")));
            return new[] { proxy.ClientToServer, proxy.ServerToClient }.Any(d => d.DroppedOverflow > 0 || d.LatenessMs?.P99 > limit);
        }
        catch (Exception ex) when (LoadEvidence.Missing(ex))
        {
            return true;
        }
    }

    private static double Limit(string root, string rule) =>
        StressQualityBoundary.Load(Path.Combine(root, StressLoadPlanRequest.DefaultQualityBoundaryPath))
            .Rules.Single(r => r.Rule == rule).Limit;

    // The nearest measured value, so a percentile is always one that a player had.
    internal static double Percentile(double[] ordered, int percent) =>
        ordered[Math.Max(0, (int)Math.Ceiling(ordered.Length * percent / 100d) - 1)];

    // A run counts as measured only with its judgment, which is written after the stack was cleaned up.
    internal static Attempt Recover(string directory, Attempt attempt)
    {
        string path = Path.Combine(directory, Result);
        if (!File.Exists(path))
        {
            return attempt;
        }
        var report = Files.Read<LiveReport>(path);
        return report.Status switch
        {
            Verdict.Passed => attempt with { Status = "measured", ExitCode = 0 },
            Verdict.Failed or Verdict.Critical => attempt with { Status = "measured", ExitCode = 1 },
            Verdict.Invalid => attempt with { Status = "invalid", ExitCode = 4 },
            _ => attempt
        };
    }

    internal static Observation Read(string directory, Attempt attempt, BenchmarkTask task, EnvironmentStamp stamp)
    {
        Observation Stop(Verdict verdict, params string[] reasons) => new(attempt.Sample, verdict, [], [], reasons);
        string crash = Path.Combine(directory, "crash");
        if (attempt.Status is "critical" || File.Exists(crash))
        {
            string cause = File.Exists(crash) ? File.ReadAllText(crash).Trim() : "";
            return Stop(Verdict.Critical, cause.Length == 0 ? "Live run crashed." : $"Live run crashed. {cause}.");
        }
        try
        {
            var report = Files.Read<LiveReport>(Path.Combine(directory, Result));
            if (report.Id != attempt.Id || report.Case != task.Scenario || report.Profile != task.Network ||
                report.Commit != stamp.Commit || report.Dirty != stamp.Dirty)
            {
                return Stop(Verdict.Invalid, "Live result differs from the planned run.");
            }
            if (report.Unfinished)
            {
                return Stop(Verdict.Failed, report.Issues) with { Unfinished = true };
            }
            Dictionary<string, decimal> values = new(report.Metrics ?? []);
            foreach (var check in report.Checks)
            {
                values.TryAdd("detail." + check.Name.Replace(' ', '-'), (decimal)Math.Clamp(check.Actual, -1e18, 1e18));
            }
            return new(attempt.Sample, report.Status, values, report.Activity ?? [], [.. report.Issues, .. Reasons(report.Checks)]);
        }
        catch (Exception ex) when (LoadEvidence.Missing(ex) || ex is InvalidDataException)
        {
            return Stop(Verdict.Incomplete, "Missing or malformed live evidence.");
        }
    }

    // Both players meet the same limits, so only the worse one is named. The load tool words its own
    // rules, and the starved share is a metric.
    internal static IEnumerable<string> Reasons(IEnumerable<Requirement> checks) => checks
        .Where(c => !c.Met && !StressQualityBoundary.KnownRules.ContainsKey(c.Name) &&
            !c.Name.EndsWith(".remoteStarvedPercent", StringComparison.Ordinal))
        .GroupBy(c => Regex.Replace(c.Name, "^Bench[AB]\\.", "player."))
        .Select(group =>
        {
            var worst = group.MaxBy(c => Math.Max(c.Minimum - c.Actual, c.Actual - c.Maximum))!;
            return FormattableString.Invariant(
                $"{group.Key} {worst.Actual:0.####} misses {(worst.Actual < worst.Minimum ? worst.Minimum : worst.Maximum):0.####}.");
        });
}
