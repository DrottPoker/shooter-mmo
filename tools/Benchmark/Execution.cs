using System.Diagnostics;
using System.Text.Json.Serialization;
using Mmorpg.Tools.StackStressGenerator;

namespace Mmorpg.Tools.Benchmark;

internal sealed record EnvironmentStamp(string Commit, bool Dirty, string Source, string Build,
    string Content, StressMachine Machine, string Engine, string SuiteHash)
{
    // The bots, the network proxy and the service settings. Runs from before it have them in Content.
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? Load { get; init; }

    // What two runs must share beside suite, host and engine. The game content is part of the game they measure.
    internal string Workload => Load ?? Content;

    // Only runs with client tasks have one.
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public ClientStamp? Client { get; init; }
}

internal sealed record Sample(string TaskId, int Seed, int Repetition);
internal sealed record Attempt(Sample Sample, string Id, string Status, int? ExitCode)
{
    // Wall time with setup and cleanup.
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public double? Seconds { get; init; }
}
internal sealed record Execution(int Schema, string Id, DateTime StartedUtc, string Selection,
    EnvironmentStamp Environment, List<Attempt> Attempts)
{
    internal static BenchmarkTask[] Select(Suite suite, string selection)
    {
        if (selection == "full")
        {
            return suite.Tasks;
        }
        // Standard covers the scored mix once. Full adds the remaining seeds and repetitions.
        if (selection == "standard")
        {
            return [.. suite.Tasks.Select(Once)];
        }
        var tasks = suite.Tasks.Concat(suite.Studies?.Diagnostics ?? []).ToArray();
        if (selection.StartsWith("study.", StringComparison.Ordinal) &&
            suite.Studies?.Groups.TryGetValue(selection[6..], out var group) == true)
        {
            var seen = new HashSet<string>();
            var ordered = new List<BenchmarkTask>();
            var byId = tasks.ToDictionary(t => t.Id);
            void Include(string id)
            {
                if (!seen.Add(id))
                {
                    return;
                }
                var task = byId[id];
                foreach (string dependency in task.DependsOn)
                {
                    Include(dependency);
                }
                ordered.Add(task);
            }
            foreach (string id in group)
            {
                Include(id);
            }
            return ordered.ToArray();
        }
        string? category = selection.StartsWith("category.", StringComparison.Ordinal) ? selection[9..] : null;
        string? area = selection.StartsWith("area.", StringComparison.Ordinal) ? selection[5..] : null;
        var wanted = suite.Tasks.Where(t => category != null ? t.Category == category
            : area != null ? suite.Categories.Single(c => c.Name == t.Category).Area == area
            : selection == "quick" && t.Quick).Concat(tasks.Where(t => t.Id == selection)).Select(t => t.Id).ToHashSet();
        if (wanted.Count == 0)
        {
            throw new InvalidDataException(area != null ? $"Suite {suite.Version} has no scored {area} tasks yet."
                : category != null ? $"Unknown category {category}. Choose {string.Join(", ", suite.Categories.Select(c => c.Name))}."
                : "No matching benchmark tasks.");
        }
        foreach (var task in tasks.Reverse().Where(t => wanted.Contains(t.Id)))
        {
            wanted.UnionWith(task.DependsOn);
        }
        var selected = tasks.Where(t => wanted.Contains(t.Id));
        return (selection == "quick" ? selected.Select(Once) : selected).ToArray();
    }

    private static BenchmarkTask Once(BenchmarkTask task) => task with { Seeds = [task.Seeds[0]], Repetitions = 1 };

    internal static TimeSpan MeasuredTime(IEnumerable<BenchmarkTask> tasks) => TimeSpan.FromSeconds(
        tasks.Sum(t => (long)Samples(t).Count() * (t.WarmupSeconds + t.DurationSeconds + t.RecoverySeconds)));

    internal static IEnumerable<Sample> Samples(BenchmarkTask task) =>
        from seed in task.Seeds
        from repeat in Enumerable.Range(1, task.Repetitions)
        select new Sample(task.Id, seed, repeat);

    internal static Execution Open(string folder, ResolvedSuite suite, EnvironmentStamp stamp, string selection, bool resume)
    {
        var path = Path.Combine(folder, "execution.json");
        var manifest = Path.Combine(folder, "manifest.json");
        if (resume)
        {
            var existing = Files.Read<Execution>(path);
            if (existing.Schema != 1 || existing.Id != Path.GetFileName(folder) || existing.Environment != stamp ||
                Files.Fingerprint(Files.Read<ResolvedSuite>(manifest)) != stamp.SuiteHash)
            {
                throw new InvalidDataException("Cannot resume after build, suite, input or environment drift.");
            }
            return existing;
        }

        Select(suite.Definition, selection);
        Directory.CreateDirectory(folder);
        var run = new Execution(1, Path.GetFileName(folder), DateTime.UtcNow, selection, stamp, []);
        Files.Write(manifest, suite);
        Files.Write(path, run);
        return run;
    }

    // Other programs used too much of the computer meanwhile, or nobody knows, so the attempt proves nothing.
    internal const string Disturbed = "disturbed";
    // Ends the run when a program comes and goes, which the wait before each attempt does not see.
    private const int MostDisturbed = 3;

    // Only interruptions, setup failures and disturbed attempts can be retried. Never replace a measured
    // failure. Without quiet nothing waits, and a disturbed attempt counts with a warning.
    internal async Task Run(string folder, Suite suite, Func<BenchmarkTask, Attempt, CancellationToken, Task<int>> execute,
        CancellationToken cancellation, Func<CancellationToken, Task<bool>>? quiet = null)
    {
        Attempt Settle(Attempt attempt)
        {
            var settled = LoadEvidence.Recover(folder, attempt);
            return quiet != null && LoadEvidence.WasDisturbed(folder, settled) ? settled with { Status = Disturbed } : settled;
        }

        var path = Path.Combine(folder, "execution.json");
        bool recovered = false;
        for (int i = 0; i < Attempts.Count; i++)
        {
            var original = Attempts[i];
            Attempts[i] = original.Status is "measured" or "invalid" ? original : Settle(original);
            recovered |= Attempts[i] != original;
        }
        if (recovered)
        {
            Files.Write(path, this);
        }
        if (Attempts.Any(a => a.Status == "critical"))
        {
            return;
        }
        foreach (var task in Select(suite, Selection))
        {
            foreach (var sample in Samples(task))
            {
                int disturbed = 0;
                // An invalid sample ends its task: this host cannot measure the load. The other tasks go on.
                while (!Attempts.Any(a => a.Sample.TaskId == task.Id && a.Status == "invalid" ||
                    a.Sample == sample && a.Status == "measured"))
                {
                    cancellation.ThrowIfCancellationRequested();
                    if (disturbed == MostDisturbed || quiet != null && !await quiet(cancellation))
                    {
                        throw new InvalidOperationException(
                            $"Other programs kept this computer busy, or their use could not be read. Continue with -Resume {Id}.");
                    }
                    bool ran = await Measure(path, task, sample, execute, Settle, cancellation);
                    if (Attempts[^1].Status == Disturbed)
                    {
                        disturbed++;
                        Console.WriteLine($"{task.Id}, seed {sample.Seed}, repetition {sample.Repetition} does not count: " +
                            $"{LoadEvidence.Disturbance(folder, Attempts[^1])}.");
                    }
                    else if (!ran)
                    {
                        return;
                    }
                }
            }
        }
    }

    // False when the game crashed, the attempt could not run or its stack could not be removed. The last
    // one can still leave a finished judgment.
    private async Task<bool> Measure(string path, BenchmarkTask task, Sample sample,
        Func<BenchmarkTask, Attempt, CancellationToken, Task<int>> execute, Func<Attempt, Attempt> settle, CancellationToken cancellation)
    {
        var attempt = new Attempt(sample, Guid.NewGuid().ToString("N"), "running", null);
        Attempts.Add(attempt);
        Files.Write(path, this);
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellation);
        timeout.CancelAfter(TimeSpan.FromSeconds(task.TimeoutSeconds));
        var clock = Stopwatch.StartNew();
        try
        {
            int code = await execute(task, attempt, timeout.Token);
            string status = code switch
            {
                0 or 1 => "measured",
                3 => "critical",
                4 => "invalid",
                _ => "setup-failed"
            };
            Attempts[^1] = attempt with { Status = status, ExitCode = code };
            return status is "measured" or "invalid";
        }
        catch (OperationCanceledException) when (timeout.IsCancellationRequested)
        {
            Attempts[^1] = attempt with { Status = cancellation.IsCancellationRequested ? "cancelled" : "timeout" };
            throw;
        }
        catch
        {
            Attempts[^1] = attempt with { Status = "setup-failed" };
            throw;
        }
        finally
        {
            Attempts[^1] = settle(Attempts[^1]) with { Seconds = Math.Round(clock.Elapsed.TotalSeconds, 1) };
            Files.Write(path, this);
        }
    }
}
