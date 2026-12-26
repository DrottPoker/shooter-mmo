using System.Globalization;
using System.Text.Json;
using Mmorpg.GameService.Testing;
using Mmorpg.Testing;
using Mmorpg.Testing.Load;
using Npgsql;

namespace Mmorpg.DirectoryService.Tests;

// What real DirectoryService processes carry of the traffic of many players, without the rest of the
// game. tools/Measure-Directory.ps1 runs it, and docs/STACK_STRESS_TESTING.md describes it.
public sealed class DirectoryLoadTests(ITestOutputHelper output)
{
    private const string Prefix = "MMORPG_DIRECTORY_LOAD_";

    // Players who are out of the World, for each one in it.
    private const double AwayShare = 0.2;
    private const int ReturnsAtOnce = 512;
    private const double ReturnSeconds = 60;

    // One address may log in 5 times a minute, and the phase "whole" needs two of them.
    private const int LoginsPerPlayer = 3;
    private static readonly int[] ProxyRates = [200, 500, 1_000];

    // Longer than the calls of a visit, so a phase begins with visits in every state.
    private const double WarmUpSeconds = 2;

    // A new process hashes slowly at first, and then the logins that waited take as long to catch up.
    private const double LoginWarmUpSeconds = 25;
    private static readonly TimeSpan DrainTime = TimeSpan.FromSeconds(90);

    public static bool Enabled => Setting("RESULT") is not null;

    private static string? Setting(string name) =>
        Environment.GetEnvironmentVariable(Prefix + name) is { Length: > 0 } value ? value : null;

    private static double Number(string name, double standard) =>
        Setting(name) is { } value ? double.Parse(value, CultureInfo.InvariantCulture) : standard;

    [Fact(Skip = "Run tools/Measure-Directory.ps1", SkipUnless = nameof(Enabled))]
    [Trait(TestCategories.Category, TestCategories.Benchmark)]
    public async Task MeasureDirectory()
    {
        var options = new Options(
            Players: (int)Number("PLAYERS", 100_000),
            Groups: (int)Number("GROUPS", 10),
            ShardsPerGroup: (int)Number("SHARDS_PER_GROUP", 10),
            Instances: (int)Number("INSTANCES", 2),
            Processors: (int)Number("PROCESSORS", 4),
            Seconds: Number("SECONDS", 30),
            Multiples: [.. (Setting("MULTIPLES") ?? "1,2,4,8").Split(',').Select(value => int.Parse(value, CultureInfo.InvariantCulture))],
            Phases: (Setting("PHASES") ?? "logins,visits,whole,return").Split(','),
            HistoryRows: (int)Number("HISTORY_ROWS", 0),
            VisitMinutes: Number("VISIT_MINUTES", 60),
            JoinsPerVisit: Number("JOINS_PER_VISIT", 1.5),
            StrangerShare: Number("STRANGER_SHARE", 0.2),
            Proxy: Setting("PROXY") == "1");
        var sets = ProcessorSets.ForThisComputer(options.Instances, options.Processors, Setting("MIXED_PROCESSORS") == "1");
        using var hold = sets.HoldClients();
        await using var lease = await PostgresTestDatabase.LeaseAsync(DirectoryTestService.Migrated);
        await using var db = NpgsqlDataSource.Create(lease.ConnectionString);
        await using var run = new Run(options, sets, lease.ConnectionString, new DirectoryLoadData(db), output);
        await run.PrepareAsync(TestContext.Current.CancellationToken);
        try
        {
            await run.MeasureAsync(TestContext.Current.CancellationToken);
        }
        catch
        {
            output.WriteLine(run.Log);
            throw;
        }

        await File.WriteAllTextAsync(Setting("RESULT")!, JsonSerializer.Serialize(
            await run.ResultAsync(TestContext.Current.CancellationToken),
            new JsonSerializerOptions(JsonSerializerDefaults.Web) { WriteIndented = true }), TestContext.Current.CancellationToken);
    }

    internal sealed record Options(
        int Players, int Groups, int ShardsPerGroup, int Instances, int Processors, double Seconds, int[] Multiples,
        string[] Phases, int HistoryRows, double VisitMinutes, double JoinsPerVisit, double StrangerShare, bool Proxy)
    {
        public double VisitsPerSecond => Players / (VisitMinutes * 60);
        public int AwayPlayers => (int)Math.Ceiling(Players * AwayShare);
    }

    // One phase of the result. What does not belong to the phase is null.
    internal sealed record DirectoryPhase(string Name) : LoadPhase(Name)
    {
        public int HashingLanes { get; init; }
        public double SendLatenessP99Ms { get; init; }
        public required IReadOnlyDictionary<string, LoadCalls> Calls { get; init; }
        public required double[] ProcessorSeconds { get; init; }
        public required double[] Processors { get; init; }
        public required long[] Megabytes { get; init; }
        public double DatabaseProcessors { get; init; }
        public double RedisProcessors { get; init; }
        public int PlayersInWorld { get; init; }
        public double? LoginsPerSecond { get; init; }
        public double? ProcessorSecondsPerLogin { get; init; }
        public double? JoinsPerSecond { get; init; }
        public int? Returned { get; init; }
    }

    private sealed record Usage(
        long At, DateTime Time, (double ProcessorSeconds, long Bytes)[] Services,
        LoadContainer.Counters? Database, LoadContainer.Counters? Redis, LoadContainer.Counters? Proxy);

    private sealed class Run(
        Options options, ProcessorSets sets, string connection, DirectoryLoadData data, ITestOutputHelper output) : IAsyncDisposable
    {
        private readonly DirectoryLoadTraffic traffic = new();
        private readonly DirectoryLoadPool inWorld = new();
        private readonly DirectoryLoadPool away = new();
        private readonly DirectoryLoadPool signedOut = new();
        private readonly List<DirectoryServiceProcess> services = [];
        private readonly List<DirectoryPhase> phases = [];
        private readonly string redisPrefix = $"shooter-mmo-test-{Guid.NewGuid():N}";
        private DirectoryLoadPlayer[] players = [];
        private DirectoryLoadGroups groups = null!;
        private DirectoryLoadSocial social = null!;
        private DirectoryLoadClients clients = null!;
        private LoadProxy? proxy;
        private int hashingLanes;

        private int DefaultLanes => Math.Max(1, options.Processors / 2);
        public string Log => string.Join(Environment.NewLine, services.Select(service => service.Log));

        public async Task PrepareAsync(CancellationToken ct)
        {
            // Known before the first phase, so that no long run ends without a result.
            var multiple = options.Proxy ? 0 : Math.Max(
                options.Phases.Contains("visits") ? options.Multiples.Max() : 0, options.Phases.Contains("whole") ? 1 : 0);
            var arrivals = multiple == 0 ? 0
                : LoadClock.Schedule(options.VisitsPerSecond * multiple, WarmUpSeconds + options.Seconds).Count;
            if (arrivals > options.AwayPlayers)
            {
                throw new InvalidOperationException(
                    $"x{multiple} needs {arrivals} players who are out of the World, and there are {options.AwayPlayers}. Choose fewer Seconds or a lower multiple.");
            }

            players = [.. Enumerable.Range(0, options.Players + options.AwayPlayers)
                .Select(number => new DirectoryLoadPlayer(number, number % options.Groups))];
            await data.SeedAsync(players, options.Players, options.Groups, options.ShardsPerGroup, options.HistoryRows, ct);
            foreach (var player in players)
            {
                (player.Playing is null ? away : inWorld).Add(player);
            }

            groups = await DirectoryLoadGroups.StartAsync(traffic, players, options.Groups, options.ShardsPerGroup, ct);
            social = new DirectoryLoadSocial(traffic, inWorld, players.ToDictionary(player => player.AccountId));
        }

        public async Task MeasureAsync(CancellationToken ct)
        {
            await MeasurePhasesAsync(ct);

            // tools/Measure-Capacity.ps1 needs a sample of every process after the last phase.
            await Task.Delay(TimeSpan.FromSeconds(3), ct);
        }

        private async Task MeasurePhasesAsync(CancellationToken ct)
        {
            if (options.Proxy)
            {
                await StartServicesAsync(DefaultLanes, ct);
                foreach (var rate in ProxyRates)
                {
                    await MeasureRequestsAsync(rate, ct);
                }

                return;
            }

            if (options.Phases.Contains("logins"))
            {
                await StartServicesAsync(DefaultLanes, ct);
                await MeasureLoginsAsync(ct);
            }

            if (options.Phases.Contains("visits"))
            {
                await StartServicesAsync(DefaultLanes, ct);
                foreach (var multiple in options.Multiples)
                {
                    if (!Keep(await MeasureVisitsAsync($"visits x{multiple}", multiple, withLogin: false, options.Seconds, ct)).Held)
                    {
                        break;
                    }
                }
            }

            if (options.Phases.Contains("whole"))
            {
                await StartServicesAsync(options.Processors, ct);
                var start = await MeasureVisitsAsync("warm-up", 1, withLogin: true, LoginWarmUpSeconds, ct);
                output.WriteLine($"The first {start.Seconds} s of new processes: {start.Failed} of {start.Sent} calls failed, {start.Why ?? "held"}.");
                Keep(await MeasureVisitsAsync("whole", 1, withLogin: true, options.Seconds, ct));
            }

            if (options.Phases.Contains("return"))
            {
                await StartServicesAsync(DefaultLanes, ct);
                await MeasureReturnAsync(ct);
            }
        }

        public async Task<object> ResultAsync(CancellationToken ct) => new
        {
            commit = LoadMachine.Commit(),
            machine = LoadMachine.Current(),
            processorSets = sets,
            players = options.Players,
            instances = options.Instances,
            processorsPerInstance = options.Processors,
            groups = options.Groups,
            shards = options.Groups * options.ShardsPerGroup,
            connections = 0,
            throughProxy = options.Proxy,
            seconds = options.Seconds,
            visitMinutes = options.VisitMinutes,
            joinsPerVisit = options.JoinsPerVisit,
            strangerShare = options.StrangerShare,
            historyRows = options.HistoryRows,
            runtime = Environment.Version.ToString(),
            phases,
            tables = await data.MeasureTablesAsync(ct)
        };

        public async ValueTask DisposeAsync()
        {
            traffic.Dispose();
            await StopServicesAsync();
            social?.Dispose();
            if (groups is not null)
            {
                await groups.DisposeAsync();
            }
        }

        // The same processes serve every phase that needs the same settings.
        private async Task StartServicesAsync(int lanes, CancellationToken ct)
        {
            if (hashingLanes == lanes)
            {
                return;
            }

            await StopServicesAsync();
            var settings = new Dictionary<string, string>
            {
                // Only Development takes the published password of the test database and a Redis without
                // one. appsettings.Development.json changes nothing else that a request would meet.
                ["DOTNET_ENVIRONMENT"] = "Development",
                ["ASPNETCORE_ENVIRONMENT"] = "Development",
                ["ConnectionStrings__Directory"] = connection,
                ["ConnectionStrings__Redis"] = Environment.GetEnvironmentVariable("MMORPG_TEST_REDIS")
                    ?? throw new InvalidOperationException("Set MMORPG_TEST_REDIS as tests/README.md describes."),
                // Every key ends by itself within two minutes.
                ["RedisAcceleration__KeyPrefix"] = redisPrefix,
                ["Http__TrustedProxies"] = "127.0.0.1;::1",
                ["Social__ServiceKey"] = DirectoryLoadSocial.Key,
                ["Auth__PasswordHashing__MaxConcurrency"] = lanes.ToString(CultureInfo.InvariantCulture)
            };
            if (options.Proxy)
            {
                // The proxy sees one address for all players, and so do the services.
                settings["RateLimiting__Public__PermitLimit"] = "100000";
            }

            groups.AddSettings(settings);
            foreach (var processors in sets.Services)
            {
                services.Add(await DirectoryServiceProcess.StartAsync(settings, processors, ct));
            }

            hashingLanes = lanes;
            var addresses = services.Select(service => service.Address).ToArray();
            if (options.Proxy)
            {
                proxy = await LoadProxy.StartAsync(Path.GetDirectoryName(Setting("RESULT"))!, LoadProxy.DirectoryUpstreams,
                    addresses.Select(address => address.Port), ct);
            }

            await groups.ConnectAsync(addresses);
            social.Connect(addresses);
            clients = new DirectoryLoadClients(
                traffic, groups, social, inWorld, away, signedOut, addresses, proxy, data.Password, options.ShardsPerGroup);
        }

        private async Task StopServicesAsync()
        {
            clients?.Dispose();
            if (proxy is not null)
            {
                await proxy.DisposeAsync();
                proxy = null;
            }

            services.ForEach(service => service.Dispose());
            services.Clear();
            hashingLanes = 0;
        }

        // Nothing but logins, as many at once as keep every hashing lane busy.
        private async Task MeasureLoginsAsync(CancellationToken ct)
        {
            var waiting = away.TakeAll();
            await data.SignOutAsync(waiting, ct);
            var next = -1;
            Task LogInUntilAsync(long end) => Task.WhenAll(
                Enumerable.Range(0, 2 * hashingLanes * options.Instances).Select(async _ =>
                {
                    while (LoadClock.Now < end)
                    {
                        var login = Interlocked.Increment(ref next);
                        if (login >= LoginsPerPlayer * waiting.Length)
                        {
                            throw new InvalidOperationException("Too few players for so many logins. Choose more Players or fewer Seconds.");
                        }

                        await clients.LoginNowAsync(waiting[login % waiting.Length]);
                    }
                }));

            // .NET has compiled the hashing for speed only after the first of them.
            await LogInUntilAsync(LoadClock.After(LoadClock.Now, WarmUpSeconds));
            var phase = await MeasureClosedAsync("logins", LogInUntilAsync, options.Seconds, ct);
            var logins = phase.Calls.TryGetValue("login", out var calls) ? calls.Answered : 0;
            Keep(phase with
            {
                LoginsPerSecond = Math.Round(logins / phase.Seconds, 1),
                ProcessorSecondsPerLogin = Math.Round(phase.ProcessorSeconds.Sum() / Math.Max(1, logins), 4)
            });
            foreach (var player in waiting)
            {
                away.Add(player);
            }
        }

        private async Task<DirectoryPhase> MeasureVisitsAsync(
            string name, int multiple, bool withLogin, double measuredSeconds, CancellationToken ct)
        {
            await PreparePlayersAsync(withLogin, ct);
            var perSecond = options.VisitsPerSecond * multiple;
            var seconds = WarmUpSeconds + measuredSeconds;
            var visits = LoadClock.Schedule(perSecond, seconds);
            return await MeasureOpenAsync(name, multiple, measuredSeconds, start =>
            {
                foreach (var at in visits)
                {
                    clients.Arrive(LoadClock.After(start, at), withLogin);
                    clients.Depart(LoadClock.After(start, at));
                }

                // The joins of a visit after its first one.
                if (options.JoinsPerVisit > 1)
                {
                    foreach (var at in LoadClock.Schedule(perSecond * (options.JoinsPerVisit - 1), seconds))
                    {
                        clients.ChangeWorld(LoadClock.After(start, at));
                    }
                }

                return [.. groups.SendRegularly(multiple), .. social.SendRegularly(multiple, options.Players, options.StrangerShare)];
            }, ct);
        }

        // The two reads that every player repeats, at a fixed rate, for what the proxy itself costs.
        private async Task MeasureRequestsAsync(int perSecond, CancellationToken ct)
        {
            Keep(await MeasureOpenAsync($"requests x{perSecond}", 1, options.Seconds, start =>
            {
                foreach (var (index, at) in LoadClock.Schedule(perSecond, WarmUpSeconds + options.Seconds).Index())
                {
                    var due = LoadClock.After(start, at);
                    traffic.Start(due, () => clients.RequestAsync(index % 2 == 0, due));
                }

                return groups.SendRegularly(1, onlyShards: true);
            }, ct));
        }

        // Everybody lost the World at once and wants back.
        private async Task MeasureReturnAsync(CancellationToken ct)
        {
            await PreparePlayersAsync(withLogin: false, ct);
            var lost = inWorld.TakeAll();
            await LoseWorldAsync(lost, ct);
            Random.Shared.Shuffle(lost);

            // Services that players were in are not new, so a part of them comes and goes before.
            var first = lost.Take(Math.Min(ReturnsAtOnce, lost.Length / 2)).ToArray();
            var back = await Task.WhenAll(first.Select(clients.JoinNowAsync));
            await LoseWorldAsync(first.Where((_, index) => back[index]), ct);
            var next = -1;
            var returned = 0;
            var sending = Array.Empty<IDisposable>();
            var phase = await MeasureClosedAsync("return", async end =>
            {
                sending = [.. groups.SendRegularly(1), .. social.SendRegularly(1, options.Players, options.StrangerShare)];
                await Task.WhenAll(Enumerable.Range(0, ReturnsAtOnce).Select(async _ =>
                {
                    while (LoadClock.Now < end && Interlocked.Increment(ref next) is var index && index < lost.Length)
                    {
                        var isBack = await clients.JoinNowAsync(lost[index]);
                        (isBack ? inWorld : away).Add(lost[index]);
                        if (isBack)
                        {
                            Interlocked.Increment(ref returned);
                        }
                    }
                }));
            }, ReturnSeconds, ct, () => Stop(sending));
            Keep(phase with { Returned = returned, JoinsPerSecond = Math.Round(returned / phase.Seconds, 1) });
            foreach (var player in lost.Skip(next + 1))
            {
                away.Add(player);
            }
        }

        private async Task LoseWorldAsync(IEnumerable<DirectoryLoadPlayer> lost, CancellationToken ct)
        {
            foreach (var player in lost)
            {
                groups.Leave(player);
            }

            await groups.DrainAsync(DrainTime, ct);
        }

        // Those who are out have a login, or none when they come by password, and the World is full.
        private async Task PreparePlayersAsync(bool withLogin, CancellationToken ct)
        {
            // A failed phase may have left a gap.
            var missing = options.Players - inWorld.Count;
            DirectoryLoadPlayer[] waiting = [.. away.TakeAll(), .. signedOut.TakeAll()];
            await data.SignInAsync([.. waiting.Where(player => player.Token is null)], ct);
            await Parallel.ForEachAsync(waiting.Take(missing), new ParallelOptions { MaxDegreeOfParallelism = 32, CancellationToken = ct },
                async (player, _) =>
                {
                    if (!await clients.JoinNowAsync(player))
                    {
                        throw new InvalidOperationException($"{player.Name} could not enter the World again after a phase.");
                    }

                    inWorld.Add(player);
                });
            var rest = waiting.Skip(Math.Max(0, missing)).ToArray();
            if (withLogin)
            {
                // Warms the hashing, from the end of those who come. Who visits first has the most logins left.
                await Task.WhenAll(rest.TakeLast(4 * hashingLanes * options.Instances).Select(clients.LoginNowAsync));
                await data.SignOutAsync(rest, ct);
            }

            foreach (var player in rest)
            {
                away.Add(player);
            }
        }

        private async Task<DirectoryPhase> MeasureOpenAsync(
            string name, int multiple, double seconds, Func<long, IDisposable[]> schedule, CancellationToken ct)
        {
            await groups.ReportShardsAsync();
            var recorder = new LoadRecorder();
            var start = LoadClock.After(LoadClock.Now, 0.5);
            var from = LoadClock.After(start, WarmUpSeconds);
            var to = LoadClock.After(from, seconds);
            traffic.Begin(recorder, from, to);
            var sending = schedule(start);
            await traffic.Clock.UntilAsync(from);
            var before = await ReadUsageAsync(ct);
            await traffic.Clock.UntilAsync(to);
            var after = await ReadUsageAsync(ct);
            Stop(sending);
            await SettleAsync(ct);
            return Describe(name, multiple, recorder, isOpen: true, before, after);
        }

        // Runs until its work is done, or the time is up.
        private async Task<DirectoryPhase> MeasureClosedAsync(
            string name, Func<long, Task> work, double seconds, CancellationToken ct, Action? stop = null)
        {
            await groups.ReportShardsAsync();
            var recorder = new LoadRecorder();
            var before = await ReadUsageAsync(ct);
            traffic.Begin(recorder, LoadClock.Now, long.MaxValue);
            await work(LoadClock.After(LoadClock.Now, seconds));
            traffic.End();
            var after = await ReadUsageAsync(ct);
            stop?.Invoke();
            await SettleAsync(ct);
            return Describe(name, 1, recorder, isOpen: false, before, after);
        }

        private static void Stop(IDisposable[] sending)
        {
            foreach (var one in sending)
            {
                one.Dispose();
            }
        }

        // Waits for every answer, and then compares who is in the World with the groups.
        private async Task SettleAsync(CancellationToken ct)
        {
            await traffic.DrainAsync(DrainTime, ct);
            await groups.DrainAsync(DrainTime, ct);
            await traffic.DrainAsync(DrainTime, ct);
            var expected = players.Select(player => player.Playing?.Id).OfType<Guid>().ToHashSet();
            var found = await data.ReadPlayingAsync(ct);
            if (!found.SetEquals(expected))
            {
                throw new InvalidOperationException(
                    $"The groups have {expected.Count} players in the World and the directory {found.Count}, of whom {found.Count(expected.Contains)} are the same.");
            }
        }

        private async Task<Usage> ReadUsageAsync(CancellationToken ct)
        {
            var at = LoadClock.Now;
            var time = DateTime.UtcNow;
            var used = services.Select(service => service.Usage()).ToArray();
            var database = LoadContainer.ReadAsync(Setting("CONTAINER"), ct);
            var redis = LoadContainer.ReadAsync(Setting("REDIS_CONTAINER"), ct);
            var proxied = LoadContainer.ReadAsync(proxy?.Container, ct);
            return new Usage(at, time, used, await database, await redis, await proxied);
        }

        private DirectoryPhase Describe(string name, int multiple, LoadRecorder recorder, bool isOpen, Usage before, Usage after)
        {
            var seconds = LoadClock.Milliseconds(before.At, after.At) / 1_000;
            var calls = recorder.Calls();
            var used = after.Services.Zip(before.Services, (a, b) => a.ProcessorSeconds - b.ProcessorSeconds).ToArray();
            return new DirectoryPhase(name)
            {
                Multiple = multiple,
                Why = LoadRule.WhyNot(recorder, isOpen),
                StartedAt = before.Time,
                EndedAt = after.Time,
                Seconds = Math.Round(seconds, 2),
                Planned = calls.Values.Sum(kind => kind.Planned),
                Sent = calls.Values.Sum(kind => kind.Sent),
                Failed = calls.Values.Sum(kind => kind.Failed),
                ClientRequests = calls.Where(kind => DirectoryLoadClients.Kinds.Contains(kind.Key)).Sum(kind => kind.Value.Sent),
                Latencies = recorder.Latencies(),
                Proxy = LoadProxy.Use(before.Proxy, after.Proxy),
                HashingLanes = hashingLanes,
                SendLatenessP99Ms = recorder.LatenessP99Ms,
                Calls = calls,
                ProcessorSeconds = [.. used.Select(value => Math.Round(value, 2))],
                Processors = [.. used.Select(value => Math.Round(value / seconds, 2))],
                Megabytes = [.. after.Services.Select(service => service.Bytes / 1048576)],
                DatabaseProcessors = LoadContainer.Processors(before.Database, after.Database),
                RedisProcessors = LoadContainer.Processors(before.Redis, after.Redis),
                PlayersInWorld = inWorld.Count
            };
        }

        private DirectoryPhase Keep(DirectoryPhase phase)
        {
            phases.Add(phase);
            output.WriteLine($"{phase.Name}: {phase.Sent} calls in {phase.Seconds} s, {phase.Why ?? "held"}.");
            return phase;
        }
    }
}
