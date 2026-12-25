using System.Collections.Concurrent;
using System.Diagnostics;
using System.Globalization;
using System.Net;
using System.Net.Http;
using System.Net.Sockets;
using System.Net.WebSockets;
using System.Text.Json;
using Mmorpg.Server.Common.Social;
using Mmorpg.Testing;
using Npgsql;

namespace Mmorpg.SocialService.Tests;

// How much one and several SocialService processes carry. Each has the same number of processors of its
// own, so what two do beside one shows on one computer. tools/Measure-SocialInstances.ps1 runs it.
public sealed class SocialInstancesLoadTests(ITestOutputHelper output)
{
    private const string Prefix = "MMORPG_SOCIAL_LOAD_";

    public static bool Enabled => Setting("RESULT") is not null;

    private static string? Setting(string name) =>
        Environment.GetEnvironmentVariable(Prefix + name) is { Length: > 0 } value ? value : null;

    private static int Number(string name, int standard) =>
        Setting(name) is { } value ? int.Parse(value, CultureInfo.InvariantCulture) : standard;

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
        await using var lease = await PostgresTestDatabase.LeaseAsync(PostgresTestTemplate.Empty);
        await using var db = NpgsqlDataSource.Create(lease.ConnectionString);
        await using var directory = await DirectoryStandIn.StartAsync(ct);
        directory.OnlineShards = Enumerable.Range(0, 10).Select(i => $"shard-{i}").ToArray();
        var services = new List<SocialServiceProcess>();
        var crowd = new LoadPlayer[players];
        var phases = new List<object>();
        try
        {
            for (var i = 0; i < instances; i++)
            {
                services.Add(await SocialServiceProcess.StartAsync(lease.ConnectionString, directory.Address, processors, i, ct));
            }

            // The first process made the tables.
            var accounts = await SeedAsync(db, players, friends / 2, ct);
            var empty = services.Sum(service => service.Usage().Bytes);

            async Task PhaseAsync(string name, Func<ConcurrentBag<double>, Task> work)
            {
                var samples = new ConcurrentBag<double>();
                var before = services.Select(service => service.Usage()).ToArray();
                var databaseBefore = await DatabaseSecondsAsync(ct);
                var watch = Stopwatch.StartNew();
                await work(samples);
                var elapsed = watch.Elapsed.TotalSeconds;
                var after = services.Select(service => service.Usage()).ToArray();
                var database = await DatabaseSecondsAsync(ct) - databaseBefore;
                var sorted = samples.Order().ToArray();
                double At(double part) => sorted.Length == 0 ? 0 : Math.Round(sorted[(int)Math.Ceiling(part * sorted.Length) - 1], 1);
                var phase = new
                {
                    name,
                    samples = sorted.Length,
                    seconds = Math.Round(elapsed, 2),
                    perSecond = Math.Round(sorted.Length / elapsed),
                    p50Ms = At(.50),
                    p95Ms = At(.95),
                    p99Ms = At(.99),
                    processors = after.Zip(before, (a, b) => Math.Round((a.ProcessorSeconds - b.ProcessorSeconds) / elapsed, 2)).ToArray(),
                    databaseProcessors = Math.Round(database / elapsed, 2),
                    megabytes = after.Select(usage => usage.Bytes / 1048576).ToArray()
                };
                phases.Add(phase);
                output.WriteLine(phase.ToString()!);
            }

            var random = new Random(7);
            var homes = accounts.Select(_ => random.Next(instances)).ToArray();
            await PhaseAsync("connect", samples => Parallel.ForEachAsync(Enumerable.Range(0, players),
                new ParallelOptions { MaxDegreeOfParallelism = 64, CancellationToken = ct }, async (i, token) =>
                {
                    var start = Stopwatch.GetTimestamp();
                    crowd[i] = await LoadPlayer.ConnectAsync(services[homes[i]].Endpoints[i % 8], directory.Issue(accounts[i]), accounts[i], token);
                    samples.Add(Stopwatch.GetElapsedTime(start).TotalMilliseconds);
                }));
            Assert.All(crowd, player => Assert.Equal(friends, player.Friends.Count));
            var perConnection = (services.Sum(service => service.Usage().Bytes) - empty) / players;
            await Task.Delay(TimeSpan.FromSeconds(3), ct);
            var byName = crowd.ToDictionary(player => player.Name);

            // Everyone's friends see each change. A source goes again only once they all did.
            async Task LoopAsync(int count, double pause, Func<LoadPlayer, CancellationToken, Task<double>> once, ConcurrentBag<double> samples)
            {
                var stop = Stopwatch.StartNew();
                var next = -1;
                await Task.WhenAll(Enumerable.Range(0, count).Select(async worker =>
                {
                    await Task.Delay(TimeSpan.FromSeconds(pause * worker / count), ct);
                    while (stop.Elapsed.TotalSeconds < seconds)
                    {
                        var turn = Stopwatch.StartNew();
                        samples.Add(await once(crowd[(uint)Interlocked.Increment(ref next) % (uint)players], ct));
                        if (pause > 0 && pause - turn.Elapsed.TotalSeconds is > 0 and var rest)
                        {
                            await Task.Delay(TimeSpan.FromSeconds(rest), ct);
                        }
                    }
                }));
            }

            Task<double> PresenceAsync(LoadPlayer player, CancellationToken token) =>
                player.ChangeAsync(player.Friends.Keys.Select(name => byName[name]).ToArray(), token);
            Task<double> MailAsync(LoadPlayer player, CancellationToken token) =>
                player.WriteAsync(byName[player.Partner], token);

            await PhaseAsync("presence", samples => LoopAsync(busy, 0, PresenceAsync, samples));
            await PhaseAsync("mail", samples => LoopAsync(busy, 0, MailAsync, samples));

            // As many as these players would do: a change every two minutes and a message every minute.
            await PhaseAsync("normal presence", samples => Task.WhenAll(
                LoopAsync(Math.Max(1, players / 120), 1, PresenceAsync, samples),
                LoopAsync(Math.Max(1, players / 60), 1, MailAsync, [])));
            await PhaseAsync("normal mail", samples => Task.WhenAll(
                LoopAsync(Math.Max(1, players / 120), 1, PresenceAsync, []),
                LoopAsync(Math.Max(1, players / 60), 1, MailAsync, samples)));

            Assert.All(crowd, player => Assert.Null(player.Failure));
            await using var check = db.CreateCommand("select count(*)::int, count(*) filter (where published = 1)::int from private_messages");
            await using var totals = await check.ExecuteReaderAsync(ct);
            Assert.True(await totals.ReadAsync(ct));
            Assert.Equal(crowd.Sum(player => player.Written), totals.GetInt32(0));
            Assert.Equal(totals.GetInt32(0), totals.GetInt32(1));

            var result = new
            {
                instances,
                players,
                friends,
                processors,
                concurrency = busy,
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
        }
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

    // The processor time of the database container, when the script names it.
    private static async Task<double> DatabaseSecondsAsync(CancellationToken ct)
    {
        if (Setting("CONTAINER") is not { } container)
        {
            return 0;
        }

        var start = new ProcessStartInfo("docker", ["exec", container, "cat", "/sys/fs/cgroup/cpu.stat"]) { RedirectStandardOutput = true };
        using var process = Process.Start(start)!;
        var text = await process.StandardOutput.ReadToEndAsync(ct);
        await process.WaitForExitAsync(ct);
        return double.Parse(text.Split('\n')[0].Split(' ')[1], CultureInfo.InvariantCulture) / 1_000_000;
    }
}

// A client that reads all the time, as the game does, and says when something that it waits for has come.
internal sealed class LoadPlayer : IDisposable
{
    private static readonly HttpMessageInvoker[] Sources = Enumerable.Range(1, 8).Select(Source).ToArray();
    private readonly ClientWebSocket socket = new();
    private readonly SemaphoreSlim sending = new(1);
    private readonly SemaphoreSlim turn = new(1);
    private readonly SemaphoreSlim writing = new(1);
    private readonly ConcurrentDictionary<string, string> seen = new();
    private readonly ConcurrentDictionary<(string Name, string Status), TaskCompletionSource> awaited = new();
    private volatile TaskCompletionSource<JsonElement>? sent;
    private volatile TaskCompletionSource? receipt;
    private bool away;
    private int written;
    private volatile Exception? failure;

    public required string Name { get; init; }
    public string Partner { get; private set; } = "";
    public Dictionary<string, Guid> Friends { get; } = [];
    public int Written => written;
    public Exception? Failure => failure;

    // Windows hands out 16,384 client ports for all addresses and programs together. These clients
    // take ports of their own below that range, on loopback addresses that nothing else uses.
    private static HttpMessageInvoker Source(int host)
    {
        var next = Random.Shared.Next(20_000, 40_000);
        return new(new SocketsHttpHandler
        {
            UseProxy = false,
            ConnectCallback = async (context, ct) =>
            {
                for (var attempt = 1; ; attempt++)
                {
                    var port = 20_000 + (Interlocked.Increment(ref next) % 29_000);
                    var tcp = new Socket(AddressFamily.InterNetwork, SocketType.Stream, ProtocolType.Tcp) { NoDelay = true };
                    try
                    {
                        tcp.Bind(new IPEndPoint(new IPAddress([127, 0, 0, (byte)(10 + host)]), port));
                        await tcp.ConnectAsync(context.DnsEndPoint, ct);
                        return new NetworkStream(tcp, ownsSocket: true);
                    }
                    catch (SocketException taken) when (attempt < 20 && taken.SocketErrorCode
                        is SocketError.AddressAlreadyInUse or SocketError.AccessDenied)
                    {
                        tcp.Dispose();
                    }
                    catch
                    {
                        tcp.Dispose();
                        throw;
                    }
                }
            }
        });
    }

    public static async Task<LoadPlayer> ConnectAsync(Uri endpoint, string ticket, SocialAccount account, CancellationToken ct)
    {
        var player = new LoadPlayer { Name = account.Character! };
        await player.socket.ConnectAsync(endpoint, Sources[int.Parse(endpoint.Host.Split('.')[3], CultureInfo.InvariantCulture) - 1], ct);
        await player.SendAsync(new("hello", ticket, Version: 3), ct);
        var buffer = new byte[SocialPeer.MaximumBytes];
        using var snapshot = await player.ReceiveAsync(buffer, ct);
        foreach (var row in snapshot.RootElement.GetProperty("rows").EnumerateArray())
        {
            player.Friends.Add(row.GetProperty("name").GetString()!, row.GetProperty("id").GetGuid());
            player.seen[row.GetProperty("name").GetString()!] = row.GetProperty("status").GetString()!;
        }

        player.Partner = player.Friends.Keys.First();
        _ = Task.Run(() => player.ReadAsync(ct), CancellationToken.None);
        return player;
    }

    // Turns away or back, and returns after how many milliseconds the last friend saw it.
    public async Task<double> ChangeAsync(LoadPlayer[] friends, CancellationToken ct)
    {
        await turn.WaitAsync(ct);
        try
        {
            away = !away;
            var status = away ? "away" : "world";
            var all = Task.WhenAll(friends.Select(friend => friend.SeesAsync(Name, status)));
            var start = Stopwatch.GetTimestamp();
            await SendAsync(new("activity", away ? "away" : "active"), ct);
            await all.WaitAsync(TimeSpan.FromSeconds(30), ct);
            return Stopwatch.GetElapsedTime(start).TotalMilliseconds;
        }
        finally
        {
            turn.Release();
        }
    }

    // Writes to a friend, and returns after how many milliseconds the receipt says that it arrived.
    public async Task<double> WriteAsync(LoadPlayer friend, CancellationToken ct)
    {
        await writing.WaitAsync(ct);
        try
        {
            var sendId = Guid.NewGuid();
            var answer = sent = new(TaskCreationOptions.RunContinuationsAsynchronously);
            var arrived = receipt = new(TaskCreationOptions.RunContinuationsAsynchronously);
            var start = Stopwatch.GetTimestamp();
            await SendAsync(new("send", "Hello", Friends[friend.Name], SendId: sendId, AsName: Name), ct);
            var reply = await answer.Task.WaitAsync(TimeSpan.FromSeconds(30), ct);
            Assert.Equal(sendId, reply.GetProperty("sendId").GetGuid());
            Assert.Equal(JsonValueKind.Null, reply.GetProperty("error").ValueKind);
            Interlocked.Increment(ref written);
            await arrived.Task.WaitAsync(TimeSpan.FromSeconds(30), ct);
            return Stopwatch.GetElapsedTime(start).TotalMilliseconds;
        }
        finally
        {
            writing.Release();
        }
    }

    private Task SeesAsync(string name, string status)
    {
        var source = awaited.GetOrAdd((name, status), _ => new(TaskCreationOptions.RunContinuationsAsynchronously));
        if (seen.GetValueOrDefault(name) == status)
        {
            Arrived(name, status);
        }

        return source.Task;
    }

    private void Arrived(string name, string status)
    {
        if (awaited.TryRemove((name, status), out var source))
        {
            source.TrySetResult();
        }
    }

    private async Task ReadAsync(CancellationToken ct)
    {
        var buffer = new byte[SocialPeer.MaximumBytes / 8];
        try
        {
            while (true)
            {
                using var document = await ReceiveAsync(buffer, ct);
                var frame = document.RootElement;
                switch (frame.GetProperty("type").GetString())
                {
                    case "delta":
                        foreach (var row in frame.GetProperty("rows").EnumerateArray())
                        {
                            var (name, status) = (row.GetProperty("name").GetString()!, row.GetProperty("status").GetString()!);
                            seen[name] = status;
                            Arrived(name, status);
                        }

                        // 60 commands a minute and player. More players or fewer seconds stay below it.
                        Assert.True(frame.GetProperty("notices").GetArrayLength() == 0, $"{Name} reached a limit: {frame.GetProperty("notices")}");
                        if (frame.GetProperty("inboxChanged").GetBoolean())
                        {
                            await SendAsync(new("inbox"), ct);
                        }

                        if (frame.GetProperty("receiptsChanged").GetBoolean())
                        {
                            receipt?.TrySetResult();
                        }

                        break;
                    case "sent":
                        sent?.TrySetResult(frame.Clone());
                        break;
                    case "inbox":
                        var letters = frame.GetProperty("inbox").GetProperty("delivery").EnumerateArray()
                            .Select(letter => letter.GetProperty("id").GetGuid()).ToArray();
                        if (letters.Length != 0)
                        {
                            await SendAsync(new("delivered", Ids: letters), ct);
                        }

                        break;
                }
            }
        }
        catch (Exception error)
        {
            failure = error;
        }
    }

    private async Task SendAsync(Intent intent, CancellationToken ct)
    {
        await sending.WaitAsync(ct);
        try
        {
            await socket.SendAsync(new ArraySegment<byte>(JsonSerializer.SerializeToUtf8Bytes(intent, JsonSerializerOptions.Web)),
                WebSocketMessageType.Text, true, ct);
        }
        finally
        {
            sending.Release();
        }
    }

    private async Task<JsonDocument> ReceiveAsync(byte[] buffer, CancellationToken ct)
    {
        var used = 0;
        while (used < buffer.Length)
        {
            var part = await socket.ReceiveAsync(buffer.AsMemory(used), ct);
            if (part.MessageType != WebSocketMessageType.Text)
            {
                throw new InvalidDataException($"SocialService disconnected {Name}.");
            }

            used += part.Count;
            if (part.EndOfMessage)
            {
                return JsonDocument.Parse(buffer.AsMemory(0, used));
            }
        }

        throw new InvalidDataException("Oversized social frame.");
    }

    public void Dispose() => socket.Dispose();
}
