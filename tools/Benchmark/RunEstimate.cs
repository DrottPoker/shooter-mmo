using System.Text.Json;
using Mmorpg.Tools.StackStressGenerator;

namespace Mmorpg.Tools.Benchmark;

// Known counts the tasks whose time comes from earlier attempts on this computer.
internal sealed record SelectionEstimate(string Selection, double Seconds, int Tasks, int Known, int Attempts, bool BuildsClient);

// How long a run takes from start to end, from the attempts that this computer has already measured.
internal sealed class RunEstimate
{
    internal static readonly string[] Selections = ["quick", "standard", "full"];
    // The builds and checks before the first attempt, and the wait for a quiet computer before each one.
    internal const double StartSeconds = 30, WaitSeconds = 15;
    internal const double ClientBuildSeconds = 12 * 60;
    // Setup and cleanup of an area without a measured task.
    internal const double UnknownSetupSeconds = 180;
    // Setup times change with the code, so only the newest attempts count.
    private const int Newest = 5;

    private readonly Suite suite;
    private readonly bool clientBuilt;
    private readonly Dictionary<string, double> known = [];
    private readonly Dictionary<string, double> setups;

    internal RunEstimate(Suite suite, IEnumerable<Execution> saved, StressMachine machine, bool clientBuilt)
    {
        this.suite = suite;
        this.clientBuilt = clientBuilt;
        var tasks = suite.Tasks.ToDictionary(t => t.Id);
        var measured = saved.Where(r => r.Environment.Machine.Cpu == machine.Cpu && r.Environment.Machine.LogicalCores == machine.LogicalCores)
            .OrderByDescending(r => r.StartedUtc)
            .SelectMany(r => r.Attempts.AsEnumerable().Reverse())
            .Where(a => a is { Status: "measured", Seconds: > 0 } && tasks.ContainsKey(a.Sample.TaskId))
            .GroupBy(a => a.Sample.TaskId);
        foreach (var task in measured)
        {
            known[task.Key] = Median(task.Take(Newest).Select(a => a.Seconds!.Value));
        }
        setups = known.GroupBy(t => suite.AreaOf(tasks[t.Key]))
            .ToDictionary(area => area.Key, area => Median(area.Select(t => Math.Max(0, t.Value - LoadSeconds(tasks[t.Key])))));
    }

    internal static Execution[] ReadSaved(string runs)
    {
        List<Execution> saved = [];
        foreach (string folder in Directory.Exists(runs) ? Directory.GetDirectories(runs) : [])
        {
            try
            {
                saved.Add(Files.Read<Execution>(Path.Combine(folder, "execution.json")));
            }
            catch (Exception ex) when (ex is IOException or InvalidDataException or JsonException)
            {
                // The dashboard lists unreadable runs. They only make the estimate less exact.
            }
        }
        return [.. saved];
    }

    internal SelectionEstimate Of(string selection)
    {
        var tasks = Execution.Select(suite, selection);
        int attempts = tasks.Sum(t => Execution.Samples(t).Count());
        return new(selection, Before(tasks) + tasks.Sum(t => Execution.Samples(t).Count() * Seconds(t)), tasks.Length,
            tasks.Count(t => known.ContainsKey(t.Id)), attempts, BuildsClient(tasks));
    }

    // Without an execution the run is still building.
    internal (int Finished, double Seconds) Remaining(string selection, Execution? run, TimeSpan sinceStep)
    {
        var tasks = Execution.Select(suite, selection);
        int finished = 0;
        double seconds = run == null ? Before(tasks) : 0;
        double step = seconds;
        foreach (var task in tasks)
        {
            foreach (var sample in Execution.Samples(task))
            {
                if (run?.Attempts.Any(a => a.Sample.TaskId == task.Id && a.Status == "invalid" ||
                    a.Sample == sample && a.Status == "measured") == true)
                {
                    finished++;
                    continue;
                }
                if (step == 0)
                {
                    step = Seconds(task);
                }
                seconds += Seconds(task);
            }
        }
        // A step that takes longer than usual never eats the time of the next ones.
        return (finished, Math.Max(0, seconds - Math.Clamp(sinceStep.TotalSeconds, 0, step)));
    }

    // One attempt of the task with the wait before it.
    private double Seconds(BenchmarkTask task) => WaitSeconds + (known.TryGetValue(task.Id, out double seconds) ? seconds
        : LoadSeconds(task) + setups.GetValueOrDefault(suite.AreaOf(task), UnknownSetupSeconds));

    private double Before(BenchmarkTask[] tasks) => StartSeconds + (BuildsClient(tasks) ? ClientBuildSeconds : 0);

    private bool BuildsClient(BenchmarkTask[] tasks) => !clientBuilt && tasks.Any(t => suite.AreaOf(t) != "server");

    private static double LoadSeconds(BenchmarkTask task) => task.WarmupSeconds + task.DurationSeconds + task.RecoverySeconds;

    private static double Median(IEnumerable<double> values)
    {
        double[] sorted = [.. values.Order()];
        int middle = sorted.Length / 2;
        return sorted.Length % 2 == 1 ? sorted[middle] : (sorted[middle - 1] + sorted[middle]) / 2;
    }
}
