using System.Diagnostics;
using System.Globalization;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using Mmorpg.Tools.StackStressGenerator;

namespace Mmorpg.Tools.Benchmark;

internal sealed class LoadRunner(string root, string folder)
{
    // Raise when judging, scoring or the way a task is measured changes. Saved runs only open with the engine that judged them.
    internal const string Version = "1.5";
    private static readonly string[] Projects = ["src/Server/SimulationWorker", "src/Server/GameService", "src/Server/DirectoryService"];
    private const string Social = "src/Server/SocialService";
    private static readonly HashSet<string> HostVariables = new(StringComparer.OrdinalIgnoreCase)
    {
        "SystemRoot", "windir", "SystemDrive", "ComSpec", "Path", "PATHEXT", "PSModulePath",
        "ProgramFiles", "ProgramFiles(x86)", "ProgramW6432", "ProgramData", "LOCALAPPDATA", "APPDATA",
        "USERPROFILE", "USERNAME", "USERDOMAIN", "HOMEDRIVE", "HOMEPATH", "HOME", "TEMP", "TMP",
        "COMPUTERNAME", "PROCESSOR_ARCHITECTURE", "PROCESSOR_IDENTIFIER", "NUMBER_OF_PROCESSORS", "OS"
    };
    private string? settings;
    private bool social;
    private Dictionary<string, Workload> clients = [];

    internal static void Isolate(IDictionary<string, string?> environment, string project)
    {
        // Keep the host tools and Docker context. Only the load plan may set service overrides.
        foreach (string key in environment.Keys.ToArray())
        {
            if (!HostVariables.Contains(key) && !key.StartsWith("DOCKER_", StringComparison.OrdinalIgnoreCase))
            {
                environment.Remove(key);
            }
        }
        environment["COMPOSE_PROJECT_NAME"] = project;
    }

    internal static string ServiceSettings(string root, bool social = false)
    {
        var inputs = new SortedDictionary<string, string>(StringComparer.Ordinal);
        void Include(string path)
        {
            if (File.Exists(path))
            {
                inputs[Path.GetRelativePath(root, path)] = Files.Hash(path);
            }
        }

        Include(Path.Combine(root, ".env"));
        Include(Path.Combine(root, "docker-compose.stack-stress.yml"));
        foreach (string project in social ? [.. Projects, Social] : Projects)
        {
            string relative = Path.Combine(project, "bin", "Release", "net10.0");
            string output = Path.Combine(root, relative);
            foreach (string folder in new[] { output, Path.Combine(output, "Config") })
            {
                Include(Path.Combine(folder, "appsettings.json"));
                Include(Path.Combine(folder, "appsettings.Development.json"));
            }
            // The services also search upward from the executable if the root has no .env.
            if (!inputs.ContainsKey(".env"))
            {
                for (string? dir = relative; !string.IsNullOrEmpty(dir); dir = Path.GetDirectoryName(dir))
                {
                    string path = Path.Combine(root, dir, ".env");
                    if (File.Exists(path))
                    {
                        Include(path);
                        break;
                    }
                }
            }
        }
        return Files.Fingerprint(inputs);
    }

    internal async Task<EnvironmentStamp> Prepare(ResolvedSuite suite, CancellationToken token, bool integrated = false,
        bool client = false)
    {
        if (!OperatingSystem.IsWindows())
        {
            throw new PlatformNotSupportedException("Live load tests need Windows PowerShell.");
        }

        var machine = StressMachine.Current();
        var profile = suite.Definition.Hardware;
        if (machine.LogicalCores < profile.MinimumCores || machine.MemoryBytes < (long)profile.MinimumMemoryGiB << 30)
        {
            throw new InvalidDataException($"This host does not meet {profile.Id}.");
        }
        await Docker(["compose", "version"], token);
        await Docker(["version", "--format", "{{.Server.Version}}"], token);
        string commit = await Git(token, "rev-parse", "HEAD");
        string source = await Source(token);
        social = integrated;
        clients = suite.Definition.Tasks.Concat(suite.Definition.Studies?.Diagnostics ?? [])
            .Where(t => suite.Definition.AreaOf(t) == "client").ToDictionary(t => t.Id, t => suite.Workloads[t.Id]);
        string[] services = [.. Projects, .. social ? [Social] : Array.Empty<string>(), .. client ? [ClientPlayer.Bots] : Array.Empty<string>()];
        foreach (var project in services)
        {
            Console.WriteLine($"Building {project} in Release.");
            await Command("dotnet", ["build", project, "-c", "Release", "--nologo", "-v", "q"], token);
        }
        string[] builds = [.. services, "tools/Benchmark", "tools/StackStressGenerator", "tools/NetworkImpairmentProxy"];
        string build = Files.Fingerprint(builds.SelectMany(project =>
            Directory.EnumerateFiles(Path.Combine(root, project, "bin", "Release", "net10.0"), "Mmorpg.*.dll")
                .Order(StringComparer.Ordinal).Select(Files.Hash)).ToArray());
        string content = Files.Fingerprint(await Trees(token, "content", "src/Shared/WorldData"));
        // Bot or proxy changes alter the workload, so they separate profiles.
        string[] load = await Trees(token, "tools/StackStressGenerator", "tools/SimulationBotClient", "tools/NetworkImpairmentProxy");
        var player = client ? await new ClientPlayer(root, this).Prepare(commit, source, token) : null;
        if (source != await Source(token) || commit != await Git(token, "rev-parse", "HEAD"))
        {
            throw new InvalidDataException("Checkout changed while building.");
        }
        settings = ServiceSettings(root, social);
        return new(commit, (await Git(token, "status", "--porcelain")).Length != 0, source, build,
            content, machine, Version, Files.Fingerprint(suite))
        { Client = player, Load = Files.Fingerprint(new { load, settings }) };
    }

    // Whether the next client or live run can use the saved player.
    internal async Task<bool> ClientBuilt(CancellationToken token) =>
        new ClientPlayer(root, this).Saved(await Git(token, "rev-parse", "HEAD"), await Source(token)) != null;

    // The committed folders and what the checkout changes in them.
    private async Task<string[]> Trees(CancellationToken token, params string[] paths) =>
    [
        await Git(token, ["rev-parse", .. paths.Select(path => "HEAD:" + path)]),
        await Git(token, ["diff", "--binary", "HEAD", "--", .. paths])
    ];

    private async Task<string> Source(CancellationToken token)
    {
        string diff = await Git(token, "diff", "--binary", "HEAD");
        string untracked = await Git(token, "ls-files", "-z", "--others", "--exclude-standard");
        return Files.Fingerprint(new
        {
            diff,
            files = untracked.Split('\0', StringSplitOptions.RemoveEmptyEntries)
                .Select(file => new { file, hash = Files.Hash(Path.Combine(root, file)) }).ToArray()
        });
    }

    internal Task<string> Git(CancellationToken token, params string[] args) => Command("git", args, token);

    private Process Start(string file, string[] arguments, string? project = null)
    {
        var info = new ProcessStartInfo(file)
        {
            WorkingDirectory = root,
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            StandardOutputEncoding = Encoding.UTF8
        };
        foreach (string arg in arguments)
        {
            info.ArgumentList.Add(arg);
        }
        if (project != null)
        {
            Isolate(info.Environment, project);
        }
        return Process.Start(info) ?? throw new IOException($"Could not start {file}.");
    }

    internal async Task<string> Command(string file, string[] args, CancellationToken token)
    {
        using var process = Start(file, args);
        var output = process.StandardOutput.ReadToEndAsync();
        var errors = process.StandardError.ReadToEndAsync();
        try
        {
            await process.WaitForExitAsync(token);
        }
        catch (OperationCanceledException)
        {
            process.Kill(entireProcessTree: true);
            await process.WaitForExitAsync(CancellationToken.None);
            throw;
        }
        await Task.WhenAll(output, errors);
        if (process.ExitCode != 0)
        {
            throw new IOException($"{file} {args[0]} failed with exit code {process.ExitCode}.");
        }
        return (await output).TrimEnd('\r', '\n');
    }

    // A hung Docker answers nothing and fails nothing, so every command to it has a limit.
    private async Task Docker(string[] args, CancellationToken token)
    {
        using var limit = CancellationTokenSource.CreateLinkedTokenSource(token);
        limit.CancelAfter(TimeSpan.FromMinutes(2));
        try
        {
            await Command("docker", args, limit.Token);
        }
        catch (OperationCanceledException) when (!token.IsCancellationRequested)
        {
            throw new IOException("Docker does not answer. Restart Docker Desktop.");
        }
    }

    // Report progress without echoing service logs or the generator command line.
    private static async Task Progress(StreamReader output)
    {
        while (await output.ReadLineAsync() is { } line)
        {
            var match = Regex.Match(line, @"^(?:  \| (Bots joined [0-9]+, joining [0-9]+, failed [0-9]+|[0-9]+/[0-9]+ players joined);|\[client\] (.+)$)");
            if (match.Success)
            {
                Console.WriteLine(match.Groups[1].Value + match.Groups[2].Value);
            }
        }
    }

    internal static async Task ArchiveAndCleanup(string raw, string archive, Func<Task> cleanup)
    {
        try
        {
            // Save definitive evidence first, even if Docker is no longer available.
            bool live = File.Exists(Path.Combine(raw, "session.json"));
            string[] names = ["crash", "summary.json", "generator-report.json", "worker-performance.jsonl", "recovery.json", "outage-window.json",
                "background.json", "load.csv", "processors.json", ClientEvidence.Result, ClientEvidence.Completed, ClientEvidence.Failure];
            foreach (string name in live ? names.Union(Receipt.Names) : names)
            {
                string source = Path.Combine(raw, name);
                if (File.Exists(source))
                {
                    File.Copy(source, Path.Combine(archive, name));
                }
            }
        }
        finally
        {
            if (!File.Exists(Path.Combine(raw, "cleanup-complete")))
            {
                await cleanup();
            }
        }
    }

    // False when other programs kept this computer busy all the time that the script waits.
    internal async Task<bool> Quiet(CancellationToken token)
    {
        using var process = Start("powershell.exe", ["-NoProfile", "-ExecutionPolicy", "Bypass", "-File", "tools/Wait-QuietHost.ps1",
            "-Processors", Report.BusyProcessors.ToString(CultureInfo.InvariantCulture),
            "-GraphicsPercent", Report.BusyGraphicsPercent.ToString(CultureInfo.InvariantCulture),
            "-OwnerProcessId", Environment.ProcessId.ToString(CultureInfo.InvariantCulture)]);
        using var tree = new ProcessTree(endWithOwner: true);
        tree.Add(process);
        var errors = process.StandardError.ReadToEndAsync(CancellationToken.None);
        while (await process.StandardOutput.ReadLineAsync(token) is { } line)
        {
            Console.WriteLine(line);
        }
        await process.WaitForExitAsync(token);
        string error = await errors;
        return process.ExitCode switch
        {
            0 => true,
            1 when error.Length == 0 => false,
            _ => throw new IOException("Could not read what other programs use. " + error.Trim())
        };
    }

    internal Task<int> Execute(BenchmarkTask task, Attempt attempt, CancellationToken token) =>
        Execute(task, attempt, token, null, 0);

    // A client task has a crowd and a live case has bots beside its players. In both the players need the
    // fast processors too, so only server tasks split them. A burst measures how fast the whole computer
    // hashes passwords, so it keeps every processor.
    internal static string[] Arguments(BenchmarkTask task, Attempt attempt, Workload? crowd, int? liveBots)
    {
        static string Number(int n) => n.ToString(CultureInfo.InvariantCulture);
        bool split = crowd == null && !task.Activity.Contains("burst");
        return
        [
            "-NoProfile", "-ExecutionPolicy", "Bypass", "-File", crowd != null ? "tools/Test-ClientLoad.ps1" : "tools/Test-Load.ps1",
            "-Scenario", task.Scenario, "-BenchmarkId", attempt.Id,
            "-DurationSeconds", Number(task.DurationSeconds), "-Seed", Number(attempt.Sample.Seed),
            "-OwnerProcessId", Number(Environment.ProcessId),
            .. crowd != null ? new[] { "-Bots", Number(crowd.Bots), "-Mobs", Number(crowd.Mobs) } : new[] { "-Network", task.Network,
                "-WarmupSeconds", Number(task.WarmupSeconds), "-RecoverySeconds", Number(task.RecoverySeconds) },
            .. liveBots is { } bots ? new[] { "-Integrated", "-Bots", Number(bots) } : split ? ["-SplitProcessors"] : []
        ];
    }

    internal async Task<int> Execute(BenchmarkTask task, Attempt attempt, CancellationToken token,
        LiveSession? session, int bots)
    {
        if (ServiceSettings(root, social) != settings)
        {
            throw new InvalidDataException("Service configuration changed before the sample.");
        }
        string project = "benchmark-" + attempt.Id;
        string raw = Path.Combine(root, "artifacts", "load", project);
        string archive = Directory.CreateDirectory(Path.Combine(folder, attempt.Id)).FullName;
        Console.WriteLine($"{task.Id} seed {attempt.Sample.Seed}, repetition {attempt.Sample.Repetition}. Evidence: {raw}");
        bool client = clients.TryGetValue(task.Id, out var workload);
        using var process = Start("powershell.exe", Arguments(task, attempt, workload, session == null ? null : bots), project);
        using var tree = new ProcessTree(endWithOwner: false);
        tree.Add(process);
        // Keep service output in the load tool's private logs, outside the index.
        var stdout = Progress(process.StandardOutput);
        var stderr = process.StandardError.BaseStream.CopyToAsync(Stream.Null);
        try
        {
            if (session != null)
            {
                await Integrated.Coordinate(root, raw, session, process, token);
            }
            await process.WaitForExitAsync(token);
        }
        catch
        {
            // Let the load tool stop the services in order before tearing down Compose.
            Directory.CreateDirectory(raw);
            File.WriteAllText(Path.Combine(raw, "cancel"), "");
            using var grace = new CancellationTokenSource(TimeSpan.FromMinutes(3));
            try
            {
                await process.WaitForExitAsync(grace.Token);
            }
            catch (OperationCanceledException)
            {
                process.Kill(entireProcessTree: true);
                await process.WaitForExitAsync(CancellationToken.None);
            }
            throw;
        }
        finally
        {
            try
            {
                // Services outlive a killed load tool and keep its output pipes open.
                if (!File.Exists(Path.Combine(raw, "cleanup-complete")))
                {
                    tree.Kill();
                }
                await Task.WhenAll(stdout, stderr).WaitAsync(TimeSpan.FromSeconds(30));
            }
            finally
            {
                await ArchiveAndCleanup(raw, archive, () =>
                    Docker(["compose", "-p", project, "-f", "docker-compose.stack-stress.yml", "down"], CancellationToken.None));
            }
        }

        if (File.Exists(Path.Combine(archive, "crash")))
        {
            return 3;
        }
        if (ServiceSettings(root, social) != settings)
        {
            Console.Error.WriteLine("Service configuration changed during the sample.");
            return 4;
        }
        if (client)
        {
            return File.Exists(Path.Combine(archive, ClientEvidence.Completed)) ? 0
                : File.Exists(Path.Combine(archive, ClientEvidence.Failure)) ? 1 : 2;
        }
        if (!File.Exists(Path.Combine(archive, "summary.json")) ||
            !File.Exists(Path.Combine(archive, "generator-report.json")))
        {
            return 2;
        }
        return process.ExitCode is 0 or 1 ? process.ExitCode : 4;
    }
}
