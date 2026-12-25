using System.Diagnostics;
using Mmorpg.Server.Common.Abilities;
using Mmorpg.Server.Common.Items;
using Mmorpg.Server.Common.Quests;
using Mmorpg.Tools.SimulationBotClient;

namespace Mmorpg.Tools.StackStressGenerator;

// Runs the game-service mode: seeds the accounts, registers every synthetic Shard, creates the
// characters, lets the players join over the ramp, measures the steady interval, and releases
// everything. The schedule offers the load; this class only waits and samples.
public sealed class ShardsRunCoordinator(StressGeneratorOptions options, StressGameServiceStopTracker? gameServiceStop = null)
{
    private static readonly TimeSpan SampleInterval = TimeSpan.FromSeconds(1);

    private readonly ShardsScenario scenario = options.Shards
        ?? throw new ArgumentException("The game-service mode needs its scenario.", nameof(options));
    private readonly ShardsCalls calls = new(options.Seed) { Stop = gameServiceStop };
    private readonly SemaphoreSlim samplingGate = new(1, 1);
    private readonly List<ShardsSyntheticShard> shards = [];
    private int joinsStarted;
    private int joined;

    // The Stopwatch timestamp at which the steady interval started, or 0 before it.
    private long steadyStarted;

    public async Task<StressRunReport> RunAsync(CancellationToken cancellationToken)
    {
        // Both refuse the databases before anything connects to them.
        await using var database = ShardsDatabase.Create(
            options.PostgresConnectionString!,
            options.ConfirmedDisposableDatabase!,
            options.DirectoryPostgresConnectionString!,
            options.ConfirmedDisposableDirectoryDatabase!);
        await using var postgres = StressPostgresSampler.Create(
            options.PostgresConnectionString!,
            options.ConfirmedDisposableDatabase!,
            options.DirectoryPostgresConnectionString!,
            options.ConfirmedDisposableDirectoryDatabase!,
            options.WorkerId,
            options.WorkerHeartbeatTimeoutSeconds,
            options.DatabasePoolSize);
        ShardsWorkerSettings.RequirePlayersFit(
            scenario,
            ShardsWorkerSettings.ReadMaximumPlayers(ShardsWorkerSettings.DefaultPath));

        using var playersHttp = new StressPlayersClient(options);
        // The run counts its calls itself, from when they were due, so the client's own count of
        // its requests is not used.
        var client = new FullStackStressClient(playersHttp.DirectoryHttp, playersHttp.GroupHttp, new FullStackStressMetrics(options.Seed));
        await WaitForServicesAsync(client, cancellationToken);
        using var gameServiceProcess = options.GameServiceProcessIds.Count > 0
            ? StressProcessSampler.AttachByIds(options.GameServiceProcessIds, StressProcessSampler.GameServiceProcessName)
            : StressProcessSampler.TryAttach(StressProcessSampler.GameServiceProcessName);
        using var directoryServiceProcess = StressProcessSampler.AttachDirectoryService(options);
        PutGeneratorFirst();
        using var generatorProcess = StressProcessSampler.AttachCurrent();
        await postgres.InitializeAsync(cancellationToken);
        gameServiceProcess?.Sample();
        directoryServiceProcess?.Sample();
        generatorProcess.Sample();

        var startedAt = DateTime.UtcNow;
        var accounts = await database.SeedAccountsAsync(options.RunId, scenario.Players, cancellationToken);
        Console.WriteLine($"Seeded {accounts.Count} logged-in accounts into the disposable database.");

        using var stop = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        using var schedule = new ShardsSchedule(cancellationToken);
        var sampling = Task.CompletedTask;
        try
        {
            var lootStackSize = await StartShardsAsync(schedule, stop.Token);
            sampling = SampleLoopAsync(postgres, gameServiceProcess, directoryServiceProcess, generatorProcess, stop.Token);
            var play = new ShardsPlay(
                options,
                scenario.PerPlayer,
                client,
                CollisionRevision(),
                lootStackSize,
                schedule,
                calls);
            var players = accounts
                .Select(account => new ShardsPlayer(account, shards[(account.Index - 1) % shards.Count]))
                .ToArray();
            await WhileHealthyAsync(ForEachAsync(players, play.CreateCharacterAsync, stop.Token));
            Console.WriteLine($"Created the characters of {players.Count(player => player.Items is not null)} of {players.Length} players. They join over {scenario.RampSeconds} s.");
            await WhileHealthyAsync(RampAsync(play, players, schedule, stop.Token));

            var redisEndpoint = options.RedisEndpoint is null ? null : StressRedisSampler.ParseEndpoint(options.RedisEndpoint);
            var tablesAtStart = await postgres.CountTablesAsync(cancellationToken);
            var redisAtStart = redisEndpoint is null ? null : await StressRedisSampler.ReadAsync(redisEndpoint, cancellationToken);
            var steadySeconds = joined == 0 ? TimeSpan.Zero : options.SteadyDuration;
            long steadyStart = 0;
            var steadyStartedAt = DateTime.MinValue;
            await WhileSamplersWaitAsync(
                () =>
                {
                    steadyStart = Stopwatch.GetTimestamp();
                    steadyStartedAt = DateTime.UtcNow;
                    calls.BeginSteady(steadyStart);
                    gameServiceProcess?.MarkSteadyState(steadyStart, options.SteadyDuration);
                    directoryServiceProcess?.MarkSteadyState(steadyStart, options.SteadyDuration);
                    generatorProcess.MarkSteadyState(steadyStart, options.SteadyDuration);
                    postgres.MarkSteadyState();
                    Volatile.Write(ref steadyStarted, steadyStart);
                },
                cancellationToken);
            Console.WriteLine($"{joined}/{players.Length} players joined on {shards.Count} Shards. Beginning {steadySeconds.TotalSeconds:0}-second steady interval.");
            var steadyEnd = ShardsSchedule.Add(steadyStart, steadySeconds);
            calls.EndSteady(steadyEnd);
            schedule.EndAt(steadyEnd);
            await WhileHealthyAsync(Task.Delay(RemainingUntil(steadyEnd), stop.Token));

            // Before anything else, so the leases are what the steady interval left.
            var notRenewed = await FindLeasesNotRenewedAsync(database, cancellationToken);
            await WhileSamplersWaitAsync(
                () =>
                {
                    var steadyEnded = Stopwatch.GetTimestamp();
                    gameServiceProcess?.MarkSteadyEnd(steadyEnded);
                    directoryServiceProcess?.MarkSteadyEnd(steadyEnded);
                    generatorProcess.MarkSteadyEnd(steadyEnded);
                    postgres.MarkSteadyEnd();
                },
                cancellationToken);
            var steadyEndedAt = DateTime.UtcNow;

            await DrainAsync(schedule, cancellationToken);
            await stop.CancelAsync();
            calls.Close(schedule.Stop());
            // After the drain, so the answers of the last heartbeats count too.
            var refused = shards.SelectMany(shard => shard.RefusedLeases).ToHashSet();
            await sampling;
            gameServiceProcess?.Sample();
            directoryServiceProcess?.Sample();
            generatorProcess.Sample();
            await postgres.SampleAsync(cancellationToken);
            var tablesAtEnd = await postgres.CountTablesAsync(cancellationToken);
            var redisAtEnd = redisEndpoint is null ? null : await StressRedisSampler.ReadAsync(redisEndpoint, cancellationToken);

            var released = await LeaveAsync(cancellationToken);
            await postgres.SampleAsync(cancellationToken);
            await postgres.VerifyAccountCountAsync(players.Length, cancellationToken);
            await postgres.VerifyGameplayInvariantsAsync(options.Workload, 0, 0, null, cancellationToken);

            var (lateness, neverSent) = calls.CaptureLateness();
            var gameService = gameServiceProcess?.CreateSummary();
            var directoryService = directoryServiceProcess?.CreateSummary();
            var generator = generatorProcess.CreateSummary();
            return StressRunReport.CreateShards(
                startedAt,
                DateTime.UtcNow,
                options,
                gameService,
                generator,
                postgres.CreateSummary(),
                new ShardsRunSummary(
                    scenario.Shards,
                    scenario.PlayersPerShard,
                    scenario.RampSeconds,
                    scenario.PerPlayer,
                    joined,
                    released,
                    calls.Capture())
                {
                    // A session that both name is lost once.
                    LostLeases = refused.Union(notRenewed).Count(),
                    LeasesRefused = refused.Count,
                    LeasesNotRenewed = notRenewed.Count,
                    SendLateness = lateness,
                    NeverSentCalls = neverSent
                }) with
            {
                DirectoryServiceProcess = directoryService,
                SteadyStartedAt = steadyStartedAt,
                SteadyEndedAt = steadyEndedAt,
                GameServiceStop = gameServiceStop?.Capture(
                    playersHttp.CallsNotConnected + shards.Sum(shard => shard.CallsNotConnected),
                    playersHttp.CallsRepeated + shards.Sum(shard => shard.CallsRepeated)),
                Soak = new StressSoakSummary(
                    StressStorageGrowthSummary.Create(tablesAtStart, tablesAtEnd, redisAtStart, redisAtEnd, joined),
                    postgres.CaptureDrift(),
                    new[] { gameService?.Memory, directoryService?.Memory, generator?.Memory }.OfType<StressMemoryTrend>().ToArray())
            };
        }
        finally
        {
            await stop.CancelAsync();
            await Task.WhenAny(sampling);
            schedule.Stop();
            foreach (var shard in shards)
            {
                shard.Dispose();
            }
        }

        // The samplers and the schedule only end on their own by failing, and then the run has no
        // load or no evidence to go on with.
        async Task WhileHealthyAsync(Task work)
        {
            var first = await Task.WhenAny(work, sampling, schedule.Completion);
            await first;
            await work;
        }
    }

    private async Task WaitForServicesAsync(FullStackStressClient client, CancellationToken cancellationToken)
    {
        var started = Stopwatch.GetTimestamp();
        while (true)
        {
            try
            {
                await client.CheckReadyAsync(cancellationToken);
                return;
            }
            catch (FullStackApiException exception)
            {
                if (Stopwatch.GetElapsedTime(started) > options.WorkerWaitTimeout)
                {
                    throw new TimeoutException($"The services did not become ready before the timeout. Last result: {exception.Code}: {exception.Message}");
                }
            }

            await Task.Delay(TimeSpan.FromMilliseconds(500), cancellationToken);
        }
    }

    // Registers every Shard with the content of this build, then starts their loops, each Shard
    // at its own share of the intervals. Returns the stack size of the granted loot.
    private async Task<int> StartShardsAsync(ShardsSchedule schedule, CancellationToken cancellationToken)
    {
        var configs = Enumerable.Range(1, scenario.Shards)
            .Select(number => ShardsWorkerSettings.Create(ShardsWorkerSettings.DefaultPath, number, options))
            .ToArray();
        var items = ItemCatalogFileLoader.Load(configs[0].ItemCatalogPath);
        var revisions = new ShardsContentRevisions(
            CollisionRevision(),
            items.Revision,
            QuestCatalogFileLoader.Load(configs[0].QuestCatalogPath).Revision,
            AbilityCatalogFileLoader.Load(configs[0].AbilityCatalogPath).Revision);
        shards.AddRange(configs.Select((config, index) => new ShardsSyntheticShard(index + 1, config, revisions, calls)));
        var registered = await Task.WhenAll(shards.Select(shard => shard.RegisterAsync(cancellationToken)));
        if (registered.Contains(false))
        {
            var codes = calls.Capture()[ShardsCallKind.RegistryHeartbeat].FailureCodes.Keys;
            throw new InvalidOperationException(
                $"GameService registered {registered.Count(succeeded => succeeded)} of {shards.Count} Shards: {string.Join(", ", codes)}.");
        }

        var random = new Random(options.Seed);
        var start = Stopwatch.GetTimestamp();
        foreach (var shard in shards)
        {
            shard.StartLoops(schedule, start, random.NextDouble(), cancellationToken);
        }

        Console.WriteLine($"Registered {shards.Count} synthetic Shards of {scenario.PlayersPerShard} players each.");
        return items.Definitions.Single(definition => definition.Id == ShardsItemState.LootDefinitionId).MaximumStackSize;
    }

    private string CollisionRevision() => SimulationBotNavigation.ReadCollisionRevision(options.WorldDataPath, options.WorldId);

    // Every player's join is due at its own moment, evenly over the ramp. Ends when the last
    // attempt did.
    private async Task RampAsync(
        ShardsPlay play,
        ShardsPlayer[] players,
        ShardsSchedule schedule,
        CancellationToken cancellationToken)
    {
        var attempts = new List<Task>(players.Length);
        var allStarted = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var start = Stopwatch.GetTimestamp();
        var step = TimeSpan.FromSeconds(scenario.RampSeconds) / players.Length;
        for (var index = 0; index < players.Length; index++)
        {
            var player = players[index];
            schedule.At(ShardsSchedule.Add(start, step * index), due =>
            {
                Interlocked.Increment(ref joinsStarted);
                attempts.Add(JoinAsync(player, due));
                if (attempts.Count == players.Length)
                {
                    allStarted.SetResult();
                }
            });
        }

        await allStarted.Task.WaitAsync(cancellationToken);
        await Task.WhenAll(attempts);

        async Task JoinAsync(ShardsPlayer player, long due)
        {
            if (await play.JoinAsync(player, due, cancellationToken))
            {
                Interlocked.Increment(ref joined);
            }
        }
    }

    // The generator stands for machines that do not share a processor with GameService and
    // PostgreSQL, so it sends on time also when they use the whole computer. It needs less than
    // one processor. Elsewhere than on Windows this takes rights that a test does not have.
    private static void PutGeneratorFirst()
    {
        if (OperatingSystem.IsWindows())
        {
            using var process = Process.GetCurrentProcess();
            process.PriorityClass = ProcessPriorityClass.High;
        }
    }

    private async Task<IReadOnlyCollection<Guid>> FindLeasesNotRenewedAsync(
        ShardsDatabase database,
        CancellationToken cancellationToken)
    {
        var worker = ShardsWorkerSettings.Create(ShardsWorkerSettings.DefaultPath, 1, options);
        return await database.FindLostLeasesAsync(
            shards.SelectMany(shard => shard.Sessions).Select(session => session.Id).ToArray(),
            LongestWithoutRenewal(worker.RegistryHeartbeatInterval, worker.GameServiceTimeout),
            cancellationToken);
    }

    // Two rounds in a row that renewed nothing, with the longest a renewal itself may take.
    public static TimeSpan LongestWithoutRenewal(TimeSpan heartbeatInterval, TimeSpan gameServiceTimeout)
    {
        return (2 * heartbeatInterval) + gameServiceTimeout;
    }

    // Waits for the answers of the calls that were due, for as long as an answer may take.
    private async Task DrainAsync(ShardsSchedule schedule, CancellationToken cancellationToken)
    {
        var worker = ShardsWorkerSettings.Create(ShardsWorkerSettings.DefaultPath, 1, options);
        var longest = options.HttpTimeout > worker.GameServiceTimeout ? options.HttpTimeout : worker.GameServiceTimeout;
        var deadline = ShardsSchedule.Add(Stopwatch.GetTimestamp(), longest + TimeSpan.FromSeconds(1));
        while (Stopwatch.GetTimestamp() < deadline && !(schedule.Completion.IsCompleted && calls.Open == 0))
        {
            await Task.Delay(TimeSpan.FromMilliseconds(10), cancellationToken);
        }

        if (schedule.Completion.IsFaulted)
        {
            await schedule.Completion;
        }
    }

    // Every player leaves with its final state and every Shard signs off, as workers that stop.
    private async Task<int> LeaveAsync(CancellationToken cancellationToken)
    {
        var released = 0;
        await ForEachAsync(
            shards.SelectMany(shard => shard.Sessions.Select(session => (shard, session))).ToArray(),
            async (entry, token) =>
            {
                if (await entry.shard.ReleaseAsync(entry.session, token))
                {
                    Interlocked.Increment(ref released);
                }
            },
            cancellationToken);
        await Task.WhenAll(shards.Select(shard => shard.GoOfflineAsync(cancellationToken)));
        return released;
    }

    private Task ForEachAsync<T>(IEnumerable<T> source, Func<T, CancellationToken, Task> body, CancellationToken cancellationToken)
    {
        return Parallel.ForEachAsync(
            source,
            new ParallelOptions { CancellationToken = cancellationToken, MaxDegreeOfParallelism = options.HttpConcurrency },
            async (item, token) => await body(item, token));
    }

    private static TimeSpan RemainingUntil(long timestamp)
    {
        var now = Stopwatch.GetTimestamp();
        return timestamp <= now ? TimeSpan.Zero : Stopwatch.GetElapsedTime(now, timestamp);
    }

    // The marks of all samplers describe the same interval, so no sample may be half taken.
    private async Task WhileSamplersWaitAsync(Action mark, CancellationToken cancellationToken)
    {
        await samplingGate.WaitAsync(cancellationToken);
        try
        {
            mark();
        }
        finally
        {
            samplingGate.Release();
        }
    }

    private async Task SampleLoopAsync(
        StressPostgresSampler postgres,
        StressProcessSampler? gameServiceProcess,
        StressProcessSampler? directoryServiceProcess,
        StressProcessSampler generatorProcess,
        CancellationToken cancellationToken)
    {
        var nextDrift = ShardsSchedule.Add(Stopwatch.GetTimestamp(), options.ReportInterval);
        try
        {
            while (true)
            {
                await Task.Delay(SampleInterval, cancellationToken);
                await samplingGate.WaitAsync(cancellationToken);
                try
                {
                    var steady = Volatile.Read(ref steadyStarted);
                    if (steady != 0)
                    {
                        gameServiceStop?.RequestIfDue(Stopwatch.GetElapsedTime(steady));
                    }

                    if (gameServiceStop?.TakeRestartedProcess() is { } restarted)
                    {
                        gameServiceProcess?.AddById(restarted, StressProcessSampler.GameServiceProcessName);
                    }

                    gameServiceProcess?.Sample();
                    directoryServiceProcess?.Sample();
                    generatorProcess.Sample();
                    await postgres.SampleAsync(cancellationToken);
                    if (Stopwatch.GetTimestamp() >= nextDrift)
                    {
                        nextDrift = ShardsSchedule.Add(Stopwatch.GetTimestamp(), options.ReportInterval);
                        await postgres.SampleDriftAsync(
                            Volatile.Read(ref joined),
                            Volatile.Read(ref joinsStarted),
                            cancellationToken);
                        Console.WriteLine(
                            $"{Volatile.Read(ref joined)}/{scenario.Players} players joined; {calls.Total} calls answered, {calls.Failures} failed, {calls.Open} open.");
                    }
                }
                finally
                {
                    samplingGate.Release();
                }
            }
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            // The run is over.
        }
    }
}
