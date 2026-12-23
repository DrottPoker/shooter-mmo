namespace Mmorpg.Tools.StackStressGenerator;

public sealed record StressGameplayOperationSummary(
    long Requests,
    long Successes,
    long ExpectedRejections,
    long UnexpectedRejections,
    long Timeouts,
    StressLatencySummary? Latency,
    IReadOnlyDictionary<string, long> ResultCodes)
{
    public long IncompleteRequests => Math.Max(
        0,
        Requests - Successes - ExpectedRejections - UnexpectedRejections - Timeouts);
}

public sealed record StressGameplaySummary(
    string Workload,
    Guid? LootHotspotCorpseId,
    long InventoryRefreshFailures,
    IReadOnlyDictionary<string, StressGameplayOperationSummary> Operations)
{
    public long ChatDeliveries { get; init; }

    public long UnexpectedFailures => InventoryRefreshFailures
        + Operations.Values.Sum(operation =>
            operation.UnexpectedRejections
            + operation.Timeouts
            + operation.IncompleteRequests);
}

public sealed class StressGameplayMetrics(int seed)
{
    private readonly object gate = new();
    private readonly Dictionary<string, OperationMetrics> operations =
        new(StringComparer.Ordinal);
    private long inventoryRefreshFailures;
    private long chatDeliveries;

    // Counts the operations around the stop of a GameService process, or null for a run without one.
    public StressGameServiceStopTracker? Stop { get; init; }

    public void RecordChatDelivery() => Interlocked.Increment(ref chatDeliveries);

    public void RecordRequest(string operation)
    {
        lock (gate)
        {
            GetOrCreate(operation).Requests++;
        }
    }

    // An untimed result counts without its latency, such as an answer that a GameService outage
    // explains, whose time the outage's own summary keeps.
    public void RecordResult(
        string operation,
        double elapsedMilliseconds,
        bool succeeded,
        string? resultCode,
        bool expectedRejection,
        bool timed = true)
    {
        var code = string.IsNullOrWhiteSpace(resultCode) ? "unknown_rejection" : resultCode;
        Stop?.Record(operation, elapsedMilliseconds, succeeded || expectedRejection ? null : code);
        lock (gate)
        {
            var metrics = GetOrCreate(operation);
            if (timed)
            {
                metrics.Latency.Record(elapsedMilliseconds);
            }

            if (succeeded)
            {
                metrics.Successes++;
                metrics.ResultCodes["success"] = metrics.ResultCodes.GetValueOrDefault("success") + 1;
            }
            else if (expectedRejection)
            {
                metrics.ExpectedRejections++;
            }
            else
            {
                metrics.UnexpectedRejections++;
            }

            if (!succeeded)
            {
                metrics.ResultCodes[code] = metrics.ResultCodes.GetValueOrDefault(code) + 1;
            }
        }
    }

    public void RecordTimeout(string operation, TimeSpan timeout)
    {
        Stop?.Record(operation, timeout.TotalMilliseconds, "operation_timeout");
        lock (gate)
        {
            var metrics = GetOrCreate(operation);
            metrics.Timeouts++;
            metrics.ResultCodes["operation_timeout"] =
                metrics.ResultCodes.GetValueOrDefault("operation_timeout") + 1;
        }
    }

    public void RecordInventoryRefreshFailure()
    {
        Interlocked.Increment(ref inventoryRefreshFailures);
    }

    public StressGameplaySummary Capture(
        StressWorkloadProfile workload,
        Guid? lootHotspotCorpseId)
    {
        lock (gate)
        {
            return new StressGameplaySummary(
                StressGeneratorOptions.FormatWorkload(workload),
                lootHotspotCorpseId,
                Volatile.Read(ref inventoryRefreshFailures),
                operations
                    .OrderBy(pair => pair.Key, StringComparer.Ordinal)
                    .ToDictionary(
                        pair => pair.Key,
                        pair => new StressGameplayOperationSummary(
                            pair.Value.Requests,
                            pair.Value.Successes,
                            pair.Value.ExpectedRejections,
                            pair.Value.UnexpectedRejections,
                            pair.Value.Timeouts,
                            pair.Value.Latency.CaptureSummary(),
                            new SortedDictionary<string, long>(
                                pair.Value.ResultCodes,
                                StringComparer.Ordinal)),
                        StringComparer.Ordinal))
            {
                ChatDeliveries = Interlocked.Read(ref chatDeliveries)
            };
        }
    }

    private OperationMetrics GetOrCreate(string operation)
    {
        if (!operations.TryGetValue(operation, out var metrics))
        {
            metrics = new OperationMetrics(
                new StressLatencyAccumulator(unchecked(seed + operations.Count + 500)));
            operations.Add(operation, metrics);
        }

        return metrics;
    }

    private sealed record OperationMetrics(StressLatencyAccumulator Latency)
    {
        public long Requests { get; set; }

        public long Successes { get; set; }

        public long ExpectedRejections { get; set; }

        public long UnexpectedRejections { get; set; }

        public long Timeouts { get; set; }

        public Dictionary<string, long> ResultCodes { get; } =
            new(StringComparer.Ordinal);
    }
}
