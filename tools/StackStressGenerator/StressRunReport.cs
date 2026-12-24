using System.Text.Json;
using System.Text.Json.Serialization;

namespace Mmorpg.Tools.StackStressGenerator;

public sealed record StressLatencySummary(
    long Samples,
    double MinimumMs,
    double P50Ms,
    double P95Ms,
    double P99Ms,
    double MaximumMs,
    double AverageMs)
{
    public static StressLatencySummary? Create(IEnumerable<double> source)
    {
        var values = source.Order().ToArray();
        if (values.Length == 0)
        {
            return null;
        }

        return new StressLatencySummary(
            values.Length,
            values[0],
            Percentile(values, 0.50),
            Percentile(values, 0.95),
            Percentile(values, 0.99),
            values[^1],
            values.Average());
    }

    internal static StressLatencySummary CreateFromSample(
        long samples,
        double minimumMs,
        double maximumMs,
        double averageMs,
        IReadOnlyList<double> sortedSample)
    {
        return new StressLatencySummary(
            samples,
            minimumMs,
            Percentile(sortedSample, 0.50),
            Percentile(sortedSample, 0.95),
            Percentile(sortedSample, 0.99),
            maximumMs,
            averageMs);
    }

    private static double Percentile(IReadOnlyList<double> sorted, double percentile)
    {
        var index = (int)Math.Ceiling(percentile * sorted.Count) - 1;
        return sorted[Math.Clamp(index, 0, sorted.Count - 1)];
    }
}

public sealed record StressBotAggregate(
    int RequestedBots,
    int JoinedBots,
    int CompletedBots,
    int FailedBots,
    int OtherBots,
    long PacketsSent,
    long BytesSent,
    long PacketsReceived,
    long BytesReceived,
    long SnapshotsReceived,
    long EstimatedMissingSnapshots,
    long SpawnPackets,
    long DespawnPackets,
    long UnacknowledgedInputsDropped,
    uint LatestServerTick,
    StressLatencySummary? JoinLatency,
    StressLatencySummary? InputAcknowledgementLatency,
    IReadOnlyDictionary<string, int> FailureCodes,
    StressRemoteCadenceSummary? RemoteCadence = null);

// How often the bots received the state of the remote players that walked near them during the
// steady interval. Each bot's rate is its updates per second of the remote players while they
// walked within the near radius, over the time between those updates; the average, p5, and
// minimum are over the bots that saw one walk near. VisitP5Hz is the fifth percentile, to 0.05 Hz,
// over every visit, a remote player's stay in a bot's interest, in which it walked near. The
// all-entities numbers are the received states
// per second over every remote player a bot saw, standing or walking, near or far, weighted by
// how long it saw each, which the worker no longer sends at the snapshot rate.
public sealed record StressRemoteCadenceSummary(
    int Bots,
    long Visits,
    double AverageHz,
    double P5Hz,
    double MinimumHz,
    double VisitP5Hz,
    long UntrackedRecords,
    double AllEntitiesAverageHz = 0,
    double AllEntitiesP5Hz = 0)
{
    public static StressRemoteCadenceSummary? Create(
        IEnumerable<Mmorpg.Tools.SimulationBotClient.SimulationBotRemoteCadenceSummary?> bots)
    {
        var all = bots
            .OfType<Mmorpg.Tools.SimulationBotClient.SimulationBotRemoteCadenceSummary>()
            .ToArray();
        var measured = all.Where(bot => bot.UpdatesPerSecond is not null).ToArray();
        if (measured.Length == 0)
        {
            return null;
        }

        var rates = measured.Select(bot => bot.UpdatesPerSecond!.Value).Order().ToArray();
        var visits = new Mmorpg.Tools.SimulationBotClient.SimulationBotRateHistogram();
        foreach (var bot in measured)
        {
            visits.Add(bot.VisitRates);
        }

        var allRates = all
            .Where(bot => bot.AllEntitiesUpdatesPerSecond is not null)
            .Select(bot => bot.AllEntitiesUpdatesPerSecond!.Value)
            .Order()
            .ToArray();
        return new StressRemoteCadenceSummary(
            measured.Length,
            visits.Count,
            rates.Average(),
            Percentile(rates, 0.05),
            rates[0],
            visits.Percentile(0.05) ?? 0,
            all.Sum(bot => bot.UntrackedRecords),
            allRates.Length == 0 ? 0 : allRates.Average(),
            allRates.Length == 0 ? 0 : Percentile(allRates, 0.05));
    }

    private static double Percentile(IReadOnlyList<double> sorted, double percentile)
    {
        var index = (int)Math.Ceiling(percentile * sorted.Count) - 1;
        return sorted[Math.Clamp(index, 0, sorted.Count - 1)];
    }
}

// The generator's own timing in the steady interval: how late the latest bot's poll ran against
// the poll interval in every poll round, and how long route plans waited for a planner thread.
public sealed record StressGeneratorTimingSummary(
    double PollIntervalMs,
    StressLatencySummary? PollLateness,
    StressLatencySummary? RouteQueue,
    bool PlansRoutes)
{
    // The poll threads that shared the bots.
    public int PollThreads { get; init; } = 1;

    // How long one step of the process and PostgreSQL samplers took; they run apart from the
    // poll threads.
    public StressLatencySummary? SamplingStep { get; init; }

    // How long garbage collections stopped the generator between two of those samples, about a
    // second apart. Such a pause makes every poll thread late at once.
    public StressLatencySummary? CollectionPause { get; init; }
}

public sealed record StressRunConfiguration(
    string Mode,
    string Workload,
    string AuthorityUrl,
    string WorkerHost,
    int WorkerUdpPort,
    string WorkerId,
    string FleetId,
    string NodeId,
    string ShardId,
    string WorldId,
    int BotCount,
    int BotStartIndex,
    int RampStep,
    int SessionValidationRequestsPerBot,
    double RampIntervalSeconds,
    double SteadyDurationSeconds,
    double InventoryOperationIntervalSeconds,
    double LootOperationIntervalSeconds,
    int Seed)
{
    // The login or logout burst the run planned, or null for none.
    public StressBurstPlan? Burst { get; init; }

    // GameService's retention settings and the retention sample the run planned, or null when the
    // plan passed no retention settings.
    public StressRetentionPlan? Retention { get; init; }
}

public sealed record StressRunReport(
    DateTime StartedAt,
    DateTime EndedAt,
    double DurationSeconds,
    StressRunConfiguration Configuration,
    StressWorkerRegistration? Worker,
    StressProcessSummary? WorkerProcess,
    StressProcessSummary? GameServiceProcess,
    StressProcessSummary? GeneratorProcess,
    StressPostgresSummary? Postgres,
    StressFullStackSummary? FullStack,
    StressGameplaySummary Gameplay,
    StressBotAggregate Bots,
    StressAuthorityCounters? Authority)
{
    // The generator's own checks, which decide exit code 1 as before the quality boundary.
    public bool PassedOwnChecks()
    {
        if (Shards is not null)
        {
            return Shards.Passed && Postgres?.ItemInvariants is { Hold: true };
        }

        var bots = Configuration.BotCount;
        return Bots.FailedBots == 0
            && Bots.JoinedBots == bots
            && Bots.CompletedBots == bots
            && (FullStack is null || FullStack.LoggedOutBots == FullStack.AdmittedBots)
            && Gameplay.UnexpectedFailures == 0
            && (Postgres?.ItemInvariants is not { } invariants || invariants.Hold)
            && BurstCompleted()
            && (Outage is null || Outage.UnexplainedFailures == 0);
    }

    // A planned burst ran, registered every account, and every account finished its login or
    // logout. Whether they finished in time is the quality boundary's question.
    private bool BurstCompleted()
    {
        if (Configuration.Burst is null)
        {
            return true;
        }

        return FullStack?.Burst is { } burst
            && burst.Provisioned == burst.Accounts
            && burst.Completed == burst.Accounts;
    }

    // DirectoryService, or null for a run without a GameService.
    public StressProcessSummary? DirectoryServiceProcess { get; init; }

    // The steady interval, in which the worker's steady intervals and the remote cadence count.
    public DateTime? SteadyStartedAt { get; init; }

    public DateTime? SteadyEndedAt { get; init; }

    // The worker's own performance file folded over the steady interval, when it was given.
    public StressWorkerPerformanceSummary? WorkerPerformance { get; init; }

    // The judgement against the quality boundary, when one was given.
    public StressVerdict? Verdict { get; init; }

    // The playing workload's roles, counters, timings, and expected conflicts.
    public PlayingSummary? Playing { get; init; }

    // How far the generator itself kept up, which the validity rules judge.
    public StressGeneratorTimingSummary? GeneratorTiming { get; init; }

    // What a long run shows: the growth of the database and Redis, the worst drift values, and
    // the memory of every process over the steady interval.
    public StressSoakSummary? Soak { get; init; }

    // The warning, error, and critical lines of the service logs, which StackStressGenerator
    // judge adds once the services stopped.
    public StressServiceLogSummary? ServiceLogs { get; init; }

    // The PostgreSQL log the run kept, with its deadlock and lock wait reports.
    public StressPostgresLogSummary? PostgresLog { get; init; }

    // The network profile the bots' traffic went through, or null for a direct connection.
    public StressNetworkSummary? Network { get; init; }

    // The GameService outage of the run, or null for a run without one.
    public StressOutageSummary? Outage { get; init; }

    // How many GameService processes served the run on one database; 0 without a GameService.
    public int GameServiceProcesses { get; init; }

    // The stop of one of them and what it cost, or null for a run without one.
    public StressGameServiceStopSummary? GameServiceStop { get; init; }

    // The calls of the synthetic Shards of a game-service run, or null for another mode.
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public ShardsRunSummary? Shards { get; init; }

    // A game-service run has no worker and no UDP traffic, so what only they fill stays null or
    // zero and its players' calls are in Shards.
    public static StressRunReport CreateShards(
        DateTime startedAt,
        DateTime endedAt,
        StressGeneratorOptions options,
        StressProcessSummary? gameServiceProcess,
        StressProcessSummary? generatorProcess,
        StressPostgresSummary? postgres,
        ShardsRunSummary shards)
    {
        var report = Create(
            startedAt,
            endedAt,
            options,
            new StressRunTarget(options.ShardId, options.WorldId, shards.PlayersPerShard, null),
            new StressProviderReport(null, null, null, gameServiceProcess, postgres),
            null,
            generatorProcess,
            [],
            null,
            new StressGameplaySummary(ShardsScenario.Workload, null, 0, new Dictionary<string, StressGameplayOperationSummary>()));
        return report with
        {
            Configuration = report.Configuration with { WorkerUdpPort = 0 },
            Bots = report.Bots with
            {
                JoinedBots = shards.JoinedPlayers,
                CompletedBots = shards.ReleasedPlayers,
                FailedBots = options.BotCount - shards.ReleasedPlayers,
                OtherBots = 0
            },
            Shards = shards
        };
    }

    public static StressRunReport Create(
        DateTime startedAt,
        DateTime endedAt,
        StressGeneratorOptions options,
        StressRunTarget target,
        StressProviderReport providerReport,
        StressProcessSummary? workerProcess,
        StressProcessSummary? generatorProcess,
        IReadOnlyCollection<StressBotSnapshot> bots,
        StressLatencySummary? inputAcknowledgementLatency,
        StressGameplaySummary gameplay)
    {
        var failureCodes = bots
            .Where(bot => bot.FailureCode is not null)
            .GroupBy(bot => bot.FailureCode!, StringComparer.Ordinal)
            .ToDictionary(group => group.Key, group => group.Count(), StringComparer.Ordinal);
        var joinedBots = bots.Count(bot => bot.JoinLatencyMs is not null);
        var completedBots = bots.Count(bot => bot.State == StressBotState.Completed);
        var failedBots = bots.Count(bot => bot.State == StressBotState.Failed);
        var aggregate = new StressBotAggregate(
            options.BotCount,
            joinedBots,
            completedBots,
            failedBots,
            bots.Count - completedBots - failedBots,
            bots.Sum(bot => bot.PacketsSent),
            bots.Sum(bot => bot.BytesSent),
            bots.Sum(bot => bot.PacketsReceived),
            bots.Sum(bot => bot.BytesReceived),
            bots.Sum(bot => bot.SnapshotsReceived),
            bots.Sum(bot => bot.EstimatedMissingSnapshots),
            bots.Sum(bot => bot.SpawnPackets),
            bots.Sum(bot => bot.DespawnPackets),
            bots.Sum(bot => bot.UnacknowledgedInputsDropped),
            bots.Count == 0 ? 0 : bots.Max(bot => bot.LatestServerTick),
            StressLatencySummary.Create(
                bots.Where(bot => bot.JoinLatencyMs is not null)
                    .Select(bot => bot.JoinLatencyMs!.Value)),
            inputAcknowledgementLatency,
            failureCodes,
            StressRemoteCadenceSummary.Create(bots.Select(bot => bot.RemoteCadence)));

        return new StressRunReport(
            startedAt,
            endedAt,
            (endedAt - startedAt).TotalSeconds,
            new StressRunConfiguration(
                StressGeneratorOptions.FormatMode(options.Mode),
                StressGeneratorOptions.FormatWorkload(options.Workload),
                options.AuthorityUrl.ToString(),
                providerReport.Worker?.Host ?? options.WorkerHost,
                providerReport.Worker?.UdpPort ?? options.WorkerUdpPort,
                options.WorkerId,
                options.FleetId,
                options.NodeId,
                target.ShardId,
                target.WorldId,
                options.BotCount,
                options.BotStartIndex,
                options.RampStep,
                options.SessionValidationRequestsPerBot,
                options.RampInterval.TotalSeconds,
                options.SteadyDuration.TotalSeconds,
                options.InventoryOperationInterval.TotalSeconds,
                options.LootOperationInterval.TotalSeconds,
                options.Seed)
            {
                Burst = options.Burst is { } burst
                    ? new StressBurstPlan(burst.KindName, burst.Accounts, burst.At.TotalSeconds, burst.Deadline.TotalSeconds)
                    : null,
                Retention = StressRetentionPlan.Create(
                    options.RetentionItemHistorySeconds,
                    options.RetentionIntervalSeconds,
                    options.SteadyDuration)
            },
            providerReport.Worker ?? target.Worker,
            workerProcess,
            providerReport.GameServiceProcess,
            generatorProcess,
            providerReport.Postgres,
            providerReport.FullStack,
            gameplay,
            aggregate,
            providerReport.Authority)
        {
            DirectoryServiceProcess = providerReport.DirectoryServiceProcess,
            GameServiceProcesses = options.Mode == StressRunMode.WorkerOnly ? 0 : options.GameServiceAddresses.Count,
            GameServiceStop = providerReport.GameServiceStop,
            Network = options.Network is { } profile ? StressNetworkSummary.Create(profile, options.Seed) : null
        };
    }

    private static readonly JsonSerializerOptions SerializerOptions = new(JsonSerializerDefaults.Web)
    {
        WriteIndented = true,
        Converters = { new JsonStringEnumConverter() }
    };

    public async Task WriteAsync(string path, CancellationToken cancellationToken)
    {
        var directory = Path.GetDirectoryName(path);
        if (!string.IsNullOrWhiteSpace(directory))
        {
            Directory.CreateDirectory(directory);
        }

        await using var stream = File.Create(path);
        await JsonSerializer.SerializeAsync(stream, this, SerializerOptions, cancellationToken);
        await stream.FlushAsync(cancellationToken);
    }

    // Reads a report that WriteAsync wrote, so StackStressGenerator judge can add to it.
    public static async Task<StressRunReport> ReadAsync(string path, CancellationToken cancellationToken)
    {
        await using var stream = File.OpenRead(path);
        return await JsonSerializer.DeserializeAsync<StressRunReport>(stream, SerializerOptions, cancellationToken)
            ?? throw new InvalidDataException($"The report '{path}' is empty.");
    }

    public static StressRunReport Parse(string json)
    {
        return JsonSerializer.Deserialize<StressRunReport>(json, SerializerOptions)
            ?? throw new InvalidDataException("The report is empty.");
    }

    public string ToJson()
    {
        return JsonSerializer.Serialize(this, SerializerOptions);
    }
}
