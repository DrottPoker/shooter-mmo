using System.Diagnostics;
using Mmorpg.Tools.StackStressGenerator;

namespace Mmorpg.Tools.Benchmark;

internal sealed class Lease(TimeProvider? provider = null)
{
    private readonly TimeProvider clock = provider ?? TimeProvider.System;
    private long started = (provider ?? TimeProvider.System).GetTimestamp();
    private long? previous;

    internal static void Pulse(string raw, string role)
    {
        using var stream = File.Open(Path.Combine(raw, role + ".pulse"), FileMode.Append, FileAccess.Write, FileShare.Read);
        stream.WriteByte(1);
    }

    internal void Check(string raw, string role, TimeSpan initial)
    {
        if (File.Exists(Path.Combine(raw, "cancel")) || File.Exists(Path.Combine(raw, role + ".failed")))
        {
            throw new IOException($"Run aborted by {role}.");
        }
        if (File.Exists(Path.Combine(raw, role + ".done")))
        {
            return;
        }
        var pulse = Path.Combine(raw, role + ".pulse");
        if (File.Exists(pulse))
        {
            long value = new FileInfo(pulse).Length;
            if (previous != value)
            {
                previous = value;
                started = clock.GetTimestamp();
            }
        }
        if (clock.GetElapsedTime(started) > (previous == null ? initial : TimeSpan.FromSeconds(15)))
        {
            throw new TimeoutException($"Lost {role} host.");
        }
    }
}

internal sealed record Participant(string Host, string Build, StressMachine Machine);

// Bound server minus participant time without assuming that either direction is symmetric.
internal sealed record ClockProbe(long Before, long Server, long After)
{
    internal ClockWindow Window()
    {
        if (Before <= 0 || Server <= 0 || After < Before)
        {
            throw new InvalidDataException("Invalid clock probe.");
        }
        return new((Server - After) / 10000d, (Server - Before) / 10000d);
    }

    internal const int Rounds = 5;

    // Keep the shortest of several round trips. Refuse an imprecise clock before any load starts.
    internal static async Task Measure(string raw, string role, double limitMs, Action pulse, CancellationToken token)
    {
        ClockProbe? best = null;
        for (int round = 1; round <= Rounds; round++)
        {
            pulse();
            long before = DateTime.UtcNow.Ticks;
            Files.Write(Path.Combine(raw, $"{role}.ping.{round}"), new[] { before });
            string reply = Path.Combine(raw, $"{role}.pong.{round}");
            using var limit = CancellationTokenSource.CreateLinkedTokenSource(token);
            limit.CancelAfter(TimeSpan.FromSeconds(10));
            while (!File.Exists(reply))
            {
                await Task.Delay(5, limit.Token);
            }
            var probe = new ClockProbe(before, Files.Read<long[]>(reply).Single(), DateTime.UtcNow.Ticks);
            if (best == null || probe.After - probe.Before < best.After - best.Before)
            {
                best = probe;
            }
        }
        double uncertainty = best!.Window().UncertaintyMs;
        if (uncertainty > limitMs)
        {
            throw new InvalidDataException($"Clock uncertainty {uncertainty:F1} ms exceeds {limitMs} ms. " +
                "Check the shared folder's latency and the SMB client cache settings in docs/BENCHMARK.md.");
        }
        Files.Write(Path.Combine(raw, role + ".clock"), best);
    }
}

// Answers one participant's probes in order on the server.
internal sealed class ClockAnswers(string raw, string role)
{
    private int round = 1;
    internal bool Finished => round > ClockProbe.Rounds;

    internal void Answer()
    {
        if (!Finished && File.Exists(Path.Combine(raw, $"{role}.ping.{round}")))
        {
            Files.Write(Path.Combine(raw, $"{role}.pong.{round}"), new[] { DateTime.UtcNow.Ticks });
            round++;
        }
    }
}

internal static class Participants
{
    // Names a player that ended by itself. A player ends with 1 after a failed check and with 0 at
    // its end or when someone closes its window. Null is a player that still runs.
    internal static string? Crash(params int?[] exitCodes) => LiveEvidence.Players.Zip(exitCodes)
        .Where(p => p.Second is not (null or 0 or 1))
        .Select(p => FormattableString.Invariant($"{p.First} crashed with exit code {p.Second}")).FirstOrDefault();

    internal static async Task Run(string root, string raw, string role, CancellationToken token)
    {
        if (role is not ("generator" or "client"))
        {
            throw new ArgumentException("Expected client or generator.");
        }
        var session = Files.Read<LiveSession>(Path.Combine(raw, "session.json"));
        var suite = LiveSuite.Load(root, session.Suite);
        var trial = suite.Cases[session.Case];
        if (!Guid.TryParseExact(session.Id, "N", out _) || Path.GetFileName(Path.TrimEndingDirectorySeparator(raw)) != "benchmark-" + session.Id ||
            !suite.Profiles.ContainsKey(session.Profile) || Integrated.Configuration(root, suite) != session.Configuration ||
            File.Exists(Path.Combine(raw, "cleanup-complete")))
        {
            throw new InvalidDataException("Stale run or incompatible participant configuration.");
        }
        if (session.Distributed)
        {
            var runner = new LoadRunner(root, raw);
            if (session.Server == Environment.MachineName || session.Stamp.Commit != await runner.Git(token, "rev-parse", "HEAD")
                || (await runner.Git(token, "status", "--porcelain")).Length != 0)
            {
                throw new InvalidOperationException("Use a separate host with the same clean checkout.");
            }
        }
        string FileInRun(string name) => Path.Combine(raw, name);
        using (File.Open(FileInRun(role + ".claim"), FileMode.CreateNew, FileAccess.Write)) { }
        var jobs = new List<Process>();
        using var tree = new ProcessTree(endWithOwner: true);
        bool completed = false;
        try
        {
            var lease = new Lease();
            void Pulse()
            {
                token.ThrowIfCancellationRequested();
                lease.Check(raw, "server", TimeSpan.FromSeconds(15));
                Lease.Pulse(raw, role);
            }
            var executable = role == "client" ? Path.Combine(root, "src/Client/Builds/local-release-crowd/MMORPG.exe")
                : Path.Combine(root, "tools/StackStressGenerator/bin/Release/net10.0/Mmorpg.Tools.StackStressGenerator.exe");
            string binary = role == "client" ? Path.Combine(Path.GetDirectoryName(executable)!, "GameAssembly.dll")
                : Path.ChangeExtension(executable, ".dll");
            var participant = new Participant(Environment.MachineName, Files.Hash(binary), StressMachine.Current());
            Pulse();
            await ClockProbe.Measure(raw, role, suite.Limits.ClockErrorMs, Pulse, token);
            Files.Write(FileInRun(role + ".json"), participant);
            while (!File.Exists(FileInRun(role + ".start")))
            {
                Pulse();
                await Task.Delay(500, token);
            }
            Pulse();
            Process Start(IEnumerable<string> args, IReadOnlyDictionary<string, string> environment)
            {
                var info = new ProcessStartInfo(executable)
                {
                    WorkingDirectory = root,
                    UseShellExecute = false,
                    CreateNoWindow = true,
                    RedirectStandardOutput = true,
                    RedirectStandardError = true
                };
                LoadRunner.Isolate(info.Environment, "benchmark-" + session.Id);
                foreach (var (key, value) in environment)
                {
                    info.Environment[key] = value;
                }
                foreach (string arg in args)
                {
                    info.ArgumentList.Add(arg);
                }
                var job = Process.Start(info) ?? throw new IOException($"Cannot start {role}.");
                jobs.Add(job);
                tree.Add(job);
                return job;
            }

            var logs = new List<Task>();
            if (role == "client")
            {
                foreach (var name in LiveEvidence.Players)
                {
                    var player = Start(["-screen-fullscreen", "0", "-screen-width", "1920", "-screen-height", "1080",
                        "-logFile", FileInRun(name + ".log")], new Dictionary<string, string>
                        {
                            ["MMORPG_CROWD_RESULTS"] = raw,
                            ["MMORPG_BENCHMARK_ROLE"] = name
                        });
                    logs.Add(player.StandardOutput.BaseStream.CopyToAsync(Stream.Null));
                    logs.Add(player.StandardError.BaseStream.CopyToAsync(Stream.Null));
                }
            }
            else
            {
                var scenario = StressLoadScenario.Load(Path.Combine(root, "tools/load/scenarios", trial.Scenario + ".json"));
                var plan = StressLoadPlan.Create(scenario, new(raw, StressLoadPlanRequest.DefaultQualityBoundaryPath,
                    trial.Bots, trial.Seconds, session.Stamp.Commit, session.Stamp.Dirty, session.Profile, Integrated.Seed), root);
                var arguments = plan.GeneratorArguments.ToList();
                if (!session.Distributed)
                {
                    var ids = Files.Read<int[]>(FileInRun("generator.start"));
                    arguments.AddRange(["--game-service-process-id", ids[0].ToString(), "--worker-process-id", ids[1].ToString(),
                        "--directory-service-process-id", ids[2].ToString()]);
                }
                var generator = Start(arguments, new Dictionary<string, string>(plan.GeneratorEnvironment)
                {
                    ["MMORPG_BENCHMARK_PLAYERS"] = raw
                });
                logs.Add(Drain(generator.StandardOutput, FileInRun("generator.log")));
                logs.Add(Drain(generator.StandardError, FileInRun("generator.err.log")));
            }
            while (jobs.Any(j => !j.HasExited))
            {
                Pulse();
                if (role == "client" && jobs.Exists(j => j.HasExited && (j.ExitCode != 0 || !File.Exists(FileInRun("finish")))))
                {
                    break;
                }
                await Task.Delay(500, token);
            }
            if (role == "client")
            {
                int?[] codes = [.. jobs.Select(j => j.HasExited ? j.ExitCode : (int?)null)];
                if (Crash(codes) is { } crash)
                {
                    File.WriteAllText(FileInRun("crash"), crash);
                }
                if (codes.Any(code => code != 0) || LiveEvidence.Players.Any(name => !File.Exists(FileInRun(name + ".json"))))
                {
                    throw new IOException("Client stopped early. Inspect BenchA.log and BenchB.log.");
                }
            }
            await Task.WhenAll(logs);
            Files.Write(FileInRun(role + ".done"), jobs[0].ExitCode);
            completed = true;
        }
        finally
        {
            foreach (var process in jobs)
            {
                if (!process.HasExited)
                {
                    process.Kill(entireProcessTree: true);
                    await process.WaitForExitAsync(CancellationToken.None);
                }
                process.Dispose();
            }
            if (!completed && !token.IsCancellationRequested)
            {
                File.WriteAllText(FileInRun(role + ".failed"), "");
            }
        }
    }

    private static async Task Drain(StreamReader reader, string path)
    {
        await using var file = new StreamWriter(path, append: false) { AutoFlush = true };
        while (await reader.ReadLineAsync() is { } line)
        {
            await file.WriteLineAsync(line);
        }
    }
}
