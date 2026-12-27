using System.Diagnostics;
using Mmorpg.Server.Common.Abilities;
using Mmorpg.Server.Common.Items;
using Mmorpg.Server.Common.Quests;
using Mmorpg.Tools.SimulationBotClient;

namespace Mmorpg.Tools.StackStressGenerator;

// Runs the game-service mode: seeds the accounts, registers every synthetic Shard, creates the
// characters, lets the players join over the ramp, measures the steady interval, and releases
// everything. The schedule offers the load; this class only waits and samples. With two Shard Groups
// it also gives the players gold before the ramp and checks both databases after everybody left.
public sealed class ShardsRunCoordinator(StressGeneratorOptions options, StressGameServiceStopTracker? gameServiceStop = null)
{
    private static readonly TimeSpan SampleInterval = TimeSpan.FromSeconds(1);

    // DirectoryService's sweep confirms or ends a move within a few rounds of ten seconds.
    private static readonly TimeSpan LongestWaitForMoves = TimeSpan.FromSeconds(60);

    // Every player gets another amount, so gold that ended up with the wrong player shows.
    private const long LeastGold = 1_000;

    private readonly ShardsScenario scenario = options.Shards
        ?? throw new ArgumentException("The game-service mode needs its scenario.", nameof(options));
    private readonly ShardsCalls calls = new(
        options.Seed,
        options.Shards.ShardGroups,
        options.Shards.PerPlayer.GroupMovesPerMinute is not null)
    {
        Stop = gameServiceStop
    };
    private readonly SemaphoreSlim samplingGate = new(1, 1);
    private readonly List<ShardsSyntheticShard> shards = [];
    private ShardsPlay? play;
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
            options.ConfirmedDisposableDirectoryDatabase!,
            options.SecondGroup);
        await using var postgres = StressPostgresSampler.Create(
            options.PostgresConnectionString!,
            options.ConfirmedDisposableDatabase!,
            options.DirectoryPostgresConnectionString!,
            options.ConfirmedDisposableDirectoryDatabase!,
            options.WorkerId,
            options.WorkerHeartbeatTimeoutSeconds,
            options.DatabasePoolSize);
        await using var secondPostgres = options.SecondGroup is { } secondGroup
            ? StressPostgresSampler.CreateSecondGroup(
                secondGroup,
                ShardsScenario.WorkerId(scenario.ShardsPerGroup + 1),
                options.WorkerHeartbeatTimeoutSeconds,
                options.DatabasePoolSize)
            : null;
        ShardsWorkerSettings.RequirePlayersFit(
            scenario,
            ShardsWorkerSettings.ReadMaximumPlayers(ShardsWorkerSettings.DefaultPath));

        using var playersHttp = new StressPlayersClient(options);
        // The run counts its calls itself, from when they were due, so the client's own count of
        // its requests is not used.
        var clients = new[] { playersHttp.GroupHttp, playersHttp.SecondGroupHttp }
            .OfType<HttpClient>()
            .Select(group => new FullStackStressClient(playersHttp.DirectoryHttp, group, new FullStackStressMetrics(options.Seed)))
            .ToArray();
        foreach (var client in clients)
        {
            await WaitForServicesAsync(client, cancellationToken);
        }

        using var gameServiceProcess = options.GameServiceProcessIds.Count > 0
            ? StressProcessSampler.AttachByIds(options.GameServiceProcessIds, StressProcessSampler.GameServiceProcessName)
            : StressProcessSampler.TryAttach(StressProcessSampler.GameServiceProcessName);
        // Each group's own process, beside the sum of both above. The first id is the first group's.
        var groupProcesses = scenario.ShardGroups == 1
            ? []
            : options.GameServiceProcessIds
                .Select(processId => StressProcessSampler.AttachById(processId, StressProcessSampler.GameServiceProcessName))
                .ToArray();
        using var directoryServiceProcess = StressProcessSampler.AttachDirectoryService(options);
        PutGeneratorFirst();
        using var generatorProcess = StressProcessSampler.AttachCurrent();
        StressProcessSampler[] processes =
        [
            .. new[] { gameServiceProcess, directoryServiceProcess }.OfType<StressProcessSampler>(),
            generatorProcess,
            .. groupProcesses
        ];
        StressPostgresSampler[] databases = secondPostgres is null ? [postgres] : [postgres, secondPostgres];
        foreach (var sampler in databases)
        {
            await sampler.InitializeAsync(cancellationToken);
        }

        SampleProcesses();

        var startedAt = DateTime.UtcNow;
        var accounts = await database.SeedAccountsAsync(options.RunId, scenario.Players, cancellationToken);
        Console.WriteLine($"Seeded {accounts.Count} logged-in accounts into the disposable database.");

        using var stop = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        using var schedule = new ShardsSchedule(cancellationToken);
        var sampling = Task.CompletedTask;
        try
        {
            var lootStackSize = await StartShardsAsync(schedule, stop.Token);
            sampling = SampleLoopAsync(databases, gameServiceProcess, SampleProcesses, stop.Token);
            var placement = new ShardsPlacement(scenario);
            play = new ShardsPlay(
                options,
                scenario.PerPlayer,
                clients,
                shards,
                placement,
                CollisionRevision(),
                lootStackSize,
                schedule,
                calls);
            var players = accounts
                .Select(account => new ShardsPlayer(account, shards[placement.Place(account.Index) - 1]))
                .ToArray();
            if (scenario.HasSecondGroup)
            {
                await WhileHealthyAsync(WaitForShardsInDirectoryAsync(clients[0], stop.Token));
            }

            await WhileHealthyAsync(ForEachAsync(players, play.CreateCharacterAsync, stop.Token));
            Console.WriteLine($"Created the characters of {players.Count(player => player.Items is not null)} of {players.Length} players. They join over {scenario.RampSeconds} s.");
            var goldGiven = scenario.HasSecondGroup ? await GiveGoldAsync(database, players, cancellationToken) : 0;
            var joinsStartedAt = DateTime.UtcNow;
            await WhileHealthyAsync(RampAsync(play, players, schedule, stop.Token));

            var redisEndpoint = options.RedisEndpoint is null ? null : StressRedisSampler.ParseEndpoint(options.RedisEndpoint);
            var tablesAtStart = await CountTablesAsync(databases, cancellationToken);
            var redisAtStart = redisEndpoint is null ? null : await StressRedisSampler.ReadAsync(redisEndpoint, cancellationToken);
            var steadySeconds = joined == 0 ? TimeSpan.Zero : options.SteadyDuration;
            var serversAtStart = await ReadServersAsync(database, cancellationToken);
            long steadyStart = 0;
            var steadyStartedAt = DateTime.MinValue;
            await WhileSamplersWaitAsync(
                () =>
                {
                    steadyStart = Stopwatch.GetTimestamp();
                    steadyStartedAt = DateTime.UtcNow;
                    calls.BeginSteady(steadyStart);
                    foreach (var process in processes)
                    {
                        process.MarkSteadyState(steadyStart, options.SteadyDuration);
                    }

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
            var finding = FindLeasesNotRenewedAsync(database, cancellationToken);
            var serversAtEnd = await ReadServersAsync(database, cancellationToken);
            var notRenewed = await finding;
            await WhileSamplersWaitAsync(
                () =>
                {
                    var steadyEnded = Stopwatch.GetTimestamp();
                    foreach (var process in processes)
                    {
                        process.MarkSteadyEnd(steadyEnded);
                    }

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
            SampleProcesses();
            await SampleDatabasesAsync(databases, cancellationToken);
            var tablesAtEnd = await CountTablesAsync(databases, cancellationToken);
            var redisAtEnd = redisEndpoint is null ? null : await StressRedisSampler.ReadAsync(redisEndpoint, cancellationToken);

            var leavesStartedAt = DateTime.UtcNow;
            var released = await LeaveAsync(cancellationToken);
            var leavesEndedAt = DateTime.UtcNow;
            var groupsCheck = scenario.HasSecondGroup
                ? await CheckGroupsAsync(database, play, goldGiven, cancellationToken)
                : null;
            await SampleDatabasesAsync(databases, cancellationToken);
            await postgres.VerifyAccountCountAsync(players.Length, cancellationToken);
            foreach (var sampler in databases)
            {
                await sampler.VerifyGameplayInvariantsAsync(options.Workload, 0, 0, null, cancellationToken);
            }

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
                    JoinsStartedAt = joinsStartedAt,
                    LeavesStartedAt = leavesStartedAt,
                    LeavesEndedAt = leavesEndedAt,
                    SendLateness = lateness,
                    NeverSentCalls = neverSent,
                    Groups = Enumerable.Range(1, scenario.ShardGroups).Select(SummarizeGroup).ToArray(),
                    DirectoryServiceSteadyCpuSeconds = directoryServiceProcess?.SteadyProcessorSeconds,
                    GroupsCheck = groupsCheck,
                    IsSmoke = options.ScenarioName == ShardsScenario.GroupsSmokeName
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

            ShardsGroupSummary SummarizeGroup(int group)
            {
                var process = scenario.ShardGroups == 1 ? gameServiceProcess : groupProcesses.ElementAtOrDefault(group - 1);
                return new ShardsGroupSummary(
                    group == 1 ? StressDirectoryServicePlan.GroupId : StressSecondGroupPlan.Id,
                    scenario.ShardsPerGroup,
                    calls.CaptureGroup(group),
                    process?.CreateSummary(),
                    process?.SteadyProcessorSeconds,
                    serversAtEnd[group - 1].Since(serversAtStart[group - 1]))
                {
                    Postgres = group == 1 ? null : secondPostgres!.CreateSummary()
                };
            }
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

            foreach (var process in groupProcesses)
            {
                process.Dispose();
            }
        }

        void SampleProcesses()
        {
            foreach (var process in processes)
            {
                process.Sample();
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

    // Once the kits are given, so nothing else of the players runs. Returns the gold of all of them, with
    // what they were born with.
    private async Task<long> GiveGoldAsync(ShardsDatabase database, ShardsPlayer[] players, CancellationToken cancellationToken)
    {
        var total = 0L;
        foreach (var group in players.Where(player => player.Items is not null).GroupBy(player => player.Shard.Group))
        {
            var balances = await database.GiveGoldAsync(
                group.Key,
                options.RunId,
                group.ToDictionary(player => player.CharacterId, player => LeastGold + player.Index),
                cancellationToken);
            foreach (var player in group)
            {
                player.Gold = balances[player.CharacterId];
                total += player.Gold;
            }
        }

        Console.WriteLine($"Gave the players {total} gold, with a ledger row each.");
        return total;
    }

    // Waits for the last moves to end and their sources to know it, and then compares both databases
    // with the directory and with what the players were given.
    private async Task<ShardsGroupsCheck> CheckGroupsAsync(
        ShardsDatabase database,
        ShardsPlay play,
        long goldGiven,
        CancellationToken cancellationToken)
    {
        var started = Stopwatch.GetTimestamp();
        var moves = await database.CountMovesAsync(cancellationToken);
        while (moves.Unfinished > 0 && Stopwatch.GetElapsedTime(started) < LongestWaitForMoves)
        {
            await Task.Delay(TimeSpan.FromMilliseconds(500), cancellationToken);
            moves = await database.CountMovesAsync(cancellationToken);
        }

        Console.WriteLine($"{moves.Finished} moves between the groups finished and {moves.Unfinished} did not, {Stopwatch.GetElapsedTime(started).TotalSeconds:0.0} s after everybody left.");
        var captured = calls.Capture();
        var grants = captured[ShardsCallKind.MobLootGrant];
        Dictionary<string, long>? itemsGiven = null;
        if (grants.Failures == 0 && captured[ShardsCallKind.Kit].Failures == 0)
        {
            itemsGiven = new Dictionary<string, long>(play.KitItems, StringComparer.Ordinal)
            {
                [ShardsItemState.LootDefinitionId] = play.KitItems.GetValueOrDefault(ShardsItemState.LootDefinitionId) + grants.Calls
            };
        }

        return ShardsGroupsCheck.Create(
            moves,
            await database.ReadHomesAsync(cancellationToken),
            await database.ReadHoldingsAsync(cancellationToken),
            itemsGiven,
            goldGiven);
    }

    // What every group's PostgreSQL server did until now.
    private Task<ShardsServerReading[]> ReadServersAsync(ShardsDatabase database, CancellationToken cancellationToken)
    {
        return Task.WhenAll(Enumerable.Range(1, scenario.ShardGroups).Select(group => database.ReadServerAsync(group, cancellationToken)));
    }

    private static async Task SampleDatabasesAsync(StressPostgresSampler[] databases, CancellationToken cancellationToken)
    {
        foreach (var database in databases)
        {
            await database.SampleAsync(cancellationToken);
        }
    }

    // The tables of the second group behind its name, as the directory's are behind theirs.
    private static async Task<StressTableSnapshot> CountTablesAsync(StressPostgresSampler[] databases, CancellationToken cancellationToken)
    {
        var first = await databases[0].CountTablesAsync(cancellationToken);
        if (databases.Length == 1)
        {
            return first;
        }

        var second = await databases[1].CountTablesAsync(cancellationToken);
        return new StressTableSnapshot(
            second.TakenAt,
            first.Milliseconds + second.Milliseconds,
            [.. first.Tables, .. second.Tables.Select(table => table with { Table = $"{StressSecondGroupPlan.Id}.{table.Table}" })],
            first.ItemResultBytes);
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

    // With several groups DirectoryService finds the group of a Shard in what the groups last reported,
    // so nobody can join a Shard before its group's next report.
    private async Task WaitForShardsInDirectoryAsync(FullStackStressClient client, CancellationToken cancellationToken)
    {
        var started = Stopwatch.GetTimestamp();
        while (true)
        {
            var listed = (await client.ListShardsAsync(cancellationToken))
                .Where(shard => shard.IsOnline)
                .Select(shard => shard.Id)
                .ToHashSet(StringComparer.Ordinal);
            var missing = shards.Count(shard => !listed.Contains(shard.ShardId));
            if (missing == 0)
            {
                return;
            }

            if (Stopwatch.GetElapsedTime(started) > options.WorkerWaitTimeout)
            {
                throw new TimeoutException($"DirectoryService does not list {missing} of the {shards.Count} Shards as online.");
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
        shards.AddRange(configs.Select((config, index) => new ShardsSyntheticShard(
            index + 1,
            config,
            revisions,
            calls,
            scenario.GroupOf(index + 1))));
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

        Console.WriteLine($"Registered {shards.Count} synthetic Shards of {scenario.PlayersPerShard} players each{(scenario.HasSecondGroup ? ", in two Shard Groups with half of them each" : string.Empty)}.");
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
        var lost = await Task.WhenAll(shards.GroupBy(shard => shard.Group).Select(async group =>
        {
            var sessions = group.SelectMany(shard => shard.Sessions).ToDictionary(session => session.Id);
            var found = await database.FindLostLeasesAsync(
                sessions.Keys,
                LongestWithoutRenewal(worker.RegistryHeartbeatInterval, worker.GameServiceTimeout),
                cancellationToken,
                group.Key);
            // A player who left for the other group while the database looked lost nothing.
            return found.Where(session => !sessions[session].HasLeft);
        }));
        return lost.SelectMany(group => group).ToArray();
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
        while (Stopwatch.GetTimestamp() < deadline && !(schedule.Completion.IsCompleted && calls.Open == 0 && play is not { MovesUnderWay: > 0 }))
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
        StressPostgresSampler[] databases,
        StressProcessSampler? gameServiceProcess,
        Action sampleProcesses,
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

                    sampleProcesses();
                    await SampleDatabasesAsync(databases, cancellationToken);
                    if (Stopwatch.GetTimestamp() >= nextDrift)
                    {
                        nextDrift = ShardsSchedule.Add(Stopwatch.GetTimestamp(), options.ReportInterval);
                        var (holding, mayHold) = CountPlayersOfTheFirstGroup();
                        await databases[0].SampleDriftAsync(holding, mayHold, cancellationToken);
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

    // How many players certainly have a session in the first group's database, and how many may. All of
    // them in a run with one group; with two, those of its Shards and those on the way.
    private (int Holding, int MayHold) CountPlayersOfTheFirstGroup()
    {
        var started = Volatile.Read(ref joinsStarted);
        var inWorld = Volatile.Read(ref joined);
        if (!scenario.HasSecondGroup)
        {
            return (inWorld, started);
        }

        var holding = shards.Where(shard => shard.Group == 1).Sum(shard => shard.Sessions.Count);
        return (holding, holding + started - inWorld + (play?.MovesUnderWay ?? 0));
    }
}
