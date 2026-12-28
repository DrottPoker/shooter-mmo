using System.Globalization;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace Mmorpg.Tools.Benchmark;

internal sealed record TargetState(bool Passed, string Reason);

internal sealed record DashboardTask(string Id, string Area, string Category, int? Difficulty, decimal? Share, int? Players,
    Verdict Verdict, decimal? Score, Dictionary<string, Distribution> Metrics, string[] Reasons);

internal sealed record CurvePoint(string Series, int Players, Dictionary<string, decimal> Values);

internal sealed record DashboardRun(string Id, DateTime Date, TargetState Target, string Kind, string Selection, string[] Areas, string? Suite,
    string? Engine, string? Commit, bool? Dirty, string Hardware, string Profile, string? Content, Verdict? Verdict, decimal? OfficialScore,
    Dictionary<string, decimal> AreaScores, string[] Unofficial, DashboardTask[] Tasks, string[] Critical, string[] Missing,
    string[] Warnings, Dictionary<string, decimal> Values, CurvePoint[] Curve, Finding[] Findings, Comparison? Previous,
    Comparison? Baseline, bool IsBaseline, double? Seconds, Dictionary<string, string> Links);

internal sealed record TaskRecord(string Task, string Selection, string Hardware, string Suite, decimal Score, string Run, string? Commit);

// Built from saved files only and without a build time, so the same runs always give the same bytes.
internal sealed record DashboardData(int Schema, string? Selected, DashboardRun[] Runs,
    TaskRecord[] Records, string[] Problems)
{
    internal static DashboardData Load(string artifacts, string? selected = null)
    {
        List<string> problems = [];
        var saved = SavedRun.ReadAll(artifacts, problems);
        string[] baselines = [];
        try
        {
            baselines = Baselines.Read(artifacts);
        }
        catch (Exception ex) when (ex is IOException or InvalidDataException or JsonException)
        {
            problems.Add($"baselines.json is unreadable. {ex.Message}");
        }
        problems.AddRange(baselines.Where(id => saved.All(r => r.Report.Id != id)).Select(id => $"Baseline {id} is not saved here."));
        if (selected != null && saved.All(r => r.Report.Id != selected))
        {
            throw new InvalidDataException($"Unknown run {selected}. Check -History.");
        }
        selected ??= (saved.FirstOrDefault(r => r.Suite != null) ?? saved.FirstOrDefault())?.Report.Id;
        var records = saved.Where(r => r.Suite != null && r.Report.Scores != null)
            .GroupBy(r => (r.Report.Profile, r.Report.Selection)).SelectMany(group => group.First().Report.Scores!.Tasks
                .Select(task => (Task: task.Id, Best: Comparison.Best(group, task.Id))).Where(t => t.Best != null)
                .Select(t => new TaskRecord(t.Task, group.Key.Selection, group.First().Hardware, group.First().Suite!.Definition.Version,
                    t.Best!.Value.Score, t.Best.Value.Run.Report.Id, t.Best.Value.Run.Report.Commit))).ToArray();
        var targets = ReadTargets(artifacts, problems);
        return new(1, selected, [.. saved.Select(r => Describe(r, saved, baselines, targets, artifacts))],
            records, [.. problems]);
    }

    private static TargetReport[] ReadTargets(string artifacts, List<string> problems)
    {
        string parent = Path.Combine(artifacts, "integrated");
        List<TargetReport> reports = [];
        foreach (string folder in (Directory.Exists(parent) ? Directory.GetDirectories(parent, "target-*") : []).Order(StringComparer.Ordinal))
        {
            try
            {
                reports.Add(Files.Read<TargetReport>(Path.Combine(folder, "target.json")));
            }
            catch (Exception ex) when (ex is IOException or InvalidDataException or JsonException)
            {
                problems.Add($"integrated/{Path.GetFileName(folder)} is unreadable. {ex.Message}");
            }
        }
        return [.. reports.OrderByDescending(r => r.Evaluated ?? DateTime.MinValue)];
    }

    // A pass belongs to the clean build it measured and never carries over to another one.
    private static TargetState Target(TargetReport[] evaluations, Report report)
    {
        static string? Commit(TargetReport target) => target.Reports.FirstOrDefault()?.Commit;
        if (evaluations.Length == 0)
        {
            return new(false, "No evaluation is saved.");
        }
        var own = report is { Commit: not null, Dirty: false } ? evaluations.FirstOrDefault(t => Commit(t) == report.Commit) : null;
        if (own != null)
        {
            return new(own.Passed, own.Blocker ?? FormattableString.Invariant($"{own.Reports.Length} reference runs passed on {own.Evaluated:yyyy-MM-dd}."));
        }
        var latest = evaluations[0];
        return new(false, $"This build was not evaluated. The latest evaluation, of {(Commit(latest) is { } other ? "commit " + other[..Math.Min(8, other.Length)] : "an unknown commit")}, " +
            (latest.Passed ? "passed." : "did not pass."));
    }

    private static DashboardRun Describe(SavedRun run, SavedRun[] all, string[] baselines, TargetReport[] targets, string artifacts)
    {
        var report = run.Report;
        // Another run of the same build is a repetition, not something to compare with.
        var others = all.Where(r => r.Report.Id != report.Id && (run.Source == null || r.Source != run.Source) &&
            Comparison.Refusal(r, run, out _) == null).ToArray();
        var previous = others.FirstOrDefault(r => r.Report.Date < report.Date);
        var baseline = others.FirstOrDefault(r => baselines.Contains(r.Report.Id));
        var tasks = Tasks(run);
        string kind = report.Kind == "live" ? "integrated" : "runs";
        var links = new Dictionary<string, string>();
        void Link(string name, string relative)
        {
            if (File.Exists(Path.Combine(artifacts, kind, report.Id, relative)))
            {
                links.Add(name, $"../{kind}/{report.Id}/{relative}");
            }
        }
        Link("Measurements", "report.html");
        foreach (var attempt in run.Execution?.Attempts ?? [])
        {
            string label = $"{attempt.Sample.TaskId} seed {attempt.Sample.Seed} #{attempt.Sample.Repetition} ({attempt.Id[..8]})";
            Link($"{label} tick phases", $"{attempt.Id}/worker-performance.jsonl");
            Link($"{label} generator", $"{attempt.Id}/generator-report.json");
            Link($"{label} client frames", $"{attempt.Id}/{ClientEvidence.Result}");
        }
        double seconds = run.Execution?.Attempts.Sum(a => a.Seconds ?? 0) ?? 0;
        return new(report.Id, report.Date, Target(targets, report), report.Kind, report.Selection, [.. tasks.Select(t => t.Area).Distinct().DefaultIfEmpty(Area(report.Kind))],
            run.Suite?.Definition.Version ?? run.Live?.Suite, run.Execution?.Environment.Engine, report.Commit, report.Dirty, run.Hardware,
            report.Profile, run.Content, run.Live?.Status ?? report.Scores?.Verdict, report.Scores?.OfficialScore, report.Scores?.Areas ?? [],
            Unofficial(run), tasks, Critical(run), Missing(run), report.Warnings, report.Kind == "benchmark" ? [] : report.Values, Curve(run),
            Opportunities.Rank(run), previous == null ? null : Comparison.Create(previous, run, all),
            baseline == null ? null : Comparison.Create(baseline, run, all), baselines.Contains(report.Id), seconds > 0 ? Math.Round(seconds) : null, links);
    }

    private static string Area(string kind) => kind == "crowd" ? "client" : "server";

    private static DashboardTask[] Tasks(SavedRun run)
    {
        if (run.Live is { } live)
        {
            return [.. live.Checks.Select(c => new DashboardTask(c.Name, c.Area == "endToEnd" ? "end-to-end" : c.Area, c.Source, null, null, null,
                c.Met ? Benchmark.Verdict.Passed : Benchmark.Verdict.Failed, null,
                new() { ["measured"] = Scoring.DistributionOf([run.Report.Values[c.Name]]) }, [Opportunities.Expected(c)]))];
        }
        if (run.Suite is not { } suite || run.Report.Scores is not { } card)
        {
            return [];
        }
        var tasks = Execution.Select(suite.Definition, run.Report.Selection).ToDictionary(t => t.Id);
        return [.. card.Tasks.Select(score =>
        {
            var task = tasks[score.Id];
            return new DashboardTask(score.Id, suite.Definition.Categories.Single(c => c.Name == task.Category).Area, task.Category,
                task.Difficulty, Opportunities.Share(suite.Definition, task), suite.Workloads[score.Id].Bots, score.Verdict, score.Score,
                score.Metrics, score.Reasons);
        })];
    }

    private static string[] Critical(SavedRun run) => run.Live is { } live
        ? live.Status == Benchmark.Verdict.Critical ? live.Issues : []
        : [.. (run.Report.Scores?.Tasks ?? []).Where(t => t.Verdict == Benchmark.Verdict.Critical)
            .Select(t => $"{t.Id}: {string.Join(" ", t.Reasons)}")];

    private static string[] Missing(SavedRun run)
    {
        if (run.Live is { } live)
        {
            return live.Status is Benchmark.Verdict.Incomplete or Benchmark.Verdict.Invalid ? live.Issues : [];
        }
        if (run.Suite is not { } suite || run.Report.Scores is not { } card)
        {
            return [];
        }
        List<string> missing = [.. card.Tasks.Where(t => t.Verdict is Benchmark.Verdict.Incomplete or Benchmark.Verdict.Invalid)
            .Select(t => $"{t.Id}: {string.Join(" ", t.Reasons)}")];
        string[] skipped = [.. suite.Definition.Tasks.Select(t => t.Id).Where(id => card.Tasks.All(t => t.Id != id))];
        if (skipped.Length != 0)
        {
            missing.Add($"Not part of this run: {string.Join(", ", skipped)}.");
        }
        missing.AddRange(new[] { "server", "client", "end-to-end" }.Where(a => !suite.Definition.Areas.ContainsKey(a))
            .Select(a => $"Suite {suite.Definition.Version} has no scored {a} tasks."));
        return [.. missing];
    }

    private static string[] Unofficial(SavedRun run)
    {
        if (run.Report.Scores is not { OfficialScore: null } card || run.Suite is not { } suite)
        {
            return run.Report.Scores == null ? ["Not a scored suite run."] : [];
        }
        List<string> reasons = [];
        if (!suite.Definition.Released)
        {
            reasons.Add($"Suite {suite.Definition.Version} is a draft.");
        }
        if (run.Report.Selection != "full")
        {
            reasons.Add("Only a Full run can be official.");
        }
        if (run.Report.Warnings.Length != 0)
        {
            reasons.Add("The run has environment warnings.");
        }
        if (card.Verdict > Benchmark.Verdict.Failed)
        {
            reasons.Add($"The run is {card.Verdict.ToString().ToLowerInvariant()}.");
        }
        return [.. reasons];
    }

    // One series varies only the population: the suite's scaling group, or a family of replication layouts.
    private static CurvePoint[] Curve(SavedRun run)
    {
        List<CurvePoint> points = [];
        if (run.Suite?.Definition.Studies?.Groups.GetValueOrDefault("scaling") is { } scaling)
        {
            points.AddRange((run.Report.Scores?.Tasks ?? []).Where(t => scaling.Contains(t.Id) && t.Metrics.Count != 0)
                .Select(t => new CurvePoint("playing", run.Suite.Workloads[t.Id].Bots, t.Metrics.ToDictionary(m => m.Key, m => m.Value.Median))));
        }
        else if (run.Report.Kind == "replication")
        {
            foreach (var (key, players) in run.Report.Metadata?.Where(p => p.Key.EndsWith(".players", StringComparison.Ordinal)) ?? [])
            {
                string layout = key[..^".players".Length];
                points.Add(new(Regex.Replace(layout, @"-?\d+$", ""), int.Parse(players, CultureInfo.InvariantCulture),
                    run.Report.Values.Where(v => v.Key.StartsWith(layout + ".", StringComparison.Ordinal))
                        .ToDictionary(v => v.Key[(layout.Length + 1)..], v => v.Value)));
            }
        }
        return [.. points.GroupBy(p => p.Series).Where(s => s.Select(p => p.Players).Distinct().Count() > 1)
            .SelectMany(s => s.OrderBy(p => p.Players))];
    }
}

internal static class Baselines
{
    private static string PathOf(string artifacts) => Path.Combine(artifacts, "baselines.json");

    internal static string[] Read(string artifacts) =>
        File.Exists(PathOf(artifacts)) ? Files.Read<string[]>(PathOf(artifacts)) : [];

    // One baseline for each kind, selection and environment.
    internal static void Set(string artifacts, string id)
    {
        var run = SavedRun.Find(artifacts, id);
        var replaced = SavedRun.ReadAll(artifacts, []).Where(r => Comparison.Refusal(r, run, out _) == null).Select(r => r.Report.Id);
        Files.Write(PathOf(artifacts), Read(artifacts).Except(replaced).Append(run.Report.Id).Distinct().Order(StringComparer.Ordinal).ToArray());
    }

    // The newest run that is later than its baseline, together with that baseline.
    internal static (SavedRun Before, SavedRun After) Latest(string artifacts, SavedRun[] runs)
    {
        string[] ids = Read(artifacts);
        foreach (var run in runs.Where(r => !ids.Contains(r.Report.Id)))
        {
            if (runs.FirstOrDefault(r => ids.Contains(r.Report.Id) && r.Report.Date < run.Report.Date &&
                Comparison.Refusal(r, run, out _) == null) is { } baseline)
            {
                return (baseline, run);
            }
        }
        throw new InvalidDataException("No run is newer than a matching baseline. Choose one with -SetBaseline <id>.");
    }
}

internal static class Dashboard
{
    internal static string Write(string artifacts, string? selected)
    {
        var data = DashboardData.Load(artifacts, selected);
        string folder = Directory.CreateDirectory(Path.Combine(artifacts, "dashboard")).FullName;
        Files.Write(Path.Combine(folder, "dashboard.json"), data);
        File.WriteAllText(Path.Combine(folder, "dashboard.md"), Markdown(data));
        string path = Path.Combine(folder, "index.html");
        File.WriteAllText(path, Html(data));
        return path;
    }

    // In the control panel the page has the panel's token, which can start runs, and its navigation.
    internal static string Html(DashboardData data, string? token = null, string navigation = "")
    {
        using var stream = typeof(Dashboard).Assembly.GetManifestResourceStream("dashboard.html")!;
        using var template = new StreamReader(stream);
        // The serializer escapes angle brackets, so saved text cannot end the script element.
        return template.ReadToEnd().Replace("<!-- navigation -->", navigation, StringComparison.Ordinal)
            .Replace("\"__PANEL__\"", JsonSerializer.Serialize(token), StringComparison.Ordinal)
            .Replace("\"__DATA__\"", JsonSerializer.Serialize(data, Files.Json), StringComparison.Ordinal);
    }

    private static string Number(decimal? value) => value?.ToString("0.##", CultureInfo.InvariantCulture) ?? "-";

    internal static string Markdown(DashboardData data)
    {
        var text = new StringBuilder("# Benchmark dashboard\n");
        void Line(string line = "") => text.Append(line).Append('\n');
        static string Cell(string? value) => Regex.Replace((value ?? "-").ReplaceLineEndings(" "), @"[\\`\[<&|]", @"\$0");
        static string Short(string? commit) => commit == null ? "unknown" : commit[..Math.Min(8, commit.Length)];
        void Section(string title, IEnumerable<string> lines)
        {
            string[] items = [.. lines];
            if (items.Length != 0)
            {
                Line();
                Line($"## {title}");
                Line();
                foreach (string item in items)
                {
                    Line("- " + Cell(item));
                }
            }
        }

        var run = data.Runs.SingleOrDefault(r => r.Id == data.Selected);
        Line();
        if (run == null)
        {
            Line("No runs are saved.");
        }
        else
        {
            Line($"Run `{run.Id}`, {run.Kind} {run.Selection}, {run.Date.ToString("u", CultureInfo.InvariantCulture)}");
            Line();
            Line("| | |");
            Line("| --- | --- |");
            Line($"| Score | {(run.OfficialScore.HasValue ? $"{Number(run.OfficialScore)}/100 official" : "No official score. " + Cell(string.Join(" ", run.Unofficial)))} |");
            foreach (var (area, points) in run.AreaScores)
            {
                Line($"| {area} area | {Number(points)}/100, diagnostic |");
            }
            Line($"| Target-1000 | {(run.Target.Passed ? "Passed" : "Not verified")}. {Cell(run.Target.Reason)} |");
            Line($"| Critical errors | {run.Critical.Length} |");
            Line($"| Passed | {run.Tasks.Count(t => t.Verdict == Verdict.Passed)} of {run.Tasks.Length} {(run.Kind == "live" ? "checks" : "tasks")} |");
            Line($"| Missing evidence | {run.Missing.Length} |");
            Line($"| Build | {Short(run.Commit)}{(run.Dirty == true ? " with local changes" : "")} |");
            Line($"| Hardware | {Cell(run.Hardware)} |");
            Line($"| Suite | {Cell(run.Suite)} |");
            if (run.Seconds.HasValue)
            {
                Line(FormattableString.Invariant($"| Elapsed | {run.Seconds / 60:0.#} minutes |"));
            }
            Section("Critical errors", run.Critical);
            Section("Missing evidence", run.Missing);
            Section("Warnings", run.Warnings);
            if (run.Findings.Length != 0)
            {
                Line();
                Line("## Opportunities");
                Line();
                Line("Correctness comes first. Points are upper bounds of the suite's 100 and never count a loss twice.");
                foreach (var finding in run.Findings)
                {
                    Line();
                    Line($"### {Cell(finding.Title)}{(finding.Gain.HasValue ? $", at most {Number(finding.Gain)} points" : "")}");
                    Line();
                    Line($"- Affects: {string.Join(", ", finding.Tasks)}");
                    foreach (var (label, lines) in new[] { ("Next", finding.Next), ("Measured", finding.Measured), ("Hypothesis", finding.Hypotheses) })
                    {
                        foreach (string line in lines)
                        {
                            Line($"- {label}: {Cell(line)}");
                        }
                    }
                }
            }
            if (run.Kind != "live" && run.Tasks.Length != 0)
            {
                Line();
                Line("## Tasks");
                Line();
                Line("| Task | Level | Points of suite | Players | Verdict | Score | Reasons |");
                Line("| --- | ---: | ---: | ---: | --- | ---: | --- |");
                foreach (var task in run.Tasks)
                {
                    Line($"| {task.Id} | {task.Difficulty} | {Number(task.Share)} | {task.Players} | {task.Verdict} | {Number(task.Score)} | {Cell(string.Join(" ", task.Reasons))} |");
                }
            }
            foreach (var (name, comparison) in new[] { ("previous build", run.Previous), ("baseline", run.Baseline) })
            {
                if (comparison != null)
                {
                    Section($"Compared with the {name}", comparison.Lines());
                }
            }
        }
        if (data.Records.Length != 0)
        {
            Line();
            Line("## Records");
            Line();
            Line("| Task | Selection | Suite | Hardware | Score | Commit | Run |");
            Line("| --- | --- | --- | --- | ---: | --- | --- |");
            foreach (var record in data.Records)
            {
                Line($"| {record.Task} | {record.Selection} | {record.Suite} | {Cell(record.Hardware)} | {Number(record.Score)} | {Short(record.Commit)} | {record.Run[..8]} |");
            }
        }
        if (data.Runs.Length != 0)
        {
            Line();
            Line("## Runs");
            Line();
            Line("| Date | Run | Kind | Selection | Suite | Commit | Verdict | Hardware |");
            Line("| --- | --- | --- | --- | --- | --- | --- | --- |");
            foreach (var item in data.Runs)
            {
                Line($"| {item.Date.ToString("yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture)} | {item.Id[..8]} | {item.Kind} | {Cell(item.Selection)} | {Cell(item.Suite)} | {Short(item.Commit)} | {item.Verdict?.ToString() ?? "Partial"} | {Cell(item.Hardware)} |");
            }
        }
        Section("Unreadable or unfinished", data.Problems);
        return text.ToString();
    }
}
