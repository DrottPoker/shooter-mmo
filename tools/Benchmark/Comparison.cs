using System.Globalization;

namespace Mmorpg.Tools.Benchmark;

internal enum Change
{
    Same,
    WithinVariation,
    Unconfirmed,
    Improved,
    Regressed,
    Changed
}

internal sealed record Delta(string Name, Distribution Before, int BeforeSamples, Distribution After, int AfterSamples,
    bool? LowerIsBetter, Change Change);

internal sealed record TaskChange(string Id, Verdict Before, Verdict After, Delta? Score, string Outcome, bool Record);

internal sealed record Comparison(string Before, string After, string BeforeCommit, string AfterCommit, bool Scored,
    decimal? BeforeScore, decimal? AfterScore, string[] Notes, TaskChange[] Tasks, Delta[] Values)
{
    // Set when both runs measured different game content.
    public string? ContentNote { get; init; }

    // Three samples a side, apart by half the wider spread. Pure noise passes in about 2 of 100 comparisons.
    internal const int ConfirmingSamples = 3;

    // Null when scores may be compared. A different suite alone still allows unchanged measurements.
    internal static string? Refusal(SavedRun before, SavedRun after, out bool onlySuite)
    {
        List<string> unlike = [];
        void Differ(bool differs, string what)
        {
            if (differs)
            {
                unlike.Add(what);
            }
        }
        onlySuite = false;
        Differ(before.Report.Kind != after.Report.Kind, "run kinds");
        Differ(before.Report.Selection != after.Report.Selection, "selections");
        if (before.Execution?.Environment is { } a && after.Execution?.Environment is { } b)
        {
            Differ(a.Machine != b.Machine, "hosts or runtimes");
            Differ(a.Engine != b.Engine, "engines");
            Differ(a.Workload != b.Workload, "load tools or service settings");
            Differ(a.Client != null && b.Client != null && (a.Client.Inputs != b.Client.Inputs || a.Client.Graphics != b.Client.Graphics),
                "client measurements or graphics drivers");
            onlySuite = unlike.Count == 0 && a.SuiteHash != b.SuiteHash;
            Differ(a.SuiteHash != b.SuiteHash, "suites");
        }
        else if (unlike.Count == 0)
        {
            Differ(before.Report.Profile != after.Report.Profile, "workloads, hosts or settings");
        }
        return unlike.Count == 0 ? null : $"The runs have different {string.Join(", ", unlike)}.";
    }

    internal static Comparison Create(SavedRun before, SavedRun after, IReadOnlyCollection<SavedRun> history)
    {
        string? refusal = Refusal(before, after, out bool onlySuite);
        if (refusal != null && !onlySuite)
        {
            throw new InvalidDataException(refusal);
        }
        string? content = before.Content is { } first && after.Content is { } second && first != second
            ? "The game content differs, so a change can come from the content as well as from the code." : null;
        List<string> notes = [];
        bool noisy = before.Noisy || after.Noisy;
        if (noisy)
        {
            notes.Add("At least one run has background load or partial evidence. No change is confirmed.");
        }
        foreach (var run in new[] { before, after })
        {
            notes.AddRange(run.Report.Warnings.Select(w => $"{run.Report.Id[..8]}: {w}"));
        }

        // A generation change never compares scores, only measurements whose definition stayed the same.
        var tasks = onlySuite ? Unchanged(before, after) : null;
        if (tasks != null)
        {
            notes.Insert(0, $"{refusal} Scores are not comparable. Showing {tasks.Count} tasks with unchanged measurements.");
        }
        // Two runs of one build are repeats of each other, so neither may borrow the other's samples.
        var pool = before.Source != null && before.Source == after.Source ? [] : history;
        var left = Samples(before, pool);
        var right = Samples(after, pool);
        List<Delta> values = [];
        foreach (string key in left.Keys.Intersect(right.Keys).Order(StringComparer.Ordinal))
        {
            if (tasks == null || !key.EndsWith(".points", StringComparison.Ordinal) &&
                tasks.Any(id => key.StartsWith(id + ".", StringComparison.Ordinal)))
            {
                values.Add(Judge(key, left[key], right[key], after.LowerIsBetter(key), noisy));
            }
        }
        var cards = (Before: before.Report.Scores, After: after.Report.Scores);
        if (tasks != null || cards.Before == null || cards.After == null)
        {
            return new(before.Report.Id, after.Report.Id, Commit(before), Commit(after), false, null, null, [.. notes], [], [.. values])
            { ContentNote = content };
        }

        var earlier = history.Where(r => r.Report.Id != after.Report.Id && r.Report.Date < after.Report.Date &&
            Refusal(r, after, out _) == null).ToArray();
        var changes = cards.After.Tasks.Select(task =>
        {
            var old = cards.Before.Tasks.Single(t => t.Id == task.Id);
            var score = values.SingleOrDefault(v => v.Name == task.Id + ".points");
            bool record = !after.Noisy && Best(earlier, task.Id) is { } best && task.Score > best.Score;
            return new TaskChange(task.Id, old.Verdict, task.Verdict, score, Outcome(old.Verdict, task.Verdict, score), record);
        }).ToArray();
        bool official = cards.Before.OfficialScore.HasValue && cards.After.OfficialScore.HasValue;
        if (!official)
        {
            notes.Insert(0, "Diagnostic runs. No official score comparison.");
        }
        return new(before.Report.Id, after.Report.Id, Commit(before), Commit(after), true,
            official ? cards.Before.OfficialScore : null, official ? cards.After.OfficialScore : null, [.. notes], changes, [.. values])
        { ContentNote = content };
    }

    internal static (decimal Score, SavedRun Run)? Best(IEnumerable<SavedRun> runs, string task)
    {
        (decimal Score, SavedRun Run)? best = null;
        foreach (var run in runs.Where(r => !r.Noisy).OrderBy(r => r.Report.Date).ThenBy(r => r.Report.Id, StringComparer.Ordinal))
        {
            decimal? score = run.Report.Scores?.Tasks.SingleOrDefault(t => t.Id == task)?.Score;
            if (score > (best?.Score ?? -1))
            {
                best = (score.Value, run);
            }
        }
        return best;
    }

    private static string Commit(SavedRun run) =>
        (run.Report.Commit ?? "unknown") + (run.Report.Dirty == true ? " + local changes" : "");

    private static HashSet<string> Unchanged(SavedRun before, SavedRun after)
    {
        static Dictionary<string, string> Measurements(SavedRun run) =>
            Execution.Select(run.Suite!.Definition, run.Report.Selection).ToDictionary(t => t.Id, t => Files.Fingerprint(new
            {
                task = t with { Weight = 0, Difficulty = 1, Category = "", Quick = false, DependsOn = [] },
                workload = run.Suite.Workloads[t.Id],
                live = run.Suite.Definition.AreaOf(t) == LiveEvidence.Area ? run.Suite.Live : null,
                BoundaryHash = run.Suite.Workloads[t.Id].Shards > 0 ? run.Suite.ShardsBoundaryHash : run.Suite.BoundaryHash
            }));
        var old = Measurements(before);
        return Measurements(after).Where(t => old.GetValueOrDefault(t.Key) == t.Value).Select(t => t.Key).ToHashSet();
    }

    // Every repetition of this run, and of comparable runs of the same source.
    private static Dictionary<string, List<decimal>> Samples(SavedRun run, IReadOnlyCollection<SavedRun> history)
    {
        var pool = history.Where(r => r.Report.Id != run.Report.Id && !r.Noisy && run.Source != null &&
            r.Source == run.Source && Refusal(r, run, out _) == null);
        Dictionary<string, List<decimal>> samples = [];
        void Add(string key, decimal value)
        {
            if (!samples.TryGetValue(key, out var list))
            {
                samples.Add(key, list = []);
            }
            list.Add(value);
        }
        foreach (var member in pool.Prepend(run))
        {
            if (member.Suite == null || member.Report.Scores == null)
            {
                foreach (var (key, value) in member.Report.Values)
                {
                    Add(key, value);
                }
                continue;
            }
            var measured = member.Report.Scores.Tasks.Where(t => t.Score.HasValue).ToDictionary(t => t.Id, t => t.Score!.Value);
            bool current = member.Execution?.Environment.Engine == LoadRunner.Version;
            if (!current)
            {
                // This engine may score differently, so an older run only offers the score it saved.
                foreach (var (task, score) in measured)
                {
                    Add(task + ".points", score);
                }
            }
            foreach (var sample in member.Report.Observations.Where(o => measured.ContainsKey(o.Sample.TaskId)))
            {
                string task = sample.Sample.TaskId + ".";
                foreach (var (key, value) in sample.Values)
                {
                    Add(task + key, value);
                }
                if (current)
                {
                    Add(task + "points", Scoring.SamplePoints(member.Suite, sample));
                }
            }
        }
        return samples;
    }

    internal static Delta Judge(string name, List<decimal> before, List<decimal> after, bool? lowerIsBetter, bool noisy)
    {
        var a = Scoring.DistributionOf(before);
        var b = Scoring.DistributionOf(after);
        decimal gap = Math.Max(b.Minimum - a.Maximum, a.Minimum - b.Maximum);
        decimal spread = Math.Max(a.Maximum - a.Minimum, b.Maximum - b.Minimum);
        Change change;
        if (a == b)
        {
            change = Change.Same;
        }
        else if (gap <= 0)
        {
            change = Change.WithinVariation;
        }
        else if (noisy || before.Count < ConfirmingSamples || after.Count < ConfirmingSamples || gap <= spread / 2)
        {
            change = Change.Unconfirmed;
        }
        else
        {
            change = lowerIsBetter == null ? Change.Changed
                : b.Median < a.Median == lowerIsBetter ? Change.Improved : Change.Regressed;
        }
        return new(name, a, before.Count, b, after.Count, lowerIsBetter, change);
    }

    private static string Outcome(Verdict before, Verdict after, Delta? score)
    {
        if (after == Verdict.Critical)
        {
            return before == Verdict.Critical ? "still critical" : "new critical error";
        }
        if (after > Verdict.Failed || before is Verdict.Incomplete or Verdict.Invalid)
        {
            return "no comparable result";
        }
        string suffix = score?.Change is Change.Improved or Change.Regressed ? "" : ", unconfirmed";
        return (before, after) switch
        {
            (Verdict.Failed or Verdict.Critical, Verdict.Passed) => "new pass" + suffix,
            (Verdict.Passed, Verdict.Failed) => "regression" + suffix,
            _ => score?.Change switch
            {
                Change.Improved => "better score",
                Change.Regressed => "worse score",
                Change.Unconfirmed => "score differs, unconfirmed",
                _ => "no change"
            }
        };
    }

    internal static string Describe(Change change) => change switch
    {
        Change.WithinVariation => "within variation",
        _ => change.ToString().ToLowerInvariant()
    };

    internal IEnumerable<string> Lines()
    {
        static string Number(decimal value) => value.ToString("0.####", CultureInfo.InvariantCulture);
        static string Range(Distribution d, int samples) => samples == 1 ? Number(d.Median)
            : $"{Number(d.Median)} [{Number(d.Minimum)} to {Number(d.Maximum)}, n={samples}]";
        yield return $"{Before[..8]} {BeforeCommit} -> {After[..8]} {AfterCommit}";
        if (ContentNote != null)
        {
            yield return "Note: " + ContentNote;
        }
        foreach (string note in Notes)
        {
            yield return "Note: " + note;
        }
        if (AfterScore.HasValue)
        {
            yield return FormattableString.Invariant($"Official points: {BeforeScore:F2} -> {AfterScore:F2}");
        }
        foreach (var task in Tasks)
        {
            string points = task.Score == null ? "" : $", {Range(task.Score.Before, task.Score.BeforeSamples)} -> {Range(task.Score.After, task.Score.AfterSamples)} points";
            yield return $"{task.Id}: {task.Before} -> {task.After}{points}, {task.Outcome}{(task.Record ? ", record" : "")}";
        }
        foreach (var value in Values.Where(v => !v.Name.EndsWith(".points", StringComparison.Ordinal)))
        {
            decimal difference = value.After.Median - value.Before.Median;
            yield return $"{value.Name}: {Range(value.Before, value.BeforeSamples)} -> {Range(value.After, value.AfterSamples)} " +
                $"({difference.ToString("+0.####;-0.####;0", CultureInfo.InvariantCulture)}) {Describe(value.Change)}";
        }
    }
}
