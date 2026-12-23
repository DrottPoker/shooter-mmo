using System.Globalization;
using System.Text.RegularExpressions;
using Mmorpg.Tools.StackStressGenerator;

namespace Mmorpg.Tools.Benchmark;

internal enum FindingKind
{
    Correctness,
    MissingEvidence,
    Optimization
}

// Gain is an upper bound in points of the suite's 100. Null when the finding cannot be expressed in points.
internal sealed record Finding(FindingKind Kind, string Title, decimal? Gain, string[] Tasks, string[] Next,
    string[] Measured, string[] Hypotheses);

internal static class Opportunities
{
    private const int TicksPerSecond = 30;
    private const string GenericFailure = "Load tool failed the workload.";

    // Every lost point belongs to exactly one finding, so the gains add up to the loss of the measured tasks.
    internal static Finding[] Rank(SavedRun run)
    {
        if (run.Live != null)
        {
            return Rank(run.Live);
        }
        // Another engine lost its points by other rules.
        if (run.Suite is not { } suite || run.Report.Scores is not { } card || run.Execution?.Environment.Engine is { } engine && engine != LoadRunner.Version)
        {
            return [];
        }
        List<Finding> findings = [];
        var definition = suite.Definition;
        var tasks = Execution.Select(definition, run.Report.Selection).ToDictionary(t => t.Id);
        foreach (var task in card.Tasks.Where(t => t.Verdict > Verdict.Failed).OrderByDescending(t => t.Verdict))
        {
            bool critical = task.Verdict == Verdict.Critical;
            findings.Add(new(critical ? FindingKind.Correctness : FindingKind.MissingEvidence,
                critical ? $"Fix the critical error in {task.Id}" : $"Measure {task.Id} again, {task.Verdict.ToString().ToLowerInvariant()}",
                null, [task.Id], [$"{Number(Share(definition, tasks[task.Id]))} points have no score until then."], task.Reasons, []));
        }

        var unfinished = run.Report.Observations.Where(o => o.Unfinished).Select(o => o.Sample.TaskId).ToHashSet();
        foreach (var task in card.Tasks.Where(t => t.Score.HasValue && unfinished.Contains(t.Id)))
        {
            findings.Add(new(FindingKind.Correctness, $"Finish {task.Id}", Share(definition, tasks[task.Id]), [task.Id],
                ["A task that the game cannot complete has no points."], task.Reasons, []));
        }
        var scored = card.Tasks.Where(t => t.Score.HasValue && !unfinished.Contains(t.Id)).Select(t => (Score: t, Task: tasks[t.Id],
            Share: Share(definition, tasks[t.Id]), Causes: Causes(t, definition.MetricsFor(tasks[t.Id]), run.Report.Observations))).ToArray();
        foreach (var group in scored.Where(t => t.Causes.Length == 1 && definition.MetricsFor(t.Task).All(m => m.Name != t.Causes[0]))
            .GroupBy(t => t.Causes[0]))
        {
            findings.Add(new(Kind(group.Key), $"Fix {group.Key}",
                group.Sum(t => PassLoss(t.Score, t.Share)), [.. group.Select(t => t.Score.Id)], ["Passing the task recovers these points."],
                [.. group.SelectMany(t => t.Score.Reasons.Select(r => $"{t.Score.Id}: {r}"))], []));
        }
        foreach (var task in scored.Where(t => t.Causes.Length > 1))
        {
            string[] reasons = [.. task.Score.Reasons.Where(r => r != GenericFailure)];
            findings.Add(new(task.Causes.Min(Kind), $"Pass {task.Score.Id}, which misses several requirements", PassLoss(task.Score, task.Share),
                [task.Score.Id], ["All of these must be met before the pass points return."],
                [.. reasons, .. task.Causes.Where(c => !reasons.Any(r => Cause(r) == c))], []));
        }
        foreach (var metric in definition.Metrics)
        {
            decimal gain = 0;
            List<string> next = [];
            List<string> affected = [];
            List<string> measured = [];
            List<string> hypotheses = [];
            foreach (var (score, task, share, causes) in scored)
            {
                // The metric of another area or category.
                if (!score.Metrics.TryGetValue(metric.Name, out var distribution))
                {
                    continue;
                }
                decimal value = distribution.Median;
                decimal points = Scoring.Points(metric, value);
                bool blocks = causes.Length == 1 && causes[0] == metric.Name;
                decimal loss = share * metric.Weight / 100 * (100 - points) / 100 + (blocks ? PassLoss(score, share) : 0);
                if (loss == 0 && !blocks)
                {
                    continue;
                }
                gain += loss;
                affected.Add(score.Id);
                next.Add(Next(score, metric, value, points, share, blocks));
                measured.Add($"{score.Id}: {metric.Name} {Number(value)} {metric.Unit}" +
                    (metric.Name == "simulation_tick_p99_ms" ? ", a histogram upper bound" : ""));
                Explain(score, metric.Name, measured, hypotheses);
            }
            if (affected.Count != 0)
            {
                findings.Add(new(FindingKind.Optimization, $"{(metric.LowerIsBetter ? "Lower" : "Raise")} {metric.Name}", gain,
                    [.. affected], [.. next], [.. measured], [.. hypotheses]));
            }
        }
        return [.. findings.OrderBy(f => f.Kind).ThenByDescending(f => f.Gain ?? decimal.MaxValue).ThenBy(f => f.Title, StringComparer.Ordinal)];
    }

    // The performance points that a failed task holds back until it passes.
    private static decimal PassLoss(TaskScore task, decimal share) =>
        task.Verdict == Verdict.Failed ? share * task.Score!.Value * (1 - Scoring.FailedShare) / Scoring.FailedShare / 100 : 0;

    // A missed count is lost or wrong work. A missed time or rate is slow work.
    private static FindingKind Kind(string cause) =>
        ClientEvidence.Metrics.ContainsKey(cause) || LiveEvidence.Metrics.ContainsKey(cause) ||
        LoadEvidence.BurstMetrics.ContainsKey(cause) || ShardsEvidence.Metrics.ContainsKey(cause) ||
        // The live checks end in their unit.
        Regex.IsMatch(cause, @"\Aplayer\.\w+(Ms|Percent)\z") ||
        StressQualityBoundary.KnownRules.TryGetValue(cause, out var rule) && rule.Unit != "count"
            ? FindingKind.Optimization : FindingKind.Correctness;

    // Live checks have no weights yet, so their findings carry no points.
    private static Finding[] Rank(LiveReport live)
    {
        List<Finding> findings = [];
        if (live.Status > Verdict.Failed || live.Status == Verdict.Failed && live.Checks.All(c => c.Met))
        {
            findings.Add(new(live.Status is Verdict.Critical or Verdict.Failed ? FindingKind.Correctness : FindingKind.MissingEvidence,
                $"The live run is {live.Status.ToString().ToLowerInvariant()}", null, [live.Case], [], live.Issues, []));
        }
        findings.AddRange(live.Checks.Where(c => !c.Met).Select(c => new Finding(
            c.Minimum == c.Maximum ? FindingKind.Correctness : FindingKind.Optimization, $"Meet {c.Name}", null, [live.Case],
            [Expected(c)], [FormattableString.Invariant($"{c.Name} measured {c.Actual:0.###} in {c.Source}")], [])));
        return [.. findings.OrderBy(f => f.Kind)];
    }

    internal static string Expected(Requirement check) => check.Minimum == check.Maximum
        ? FormattableString.Invariant($"Required: {check.Minimum:0.###}")
        : check.Maximum >= int.MaxValue ? FormattableString.Invariant($"Required: at least {check.Minimum:0.###}")
        : check.Minimum <= 0.01 ? FormattableString.Invariant($"Required: at most {check.Maximum:0.###}")
        : FormattableString.Invariant($"Required: {check.Minimum:0.###} to {check.Maximum:0.###}");

    // The task's part of the suite's 100 points. Diagnostic and reserved tasks have none.
    internal static decimal Share(Suite suite, BenchmarkTask task)
    {
        var category = suite.Categories.Single(c => c.Name == task.Category);
        return suite.Areas[category.Area] * category.Weight * task.Weight / 10000m;
    }

    internal static string[] Causes(TaskScore task, Metric[] metrics, Observation[] observations)
    {
        if (task.Verdict != Verdict.Failed)
        {
            return [];
        }
        var samples = observations.Where(o => o.Sample.TaskId == task.Id).ToArray();
        var causes = metrics.Where(m => samples.Any(s => m.LowerIsBetter ? s.Values[m.Name] > m.Limit : s.Values[m.Name] < m.Limit))
            .Select(m => m.Name).ToList();
        causes.AddRange(task.Reasons.Where(r => r != GenericFailure).Select(Cause));
        return causes.Count == 0 ? ["the workload that the load tool failed"] : [.. causes.Distinct()];
    }

    // Repetitions word the same problem with different numbers.
    private static string Cause(string reason)
    {
        if (Regex.Match(reason, @"\A(.+?) -?[0-9.]+ misses ") is { Success: true } missed)
        {
            return missed.Groups[1].Value;
        }
        string first = reason.Split(' ')[0];
        return StressQualityBoundary.KnownRules.ContainsKey(first) || ClientEvidence.Metrics.ContainsKey(first) ? first
            : reason.StartsWith(first + " count ", StringComparison.Ordinal) ? $"the low {first} count" : reason;
    }

    private static string Next(TaskScore task, Metric metric, decimal value, decimal points, decimal share, bool blocks)
    {
        string id = task.Id;
        // A failed task gains only its share until it passes.
        decimal earned = share * (task.Verdict == Verdict.Failed ? Scoring.FailedShare : 1);
        var knots = metric.LowerIsBetter
            ? metric.Curve.Where(p => p.Value < value && p.Points > points).OrderByDescending(p => p.Value)
            : metric.Curve.Where(p => p.Value > value && p.Points > points).OrderBy(p => p.Value);
        string sign = metric.LowerIsBetter ? "at most" : "at least";
        string text = knots.FirstOrDefault() is { } knot
            ? $"{id}: {sign} {Number(knot.Value)} {metric.Unit} gives {Gain(earned * metric.Weight / 100 * (knot.Points - points) / 100)} points"
            : $"{id}: at full performance points";
        return blocks ? $"{text}, {sign} {Number(metric.Limit)} {metric.Unit} in every sample passes the task and gives {Number(PassLoss(task, share))} more" : text;
    }

    // The breakdown is measured. That a cheaper phase would move the metric is a guess until tested.
    private static void Explain(TaskScore task, string metric, List<string> measured, List<string> hypotheses)
    {
        const string prefix = "detail.phaseMsPerSecond.";
        var phases = task.Metrics.Where(p => p.Key.StartsWith(prefix, StringComparison.Ordinal))
            .Select(p => (Name: p.Key[prefix.Length..], Cost: p.Value.Median)).OrderByDescending(p => p.Cost).ToArray();
        decimal total = phases.Sum(p => p.Cost);
        if (metric == "simulation_tick_p99_ms" && total > 0)
        {
            measured.Add($"{task.Id}: worker phases {string.Join(", ", phases.Take(3).Select(p => $"{p.Name} {Number(p.Cost)} ms/s ({Number(p.Cost / total * 100)}%)"))}");
            decimal average = total / TicksPerSecond;
            measured.Add($"{task.Id}: all phases together average {Number(average)} ms per tick");
            hypotheses.Add(task.Metrics[metric].Median > 10 * average
                ? $"{task.Id}: the slowest ticks are far above that average. Look for waits, garbage collection or bursts before optimizing a phase."
                : $"{task.Id}: {phases[0].Name} is the largest average phase. Profile the slowest ticks to see whether it also causes the p99.");
        }
        else if (metric == "input_acknowledgement_p99_ms" && task.Metrics.TryGetValue("detail.completionQueuePeak", out var queue))
        {
            measured.Add($"{task.Id}: completed operations queue peak {Number(queue.Maximum)}");
            hypotheses.Add($"{task.Id}: slow ticks or queued operations may delay acknowledgements. Compare with the tick time first.");
        }
        else if (metric == "remote_update_rate_p5_hz" && task.Metrics.TryGetValue("detail.outKiBPerPlayerSecond", out var bytes))
        {
            measured.Add($"{task.Id}: {Number(bytes.Median)} KiB sent per player and second");
            hypotheses.Add($"{task.Id}: the snapshot byte budget or density may defer updates. Check the paired replication layouts.");
        }
        else if (metric.StartsWith("item_move_", StringComparison.Ordinal) &&
            task.Metrics.TryGetValue("detail.gameService.cpuCores", out var cores) &&
            task.Metrics.TryGetValue("detail.db.maximumIdleInTransactionConnections", out var held))
        {
            measured.Add($"{task.Id}: GameService used {Number(cores.Median)} processors, and up to {Number(held.Maximum)} database connections sat inside a transaction between two statements");
            hypotheses.Add($"{task.Id}: item moves wait for a free database connection when most of the pool is held like that. Fewer statements per move free them sooner.");
        }
        else if (metric == "frame_p95_ms" && task.Metrics.TryGetValue("detail.gpuP95Ms", out var gpu))
        {
            measured.Add($"{task.Id}: graphics card p95 {Number(gpu.Median)} ms");
            hypotheses.Add(gpu.Median >= 0.9m * task.Metrics[metric].Median
                ? $"{task.Id}: the graphics card needs most of the frame. Compare a lower render scale before optimizing scripts."
                : $"{task.Id}: the graphics card is done before the frame ends, so the processor side is the likelier limit. Profile the main and render threads.");
        }
    }

    private static string Gain(decimal points) => points is > 0 and < 0.005m ? "less than 0.01" : Number(points);

    private static string Number(decimal value) => value.ToString("0.##", CultureInfo.InvariantCulture);
}
