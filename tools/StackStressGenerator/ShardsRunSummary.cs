using System.Globalization;

namespace Mmorpg.Tools.StackStressGenerator;

// One kind of call to GameService. Calls and Failures count the whole run; the response times are
// of the SteadyCalls, the ones due in the steady interval, from when each was due to its answer,
// and at least ShardsCalls.FailedCallMilliseconds for a failure.
// A failure is a refusal, a timeout, an invalid answer, or a call Unanswered when the run ended.
public sealed record ShardsCallSummary(
    long Calls,
    long SteadyCalls,
    long Failures,
    long Unanswered,
    IReadOnlyDictionary<string, long> FailureCodes,
    StressLatencySummary? Latency);

// What the synthetic Shards of a game-service run did.
public sealed record ShardsRunSummary(
    int Shards,
    int PlayersPerShard,
    int RampSeconds,
    ShardsPlayRates PerPlayer,
    int JoinedPlayers,
    int ReleasedPlayers,
    IReadOnlyDictionary<string, ShardsCallSummary> Calls)
{
    // The joined sessions that lost their lease before the steady interval ended, each once.
    public int LostLeases { get; init; }

    // The ones that GameService named as ended in the answer of a heartbeat or a comparison.
    public int LeasesRefused { get; init; }

    // The ones that PostgreSQL held released or without a recently renewed lease at that end.
    public int LeasesNotRenewed { get; init; }

    // How late the generator itself sent the calls due in the steady interval.
    public StressLatencySummary? SendLateness { get; init; }

    // The due calls that it never sent at all.
    public long NeverSentCalls { get; init; }

    // The generator's own check, as the bots' of the other modes.
    public bool Passed => JoinedPlayers == Shards * PlayersPerShard
        && ReleasedPlayers == JoinedPlayers
        && LostLeases == 0
        && Calls.Values.All(call => call.Failures == 0);

    // The key numbers of the mode, in place of the bots' and the worker's.
    internal SortedDictionary<string, double?> KeyNumbers(StressRunReport report)
    {
        var numbers = new SortedDictionary<string, double?>(StringComparer.Ordinal)
        {
            ["generatorSendLatenessP99Ms"] = SendLateness?.P99Ms,
            ["generatorCpuAverageSingleCorePercent"] = report.GeneratorProcess?.AverageSingleCoreCpuPercent,
            ["gameServiceCpuAverageSingleCorePercent"] = report.GameServiceProcess?.AverageSingleCoreCpuPercent,
            ["steadyCallsPerSecond"] = Calls.Values.Sum(call => call.SteadyCalls) / report.Configuration.SteadyDurationSeconds
        };
        // Absent for a report from before the directory was a service, so its baseline still compares.
        if (report.DirectoryServiceProcess is { } directory)
        {
            numbers["directoryServiceCpuAverageSingleCorePercent"] = directory.AverageSingleCoreCpuPercent;
        }

        foreach (var (kind, call) in Calls.Where(call => call.Value.Latency is not null))
        {
            numbers[$"callP95Ms.{kind}"] = call.Latency!.P95Ms;
            numbers[$"callP99Ms.{kind}"] = call.Latency.P99Ms;
        }

        return numbers;
    }

    internal void Write(TextWriter output)
    {
        output.WriteLine(
            $"Game-service run complete: {JoinedPlayers}/{Shards * PlayersPerShard} players joined on {Shards} synthetic Shards, {ReleasedPlayers} released, {LostLeases} sessions lost their lease.");
        foreach (var (kind, call) in Calls)
        {
            var failures = call.Failures == 0
                ? string.Empty
                : $" ({string.Join(", ", call.FailureCodes.Select(code => $"{code.Key} {code.Value}"))})";
            var latency = call.Latency is { } steady
                ? string.Create(CultureInfo.InvariantCulture, $"{call.SteadyCalls} in the steady interval, p50 {steady.P50Ms:0.0} ms, p95 {steady.P95Ms:0.0} ms, p99 {steady.P99Ms:0.0} ms, max {steady.MaximumMs:0.0} ms")
                : "none in the steady interval";
            output.WriteLine($"Call {kind}: {call.Calls} calls, {call.Failures} failures{failures}; {latency}.");
        }

        if (SendLateness is { } lateness)
        {
            output.WriteLine(string.Create(
                CultureInfo.InvariantCulture,
                $"The generator sent {lateness.Samples} calls late by p50 {lateness.P50Ms:0.0} ms, p99 {lateness.P99Ms:0.0} ms, max {lateness.MaximumMs:0.0} ms, and never sent {NeverSentCalls}."));
        }
    }
}
