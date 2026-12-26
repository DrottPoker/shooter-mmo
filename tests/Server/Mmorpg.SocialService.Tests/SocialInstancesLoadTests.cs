using System.Collections.Concurrent;
using System.Diagnostics;
using System.Globalization;
using System.Text.Json;
using Mmorpg.Server.Common.Social;
using Mmorpg.Testing;
using Mmorpg.Testing.Load;
using Npgsql;

namespace Mmorpg.SocialService.Tests;

// How much one and several SocialService processes carry. Each has the same number of processors of its
// own, so what two do beside one shows on one computer. tools/Measure-SocialInstances.ps1 runs it.
public sealed class SocialInstancesLoadTests(ITestOutputHelper output)
{
    private const string Prefix = "MMORPG_SOCIAL_LOAD_";

    // Below this the computer starts to swap, and every number is about that.
    private const double LeastFreeGigabytes = 2.5;

    public static bool Enabled => Setting("RESULT") is not null;

    private static string? Setting(string name) =>
        Environment.GetEnvironmentVariable(Prefix + name) is { Length: > 0 } value ? value : null;

    private static int Number(string name, int standard) =>
        Setting(name) is { } value ? int.Parse(value, CultureInfo.InvariantCulture) : standard;

    // The fields of older results stay beside the ones that every load result has. They are about the
    // one kind of change that the phase is named after, so "normal" has none.
    private sealed record SocialPhase(string Name) : LoadPhase(Name)
    {
        public int? Samples { get; init; }
        public double? PerSecond { get; init; }
        public double? P50Ms { get; init; }
        public double? P95Ms { get; init; }
        public double? P99Ms { get; init; }
        public double SendLatenessP99Ms { get; init; }
        public required IReadOnlyDictionary<string, LoadCalls> Calls { get; init; }
        public required double[] Processors { get; init; }
        public double DatabaseProcessors { get; init; }
        public required long[] Megabytes { get; init; }
    }

    [Fact(Skip = "Run tools/Measure-SocialInstances.ps1", SkipUnless = nameof(Enabled))]
    [Trait(TestCategories.Category, TestCategories.Benchmark)]
    public async Task MeasureSocialInstances()
    {
        var ct = TestContext.Current.CancellationToken;
        var instances = Number("INSTANCES", 1);
        var players = Number("PLAYERS", 10_000);
        var friends = Number("FRIENDS", 20);
        var seconds = Number("SECONDS", 15);
        var processors = Number("PROCESSORS", 2);
        var busy = Number("CONCURRENCY", 1_000);
        var multiple = Number("MULTIPLE", 1);
        var strangerShare = double.Parse(Setting("STRANGER_SHARE") ?? "0.2", CultureInfo.InvariantCulture);
        var chosen = (Setting("PHASES") ?? "presence,mail,normal presence,normal mail,normal").Split(',');
        var sets = ProcessorSets.ForThisComputer(instances, processors, Setting("MIXED_PROCESSORS") == "1");
        using var hold = sets.HoldClients();
        await using var lease = await PostgresTestDatabase.LeaseAsync(PostgresTestTemplate.Empty);
        await using var db = NpgsqlDataSource.Create(lease.ConnectionString);
        await using var directory = await DirectoryStandIn.StartAsync(ct);
        directory.OnlineShards = Enumerable.Range(0, 10).Select(i => $"shard-{i}").ToArray();
        var services = new List<SocialServiceProcess>();
        var crowd = new LoadPlayer[players];
        var phases = new List<SocialPhase>();
        LoadProxy? proxy = null;
        try
        {
            for (var i = 0; i < instances; i++)
            {
                services.Add(await SocialServiceProcess.StartAsync(lease.ConnectionString, directory.Address, sets.Services[i], ct));
            }

            if (Setting("PROXY") == "1")
            {
                proxy = await LoadProxy.StartAsync(Path.GetDirectoryName(Setting("RESULT"))!, LoadProxy.SocialUpstreams,
                    services.Select(service => service.Endpoints[0].Port), ct);
            }

            // The first process made the tables.
            var accounts = await SeedAsync(db, players, friends / 2, ct);
            var empty = services.Sum(service => service.Usage().Bytes);

            // What is still under way when the time is up is waited for after the last reading.
            async Task PhaseAsync(string name, string? measured, Func<LoadRecorder, Task> work, Func<Task>? finish = null, int times = 1)
            {
                var recorder = new LoadRecorder();
                var before = services.Select(service => service.Usage()).ToArray();
                var databaseBefore = await LoadContainer.ReadAsync(Setting("CONTAINER"), ct);
                var proxyBefore = await LoadContainer.ReadAsync(proxy?.Container, ct);
                var frames = LoadPlayer.Frames;
                var startedAt = DateTime.UtcNow;
                var watch = Stopwatch.StartNew();
                await work(recorder);
                var elapsed = watch.Elapsed.TotalSeconds;
                var endedAt = DateTime.UtcNow;
                var messages = LoadPlayer.Frames - frames;
                var after = services.Select(service => service.Usage()).ToArray();
                var database = await LoadContainer.ReadAsync(Setting("CONTAINER"), ct);
                var proxied = await LoadContainer.ReadAsync(proxy?.Container, ct);
                await (finish?.Invoke() ?? Task.CompletedTask);

                var calls = recorder.Calls();
                var latencies = recorder.Latencies();
                var one = measured is null ? null : latencies[measured];
                int? samples = measured is null ? null : calls[measured].Answered;
                var phase = new SocialPhase(name)
                {
                    Multiple = times,
                    Why = LoadRule.WhyNot(recorder, isOpen: measured is null),
                    StartedAt = startedAt,
                    EndedAt = endedAt,
                    Seconds = Math.Round(elapsed, 2),
                    Planned = calls.Values.Sum(kind => kind.Planned),
                    Sent = calls.Values.Sum(kind => kind.Sent),
                    Failed = calls.Values.Sum(kind => kind.Failed),
                    ClientRequests = calls.TryGetValue("connect", out var connects) ? connects.Sent : 0,
                    Messages = messages,
                    Latencies = latencies,
                    Proxy = LoadProxy.Use(proxyBefore, proxied),
                    Samples = samples,
                    PerSecond = samples is { } count ? Math.Round(count / elapsed) : null,
                    P50Ms = one?.P50Ms,
                    P95Ms = one?.P95Ms,
                    P99Ms = one?.P99Ms,
                    SendLatenessP99Ms = recorder.LatenessP99Ms,
                    Calls = calls,
                    Processors = [.. after.Zip(before, (a, b) => Math.Round((a.ProcessorSeconds - b.ProcessorSeconds) / elapsed, 2))],
                    DatabaseProcessors = LoadContainer.Processors(databaseBefore, database),
                    Megabytes = [.. after.Select(usage => usage.Bytes / 1048576)]
                };
                phases.Add(phase);
                output.WriteLine($"{name}: {phase.Sent} in {phase.Seconds} s, {phase.Why ?? "held"}.");
            }

            // Work that begins when the one before it ends, so all that is planned is also sent.
            static async Task CountAsync(LoadRecorder recorder, string kind, Func<Task<double>> once)
            {
                recorder.Plan(kind);
                recorder.Sent(kind);
                recorder.Answered(kind, await once());
            }

            var random = new Random(7);
            var homes = accounts.Select(_ => random.Next(instances)).ToArray();
            var sources = LoadPlayer.CreateSources(proxy);
            Task<LoadPlayer> ConnectAsync(int i, int written, CancellationToken token) => LoadPlayer.ConnectAsync(
                proxy?.SocketAddress ?? services[homes[i]].Endpoints[i % sources.Length], sources[i % sources.Length],
                directory.Issue(accounts[i]), accounts[i], written, token, ct);

            await PhaseAsync("connect", "connect", recorder => WhileMemoryLastsAsync(enough => Parallel.ForEachAsync(
                Enumerable.Range(0, players),
                new ParallelOptions { MaxDegreeOfParallelism = 64, CancellationToken = enough },
                async (i, token) => await CountAsync(recorder, "connect", async () =>
                {
                    var start = Stopwatch.GetTimestamp();
                    crowd[i] = await ConnectAsync(i, 0, token);
                    return Stopwatch.GetElapsedTime(start).TotalMilliseconds;
                })), ct));
            Assert.All(crowd, player => Assert.Equal(friends, player.Friends.Count));
            var perConnection = (services.Sum(service => service.Usage().Bytes) - empty) / players;
            await Task.Delay(TimeSpan.FromSeconds(3), ct);
            var indexes = accounts.Index().ToDictionary(account => account.Item.Character!, account => account.Index);

            // How often one player may do it: below 60 commands a minute, and below 5 messages at once and
            // one a second after that. Only with few players does it slow the closed phases down.
            var allowed = new Dictionary<string, (double AtOnce, double PerSecond)> { ["presence"] = (20, 0.3), ["mail"] = (3, 0.9) };

            // Everyone's friends see each change. A source goes again only once they all did.
            async Task LoopAsync(int count, double pause, Func<LoadPlayer, CancellationToken, Task<double>> once, LoadRecorder recorder, string kind)
            {
                var stop = Stopwatch.StartNew();
                var next = -1;
                await Task.WhenAll(Enumerable.Range(0, count).Select(async worker =>
                {
                    await Task.Delay(TimeSpan.FromSeconds(pause * worker / count), ct);
                    while (stop.Elapsed.TotalSeconds < seconds)
                    {
                        var turn = Stopwatch.StartNew();
                        var index = Interlocked.Increment(ref next);
                        var early = (((double)index / players) - allowed[kind].AtOnce) / allowed[kind].PerSecond - stop.Elapsed.TotalSeconds;
                        if (stop.Elapsed.TotalSeconds + early >= seconds)
                        {
                            return;
                        }

                        if (early > 0)
                        {
                            await Task.Delay(TimeSpan.FromSeconds(early), ct);
                        }

                        await CountAsync(recorder, kind, () => once(crowd[index % players], ct));
                        if (pause > 0 && pause - turn.Elapsed.TotalSeconds is > 0 and var rest)
                        {
                            await Task.Delay(TimeSpan.FromSeconds(rest), ct);
                        }
                    }
                }));
            }

            Task<double> PresenceAsync(LoadPlayer player, CancellationToken token) =>
                player.ChangeAsync(player.Friends.Keys.Select(name => crowd[indexes[name]]).ToArray(), token);
            Task<double> MailAsync(LoadPlayer player, CancellationToken token) =>
                player.WriteAsync(crowd[indexes[player.Partner]], token);

            if (chosen.Contains("presence"))
            {
                await PhaseAsync("presence", "presence", recorder => LoopAsync(busy, 0, PresenceAsync, recorder, "presence"));
            }

            if (chosen.Contains("mail"))
            {
                await PhaseAsync("mail", "mail", recorder => LoopAsync(busy, 0, MailAsync, recorder, "mail"));
            }

            // As many as these players would do: a change every two minutes and a message every minute.
            foreach (var kind in new[] { "presence", "mail" }.Where(kind => chosen.Contains($"normal {kind}")))
            {
                await PhaseAsync($"normal {kind}", kind, recorder => Task.WhenAll(
                    LoopAsync(Math.Max(1, players / 120), 1, PresenceAsync, recorder, "presence"),
                    LoopAsync(Math.Max(1, players / 60), 1, MailAsync, recorder, "mail")));
            }

            if (chosen.Contains("normal"))
            {
                using var life = new SocialNormalLife(directory, accounts, crowd, indexes, strangerShare, multiple, seconds, i => ConnectAsync(i, crowd[i].Written, ct));
                await life.PrepareAsync(ct);
                await PhaseAsync("normal", null, recorder => life.RunAsync(recorder, ct), life.FinishAsync, multiple);
            }

            // tools/Measure-Capacity.ps1 needs a sample of every process after the last phase.
            await Task.Delay(TimeSpan.FromSeconds(3), ct);

            // After a call that failed nobody knows what should have arrived.
            if (phases.All(phase => phase.Failed == 0))
            {
                Assert.All(crowd, player => Assert.Null(player.Failure));
                await using var check = db.CreateCommand("select count(*)::int, count(*) filter (where published = 1)::int from private_messages");
                await using var totals = await check.ExecuteReaderAsync(ct);
                Assert.True(await totals.ReadAsync(ct));
                Assert.Equal(crowd.Sum(player => player.Written), totals.GetInt32(0));
                Assert.Equal(totals.GetInt32(0), totals.GetInt32(1));
            }

            var result = new
            {
                commit = LoadMachine.Commit(),
                machine = LoadMachine.Current(),
                processorSets = sets,
                players,
                instances,
                processorsPerInstance = processors,
                groups = 0,
                shards = 0,
                connections = players,
                throughProxy = proxy is not null,
                friends,
                processors,
                concurrency = busy,
                strangerShare,
                bytesPerConnection = perConnection,
                runtime = Environment.Version.ToString(),
                Environment.ProcessorCount,
                phases
            };
            await File.WriteAllTextAsync(Setting("RESULT")!, JsonSerializer.Serialize(result,
                new JsonSerializerOptions(JsonSerializerDefaults.Web) { WriteIndented = true }), ct);
        }
        catch
        {
            foreach (var service in services)
            {
                output.WriteLine(service.Log);
            }

            foreach (var failure in crowd.Where(player => player?.Failure is not null).Take(5))
            {
                output.WriteLine(failure.Failure!.ToString());
            }

            throw;
        }
        finally
        {
            // The services close first, so the clients' ports are free again at once.
            services.ForEach(service => service.Dispose());
            foreach (var player in crowd)
            {
                player?.Dispose();
            }

            if (proxy is not null)
            {
                await proxy.DisposeAsync();
            }
        }
    }

    // Stops the work before the computer has so little memory left that it swaps.
    private static async Task WhileMemoryLastsAsync(Func<CancellationToken, Task> work, CancellationToken ct)
    {
        using var enough = CancellationTokenSource.CreateLinkedTokenSource(ct);
        var working = work(enough.Token);
        while (await Task.WhenAny(working, Task.Delay(TimeSpan.FromSeconds(0.5), ct)) != working)
        {
            if (LoadMachine.FreeGigabytes() is < LeastFreeGigabytes and var free)
            {
                await enough.CancelAsync();
                await working.ConfigureAwait(ConfigureAwaitOptions.SuppressThrowing);
                throw new InvalidOperationException(string.Create(CultureInfo.InvariantCulture,
                    $"The computer has {free:0.0} GB of free memory left while the players connect, and the run stops below {LeastFreeGigabytes} GB. Close other programs or choose fewer Players."));
            }
        }

        await working;
    }

    private static async Task<SocialAccount[]> SeedAsync(NpgsqlDataSource db, int players, int width, CancellationToken ct)
    {
        var accounts = Enumerable.Range(0, players).Select(i =>
            new SocialAccount(Guid.NewGuid(), Guid.NewGuid(), [$"Hero{i}"], $"Hero{i}", $"Shard{i % 10}", null, 1)
            { CharacterIds = [Guid.NewGuid()], ShardId = $"shard-{i % 10}" }).ToArray();
        await using var seed = db.CreateCommand("""
            insert into contacts(id, sender, recipient, sender_name, recipient_name, friends_since, expires_at)
            select gen_random_uuid(), (@ids)[i + 1], (@ids)[1 + ((i + j) % @count)],
                   'Hero' || i, 'Hero' || ((i + j) % @count), now(), null
            from generate_series(0, @count - 1) i cross join generate_series(1, @width) j;
            analyze contacts;
            """);
        seed.CommandTimeout = 120;
        seed.Parameters.AddWithValue("ids", accounts.Select(account => account.AccountId).ToArray());
        seed.Parameters.AddWithValue("count", players);
        seed.Parameters.AddWithValue("width", width);
        await seed.ExecuteNonQueryAsync(ct);
        return accounts;
    }
}
