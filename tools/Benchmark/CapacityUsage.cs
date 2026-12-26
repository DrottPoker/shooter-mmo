using System.Globalization;
using System.Text.Json;

namespace Mmorpg.Tools.Benchmark;

// What a run used between any two moments, from the running totals of CapacityWatch and from
// the use of other programs that LoadMonitor.ps1 wrote beside them.
internal sealed class CapacityUsage
{
    private readonly UsageSample[] samples;
    private readonly (DateTime Utc, double Processors)[] foreign;

    // The server processes that ran before the measurement did, such as a local stack.
    private readonly HashSet<string> others;

    internal CapacityUsage(IEnumerable<UsageSample> samples, IEnumerable<(DateTime Utc, double Processors)> foreign)
    {
        this.samples = [.. samples.OrderBy(sample => sample.Utc)];
        this.foreign = [.. foreign.OrderBy(sample => sample.Utc)];
        if (this.samples.Length < 2)
        {
            throw new InvalidDataException("No usage was recorded.");
        }

        others = [.. this.samples[0].Processes.Keys];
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
        var between = foreign.Where(sample => sample.Utc >= from && sample.Utc <= to).ToArray();
        return between.Length == 0 ? null : between.Average(sample => sample.Processors);
    }

    internal double OthersPeak(DateTime from, DateTime to) =>
        foreign.Where(sample => sample.Utc >= from && sample.Utc <= to).Select(sample => sample.Processors).DefaultIfEmpty().Max();

    // The interval from the last reading before it to the first one after it, for one that can be shorter
    // than the time between two readings.
    internal (DateTime From, DateTime To) Around(DateTime from, DateTime to) =>
        (samples.LastOrDefault(sample => sample.Utc <= from)?.Utc ?? from, samples.FirstOrDefault(sample => sample.Utc >= to)?.Utc ?? to);

    // The sum over every process of a name or every container whose name ends so, such as "postgres-1".
    // One that is not there is an error and never a cost of nothing.
    internal double Process(string name, DateTime from, DateTime to) =>
        Sum(from, to, sample => sample.Processes, key => IsProcess(key, name) && !others.Contains(key), use => use.Seconds, name);

    internal double Container(string name, DateTime from, DateTime to) =>
        Sum(from, to, sample => sample.Containers, key => IsContainer(key, name), use => use.Seconds, name);

    // The proxy's container has a name of its own for every run.
    internal double ProxyProcessors(DateTime from, DateTime to) =>
        Sum(from, to, sample => sample.Containers, IsProxy, use => use.Seconds, CapacityWatch.ProxyPrefix);

    internal double ProxyMegabytes(DateTime from, DateTime to) => Between(from, to).Max(sample => Proxy(sample).Sum(use => use.Megabytes));

    internal double ProxyBytesSent(DateTime from, DateTime to) =>
        Sum(from, to, sample => sample.Containers, IsProxy, use => use.BytesSent, CapacityWatch.ProxyPrefix);

    private static bool IsProxy(string key) => key.StartsWith(CapacityWatch.ProxyPrefix, StringComparison.Ordinal);

    private static IEnumerable<UsageOf> Proxy(UsageSample sample) =>
        sample.Containers.Where(container => IsProxy(container.Key)).Select(container => container.Value);

    // Everything that has a counter of its own.
    internal double Counted(DateTime from, DateTime to) =>
        Sum(from, to, sample => sample.Processes, key => !others.Contains(key), use => use.Seconds, "Mmorpg", true)
        + Sum(from, to, sample => sample.Containers, _ => true, use => use.Seconds, "container", true);

    internal double ProcessMegabytes(string name, DateTime from, DateTime to) =>
        Between(from, to).Max(sample => sample.Processes.Where(process => IsProcess(process.Key, name) && !others.Contains(process.Key)).Sum(process => process.Value.Megabytes));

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

    // Every process and container by itself, because a sum of totals falls when one of them ends. One that
    // starts in the interval starts at nothing. One that is lost before the end leaves no true number,
    // unless it is only the uncounted rest that is asked for.
    private double Sum(
        DateTime from, DateTime to, Func<UsageSample, IReadOnlyDictionary<string, UsageOf>> uses,
        Func<string, bool> wanted, Func<UsageOf, double> total, string name, bool mayEnd = false)
    {
        var keys = Between(from, to).SelectMany(sample => uses(sample).Keys).Where(wanted).Distinct().ToArray();
        if (keys.Length == 0 && !mayEnd)
        {
            throw new InvalidDataException($"No {name} was running.");
        }

        double sum = 0;
        foreach (var key in keys)
        {
            var known = samples.Where(sample => uses(sample).ContainsKey(key)).ToArray();
            var gone = known[^1].Utc < to;
            var gap = samples.Any(sample => sample.Utc >= from && sample.Utc <= to
                && sample.Utc > known[0].Utc && sample.Utc < known[^1].Utc && !uses(sample).ContainsKey(key));
            if (!mayEnd && (gone || gap))
            {
                throw new InvalidDataException($"{name} was lost during the interval.");
            }

            var first = known[0].Utc >= from ? 0 : At(known, from, sample => total(uses(sample)[key]));
            var last = gone ? total(uses(known[^1])[key]) : At(known, to, sample => total(uses(sample)[key]));
            sum += last - first;
        }

        return sum / (to - from).TotalSeconds;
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
