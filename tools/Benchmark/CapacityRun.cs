using System.Globalization;

namespace Mmorpg.Tools.Benchmark;

internal enum CapacityVerdict
{
    // What the run cost counts.
    Cost,

    // The load held, but the computer was too busy for the cost to mean anything.
    Holds,

    // The load did not hold.
    Failed,

    // The run says nothing.
    Invalid
}

// One part of the servers under one load, as a run measured it. Values are rates per second, processors
// or megabytes, by the names in CapacityMetric.
internal sealed record CapacityRun(
    string Id,
    string Part,
    int Players,
    CapacityVerdict Verdict,
    string[] Reasons,
    DateTime Date,
    string Commit,
    string Computer,
    double BusyPercent,
    double OtherProcessors,
    // The part of the computer's use that no counter names: Docker's virtual machine and its network.
    double HiddenProcessors,
    SortedDictionary<string, double> Values)
{
    // Processes that shared the load, where the run had several.
    public int Instances { get; init; } = 1;

    // The processors that the service was given, or 0 when it had no limit of its own.
    public int GivenProcessors { get; init; }

    // The players who were online, when the traffic was that of another number.
    public int Online { get; init; }

    // The content of the server code and the game content that ran, so runs of different servers never mix.
    public string Servers { get; init; } = string.Empty;

    // The Shard Groups that DirectoryService served.
    public int Groups { get; init; } = 1;
}

// The rules that decide what a run may be used for. docs/CAPACITY.md explains them.
internal static class CapacityRules
{
    internal const double MaximumOtherProcessors = 2.5;
    internal const double MaximumBusyPercent = 70;
    internal const double FullComputerPercent = 85;
    internal const double MinimumFreeMegabytes = 1024;
    internal const double MinimumAnswered = 0.98;
    internal const double MaximumP99Ms = 1000;

    // How late the load generator may send, at p99, when a service is said to be too slow.
    internal const double MaximumLatenessMs = MaximumP99Ms / 4;

    // Above this a service has nothing left of the processors that it was given.
    internal const double FullService = 0.9;

    internal static (CapacityVerdict Verdict, string[] Reasons) Judge(
        bool held, string? why, double busyPercent, double? otherProcessors, double otherPeak, double leastFreeMegabytes,
        double latenessMs = 0, double slowestP99Ms = 0)
    {
        List<string> invalid = [];
        if (otherProcessors is not { } others)
        {
            invalid.Add("What other programs used is unknown.");
        }
        else if (others > MaximumOtherProcessors)
        {
            invalid.Add(string.Create(CultureInfo.InvariantCulture, $"Other programs used {others:0.0} processors."));
        }
        else if (!held && otherPeak > MaximumOtherProcessors)
        {
            // A short burst can break a rule about the slowest answers, but it makes no run better.
            invalid.Add(string.Create(CultureInfo.InvariantCulture, $"Other programs used {otherPeak:0.0} processors for a moment."));
        }

        if (leastFreeMegabytes < MinimumFreeMegabytes)
        {
            invalid.Add(string.Create(CultureInfo.InvariantCulture, $"Only {leastFreeMegabytes:0} MB of memory were free."));
        }

        // An answer is timed from when its call was due, so a late generator looks like a slow service.
        if (!held && (latenessMs > MaximumLatenessMs || (slowestP99Ms > MaximumP99Ms && slowestP99Ms - latenessMs <= MaximumP99Ms)))
        {
            invalid.Add(string.Create(CultureInfo.InvariantCulture, $"The load generator sent {latenessMs:0} ms late at p99."));
        }

        if (!held)
        {
            // A disturbed run that fails says nothing about the servers.
            return invalid.Count > 0
                ? (CapacityVerdict.Invalid, [.. invalid, why ?? "The load did not hold."])
                : (CapacityVerdict.Failed, [why ?? "The load did not hold."]);
        }

        if (invalid.Count > 0)
        {
            return (CapacityVerdict.Invalid, [.. invalid]);
        }

        return busyPercent > MaximumBusyPercent
            ? (CapacityVerdict.Holds, [string.Create(CultureInfo.InvariantCulture, $"The computer was {busyPercent:0} percent busy.")])
            : (CapacityVerdict.Cost, []);
    }
}
