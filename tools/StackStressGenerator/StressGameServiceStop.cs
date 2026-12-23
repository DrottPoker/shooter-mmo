using System.Globalization;

namespace Mmorpg.Tools.StackStressGenerator;

public enum StressGameServiceStopKind
{
    // The process gets its stop signal, says that it stops, and answers the calls it has.
    Orderly,

    // The process ends at once, as a machine that goes away.
    Kill
}

// The stop of one of several GameService processes: At into the steady interval the generator asks
// tools/Test-Load.ps1 to stop the first process, and the script starts it again Duration after the
// stop. They exchange two files in Folder, as for a GameService outage.
public sealed record StressGameServiceStopOptions(
    StressGameServiceStopKind Kind,
    TimeSpan At,
    TimeSpan Duration,
    string Folder)
{
    public const string RequestFileName = "game-service-stop-request.json";
    public const string WindowFileName = "game-service-stop-window.json";

    // The times of a planned stop. The steady interval goes on after the planned return, so the
    // return itself is measured under load.
    public const int PlannedAtSeconds = 20;
    public const int PlannedSeconds = 20;
    public const int MinimumSecondsAfter = 30;
    public const int MinimumSteadySeconds = PlannedAtSeconds + PlannedSeconds + MinimumSecondsAfter;

    // The operations due until this long after the return still belong to the stop.
    public static readonly TimeSpan Aftermath = TimeSpan.FromSeconds(5);

    public string RequestPath => Path.Combine(Folder, RequestFileName);

    public string WindowPath => Path.Combine(Folder, WindowFileName);

    public string KindName => FormatKind(Kind);

    public static string FormatKind(StressGameServiceStopKind kind)
    {
        return kind == StressGameServiceStopKind.Kill ? "kill" : "orderly";
    }

    // Null for a value that names no kind.
    public static StressGameServiceStopKind? ParseKind(string value)
    {
        return value switch
        {
            "orderly" => StressGameServiceStopKind.Orderly,
            "kill" => StressGameServiceStopKind.Kill,
            _ => null
        };
    }
}

// The operations that were under way when the process stopped, or due between then and
// StressGameServiceStopOptions.Aftermath after its return. A failure is one that fails the run too,
// so an expected conflict of a bot is none. LongestMs is the time the slowest of them took, a
// failed one included; a call that was never answered counts until the run stopped waiting for it.
public sealed record StressGameServiceStopOperations(
    long Count,
    long Failures,
    IReadOnlyDictionary<string, long> FailureCodes,
    double LongestMs);

// What the stop of one GameService process cost. WindowProblem says why the times are missing.
public sealed record StressGameServiceStopSummary(
    string Kind,
    double AtSeconds,
    double PlannedSeconds,
    DateTime? RequestedAt,
    DateTime? StoppedAt,
    DateTime? ExitedAt,
    DateTime? RestartedAt,
    DateTime? ReadyAt,
    string? WindowProblem,
    StressGameServiceStopOperations Operations,
    IReadOnlyDictionary<string, StressGameServiceStopOperations> OperationsByKind)
{
    // The time from the stop to the readiness of the restarted process.
    public double? MeasuredSeconds => StoppedAt is { } stopped && ReadyAt is { } ready
        ? (ready - stopped).TotalSeconds
        : null;

    // The calls of the generator's own callers, over the whole run, that found no connection to a
    // process and went to another one, and the ones that were cut off and sent once more.
    public long GeneratorCallsNotConnected { get; init; }

    public long GeneratorCallsRepeated { get; init; }

    // The same for the worker's calls, which the judge reads from its log; null before the judge
    // read it, and in a run without a worker.
    public long? WorkerCallsNotConnected { get; init; }

    public long? WorkerCallsRepeated { get; init; }

    public long CallsNotConnected => GeneratorCallsNotConnected + (WorkerCallsNotConnected ?? 0);

    public long CallsRepeated => GeneratorCallsRepeated + (WorkerCallsRepeated ?? 0);

    internal void Write(TextWriter output)
    {
        var how = Kind == StressGameServiceStopOptions.FormatKind(StressGameServiceStopKind.Kill) ? "killed" : "stopped in order";
        output.WriteLine(WindowProblem is null
            ? string.Create(CultureInfo.InvariantCulture, $"One GameService process was {how} and was back after {MeasuredSeconds:0.0} s: {CallsNotConnected} calls found no connection and went to another process, {CallsRepeated} calls were cut off and sent once more.")
            : $"One GameService process was to be {how}, but the stop was not measured: {WindowProblem}");
        if (WindowProblem is null)
        {
            output.WriteLine($"Operations meanwhile: {DescribeOperations()}.");
        }
    }

    internal string DescribeOperations()
    {
        var failures = Operations.Failures == 0
            ? string.Empty
            : $" ({string.Join(", ", Operations.FailureCodes.Select(code => $"{code.Key} {code.Value}"))})";
        var slowest = OperationsByKind.Count == 0
            ? string.Empty
            : $", {OperationsByKind.MaxBy(operation => operation.Value.LongestMs).Key}";
        return string.Create(
            CultureInfo.InvariantCulture,
            $"{Operations.Count} under way or due, {Operations.Failures} failed{failures}, the longest {Operations.LongestMs:0} ms{slowest}");
    }
}

// The stop of one run: the request at its time, the operations around it, and their summary.
// Thread-safe.
public sealed class StressGameServiceStopTracker(StressGameServiceStopOptions options)
{
    private const string WindowName = "GameService stop";

    private readonly object gate = new();
    private readonly List<Operation> operations = [];
    private volatile bool requested;
    private StressOutageWindow? window;

    public StressGameServiceStopOptions Options { get; } = options;

    // Asks the script to stop the process once its time in the steady interval came.
    public bool RequestIfDue(TimeSpan intoSteady)
    {
        if (requested || intoSteady < Options.At)
        {
            return false;
        }

        // First, so an operation that ends right after the stop is recorded.
        requested = true;
        StressScriptRequest.Write(Options.RequestPath);
        Console.WriteLine(
            $"Asked tools/Test-Load.ps1 to {(Options.Kind == StressGameServiceStopKind.Kill ? "kill" : "stop")} one GameService process for {Options.Duration.TotalSeconds:0} s, {intoSteady.TotalSeconds:0} s into the steady interval.");
        return true;
    }

    // The id of the restarted process, once, when the script's window names it.
    public int? TakeRestartedProcess()
    {
        lock (gate)
        {
            if (!requested || window is not null)
            {
                return null;
            }

            window = ReadWindow(out _);
            return window?.ProcessId;
        }
    }

    // An operation that ended now after this long; the code is that of a failure, or null.
    public void Record(string kind, double elapsedMilliseconds, string? failureCode)
    {
        if (!requested)
        {
            return;
        }

        var ended = DateTime.UtcNow;
        var due = ended.AddMilliseconds(-elapsedMilliseconds);
        lock (gate)
        {
            // Which ones belong to the stop is known only once the script reported its window.
            if (window is null || Belongs(window, due, ended))
            {
                operations.Add(new Operation(kind, due, ended, failureCode));
            }
        }
    }

    // The summary of the run; the calls are those of the generator's own pools.
    public StressGameServiceStopSummary Capture(long callsNotConnected, long callsRepeated)
    {
        lock (gate)
        {
            string? problem = null;
            var measured = window ?? ReadWindow(out problem);
            var around = measured is null
                ? []
                : operations.Where(operation => Belongs(measured, operation.Due, operation.Ended)).ToArray();
            return new StressGameServiceStopSummary(
                Options.KindName,
                Options.At.TotalSeconds,
                Options.Duration.TotalSeconds,
                measured?.RequestedAt,
                measured?.StoppedAt,
                measured?.ExitedAt,
                measured?.RestartedAt,
                measured?.ReadyAt,
                problem,
                Summarize(around),
                new SortedDictionary<string, StressGameServiceStopOperations>(
                    around
                        .GroupBy(operation => operation.Kind, StringComparer.Ordinal)
                        .ToDictionary(group => group.Key, group => Summarize([.. group])),
                    StringComparer.Ordinal))
            {
                GeneratorCallsNotConnected = callsNotConnected,
                GeneratorCallsRepeated = callsRepeated
            };
        }
    }

    private StressOutageWindow? ReadWindow(out string? problem)
    {
        return StressOutageWindow.TryRead(Options.WindowPath, WindowName, out problem);
    }

    private static bool Belongs(StressOutageWindow window, DateTime due, DateTime ended)
    {
        return ended >= window.StoppedAt && due <= window.ReadyAt + StressGameServiceStopOptions.Aftermath;
    }

    private static StressGameServiceStopOperations Summarize(IReadOnlyCollection<Operation> operations)
    {
        return new StressGameServiceStopOperations(
            operations.Count,
            operations.Count(operation => operation.FailureCode is not null),
            new SortedDictionary<string, long>(
                operations
                    .Where(operation => operation.FailureCode is not null)
                    .GroupBy(operation => operation.FailureCode!, StringComparer.Ordinal)
                    .ToDictionary(group => group.Key, group => group.LongCount()),
                StringComparer.Ordinal),
            operations.Select(operation => (operation.Ended - operation.Due).TotalMilliseconds).DefaultIfEmpty(0d).Max());
    }

    private readonly record struct Operation(string Kind, DateTime Due, DateTime Ended, string? FailureCode);
}
