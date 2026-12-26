namespace Mmorpg.Tools.Benchmark;

// What a run will show, written down before it is made and from smaller runs only.
internal sealed record CapacityPrediction(
    string Part,
    int Players,
    int Instances,
    DateTime MadeAt,
    string[] From,
    SortedDictionary<string, CapacityEstimate> Values)
{
    // It says nothing about runs of other server code or of another computer.
    public string Servers { get; init; } = string.Empty;
    public string Computer { get; init; } = string.Empty;

    internal bool IsFor(CapacityRun run) =>
        run.Part == Part && run.Instances == Instances && run.Servers == Servers && run.Computer == Computer
        && Math.Abs(run.Players - Players) <= Players * 0.05;
}

// One value of a prediction beside the runs that came after it.
internal sealed record CapacityComparison(string Part, int Players, string Metric, CapacityEstimate Predicted, double Measured, bool Counts)
{
    internal const double GoodWithin = 0.15;

    // Above 0 when the run used more than the prediction's nearest end.
    internal double Miss => Measured > Predicted.High
        ? (Measured / Predicted.High) - 1
        : Measured < Predicted.Low ? (Measured / Predicted.Low) - 1 : 0;

    internal bool IsGood => Math.Abs(Miss) <= GoodWithin;
}

internal static class CapacityPredictions
{
    // Values that depend on how busy the computer is.
    private static readonly string[] Processors =
        [CapacityMetric.ServiceProcessors, CapacityMetric.DatabaseProcessors, CapacityMetric.WorkerProcessors, CapacityMetric.LoopBusyPercent];

    private static readonly string[] Predicted =
    [
        .. Processors, CapacityMetric.WalBytes, CapacityMetric.Transactions, CapacityMetric.ServiceMegabytes, CapacityMetric.BitsOut
    ];

    internal static CapacityPrediction Create(IReadOnlyList<CapacityRun> all, string part, int players, int instances, DateTime now)
    {
        var smaller = all.Where(run => run.Part == part && run.Instances == instances
            && run.Verdict == CapacityVerdict.Cost && run.Players < players * 0.9).ToArray();
        if (smaller.Select(run => run.Players).Distinct().Count() < 2)
        {
            throw new InvalidDataException($"A prediction for {players} players of {part} needs usable runs of two smaller sizes.");
        }

        SortedDictionary<string, CapacityEstimate> values = new(StringComparer.Ordinal);
        foreach (var metric in Predicted)
        {
            if (CapacityLine.At(smaller, metric, players) is { High: > 0 } estimate)
            {
                values[metric] = new(CapacityCollector.Round(estimate.Low), CapacityCollector.Round(estimate.High), estimate.Basis);
            }
        }

        return new(part, players, instances, now, [.. smaller.Select(run => run.Id).Order(StringComparer.Ordinal)], values)
        {
            Servers = smaller[0].Servers,
            Computer = smaller[0].Computer
        };
    }

    internal static CapacityComparison[] Compare(IReadOnlyList<CapacityPrediction> predictions, IReadOnlyList<CapacityRun> all) =>
    [
        .. from prediction in predictions
           from run in all
           where run.Verdict != CapacityVerdict.Invalid
               && prediction.IsFor(run) && run.Date > prediction.MadeAt
           from value in prediction.Values
           where run.Values.ContainsKey(value.Key)
           // A full computer changes what a processor second does, and a run that failed did not do all of its
           // work in time. Both are shown and not judged.
           select new CapacityComparison(run.Part, prediction.Players, value.Key, value.Value, run.Values[value.Key],
               run.Verdict == CapacityVerdict.Cost || (run.Verdict == CapacityVerdict.Holds && !Processors.Contains(value.Key)))
    ];

    // How much a calculated processor time may be too low, by the worst prediction that was tried.
    // Null when none was tried.
    internal static double? Widening(IEnumerable<CapacityComparison> comparisons)
    {
        var judged = comparisons.Where(value => value.Counts && Processors.Contains(value.Metric)).Select(value => value.Miss).ToArray();
        return judged.Length == 0 ? null : 1 + Math.Max(0, judged.Max());
    }
}
