using System.Text.Json;

namespace Mmorpg.Tools.Benchmark;

internal sealed record Report(int Schema, string Id, DateTime Date, string Kind, string Selection, string? Commit,
    bool? Dirty, string Profile, string[] Warnings, Dictionary<string, decimal> Values,
    Observation[] Observations, ScoreCard? Scores)
{
    internal const string HighLoad = "High background load.";
    internal const string MissingLoad = "Missing background load.";
    // An idle desktop of the reference computer uses 0.3 processors. With 1.3 in use, the load generator
    // fell behind twice as far among 1,000 players and the tick p99 doubled.
    internal const double BusyProcessors = 1;
    internal const double BusyGraphicsPercent = 5;
    internal const string OtherHost = "Not the reference computer of this suite.";

    public SortedDictionary<string, string>? Metadata { get; init; }

    internal static Report FromRun(string folder)
    {
        var suite = Files.Read<ResolvedSuite>(Path.Combine(folder, "manifest.json"));
        var run = Files.Read<Execution>(Path.Combine(folder, "execution.json"));
        var stamp = run.Environment;
        if (run.Id != Path.GetFileName(folder) || run.Schema != 1 || stamp.Engine != LoadRunner.Version ||
            Files.Fingerprint(suite) != stamp.SuiteHash)
        {
            throw new InvalidDataException("Archived run identity, engine or manifest mismatch.");
        }

        List<string> warnings = [];
        List<string> unmeasured = [];
        if (stamp.Dirty)
        {
            warnings.Add("Uncommitted source changes.");
        }
        if (!suite.Definition.Hardware.Matches(stamp))
        {
            warnings.Add(OtherHost);
        }
        List<Observation> observations = [];
        var tasks = Execution.Select(suite.Definition, run.Selection).ToDictionary(t => t.Id);
        foreach (var saved in run.Attempts)
        {
            var attempt = LoadEvidence.Recover(folder, saved);
            string directory = Path.Combine(folder, Guid.ParseExact(attempt.Id, "N").ToString("N"));
            if (attempt.Status is not ("measured" or "invalid" or "critical"))
            {
                string outcome = attempt.Status == Execution.Disturbed ? LoadEvidence.Disturbance(folder, attempt) : attempt.Status + ", not measured";
                unmeasured.Add($"{attempt.Sample.TaskId} attempt {attempt.Id[..8]}: {outcome}. " +
                    $"See artifacts/load/benchmark-{attempt.Id}/.");
                continue;
            }
            if (LoadWarning(Path.Combine(directory, "background.json")) is { } warning)
            {
                warnings.Add(warning);
            }

            var task = tasks[attempt.Sample.TaskId];
            observations.Add(suite.Definition.AreaOf(task) switch
            {
                "client" => ClientEvidence.Read(directory, attempt, task, suite.Workloads[task.Id], stamp),
                LiveEvidence.Area => LiveEvidence.Read(directory, attempt, task, stamp),
                _ => LoadEvidence.Read(directory, attempt, task, suite.Workloads[task.Id], stamp)
            });
        }
        var card = Scoring.Evaluate(suite, run.Selection, [.. observations], warnings.Count == 0);
        Dictionary<string, decimal> values = [];
        foreach (var task in card.Tasks)
        {
            if (task.Score.HasValue)
            {
                values[task.Id + ".points"] = task.Score.Value;
            }
            foreach (var (name, distribution) in task.Metrics)
            {
                values[task.Id + "." + name] = distribution.Median;
            }
        }
        string profile = Files.Fingerprint(new { stamp.Machine, stamp.Engine, stamp.SuiteHash, stamp.Workload });
        if (stamp.Client is { } client)
        {
            profile = Files.Fingerprint(new { profile, client.Inputs, client.Graphics });
        }
        return new(1, run.Id, run.StartedUtc, "benchmark", run.Selection, stamp.Commit, stamp.Dirty,
            profile, [.. warnings.Distinct(), .. unmeasured], values, [.. observations], card);
    }

    internal static string? LoadWarning(string background)
    {
        if (!File.Exists(background))
        {
            return MissingLoad;
        }
        using var load = JsonDocument.Parse(File.ReadAllText(background));
        return load.RootElement.GetProperty("processors").GetDouble() > BusyProcessors ||
            load.RootElement.GetProperty("graphicsPercent").GetDouble() > BusyGraphicsPercent ? HighLoad : null;
    }

    internal int Save(string folder)
    {
        Files.Write(Path.Combine(folder, "summary.json"), this);
        foreach (string warning in Warnings)
        {
            Console.WriteLine($"Warning: {warning}");
        }
        if (Scores == null)
        {
            return 0;
        }
        StudyReport.Save(folder, this);
        foreach (var task in Scores.Tasks)
        {
            Console.WriteLine($"{task.Id} {task.Verdict} {task.Score:F2}".TrimEnd());
            foreach (var (metric, values) in task.Metrics)
            {
                if (metric.StartsWith("detail.", StringComparison.Ordinal))
                {
                    continue;
                }
                string bound = metric == "simulation_tick_p99_ms" ? " bucket upper bound" : "";
                Console.WriteLine($"  {metric}{bound}: {values.Median:F2} (min {values.Minimum:F2}, max {values.Maximum:F2})");
            }
            foreach (string reason in task.Reasons)
            {
                Console.WriteLine($"  {reason}");
            }
        }
        foreach (var (area, points) in Scores.Areas)
        {
            Console.WriteLine($"{area} {points:F2}/100");
        }
        Console.WriteLine(Scores.OfficialScore.HasValue
            ? $"Official: {Scores.OfficialScore:F2}/100" : "Diagnostic only. No official total.");
        Console.WriteLine("Target-1000: not evaluated by the load runner.");
        return Scoring.ExitCode(Scores.Verdict);
    }
}
