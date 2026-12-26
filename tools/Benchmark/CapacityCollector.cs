using System.Diagnostics;
using System.Text.Json;
using Mmorpg.Tools.StackStressGenerator;

namespace Mmorpg.Tools.Benchmark;

// What tools/Measure-Capacity.ps1 writes beside the usage of a run: where the run's own result is.
internal sealed record CapacitySource(string Kind, string Result, DateTime QuietFrom, DateTime QuietTo);

// Turns the folders of a measurement into the runs that the calculation reads.
internal static partial class CapacityCollector
{
    internal const string SourceName = "run.json";

    // Tables whose rows a retention task deletes after the history window. The two lists follow
    // TableLifecycleTests; every other table holds the state of an account, a character or a World.
    private static readonly HashSet<string> History = new(StringComparer.Ordinal)
    {
        "item_operations", "item_operation_changes", "item_destructions", "live_mob_loot_grants", "death_events", "corpses",
        "simulation_join_tickets", "character_simulation_sessions", "simulation_plays", "simulation_ended_logins",
        "directory.account_plays", "directory.account_sessions"
    };

    private static readonly HashSet<string> Kept = new(StringComparer.Ordinal) { "item_instances", "character_currency_ledger" };

    internal static CapacityRun[] Collect(string root, string folder)
    {
        List<CapacityRun> runs = [];
        foreach (var run in Directory.EnumerateFiles(folder, SourceName, SearchOption.AllDirectories).Order(StringComparer.Ordinal))
        {
            var place = Path.GetDirectoryName(run)!;
            var source = Files.Read<CapacitySource>(run);
            runs.AddRange(source.Kind switch
            {
                "load" => [Load(root, place, source)],
                _ => Service(place, source)
            });
        }

        var servers = runs.Select(run => run.Commit).Distinct().ToDictionary(commit => commit, commit => Servers(root, commit));
        return [.. runs.Select(run => run with { Servers = servers[run.Commit] })];
    }

    // The earlier runs that the new ones neither repeat nor contradict: a run of other server code or of
    // another computer cannot stand beside them.
    internal static CapacityRun[] Merge(IReadOnlyList<CapacityRun> earlier, IReadOnlyList<CapacityRun> later)
    {
        var kinds = later.Select(run => (run.Servers, run.Computer)).Distinct().ToArray();
        if (kinds.Length > 1)
        {
            throw new InvalidDataException("The folder holds runs of different server code or computers.");
        }

        return
        [
            .. earlier.Where(old => kinds.Contains((old.Servers, old.Computer)) && later.All(run => run.Id != old.Id))
                .Concat(later)
                .OrderBy(run => run.Part, StringComparer.Ordinal)
                .ThenBy(run => run.Players)
                .ThenBy(run => run.Id, StringComparer.Ordinal)
        ];
    }

    private static string Servers(string root, string commit)
    {
        var start = new ProcessStartInfo("git", ["-C", root, "rev-parse", $"{commit}:src/Server", $"{commit}:src/Shared", $"{commit}:content"])
        {
            RedirectStandardOutput = true
        };
        using var git = Process.Start(start)!;
        var trees = git.StandardOutput.ReadToEnd().Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        git.WaitForExit();
        return git.ExitCode == 0 ? string.Join('-', trees.Select(tree => tree[..10])) : throw new InvalidDataException($"Unknown commit {commit}.");
    }

    private static CapacityRun Load(string root, string place, CapacitySource source)
    {
        var report = StressRunReport.Parse(File.ReadAllText(Path.Combine(source.Result, "generator-report.json")));
        using var document = JsonDocument.Parse(File.ReadAllText(Path.Combine(source.Result, "summary.json")));
        var summary = document.RootElement;
        var scenario = summary.GetProperty("scenario").GetString()!;
        var passed = summary.GetProperty("result").GetString() == "passed";
        var usage = CapacityUsage.Read(place);
        var (from, to) = (report.SteadyStartedAt!.Value, report.SteadyEndedAt!.Value);
        var values = new SortedDictionary<string, double>(StringComparer.Ordinal);
        string part;
        int players;
        if (report.Shards is { } shards)
        {
            players = shards.JoinedPlayers;
            part = CapacityPart.Group;
            if (HistorySeconds(root, scenario) is { } history)
            {
                // From here on the retention deletes as many rows as the players write.
                part = CapacityPart.GroupWithDeletes;
                from = from.AddSeconds(history + 30);
            }

            if (shards.Calls.TryGetValue(ShardsCallKind.ItemMove, out var moves) && moves.Latency is { } latency)
            {
                values[CapacityMetric.P95Ms] = latency.P95Ms;
                values[CapacityMetric.P99Ms] = latency.P99Ms;
            }

            // How long the players were joining, without what those who were in did meanwhile.
            if (shards is { JoinsStartedAt: { } joins, LeavesStartedAt: { } leaves, LeavesEndedAt: { } left })
            {
                var steadyStart = report.SteadyStartedAt.Value;
                double PerPlayer(Func<DateTime, DateTime, double> rate) =>
                    Math.Max(0, ((rate(joins, steadyStart) - (rate(steadyStart, report.SteadyEndedAt.Value) / 2)) * (steadyStart - joins).TotalSeconds
                        + (rate(leaves, left) * (left - leaves).TotalSeconds)) / players);
                values[CapacityMetric.JoinServiceSeconds] = PerPlayer((a, b) => usage.Process(CapacityMetric.GameService, a, b));
                values[CapacityMetric.JoinDatabaseSeconds] = PerPlayer((a, b) => usage.Container(CapacityMetric.Postgres, a, b));
                values[CapacityMetric.JoinWalBytes] = PerPlayer(usage.WalBytesPerSecond);
            }
        }
        else
        {
            players = report.Bots.JoinedBots;
            part = CapacityPart.Worker;
            var worker = report.WorkerPerformance ?? throw new InvalidDataException($"{source.Result} has no worker numbers.");
            var rows = StressWorkerPerformance.Parse(File.ReadLines(Path.Combine(source.Result, "worker-performance.jsonl")))
                .Where(row => row.IntervalStart >= from && row.IntervalEnd <= to).ToArray();
            var seconds = rows.Sum(row => row.IntervalSeconds);
            // Every datagram also carries 28 bytes of IP and UDP headers.
            double Bits(string bytes, string datagrams) =>
                (worker.Counters[bytes].Total + (28d * worker.Counters[datagrams].Total)) * 8 / seconds;
            values[CapacityMetric.WorkerProcessors] = usage.Process(CapacityMetric.Worker, from, to);
            values[CapacityMetric.WorkerMegabytes] = usage.ProcessMegabytes(CapacityMetric.Worker, from, to);
            values[CapacityMetric.LoopBusyPercent] = worker.LoopBusyPercent?.Average ?? 0;
            values[CapacityMetric.BitsOut] = Bits("datagramBytesOut", "datagramsOut");
            values[CapacityMetric.BitsIn] = Bits("datagramBytesIn", "datagramsIn");
            values[CapacityMetric.DatagramsOut] = worker.Counters["datagramsOut"].Total / seconds;
        }

        values[CapacityMetric.ServiceProcessors] = usage.Process(CapacityMetric.GameService, from, to);
        values[CapacityMetric.ServiceMegabytes] = usage.ProcessMegabytes(CapacityMetric.GameService, from, to);
        values[CapacityMetric.DirectoryProcessors] = usage.Process(CapacityMetric.DirectoryService, from, to);
        values[CapacityMetric.DatabaseProcessors] = usage.Container(CapacityMetric.Postgres, from, to);
        values[CapacityMetric.DatabaseMegabytes] = usage.ContainerMegabytes(CapacityMetric.Postgres, from, to);
        values[CapacityMetric.RedisProcessors] = usage.Container(CapacityMetric.Redis, from, to);
        values[CapacityMetric.RedisMegabytes] = usage.ContainerMegabytes(CapacityMetric.Redis, from, to);
        values[CapacityMetric.WalBytes] = usage.WalBytesPerSecond(from, to);
        values[CapacityMetric.Transactions] = usage.TransactionsPerSecond(
            from, to, name => name.EndsWith("_test", StringComparison.Ordinal) && !name.EndsWith("_directory_test", StringComparison.Ordinal));
        if (report.Soak?.Storage is { } storage)
        {
            double Growth(HashSet<string> tables) => storage.Tables.Where(table => tables.Contains(table.Table)).Sum(table => table.BytesPerPlayerHour);
            values[CapacityMetric.HistoryBytesPerPlayerHour] = Growth(History);
            values[CapacityMetric.KeptBytesPerPlayerHour] = Growth(Kept);
        }

        var why = passed ? null : string.Join(" ", summary.GetProperty("verdict").EnumerateArray()
            .Where(rule => rule.TryGetProperty("passed", out var result) && result.ValueKind == JsonValueKind.False)
            .Select(rule => rule.GetProperty("rule").GetString() + "."));
        return Create(
            $"{Path.GetFileName(place)}", part, players, usage, source, from, to, passed, why, report.SteadyStartedAt.Value,
            summary.GetProperty("commit").GetString() ?? "unknown",
            summary.GetProperty("machine").GetProperty("cpu").GetString()!.Trim(),
            values);
    }

    private static CapacityRun Create(
        string id, string part, int players, CapacityUsage usage, CapacitySource source, DateTime from, DateTime to,
        bool held, string? why, DateTime date, string commit, string computer, SortedDictionary<string, double> values)
    {
        var busy = usage.Computer(from, to);
        var others = usage.Others(from, to);
        // What Windows itself uses when nothing runs, which other programs' counters do not hold either.
        var system = Math.Max(0, usage.Computer(source.QuietFrom, source.QuietTo) - (usage.Others(source.QuietFrom, source.QuietTo) ?? 0));
        var percent = busy / Environment.ProcessorCount * 100;
        var (verdict, reasons) = CapacityRules.Judge(held, why, percent, others, usage.LeastFreeMegabytes(from, to));
        return new(
            id, part, players, verdict, reasons, date, commit, computer,
            Math.Round(percent, 1),
            Math.Round(others ?? 0, 2),
            Math.Round(Math.Max(0, busy - system - (others ?? 0) - usage.Counted(from, to)), 2),
            new(values.ToDictionary(value => value.Key, value => Round(value.Value)), StringComparer.Ordinal));
    }

    // Four digits are more than any of these measurements is worth.
    internal static double Round(double value) =>
        value == 0 ? 0 : Math.Round(value, Math.Clamp(3 - (int)Math.Floor(Math.Log10(Math.Abs(value))), 0, 12));

    private static int? HistorySeconds(string root, string scenario)
    {
        using var document = JsonDocument.Parse(File.ReadAllText(Path.Combine(root, "tools", "load", "scenarios", scenario + ".json")));
        return document.RootElement.TryGetProperty("historySeconds", out var seconds) ? seconds.GetInt32() : null;
    }
}
