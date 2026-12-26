using System.Diagnostics;
using System.Globalization;

namespace Mmorpg.Testing.Load;

// Docker's command line, and what a container has used as its own cgroup counts it.
public static class LoadContainer
{
    public readonly record struct Counters(long At, double ProcessorSeconds, long Bytes)
    {
        // By its own clock, since asking a container takes a moment.
        public double ProcessorsSince(Counters before) =>
            Math.Round((ProcessorSeconds - before.ProcessorSeconds) * 1_000 / LoadClock.Milliseconds(before.At, At), 2);
    }

    // Null without a container, such as for a database that the script did not find.
    public static async Task<Counters?> ReadAsync(string? container, CancellationToken ct)
    {
        if (string.IsNullOrEmpty(container))
        {
            return null;
        }

        var text = await RunAsync(["exec", container, "cat", "/sys/fs/cgroup/cpu.stat", "/sys/fs/cgroup/memory.current"], ct);
        var at = LoadClock.Now;
        var lines = text.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        return new Counters(
            at,
            double.Parse(lines[0].Split(' ')[1], CultureInfo.InvariantCulture) / 1_000_000,
            long.Parse(lines[^1], CultureInfo.InvariantCulture));
    }

    // The processors between two readings, or 0 when there are none.
    public static double Processors(Counters? before, Counters? after) =>
        before is { } first && after is { } last ? last.ProcessorsSince(first) : 0;

    public static async Task<string> RunAsync(IEnumerable<string> arguments, CancellationToken ct)
    {
        var (exitCode, output, error) = await TryAsync(arguments, ct);
        return exitCode == 0 ? output : throw new InvalidOperationException($"docker ended with {exitCode}: {error.Trim()}");
    }

    public static async Task<(int ExitCode, string Output, string Error)> TryAsync(IEnumerable<string> arguments, CancellationToken ct)
    {
        var start = new ProcessStartInfo("docker", arguments)
        {
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false
        };
        using var process = Process.Start(start)!;
        var output = process.StandardOutput.ReadToEndAsync(ct);
        var error = process.StandardError.ReadToEndAsync(ct);
        await process.WaitForExitAsync(ct);
        return (process.ExitCode, await output, await error);
    }
}
