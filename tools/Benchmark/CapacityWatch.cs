using System.Diagnostics;
using System.Globalization;
using System.Runtime.InteropServices;
using System.Text.Json;

namespace Mmorpg.Tools.Benchmark;

// The running totals of everything that a capacity run uses, at one moment. Totals and not rates, so a
// reader can cut any interval out of the file afterwards.
internal sealed record UsageSample(
    DateTime Utc,
    // Processor seconds of the whole computer that were used since it started.
    double ComputerSeconds,
    double FreeMegabytes,
    IReadOnlyDictionary<string, UsageOf> Processes,
    IReadOnlyDictionary<string, UsageOf> Containers,
    IReadOnlyDictionary<string, DatabaseTotals> Databases);

internal sealed record UsageOf(double Seconds, double Megabytes)
{
    // What a container sent over its network. No process has such a counter.
    public long BytesSent { get; init; }
}

// WAL is the whole server's, transactions are per database.
internal sealed record DatabaseTotals(long WalBytes, IReadOnlyDictionary<string, long> Transactions);

// Samples the computer, the game's processes and the containers of a load run from outside it, so
// every part of every run is measured in the same way.
internal static class CapacityWatch
{
    internal const string FileName = "usage.jsonl";

    internal const string ProxyPrefix = "shooter-mmo-proxy-";

    private const string ProcessPrefix = "Mmorpg.";
    private static readonly TimeSpan Interval = TimeSpan.FromSeconds(1);

    // The projects of the disposable containers that a measurement starts.
    private static readonly string[] ContainerPrefixes = ["shooter-mmo-stack-stress-", "shooter-mmo-tests-", ProxyPrefix];

    // Until the stop file appears or the owner ends.
    internal static async Task<int> Run(string folder, int owner, CancellationToken token)
    {
        if (!OperatingSystem.IsWindows())
        {
            throw new PlatformNotSupportedException("The capacity measurements run on Windows.");
        }

        using var parent = Process.GetProcessById(owner);
        var containers = new Dictionary<string, ContainerReader>(StringComparer.Ordinal);
        var stop = Path.Combine(folder, FileName + ".stop");
        await using var output = new StreamWriter(Path.Combine(folder, FileName));
        var self = Environment.ProcessId;
        var next = Stopwatch.GetTimestamp();
        try
        {
            for (var round = 0; !File.Exists(stop) && !parent.HasExited; round++)
            {
                if (round % 5 == 0)
                {
                    await FindContainers(containers, token);
                }

                var databases = new Dictionary<string, DatabaseTotals>(StringComparer.Ordinal);
                var usage = new Dictionary<string, UsageOf>(StringComparer.Ordinal);
                foreach (var (id, container) in containers.ToArray())
                {
                    try
                    {
                        usage[container.Name] = await container.ReadUsage(token);
                        if (container.IsDatabase && round % 5 == 0 && await container.ReadDatabase(token) is { } totals)
                        {
                            databases[container.Name] = totals;
                        }
                    }
                    catch (Exception gone) when (gone is IOException or InvalidDataException or TimeoutException)
                    {
                        // The container stopped.
                        container.Dispose();
                        containers.Remove(id);
                    }
                }

                var sample = new UsageSample(
                    DateTime.UtcNow, ComputerSeconds(), FreeMegabytes(),
                    ReadProcesses(self), usage, databases);
                await output.WriteLineAsync(JsonSerializer.Serialize(sample, JsonSerializerOptions.Web));
                await output.FlushAsync(token);
                next += (long)(Interval.TotalSeconds * Stopwatch.Frequency);
                var rest = Stopwatch.GetElapsedTime(Stopwatch.GetTimestamp(), next);
                if (rest > TimeSpan.Zero)
                {
                    await Task.Delay(rest, token);
                }
                else
                {
                    next = Stopwatch.GetTimestamp();
                }
            }
        }
        finally
        {
            foreach (var container in containers.Values)
            {
                container.Dispose();
            }
        }

        return 0;
    }

    private static Dictionary<string, UsageOf> ReadProcesses(int self)
    {
        var usage = new Dictionary<string, UsageOf>(StringComparer.Ordinal);
        foreach (var process in Process.GetProcesses())
        {
            using (process)
            {
                try
                {
                    if (process.Id != self && process.ProcessName.StartsWith(ProcessPrefix, StringComparison.Ordinal))
                    {
                        usage[$"{process.ProcessName}:{process.Id}"] =
                            new(process.TotalProcessorTime.TotalSeconds, process.PrivateMemorySize64 / 1048576d);
                    }
                }
                catch (Exception ended) when (ended is InvalidOperationException or System.ComponentModel.Win32Exception)
                {
                    // It ended between the listing and the reading.
                }
            }
        }

        return usage;
    }

    private static async Task FindContainers(Dictionary<string, ContainerReader> containers, CancellationToken token)
    {
        var start = new ProcessStartInfo("docker", ["ps", "--no-trunc", "--format", "{{.ID}} {{.Names}} {{.Image}}"])
        {
            RedirectStandardOutput = true,
            RedirectStandardError = true
        };
        using var docker = Process.Start(start)!;
        var text = await docker.StandardOutput.ReadToEndAsync(token);
        await docker.WaitForExitAsync(token);
        foreach (var line in text.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            if (line.Split(' ') is [var id, var name, var image]
                && !containers.ContainsKey(id)
                && ContainerPrefixes.Any(prefix => name.StartsWith(prefix, StringComparison.Ordinal)))
            {
                containers[id] = new ContainerReader(id, name, image.StartsWith("postgres:", StringComparison.Ordinal));
            }
        }
    }

    private static double ComputerSeconds()
    {
        if (!GetSystemTimes(out var idle, out var kernel, out var user))
        {
            throw new System.ComponentModel.Win32Exception();
        }

        // The kernel's time holds the idle time.
        return (kernel - idle + user) / 1e7;
    }

    private static double FreeMegabytes()
    {
        var status = new MemoryStatus { Length = (uint)Marshal.SizeOf<MemoryStatus>() };
        return GlobalMemoryStatusEx(ref status) ? status.AvailablePhysical / 1048576d : throw new System.ComponentModel.Win32Exception();
    }

    [DllImport("kernel32.dll", SetLastError = true)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetSystemTimes(out long idle, out long kernel, out long user);

    [DllImport("kernel32.dll", SetLastError = true)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GlobalMemoryStatusEx(ref MemoryStatus status);

    [StructLayout(LayoutKind.Sequential)]
    private struct MemoryStatus
    {
        public uint Length;
        public uint Load;
        public ulong TotalPhysical;
        public ulong AvailablePhysical;
        public ulong TotalPageFile;
        public ulong AvailablePageFile;
        public ulong TotalVirtual;
        public ulong AvailableVirtual;
        public ulong AvailableExtendedVirtual;
    }

    // One shell in a container for the whole run, because starting one costs more than a reading.
    private sealed class ContainerReader(string id, string name, bool isDatabase) : IDisposable
    {
        private const string End = "--end--";
        private static readonly TimeSpan Limit = TimeSpan.FromSeconds(20);
        private readonly Process shell = Process.Start(new ProcessStartInfo("docker", ["exec", "-i", id, "sh"])
        {
            RedirectStandardInput = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true
        })!;

        internal string Name => name;
        internal bool IsDatabase => isDatabase;

        internal async Task<UsageOf> ReadUsage(CancellationToken token)
        {
            var lines = await Ask("cat /sys/fs/cgroup/cpu.stat; grep '^anon ' /sys/fs/cgroup/memory.stat; echo sent $(cat /sys/class/net/eth0/statistics/tx_bytes)", token);
            return new(Value(lines, "usage_usec ") / 1e6, Value(lines, "anon ") / 1048576d) { BytesSent = (long)Value(lines, "sent ") };
        }

        internal async Task<DatabaseTotals?> ReadDatabase(CancellationToken token)
        {
            var lines = await Ask(
                "psql -U \"$POSTGRES_USER\" -d postgres -At -F ' ' -c \"select 'wal', (pg_current_wal_lsn() - '0/0'::pg_lsn)::bigint "
                + "union all select datname, xact_commit + xact_rollback from pg_stat_database where datname is not null\" 2>/dev/null",
                token);
            // Nothing while the server starts.
            return lines.Count == 0 ? null : new(
                (long)Value(lines, "wal "),
                lines.Where(line => !line.StartsWith("wal ", StringComparison.Ordinal))
                    .Select(line => line.Split(' '))
                    .ToDictionary(parts => parts[0], parts => long.Parse(parts[1], CultureInfo.InvariantCulture), StringComparer.Ordinal));
        }

        private static double Value(List<string> lines, string start) =>
            lines.Find(line => line.StartsWith(start, StringComparison.Ordinal)) is { } line
                ? double.Parse(line[start.Length..], CultureInfo.InvariantCulture)
                : throw new InvalidDataException($"The container gave no {start.Trim()}.");

        private async Task<List<string>> Ask(string command, CancellationToken token)
        {
            await shell.StandardInput.WriteAsync($"{command}; echo {End}\n");
            await shell.StandardInput.FlushAsync(token);
            var lines = new List<string>();
            while (true)
            {
                var line = await shell.StandardOutput.ReadLineAsync(token).AsTask().WaitAsync(Limit, token)
                    ?? throw new IOException($"The shell in {Name} ended.");
                if (line == End)
                {
                    return lines;
                }

                lines.Add(line);
            }
        }

        public void Dispose()
        {
            if (!shell.HasExited)
            {
                shell.Kill();
            }

            shell.Dispose();
        }
    }
}
