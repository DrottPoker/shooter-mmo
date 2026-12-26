using System.Collections.Concurrent;
using System.Globalization;

namespace Mmorpg.Testing.Load;

public sealed record LoadLatency(double P50Ms, double P95Ms, double P99Ms)
{
    public static LoadLatency Of(IEnumerable<double> samples)
    {
        var sorted = samples.Order().ToArray();
        double At(double part) => sorted.Length == 0 ? 0 : Math.Round(sorted[(int)Math.Ceiling(part * sorted.Length) - 1], 1);
        return new LoadLatency(At(.50), At(.95), At(.99));
    }
}

// Answered are the calls that got a right answer before the caller gave up.
public sealed record LoadCalls(int Planned, int Sent, int Failed, int Answered);

// What the calls of one phase did, by their kind. Thread-safe.
public sealed class LoadRecorder
{
    private readonly ConcurrentDictionary<string, Counts> kinds = new(StringComparer.Ordinal);
    private readonly ConcurrentBag<double> lateness = [];
    private string? firstFailure;

    public string? FirstFailure => firstFailure;

    // How long after its time the schedule sent a call.
    public double LatenessP99Ms => LoadLatency.Of(lateness).P99Ms;

    public void Plan(string kind, int count = 1) => Interlocked.Add(ref Of(kind).Planned, count);

    public void Sent(string kind) => Interlocked.Increment(ref Of(kind).Sent);

    public void Late(double milliseconds) => lateness.Add(milliseconds);

    public void Answered(string kind, double milliseconds) => Of(kind).Latencies.Add(milliseconds);

    public void Failed(string kind, string why)
    {
        Interlocked.Increment(ref Of(kind).Failed);
        Interlocked.CompareExchange(ref firstFailure, $"{kind}: {why}", null);
    }

    public SortedDictionary<string, LoadCalls> Calls() => new(kinds.ToDictionary(
        pair => pair.Key,
        pair => new LoadCalls(pair.Value.Planned, pair.Value.Sent, pair.Value.Failed, pair.Value.Latencies.Count)), StringComparer.Ordinal);

    // Only of the kinds that got an answer.
    public SortedDictionary<string, LoadLatency> Latencies() => new(kinds
        .Where(pair => !pair.Value.Latencies.IsEmpty)
        .ToDictionary(pair => pair.Key, pair => LoadLatency.Of(pair.Value.Latencies)), StringComparer.Ordinal);

    private Counts Of(string kind) => kinds.GetOrAdd(kind, _ => new Counts());

    private sealed class Counts
    {
        public readonly ConcurrentBag<double> Latencies = [];
        public int Planned;
        public int Sent;
        public int Failed;
    }
}

// Whether a phase held, and why it did not.
public static class LoadRule
{
    public const double AnsweredShare = 0.98;
    public const double SlowestP99Ms = 1_000;

    // A closed phase sends as much as gets through, so only a failed call counts against it. In an
    // open one the calls of the schedule must also have been answered, and soon enough.
    public static string? WhyNot(LoadRecorder recorder, bool isOpen = true)
    {
        ArgumentNullException.ThrowIfNull(recorder);
        var calls = recorder.Calls();
        var reasons = new List<string>();
        var failed = calls.Values.Sum(kind => kind.Failed);
        if (failed > 0)
        {
            reasons.Add(string.Create(CultureInfo.InvariantCulture, $"{failed} calls failed, the first one {recorder.FirstFailure}"));
        }

        if (isOpen)
        {
            var planned = calls.Values.Sum(kind => kind.Planned);
            var answered = calls.Values.Sum(kind => kind.Answered);
            if (answered < planned * AnsweredShare)
            {
                reasons.Add(string.Create(CultureInfo.InvariantCulture, $"{answered} of {planned} planned calls were answered in time"));
            }

            reasons.AddRange(recorder.Latencies()
                .Where(kind => kind.Value.P99Ms > SlowestP99Ms)
                .Select(kind => string.Create(CultureInfo.InvariantCulture, $"p99 of {kind.Key} was {kind.Value.P99Ms} ms")));
        }

        return reasons.Count == 0 ? null : string.Join("; ", reasons);
    }
}

// What every load result says about a phase, so one reader can take the results of every service.
public abstract record LoadPhase(string Name)
{
    // How many times the traffic of the players, or 1 when that means nothing.
    public int Multiple { get; init; } = 1;
    public bool Held => Why is null;
    public string? Why { get; init; }
    public required DateTime StartedAt { get; init; }
    public required DateTime EndedAt { get; init; }
    public double Seconds { get; init; }
    public int Planned { get; init; }
    public int Sent { get; init; }
    public int Failed { get; init; }

    // HTTP requests by players, and socket messages delivered to them.
    public long ClientRequests { get; init; }
    public long Messages { get; init; }
    public required IReadOnlyDictionary<string, LoadLatency> Latencies { get; init; }

    // What the proxy used, when there is one.
    public LoadProxyUse? Proxy { get; init; }
}

public sealed record LoadProxyUse(double ProcessorSeconds, double Processors, double Megabytes);
