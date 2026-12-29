using System.Text.Json;
using System.Text.RegularExpressions;
using Mmorpg.Tools.StackStressGenerator;

namespace Mmorpg.Tools.Benchmark;

// One archived run with the definitions it was judged by. Reads local files only.
internal sealed record SavedRun(Report Report, ResolvedSuite? Suite, Execution? Execution)
{
    // Set for live runs, whose checks replace the scored tasks.
    internal LiveReport? Live { get; init; }

    // A suite task without valid samples has no score, so it never taints the finished tasks of its run.
    internal bool Noisy => Report.Warnings.Any(w =>
        w is Report.HighLoad or Report.MissingLoad || w.StartsWith("Partial evidence", StringComparison.Ordinal));

    internal string Hardware
    {
        get
        {
            if (Execution?.Environment.Machine is { } machine)
            {
                return Describe(machine.Cpu, machine.LogicalCores, machine.MemoryBytes);
            }
            var data = Report.Metadata;
            string? cpu = data?.GetValueOrDefault("cpu") ?? data?.GetValueOrDefault("processor");
            if (cpu == null)
            {
                return "unknown";
            }
            string? graphics = data!.GetValueOrDefault("graphicsDevice");
            return graphics == null ? cpu.Trim() : $"{cpu.Trim()}, {graphics}";
        }
    }

    // Runs of the same source can be pooled as repetitions.
    internal string? Source => Execution is { } run
        ? run.Environment.Commit + run.Environment.Source
        : Report is { Commit: not null, Dirty: false } ? Report.Commit : null;

    // The game content of the measured build, when the run kept it apart from its load tools.
    internal string? Content => Execution is { } run ? run.Environment.Load == null ? null : run.Environment.Content : Live?.Content;

    internal static string Describe(string cpu, int cores, long memory) =>
        FormattableString.Invariant($"{cpu.Trim()}, {cores} threads, {Math.Round(memory / 1073741824d)} GiB");

    internal static SavedRun Read(string folder)
    {
        var report = Files.Read<Report>(Path.Combine(folder, "summary.json"));
        if (report.Id != Path.GetFileName(Path.TrimEndingDirectorySeparator(folder)))
        {
            throw new InvalidDataException("Summary belongs to a different run.");
        }
        if (report.Kind != "benchmark")
        {
            return new(report, null, null);
        }
        var suite = Files.Read<ResolvedSuite>(Path.Combine(folder, "manifest.json"));
        var run = Files.Read<Execution>(Path.Combine(folder, "execution.json"));
        if (run.Id != report.Id || Files.Fingerprint(suite) != run.Environment.SuiteHash)
        {
            throw new InvalidDataException("Archived suite does not match the run.");
        }
        return new(report, suite, run);
    }

    internal static SavedRun From(LiveReport live)
    {
        List<string> warnings = [];
        if (live.Commit == null)
        {
            warnings.Add(Report.MissingLoad);
            warnings.Add("Recorded before live runs kept their date, commit and host.");
        }
        else if (live.LoadWarning != null)
        {
            warnings.Add(live.LoadWarning);
        }
        if (live.Status > Verdict.Failed)
        {
            warnings.Add($"Partial evidence: the live run is {live.Status.ToString().ToLowerInvariant()}.");
        }
        var report = new Report(1, live.Id, live.Started ?? default, "live", $"{live.Case} {live.Profile}", live.Commit,
            live.Dirty, live.Comparable ?? "unknown-" + live.Id, [.. warnings],
            live.Checks.ToDictionary(c => c.Name, c => ToDecimal(c.Actual)), [], null);
        if (live.Machine != null)
        {
            report = report with { Metadata = new() { ["cpu"] = live.Machine } };
        }
        return new(report, null, null) { Live = live };
    }

    private static SavedRun ReadLive(string folder)
    {
        var live = Files.Read<LiveReport>(Path.Combine(folder, "integrated.json"));
        return live.Id == Path.GetFileName(folder) ? From(live) : throw new InvalidDataException("Report belongs to a different run.");
    }

    // Judging again can lose checks when the definitions, engine or raw files changed since. Keep the fuller report.
    internal static void StoreLive(string artifacts, LiveReport live)
    {
        string folder = Directory.CreateDirectory(Path.Combine(artifacts, "integrated", live.Id)).FullName;
        string path = Path.Combine(folder, "integrated.json");
        if (File.Exists(path) && Files.Read<LiveReport>(path).Checks.Count is var saved && saved > live.Checks.Count)
        {
            throw new InvalidDataException($"Kept the saved report of {live.Id} with {saved} checks. " +
                $"The evidence now supports {live.Checks.Count}. {live.FirstFailure}");
        }
        Files.Write(path, live);
        StudyReport.Write(folder, "Live stack - provisional", [live.Row()]);
    }

    // Unreadable folders are reported, so one damaged run never hides the others.
    internal static SavedRun[] ReadAll(string artifacts, List<string> problems)
    {
        List<SavedRun> found = [];
        void Collect(string kind, string file, Func<string, SavedRun> read)
        {
            string parent = Path.Combine(artifacts, kind);
            if (!Directory.Exists(parent))
            {
                return;
            }
            foreach (string folder in Directory.EnumerateDirectories(parent).Order(StringComparer.Ordinal))
            {
                string name = Path.GetFileName(folder);
                if (!Guid.TryParseExact(name, "N", out _))
                {
                    continue;
                }
                if (!File.Exists(Path.Combine(folder, file)))
                {
                    problems.Add($"{kind}/{name} has no {file}. The run never finished.");
                    continue;
                }
                try
                {
                    found.Add(read(folder));
                }
                catch (Exception ex) when (ex is IOException or InvalidDataException or JsonException or ArgumentException)
                {
                    problems.Add($"{kind}/{name} is unreadable. {ex.Message}");
                }
            }
        }
        Collect("runs", "summary.json", Read);
        Collect("integrated", "integrated.json", ReadLive);
        return [.. found.OrderByDescending(r => r.Report.Date).ThenBy(r => r.Report.Id, StringComparer.Ordinal)];
    }

    internal static SavedRun Find(string artifacts, string id) => TryFind(artifacts, id)
        ?? throw new InvalidDataException($"Unknown run {id}. Check -History or import it.");

    internal static SavedRun? TryFind(string artifacts, string id)
    {
        id = Guid.ParseExact(id, "N").ToString("N");
        string run = Path.Combine(artifacts, "runs", id);
        string live = Path.Combine(artifacts, "integrated", id);
        return File.Exists(Path.Combine(run, "summary.json")) ? Read(run)
            : File.Exists(Path.Combine(live, "integrated.json")) ? ReadLive(live) : null;
    }

    // Copies a run archived in another checkout, after judging its evidence again with this engine.
    internal static Report Import(string source, string runs)
    {
        source = Path.TrimEndingDirectorySeparator(Path.GetFullPath(source));
        var report = Report.FromRun(source);
        string target = Path.Combine(runs, report.Id);
        if (string.Equals(source, Path.GetFullPath(target), StringComparison.OrdinalIgnoreCase))
        {
            return report;
        }
        if (Directory.Exists(target))
        {
            foreach (string name in new[] { "manifest.json", "execution.json" })
            {
                if (Files.Hash(Path.Combine(source, name)) != Files.Hash(Path.Combine(target, name)))
                {
                    throw new InvalidDataException($"A different run {report.Id} is already saved.");
                }
            }
            return Report.FromRun(target);
        }
        // Copy beside the target first, so an interrupted copy never looks like a saved run.
        string partial = target + ".partial";
        if (Directory.Exists(partial))
        {
            Directory.Delete(partial, true);
        }
        foreach (string file in Directory.EnumerateFiles(source, "*", SearchOption.AllDirectories))
        {
            string copy = Path.Combine(partial, Path.GetRelativePath(source, file));
            Directory.CreateDirectory(Path.GetDirectoryName(copy)!);
            File.Copy(file, copy);
        }
        Files.MoveNew(() => Directory.Move(partial, target));
        return report;
    }

    // Null when the name alone does not say which direction is better.
    internal bool? LowerIsBetter(string name)
    {
        if (Live?.Checks.FirstOrDefault(c => c.Name == name) is { } check)
        {
            return check.Minimum == check.Maximum ? null : check.Minimum <= 0.01 ? true : check.Maximum >= int.MaxValue ? false : null;
        }
        if (Suite?.Definition.Metrics.FirstOrDefault(m => name.EndsWith("." + m.Name, StringComparison.Ordinal)) is { } metric)
        {
            return metric.LowerIsBetter;
        }
        if (StressQualityBoundary.KnownRules.TryGetValue(name[(name.LastIndexOf('.') + 1)..], out var rule))
        {
            return rule.Kind == StressRuleKind.Maximum;
        }
        if (name.EndsWith(".points", StringComparison.Ordinal) || Regex.IsMatch(name, "(Fps|RateP5Hz)$"))
        {
            return false;
        }
        return Regex.IsMatch(name, @"(Ms|[mM]s\.(p\d+|average|maximum)|cpuCores|cpuMsPerPlayerSecond|MiB|Megabytes|KiBPerPlayerSecond|QueuePeak|stallsOver50Ms)$" +
            @"|phaseMsPerSecond\.|callP9[59]Ms\.|[bB]ytes(OutPerBot|PerPlayer)PerSecond$") ? true : null;
    }

    private static decimal ToDecimal(double value) =>
        (decimal)Math.Clamp(double.IsFinite(value) ? value : 0, -1e18, 1e18);
}
