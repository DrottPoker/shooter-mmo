using System.Globalization;
using System.Text.Json;

namespace Mmorpg.Tools.Benchmark;

// What a run used between any two moments, from the running totals of CapacityWatch and from
// the use of other programs that LoadMonitor.ps1 wrote beside them.
internal sealed class CapacityUsage
{
    private readonly UsageSample[] samples;
    private readonly (DateTime Utc, double Processors)[] others;

    internal CapacityUsage(IEnumerable<UsageSample> samples, IEnumerable<(DateTime Utc, double Processors)> others)
    {
        this.samples = [.. samples.OrderBy(sample => sample.Utc)];
        this.others = [.. others.OrderBy(sample => sample.Utc)];
    }

    internal static CapacityUsage Read(string folder)
    {
        var samples = File.ReadLines(Path.Combine(folder, CapacityWatch.FileName))
            .Where(line => line.EndsWith('}'))
            .Select(line => JsonSerializer.Deserialize<UsageSample>(line, JsonSerializerOptions.Web)!);
        // utc,foreignProcessors,... with a header line.
        var others = File.ReadLines(Path.Combine(folder, "load.csv"))
            .Skip(1)
            .Select(line => line.Split(','))
            .Where(cells => cells.Length > 1)
            .Select(cells => (
                DateTime.Parse(cells[0], CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind),
                double.Parse(cells[1], CultureInfo.InvariantCulture)));
        return new(samples, others);
    }

    internal DateTime Start => samples[0].Utc;

    // Processors that the whole computer used on average.
    internal double Computer(DateTime from, DateTime to) => Rate(from, to, sample => sample.ComputerSeconds);

    // Null when no sample lies between them, so a monitor that stopped is not a quiet computer.
    internal double? Others(DateTime from, DateTime to)
    {
        var between = others.Where(sample => sample.Utc >= from && sample.Utc <= to).ToArray();
        return between.Length == 0 ? null : between.Average(sample => sample.Processors);
    }

    // The sum over every process of a name or every container whose name ends so, such as "postgres-1".
    internal double Process(string name, DateTime from, DateTime to) =>
        Rate(from, to, sample => sample.Processes.Where(process => IsProcess(process.Key, name)).Sum(process => process.Value.Seconds));

    internal double Container(string name, DateTime from, DateTime to) =>
        Rate(from, to, sample => sample.Containers.Where(container => IsContainer(container.Key, name)).Sum(container => container.Value.Seconds));

    // The proxy's container has a name of its own for every run.
    internal double ProxyProcessors(DateTime from, DateTime to) => Rate(from, to, sample => Proxy(sample).Sum(use => use.Seconds));

    internal double ProxyMegabytes(DateTime from, DateTime to) => Between(from, to).Max(sample => Proxy(sample).Sum(use => use.Megabytes));

    internal double ProxyBytesSent(DateTime from, DateTime to) => Rate(from, to, sample => Proxy(sample).Sum(use => (double)use.BytesSent));

    private static IEnumerable<UsageOf> Proxy(UsageSample sample) =>
        sample.Containers.Where(container => container.Key.StartsWith(CapacityWatch.ProxyPrefix, StringComparison.Ordinal)).Select(container => container.Value);

    // Everything that has a counter of its own.
    internal double Counted(DateTime from, DateTime to) => Rate(from, to, sample =>
        sample.Processes.Values.Sum(use => use.Seconds) + sample.Containers.Values.Sum(use => use.Seconds));

    internal double ProcessMegabytes(string name, DateTime from, DateTime to) =>
        Between(from, to).Max(sample => sample.Processes.Where(process => IsProcess(process.Key, name)).Sum(process => process.Value.Megabytes));

    internal double ContainerMegabytes(string name, DateTime from, DateTime to) =>
        Between(from, to).Max(sample => sample.Containers.Where(container => IsContainer(container.Key, name)).Sum(container => container.Value.Megabytes));

    internal double LeastFreeMegabytes(DateTime from, DateTime to) => Between(from, to).Min(sample => sample.FreeMegabytes);

    internal double WalBytesPerSecond(DateTime from, DateTime to) =>
        DatabaseRate(from, to, totals => totals.WalBytes);

    // Of the databases with this end of their name, or of all of them.
    internal double TransactionsPerSecond(DateTime from, DateTime to, Func<string, bool> database) =>
        DatabaseRate(from, to, totals => totals.Transactions.Where(entry => database(entry.Key)).Sum(entry => (double)entry.Value));

    private double DatabaseRate(DateTime from, DateTime to, Func<DatabaseTotals, double> total)
    {
        var known = samples.Where(sample => sample.Databases.Count > 0).ToArray();
        return Rate(known, from, to, sample => sample.Databases.Values.Sum(total));
    }

    private double Rate(DateTime from, DateTime to, Func<UsageSample, double> total) => Rate(samples, from, to, total);

    private static double Rate(UsageSample[] samples, DateTime from, DateTime to, Func<UsageSample, double> total)
    {
        if (to <= from)
        {
            throw new ArgumentException("The interval is empty.", nameof(to));
        }

        return (At(samples, to, total) - At(samples, from, total)) / (to - from).TotalSeconds;
    }

    // The total at a moment, on the line between the samples around it.
    private static double At(UsageSample[] samples, DateTime moment, Func<UsageSample, double> total)
    {
        var after = Array.FindIndex(samples, sample => sample.Utc >= moment);
        if (after <= 0)
        {
            throw new InvalidDataException($"No usage was recorded around {moment:O}.");
        }

        var (first, second) = (samples[after - 1], samples[after]);
        var part = (moment - first.Utc) / (second.Utc - first.Utc);
        return total(first) + ((total(second) - total(first)) * part);
    }

    private UsageSample[] Between(DateTime from, DateTime to) =>
        samples.Where(sample => sample.Utc >= from && sample.Utc <= to).ToArray() is { Length: > 0 } between
            ? between
            : throw new InvalidDataException($"No usage was recorded after {from:O}.");

    private static bool IsProcess(string key, string name) =>
        key.Length > name.Length && key[name.Length] == ':' && key.StartsWith(name, StringComparison.Ordinal);

    private static bool IsContainer(string key, string name) => key.EndsWith(name, StringComparison.Ordinal);
}
