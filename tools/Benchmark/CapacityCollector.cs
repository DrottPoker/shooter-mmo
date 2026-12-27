using System.Diagnostics;
using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Mmorpg.Tools.StackStressGenerator;

namespace Mmorpg.Tools.Benchmark;

// What tools/Measure-Capacity.ps1 writes beside the usage of a run: where the run's own result is.
internal sealed record CapacitySource(string Kind, string Result, DateTime QuietFrom, DateTime QuietTo, int ExitCode)
{
    // What the step was meant to measure, for one that ended without numbers.
    public string Part { get; init; } = string.Empty;
    public int Players { get; init; }
    public string Commit { get; init; } = string.Empty;
}

// Turns the folders of a measurement into the runs that the calculation reads.
internal static partial class CapacityCollector
{
    internal const string SourceName = "run.json";

    // The tables of a group whose rows a retention task deletes after the history window, as
    // TableLifecycleTests classes them: first those that grow while players play.
    private static readonly HashSet<string> History = new(StringComparer.Ordinal)
    {
        "item_operations", "item_operation_changes", "item_destructions", "live_mob_loot_grants", "death_events",
        "corpses", "corpse_sections", "corpse_snapshots", "recovery_deliveries", "recovery_delivery_items"
    };

    // And those that grow with every World entry. All of them happened before the steady interval, so
    // their size counts and not their growth.
    private static readonly HashSet<string> JoinHistory = new(StringComparer.Ordinal)
    {
        "simulation_join_tickets", "character_simulation_sessions", "simulation_session_notes", "simulation_plays"
    };

    private static readonly HashSet<string> Kept = new(StringComparer.Ordinal) { "character_currency_ledger" };

    internal static CapacityRun[] Collect(string root, string folder)
    {
        List<CapacityRun> runs = [];
        foreach (var run in Directory.EnumerateFiles(folder, SourceName, SearchOption.AllDirectories).Order(StringComparer.Ordinal))
        {
            runs.AddRange(Step(root, Path.GetDirectoryName(run)!));
        }

        if (runs.Count == 0)
        {
            throw new InvalidDataException($"{folder} holds no result.");
        }

        // A run that broke does not say on which computer.
        var computer = runs.Select(run => run.Computer).FirstOrDefault(name => name.Length > 0)
            ?? throw new InvalidDataException($"Every run of {folder} broke: {string.Join(" ", runs[0].Reasons)}");
        runs = [.. runs.Select(run => run.Computer.Length > 0 ? run : run with { Computer = computer })];
        var servers = runs.Select(run => run.Commit).Distinct().ToDictionary(commit => commit, commit => Servers(root, commit));
        return [.. runs.Select(run => run with { Servers = servers[run.Commit](run.Part) })];
    }

    // The runs of one step's folder.
    internal static IReadOnlyList<CapacityRun> Step(string root, string place)
    {
        var source = Files.Read<CapacitySource>(Path.Combine(place, SourceName));
        try
        {
            return source switch
            {
                { Result: "" } => throw new InvalidDataException("The run ended without a result; its run.log says why."),
                { Kind: "load" } => [Load(root, place, source)],
                _ => [.. Service(place, source)]
            };
        }
        catch (Exception broken) when (broken is IOException or InvalidDataException or KeyNotFoundException or JsonException or InvalidOperationException)
        {
            return [Broken(Path.GetFileName(place), source.Part, source.Players, source, source.QuietFrom, source.Commit, string.Empty, broken)];
        }
    }

    // The earlier runs that the new ones neither repeat nor contradict: a run of other server code or of
    // another computer cannot stand beside them. The servers of every part are those that the new runs had.
    internal static CapacityRun[] Merge(IReadOnlyList<CapacityRun> earlier, IReadOnlyList<CapacityRun> later, Func<string, string> servers)
    {
        var computer = later[0].Computer;
        bool Fits(CapacityRun run) => run.Computer == computer && run.Servers == servers(run.Part);
        if (!later.All(Fits))
        {
            throw new InvalidDataException("The folder holds runs of different server code or computers.");
        }

        return
        [
            .. earlier.Where(old => Fits(old) && later.All(run => Step(run) != Step(old)))
                .Concat(later)
                .OrderBy(run => run.Part, StringComparer.Ordinal)
                .ThenBy(run => run.Players)
                .ThenBy(run => run.Id, StringComparer.Ordinal)
        ];
    }

    // The parts whose servers have changed since their runs. The answer still counts them, and says so.
    internal static string[] OlderParts(IEnumerable<CapacityRun> runs, Func<string, string> servers) =>
        [.. runs.Where(run => run.Servers != servers(run.Part)).Select(run => run.Part).Distinct().Order(StringComparer.Ordinal)];

    // A step that broke has one run without the name of a phase, and a good repeat has several.
    private static string Step(CapacityRun run) => run.Id.Split('/')[0];

    // What identifies the servers of a part at a commit: the code that the part runs, so a change of the
    // others leaves its runs as they are.
    internal static Func<string, string> Servers(string root, string commit)
    {
        string[] Git(params string[] arguments)
        {
            var start = new ProcessStartInfo("git", ["-C", root, .. arguments]) { RedirectStandardOutput = true };
            using var git = Process.Start(start)!;
            var lines = git.StandardOutput.ReadToEnd().Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
            git.WaitForExit();
            return git.ExitCode == 0 ? lines : throw new InvalidDataException($"Unknown commit {commit}.");
        }

        var server = Git("ls-tree", $"{commit}:src/Server");
        // Every service uses the keys and the join proof of the realtime protocol.
        string[] shared = [.. Git("ls-tree", $"{commit}:src/Shared"), .. Git("ls-tree", commit, "src/Shared/GameProtocol/Runtime/Security")];
        var content = Git("rev-parse", $"{commit}:content")[0][..10];
        return part =>
        {
            string Code(string[] entries) => Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(
                string.Join('\n', entries.Where(entry => CapacityPart.Runs(part, entry[(entry.IndexOf('\t', StringComparison.Ordinal) + 1)..]))))))[..10];
            return $"{Code(server)}-{Code(shared)}-{content}";
        };
    }

    private static CapacityRun Load(string root, string place, CapacitySource source)
    {
        var report = StressRunReport.Parse(File.ReadAllText(Path.Combine(source.Result, "generator-report.json")));
        using var document = JsonDocument.Parse(File.ReadAllText(Path.Combine(source.Result, "summary.json")));
        var summary = document.RootElement;
        var scenario = summary.GetProperty("scenario").GetString()!;
        var result = summary.GetProperty("result").GetString();
        var passed = result == "passed";
        // The generator fell behind, or the services' logs were never judged: no word about the servers.
        var unjudged = result == "could not measure" || source.ExitCode is not (0 or 1);
        var usage = CapacityUsage.Read(place);
        var (from, to) = (report.SteadyStartedAt!.Value, report.SteadyEndedAt!.Value);
        var values = new SortedDictionary<string, double>(StringComparer.Ordinal);
        string part;
        int players;
        int joined;
        string? slow = null;
        if (report.Shards is { } shards)
        {
            players = shards.Shards * shards.PlayersPerShard;
            joined = shards.JoinedPlayers;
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

            // The mode's own rules do not judge how long an answer takes.
            slow = shards.Calls.Where(call => call.Value.Latency is { P99Ms: > CapacityRules.MaximumP99Ms })
                .Select(call => string.Create(CultureInfo.InvariantCulture, $"{call.Key} took {call.Value.Latency!.P99Ms:N0} ms at p99."))
                .FirstOrDefault();

            // How long the players were joining, without what those who were in did meanwhile.
            if (shards is { JoinsStartedAt: { } joins, LeavesStartedAt: { } leaves, LeavesEndedAt: { } left })
            {
                var steadyStart = report.SteadyStartedAt.Value;
                // A thousand players leave in less than a second.
                (leaves, left) = usage.Around(leaves, left);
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
            players = report.Bots.RequestedBots;
            joined = report.Bots.JoinedBots;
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
            values[CapacityMetric.HistoryBytesPerPlayerHour] = Growth(History) - storage.ItemResultBytesPerPlayerHour;
            values[CapacityMetric.ItemResultBytesPerPlayerHour] = storage.ItemResultBytesPerPlayerHour;
            values[CapacityMetric.KeptBytesPerPlayerHour] = Growth(Kept);
            values[CapacityMetric.JoinHistoryBytes] = storage.Tables
                .Where(table => JoinHistory.Contains(table.Table) && table.StartRows > 0)
                .Sum(table => (double)table.StartBytes / table.StartRows);
        }

        var why = passed ? null : string.Join(" ", summary.GetProperty("verdict").EnumerateArray()
            .Where(rule => rule.TryGetProperty("passed", out var result) && result.ValueKind == JsonValueKind.False)
            .Select(rule => rule.GetProperty("rule").GetString() + "."));
        if (joined < players * CapacityRules.MinimumAnswered)
        {
            slow = $"Only {joined} of {players} players joined.";
        }

        why = slow ?? why;
        var run = Create(
            $"{Path.GetFileName(place)}", part, players, usage, source, from, to, passed && slow is null, why, report.SteadyStartedAt.Value,
            summary.GetProperty("commit").GetString() ?? "unknown",
            summary.GetProperty("machine").GetProperty("cpu").GetString()!.Trim(),
            values) with
        { GivenProcessors = GivenProcessors(source.Result) };
        return unjudged ? run with { Verdict = CapacityVerdict.Invalid, Reasons = [.. run.Reasons, "The run could not be judged."] } : run;
    }

    // It stays in the list, so nobody takes a run that broke for one that was never made.
    private static CapacityRun Broken(
        string id, string part, int players, CapacitySource source, DateTime date, string commit, string computer, Exception why) => new(
        id, part, players, CapacityVerdict.Invalid, [why.Message], date, commit.Length > 0 ? commit : source.Commit, computer, 0, 0, 0,
        new(StringComparer.Ordinal));

    private static int GivenProcessors(string result)
    {
        using var sets = JsonDocument.Parse(File.ReadAllText(Path.Combine(result, "processors.json")));
        return sets.RootElement.GetProperty("services").GetArrayLength();
    }

    private static CapacityRun Create(
        string id, string part, int players, CapacityUsage usage, CapacitySource source, DateTime from, DateTime to,
        bool held, string? why, DateTime date, string commit, string computer, SortedDictionary<string, double> values,
        double latenessMs = 0)
    {
        var busy = usage.Computer(from, to);
        var others = usage.Others(from, to);
        // What Windows itself uses when nothing runs, which other programs' counters do not hold either.
        var system = Math.Max(0, usage.Computer(source.QuietFrom, source.QuietTo) - (usage.Others(source.QuietFrom, source.QuietTo) ?? 0));
        var percent = busy / Environment.ProcessorCount * 100;
        var (verdict, reasons) = CapacityRules.Judge(held, why, percent, others, usage.OthersPeak(from, to), usage.LeastFreeMegabytes(from, to),
            latenessMs, values.GetValueOrDefault(CapacityMetric.P99Ms));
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
