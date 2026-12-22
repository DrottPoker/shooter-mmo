using System.Text.Json.Serialization;

namespace Mmorpg.Tools.Benchmark;

internal enum Verdict
{
    Passed,
    Failed,
    Incomplete,
    Invalid,
    Critical
}

internal sealed record Observation(Sample Sample, Verdict Verdict, Dictionary<string, decimal> Values,
    Dictionary<string, int> Activity, string[] Reasons)
{
    // The game could not complete the work, so there is nothing to measure. The task gets no points.
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public bool Unfinished { get; init; }
}
internal sealed record Distribution(decimal Minimum, decimal Median, decimal Maximum);
internal sealed record TaskScore(string Id, Verdict Verdict, decimal? Score, Dictionary<string, Distribution> Metrics,
    string[] Reasons);
internal sealed record ScoreCard(Verdict Verdict, TaskScore[] Tasks, Dictionary<string, decimal> Categories,
    Dictionary<string, decimal> Areas, decimal? OfficialScore);

internal static class Scoring
{
    // Every curve gives these points at its limit. The rest is headroom beyond what the game must do.
    internal const int PassPoints = 50;

    // A failed task keeps half its performance points, so it never scores above a pass and still shows progress.
    internal const decimal FailedShare = 0.5m;

    // 1 is a measured failure, 2 is evidence that cannot establish a result.
    internal static int ExitCode(Verdict verdict) => verdict switch
    {
        Verdict.Passed => 0,
        Verdict.Failed or Verdict.Critical => 1,
        _ => 2
    };

    internal static decimal Points(Metric metric, decimal value)
    {
        Point previous = metric.Curve[0];
        if (value <= previous.Value)
        {
            return previous.Points;
        }
        foreach (var next in metric.Curve.Skip(1))
        {
            if (value <= next.Value)
            {
                return previous.Points + (value - previous.Value) / (next.Value - previous.Value) *
                    (next.Points - previous.Points);
            }
            previous = next;
        }
        return previous.Points;
    }

    internal static Distribution DistributionOf(IEnumerable<decimal> values)
    {
        var ordered = values.Order().ToArray();
        int middle = ordered.Length / 2;
        return new(ordered[0], (ordered[middle] + ordered[(ordered.Length - 1) / 2]) / 2, ordered[^1]);
    }

    internal static ScoreCard Evaluate(ResolvedSuite manifest, string selection, Observation[] observations,
        bool referenceEnvironment)
    {
        var suite = manifest.Definition;
        var tasks = Execution.Select(suite, selection);
        var results = tasks.Select(t => EvaluateTask(t, manifest.Workloads[t.Id], suite.MetricsFor(t),
            observations.Where(o => o.Sample.TaskId == t.Id).ToArray())).ToArray();
        var verdict = results.Max(t => t.Verdict);
        Dictionary<string, decimal> categories = [];
        Dictionary<string, decimal> areas = [];
        foreach (var category in suite.Categories)
        {
            var members = suite.Tasks.Where(t => t.Category == category.Name).ToArray();
            if (members.All(t => results.Any(r => r.Id == t.Id && r.Score.HasValue)))
            {
                categories.Add(category.Name, members.Sum(t => t.Weight * results.Single(r => r.Id == t.Id).Score!.Value) / 100);
            }
        }
        foreach (string area in suite.Areas.Keys)
        {
            var members = suite.Categories.Where(c => c.Area == area).ToArray();
            if (members.All(c => categories.ContainsKey(c.Name)))
            {
                areas.Add(area, members.Sum(c => c.Weight * categories[c.Name]) / 100);
            }
        }

        bool official = selection == "full" && suite.Released && referenceEnvironment &&
            verdict is Verdict.Passed or Verdict.Failed && areas.Count == suite.Areas.Count;
        return new(verdict, results, categories, areas,
            official ? areas.Sum(a => suite.Areas[a.Key] * a.Value) / 100 : null);
    }

    // What one sample alone would score, to show how much repetitions vary.
    internal static decimal SamplePoints(ResolvedSuite manifest, Observation sample)
    {
        var suite = manifest.Definition;
        var task = suite.Tasks.Concat(suite.Studies?.Diagnostics ?? []).Single(t => t.Id == sample.Sample.TaskId);
        return EvaluateTask(task with { Seeds = [sample.Sample.Seed], Repetitions = 1 }, manifest.Workloads[task.Id], suite.MetricsFor(task),
            [sample with { Sample = sample.Sample with { Repetition = 1 } }]).Score ?? 0;
    }

    private static TaskScore EvaluateTask(BenchmarkTask task, Workload workload, Metric[] metrics, Observation[] samples)
    {
        var expected = Execution.Samples(task).ToHashSet();
        List<string> reasons = [];
        var verdict = Verdict.Passed;
        void Flag(Verdict status, string reason)
        {
            if (status > verdict)
            {
                verdict = status;
            }
            reasons.Add(reason);
        }

        foreach (var sample in samples)
        {
            if (!expected.Remove(sample.Sample))
            {
                Flag(Verdict.Invalid, "Duplicate or unexpected sample.");
            }
            if (sample.Verdict > verdict)
            {
                verdict = sample.Verdict;
            }
            reasons.AddRange(sample.Reasons);
            if (sample.Unfinished)
            {
                continue;
            }
            foreach (string activity in task.Activity)
            {
                int minimum = activity switch
                {
                    "joined" or "completed" or "shown" => workload.Bots,
                    "burst" => workload.BurstAccounts,
                    "mobs" => workload.Mobs,
                    "volley" or "replays" => 2,
                    _ => ActivityFloor.For(activity, workload.Bots, sample.Activity, task.DurationSeconds)
                };
                if (!sample.Activity.TryGetValue(activity, out int count))
                {
                    Flag(Verdict.Incomplete, $"Missing {activity} evidence.");
                }
                else if (count < minimum)
                {
                    Flag(Verdict.Failed, $"{activity} count {count} below {minimum}.");
                }
            }

            foreach (var metric in metrics)
            {
                if (!sample.Values.TryGetValue(metric.Name, out decimal value))
                {
                    Flag(Verdict.Incomplete, $"Missing {metric.Name}.");
                }
                else if (value < 0)
                {
                    Flag(Verdict.Invalid, $"Negative {metric.Name}.");
                }
                else if (metric.LowerIsBetter ? value > metric.Limit : value < metric.Limit)
                {
                    Flag(Verdict.Failed, FormattableString.Invariant($"{metric.Name} {value:0.####} misses {metric.Limit} {metric.Unit}."));
                }
            }
        }

        if (expected.Count != 0)
        {
            Flag(Verdict.Incomplete, $"Missing {expected.Count} required samples.");
        }
        Dictionary<string, Distribution> distributions = [];
        decimal? score = null;
        if (verdict == Verdict.Failed && samples.Any(s => s.Unfinished))
        {
            score = 0;
        }
        else if (verdict is Verdict.Passed or Verdict.Failed)
        {
            foreach (var metric in metrics)
            {
                distributions.Add(metric.Name, DistributionOf(samples.Select(s => s.Values[metric.Name])));
            }
            decimal performance = metrics.Sum(m => m.Weight * Points(m, distributions[m.Name].Median)) / 100;
            score = verdict == Verdict.Passed ? performance : performance * FailedShare;
            foreach (string name in samples[0].Activity.Keys)
            {
                if (samples.All(s => s.Activity.ContainsKey(name)))
                {
                    distributions.Add("detail.activity." + name, DistributionOf(samples.Select(s => (decimal)s.Activity[name])));
                }
            }
            foreach (string name in samples[0].Values.Keys.Where(n => n.StartsWith("detail.", StringComparison.Ordinal)))
            {
                if (samples.All(s => s.Values.ContainsKey(name)))
                {
                    distributions.Add(name, DistributionOf(samples.Select(s => s.Values[name])));
                }
            }
        }
        return new(task.Id, verdict, score, distributions, reasons.Distinct().ToArray());
    }
}
