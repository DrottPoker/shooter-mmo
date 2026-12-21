namespace Mmorpg.Tools.Benchmark;

// Pins a released suite. Any change to its definitions, shared inputs or scoring makes the loader refuse it.
internal sealed record SuiteLock(int Schema, string Version, string Engine, string Suite, string Live, string Scoring)
{
    private const string FileName = "lock.json";
    private const string Remedy = "Restore the frozen inputs or put the change in a new suite version.";

    internal static SuiteLock Create(string root, ResolvedSuite suite, LiveSuite live) =>
        new(1, suite.Definition.Version, LoadRunner.Version, Files.Fingerprint(suite), Integrated.Configuration(root, live), Probe(suite));

    internal static void Verify(string directory, ResolvedSuite suite)
    {
        string path = Path.Combine(directory, FileName);
        if (!File.Exists(path))
        {
            if (suite.Definition.Released)
            {
                throw new InvalidDataException($"Released suite {suite.Definition.Version} has no {FileName}.");
            }
            return;
        }
        var saved = Files.Read<SuiteLock>(path);
        string? drift = saved.Schema != 1 || saved.Version != suite.Definition.Version ? "belongs to another suite"
            : saved.Engine != LoadRunner.Version ? $"needs engine {saved.Engine}, not {LoadRunner.Version}"
            : saved.Suite != Files.Fingerprint(suite) ? "no longer matches its tasks, scenarios, networks or limits"
            : saved.Scoring != Probe(suite) ? "no longer scores the same results equally" : null;
        if (drift != null)
        {
            throw new InvalidDataException($"Frozen suite {suite.Definition.Version} {drift}. {Remedy}");
        }
    }

    internal static void Verify(string root, LiveSuite live)
    {
        string path = Path.Combine(root, "tools", "benchmarks", "suites", live.Version, FileName);
        if (File.Exists(path) && Files.Read<SuiteLock>(path).Live != Integrated.Configuration(root, live))
        {
            throw new InvalidDataException($"The live cases of frozen suite {live.Version} changed. {Remedy}");
        }
    }

    // Scores fixed values across every curve, so changed scoring logic shows even with the same engine version.
    private static string Probe(ResolvedSuite suite)
    {
        List<object?> scores = [];
        foreach (var task in suite.Definition.Tasks)
        {
            foreach (int step in Enumerable.Range(0, 11))
            {
                var values = suite.Definition.Metrics.ToDictionary(m => m.Name, m =>
                    m.Curve[0].Value + (m.Curve[^1].Value - m.Curve[0].Value) * step / 10);
                var activity = task.Activity.ToDictionary(a => a, _ => 1_000_000);
                var samples = Execution.Samples(task).Select(s => new Observation(s, Verdict.Passed, values, activity, [])).ToArray();
                var card = Benchmark.Scoring.Evaluate(suite, task.Id, samples, true);
                scores.AddRange(card.Tasks.Select(t => (object?)new { t.Id, t.Verdict, t.Score }));
            }
        }
        return Files.Fingerprint(scores);
    }

    internal static string[] Blockers(Suite suite)
    {
        List<string> blockers = [];
        foreach (string area in new[] { "server", "client", "end-to-end" }.Where(a => !suite.Areas.ContainsKey(a)))
        {
            blockers.Add($"The {area} area has no scored tasks.");
        }
        if (suite.Tasks.Any(t => t.Seeds.Length * t.Repetitions < Comparison.ConfirmingSamples))
        {
            blockers.Add($"Every task needs at least {Comparison.ConfirmingSamples} samples to show its variation.");
        }
        if (suite.Studies?.Groups.ContainsKey("reserved") != true)
        {
            blockers.Add("There is no reserved study to check optimizations against.");
        }
        if (!suite.Released)
        {
            blockers.Add("The manifest is still marked as a draft.");
        }
        return [.. blockers];
    }

    internal static int Freeze(string root, string version)
    {
        string directory = Path.Combine(root, "tools", "benchmarks", "suites", Files.Id(version));
        string path = Path.Combine(directory, FileName);
        if (File.Exists(path))
        {
            _ = ResolvedSuite.Load(root, version);
            Console.WriteLine($"Suite {version} is frozen and unchanged.");
            return 0;
        }
        var definition = Files.Read<Suite>(Path.Combine(directory, "manifest.json"));
        string[] blockers = Blockers(definition);
        foreach (string blocker in blockers)
        {
            Console.WriteLine($"Not ready: {blocker}");
        }
        if (blockers.Length != 0)
        {
            Console.WriteLine($"Suite {version} stays a draft.");
            return 2;
        }
        Files.Write(path, Create(root, ResolvedSuite.Resolve(root, definition), LiveSuite.Load(root, version)));
        Console.WriteLine($"Froze suite {version} in {path}. Commit the lock with the manifest.");
        return 0;
    }
}
