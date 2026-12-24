using System.Diagnostics;
using System.Text.Json.Serialization;
using Mmorpg.Tools.StackStressGenerator;

namespace Mmorpg.Tools.Benchmark;

internal sealed record LiveCase(string Scenario, int Bots, int Seconds);
internal sealed record Limits(double FrameP95, double FrameP99, double RemoteStarvedPercent,
    int LoginMs, int RejoinMs, int ClockErrorMs);
internal sealed record Link(int ResponseMs, int OutageMs);
internal sealed record LiveSuite(string Version, Dictionary<string, int> Roles, string[] Target, int Repetitions,
    int MinimumChurnPlayers, Limits Limits, Dictionary<string, Link> Profiles, Dictionary<string, LiveCase> Cases)
{
    internal static LiveSuite Load(string root, string version)
    {
        var suite = Read(root, version);
        SuiteLock.Verify(root, suite);
        return suite;
    }

    // Without the lock, for the manifest that names these cases and for the freeze that writes the lock.
    internal static LiveSuite Read(string root, string version, string? suites = null)
    {
        var suite = Files.Read<LiveSuite>(Path.Combine(suites ?? Path.Combine(root, "tools", "benchmarks", "suites"),
            Files.Id(version), "end-to-end.json"));
        if (suite.Version != version || suite.Repetitions < 1 || suite.Target.Length == 0 ||
            suite.Target.Distinct().Count() != suite.Target.Length ||
            suite.Roles.Values.Sum() != 1000 || suite.MinimumChurnPlayers is < 1 or > 1000 ||
            suite.Profiles.Values.Any(p => p.ResponseMs <= 0 || p.OutageMs < 0))
        {
            throw new InvalidDataException("Invalid integrated suite.");
        }
        foreach (var (name, trial) in suite.Cases)
        {
            Files.Id(name);
            var roles = trial.Roster(root);
            if (trial.Seconds is < 30 or > 2100 || trial.Bots is < 4 or > ResolvedSuite.MaximumPlayers - 2 ||
                suite.Target.Contains(name) && !suite.Roles.All(r => roles.GetValueOrDefault(r.Key) == r.Value))
            {
                throw new InvalidDataException($"Invalid population or duration for {name}.");
            }
        }
        foreach (string name in suite.Target)
        {
            _ = suite.Cases[name];
        }
        foreach (var (name, link) in suite.Profiles)
        {
            double outage = 0;
            if (name != "none")
            {
                var profile = StressNetworkProfiles.Load(Path.Combine(StressNetworkProfiles.FolderPath(root), Files.Id(name) + ".json"));
                outage = (profile.ServerToClient.Outages?.DurationSeconds ?? 0) * 1000;
            }
            if (outage != link.OutageMs)
            {
                throw new InvalidDataException($"Outage budget differs from {name}.");
            }
        }
        return suite;
    }
}

internal sealed record Receipt(int ExitCode, string Evidence)
{
    // Everything the judge reads.
    internal static readonly string[] Names = ["session.json", "client.json", "generator.json", "client.clock", "generator.clock",
        "summary.json", "generator-report.json", "worker-performance.jsonl", "network-proxy.json",
        "BenchA.trace", "BenchA.json", "BenchB.trace", "BenchB.json", "worker.trace",
        "social.checked", "generator.done", "client.done", "BenchA.played", "BenchB.played", LiveEvidence.PlayerFailed,
        "machine-before.json", "background.json", "cleanup-complete", "crash", "cancel"];

    internal static Receipt Capture(string raw, int exitCode)
    {
        var files = Names.ToDictionary(n => n, n =>
        {
            string path = Path.Combine(raw, n);
            return File.Exists(path) ? Files.Hash(path) : "missing";
        });
        foreach (var (file, _) in StressServerMemory.Files)
        {
            string memory = Path.Combine(raw, file);
            if (File.Exists(memory))
            {
                files.Add(file, Files.Hash(memory));
            }
        }
        return new(exitCode, Files.Fingerprint(new { exitCode, files }));
    }
}

internal sealed record LiveSession(string Id, string Suite, string Case, string Profile, bool Distributed,
    EnvironmentStamp Stamp, string Server, string Configuration)
{
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public DateTime? Started { get; init; }

    internal BenchmarkTask Task(LiveCase trial) => new(Case, "integrated", 1, 1, trial.Scenario, Profile,
        [Integrated.Seed], 0, trial.Seconds, 1, trial.Seconds + 1500, [], [], false);
}

internal static class Integrated
{
    // The bots, the network and both players of every live run.
    internal const int Seed = 1337;

    internal static Dictionary<string, int> Roster(this LiveCase trial, string root)
    {
        var scenario = StressLoadScenario.Load(Path.Combine(root, "tools", "load", "scenarios", Files.Id(trial.Scenario) + ".json"));
        if (scenario.Playing == null || scenario.WorldVariant == null ||
            scenario.WorldId != "development-world-2" || scenario.ShardId != "local-shard-2")
        {
            throw new InvalidDataException("The live route requires the playing variant on Development World 2.");
        }
        var roles = PlayingRoster.RoleCounts(scenario.Playing, trial.Bots)
            .ToDictionary(r => r.Key.ToString().ToLowerInvariant(), r => r.Value);
        roles["fighter"]++;
        roles["walker"]++;
        return roles;
    }

    internal static async Task<int> Run(string root, string[] args, CancellationToken token)
    {
        if (args is ["participate", var role, var path])
        {
            await Participants.Run(root, Path.GetFullPath(path), role, token);
            return 0;
        }
        var suite = LiveSuite.Load(root, args[1]);
        if (args[0] == "target")
        {
            return LiveReport.Target(root, suite, args.Skip(2).Select(Path.GetFullPath).ToArray());
        }
        if (args[0] == "live-plan")
        {
            Console.WriteLine(System.Text.Json.JsonSerializer.Serialize(new
            {
                suite,
                populations = suite.Cases.ToDictionary(p => p.Key, p => p.Value.Roster(root))
            }, Files.Json));
            return 0;
        }
        var trial = suite.Cases[args[2]];
        var profile = Files.Id(args[3]);
        _ = suite.Profiles[profile];
        var id = Guid.NewGuid().ToString("N");
        string folder = Path.Combine(root, "artifacts", "benchmarks", "integrated");
        var runner = new LoadRunner(root, folder);
        bool distributed = args[4] == "distributed";
        // The client host of a distributed run brings its own player.
        var stamp = await runner.Prepare(ResolvedSuite.Load(root, suite.Version), token, integrated: true, client: !distributed);
        if (distributed && stamp.Dirty)
        {
            throw new InvalidOperationException("Distributed measurements require a clean build.");
        }
        var session = new LiveSession(id, suite.Version, args[2], profile, distributed, stamp, Environment.MachineName,
            Configuration(root, suite))
        { Started = DateTime.UtcNow };
        using var limit = CancellationTokenSource.CreateLinkedTokenSource(token);
        limit.CancelAfter(TimeSpan.FromSeconds(session.Task(trial).TimeoutSeconds));
        var (code, report) = await Measure(root, runner, suite, session, new(new(args[2], Seed, 1), id, "running", null),
            Path.Combine(folder, id), limit.Token);
        StudyReport.Write(Path.Combine(folder, id), "Live stack - provisional", [report.Row()]);
        Console.WriteLine(report.Description());
        return code is 2 or 4 ? 2 : report.ExitCode;
    }

    // One attempt of a scored task. Its scenario names a live case. Returns the exit codes of the load runner.
    internal static async Task<int> Measure(string root, LoadRunner runner, string folder, LiveSuite suite,
        EnvironmentStamp stamp, BenchmarkTask task, Attempt attempt, CancellationToken token)
    {
        var session = new LiveSession(attempt.Id, suite.Version, task.Scenario, task.Network, false, stamp,
            Environment.MachineName, Configuration(root, suite))
        { Started = DateTime.UtcNow };
        var (code, report) = await Measure(root, runner, suite, session, attempt, Path.Combine(folder, attempt.Id), token);
        int outcome = Outcome(code, report.Status);
        if (outcome is 2 or 4)
        {
            Console.Error.WriteLine(report.FirstFailure);
        }
        return outcome;
    }

    // A crash or a stack that could not be removed ends the run whatever the evidence says. Otherwise the
    // load may have run without anything that shows how the players fared, or an instrument fell behind.
    internal static int Outcome(int code, Verdict status) => code is 2 or 3 ? code : status switch
    {
        Verdict.Incomplete => 2,
        Verdict.Invalid => 4,
        _ => code
    };

    private static async Task<(int Code, LiveReport Report)> Measure(string root, LoadRunner runner, LiveSuite suite,
        LiveSession session, Attempt attempt, string archive, CancellationToken token)
    {
        var trial = suite.Cases[session.Case];
        string raw = Path.Combine(root, "artifacts", "load", "benchmark-" + session.Id);
        LiveReport Judge(int exitCode)
        {
            Files.Write(Path.Combine(raw, "receipt.json"), Receipt.Capture(raw, exitCode));
            var report = LiveReport.Read(root, suite, raw, exitCode);
            Files.Write(Path.Combine(archive, LiveEvidence.Result), report);
            return report;
        }

        int code;
        try
        {
            code = await runner.Execute(session.Task(trial), attempt, token, session, trial.Bots);
        }
        catch (OperationCanceledException) when (File.Exists(Path.Combine(raw, "summary.json")) || LiveEvidence.Failure(raw) != null)
        {
            // What the run showed before it was cancelled stays. Without all evidence it is measured again.
            Judge(0);
            throw;
        }
        catch (Exception ex) when (ex is IOException or TimeoutException && File.Exists(Path.Combine(raw, "session.json")))
        {
            Console.Error.WriteLine(ex.Message);
            code = File.Exists(Path.Combine(raw, "crash")) ? 3 : LiveEvidence.Failure(raw) != null ? 1 : 2;
        }
        // The saved result of the load decides, not the error that ended the command.
        return (code, Judge(code == 4 ? 4 : 0));
    }

    internal static string Configuration(string root, LiveSuite suite) => Files.Fingerprint(new
    {
        suite,
        bounds = Files.Hash(Path.Combine(root, "tools", "load", "network-client-bounds.json")),
        route = Files.Hash(Path.Combine(root, "tools", "load", "client-route.json")),
        profiles = suite.Profiles.Keys.Where(name => name != "none").Select(name =>
            Files.Hash(Path.Combine(StressNetworkProfiles.FolderPath(root), name + ".json"))).ToArray(),
        scenarios = suite.Cases.Values.Select(t => StressLoadScenario.Load(
            Path.Combine(root, "tools/load/scenarios", t.Scenario + ".json")) with
        { SourcePath = null }).ToArray()
    });

    internal static async Task Coordinate(string root, string raw, LiveSession session, Process process, CancellationToken token)
    {
        while (!Directory.Exists(raw) && !process.HasExited)
        {
            await Task.Delay(100, token);
        }
        if (process.HasExited)
        {
            throw new InvalidOperationException("Load runner exited before setup.");
        }
        Files.Write(Path.Combine(raw, "session.json"), session);
        if (session.Distributed)
        {
            Console.WriteLine("Start the client and generator participants on their hosts using this shared run folder.");
        }
        using var stop = CancellationTokenSource.CreateLinkedTokenSource(token);
        var roles = new[] { "client", "generator" };
        var local = session.Distributed ? [] : roles.Select(r => Participants.Run(root, raw, r, stop.Token)).ToArray();
        var leases = roles.ToDictionary(r => r, _ => new Lease());
        var clocks = roles.Select(r => new ClockAnswers(raw, r)).ToArray();
        var pulse = Stopwatch.StartNew();
        Lease.Pulse(raw, "server");
        try
        {
            while (!process.HasExited)
            {
                token.ThrowIfCancellationRequested();
                foreach (var clock in clocks)
                {
                    clock.Answer();
                }
                if (pulse.ElapsedMilliseconds >= 500)
                {
                    Lease.Pulse(raw, "server");
                    pulse.Restart();
                }
                foreach (var task in local.Where(t => t.IsFaulted))
                {
                    await task;
                }
                foreach (var role in roles)
                {
                    leases[role].Check(raw, role, TimeSpan.FromMinutes(5));
                }
                await Task.Delay(clocks.All(c => c.Finished) ? 500 : 10, token);
            }
            if (local.Length > 0 && !local.All(t => t.IsCompletedSuccessfully))
            {
                throw new IOException("Stack stopped before the players and generator finished.");
            }
        }
        finally
        {
            await stop.CancelAsync();
            try
            {
                await Task.WhenAll(local);
            }
            catch (OperationCanceledException) when (stop.IsCancellationRequested)
            {
            }
        }
    }
}
