using System.Collections.Concurrent;
using System.Diagnostics;
using System.Net.WebSockets;
using System.Text.Json;
using Mmorpg.Server.Common.Social;
using Mmorpg.Testing;
using Npgsql;

namespace Mmorpg.SocialService.Tests;

// Real SocialService processes that stop, hang, or lose a line, while clients that reconnect as the game
// does write to each other all the time. Each situation has its own database and processes, and they run at
// the same time, because the service gives up on an instance only after 15 seconds.
public sealed class SocialInstanceFailureTests
{
    [PostgresIntegrationFact]
    public async Task NoFailureLosesOrDoublesAMessageOrLeavesAFriendWrong()
    {
        var failures = await Task.WhenAll(
            RunAsync("killed and hung", 3, KilledAndHungAsync),
            RunAsync("one database line", 2, OneLostDatabaseAsync),
            RunAsync("whole database", 2, WholeDatabaseAsync),
            RunAsync("directory line", 2, DirectoryLineAsync),
            RunAsync("restarted", 2, RestartedAsync));
        Assert.True(failures.All(failure => failure is null), string.Join(Environment.NewLine, failures.OfType<string>()));
    }

    private static async Task KilledAndHungAsync(World world)
    {
        var (viewer, killed, hung) = (world.Clients[0], world.Clients[1], world.Clients[2]);
        killed.Returns = false;
        var ids = await world.InstancesAsync();
        world.Services[1].Kill();
        world.Services[2].Hang(true);
        await viewer.SeesAsync(killed, "offline", 22);
        await viewer.SeesAsync(hung, "offline", 22);

        // It wakes up, finds that the others gave its accounts away, and takes new connections.
        world.Services[2].Hang(false);
        await viewer.SeesAsync(hung, "world", 15);
        Assert.True(hung.Connections > 1);
        await world.UntilAsync(async () => (await world.InstancesAsync()).Except(ids).Any(), 10);
        killed.Returns = true;
        await viewer.SeesAsync(killed, "world", 10);
    }

    private static async Task OneLostDatabaseAsync(World world)
    {
        var (viewer, lost) = (world.Clients[0], world.Clients[1]);
        world.Database[1].Cut(true);

        // Its clients notice with the first command that fails, and go to the other instance.
        await world.UntilAsync(() => Task.FromResult(lost.Home == 0), 30);
        await viewer.SeesAsync(lost, "world", 10);
        await world.UntilAsync(async () => (await world.InstancesAsync()).Length == 1, 25);
        world.Database[1].Cut(false);
        await world.UntilAsync(async () => (await world.InstancesAsync()).Length == 2, 20);
        lost.MoveTo(1);
        await world.UntilAsync(() => Task.FromResult(lost.Home == 1), 15);
        await viewer.SeesAsync(lost, "world", 10);
    }

    // Nobody could write a sign of life, so nobody is judged by the one that is missing.
    private static async Task WholeDatabaseAsync(World world)
    {
        var (viewer, friend) = (world.Clients[0], world.Clients[1]);
        var ids = await world.InstancesAsync();
        world.Writing = false;
        await Task.Delay(TimeSpan.FromSeconds(4));
        var connections = world.Clients.Sum(client => client.Connections);
        world.Database.ToList().ForEach(line => line.Cut(true));
        await viewer.SeesAsync(friend, "offline", 25);
        await Task.Delay(TimeSpan.FromSeconds(3));
        world.Database.ToList().ForEach(line => line.Cut(false));
        await viewer.SeesAsync(friend, "world", 15);
        await Task.Delay(TimeSpan.FromSeconds(4));
        Assert.Equal(ids.ToHashSet(), (await world.InstancesAsync()).ToHashSet());
        Assert.Equal(connections, world.Clients.Sum(client => client.Connections));
        world.Writing = true;
    }

    // Everything but the places goes on, and the places return without a new connection.
    private static async Task DirectoryLineAsync(World world)
    {
        var (viewer, friend) = (world.Clients[0], world.Clients[1]);
        world.Directories[1].Cut(true);
        await viewer.SeesAsync(friend, "online", 25);
        world.Directories[1].Cut(false);
        await viewer.SeesAsync(friend, "world", 10);
        Assert.Equal(1, friend.Connections);

        // A change that the first instance is told of reaches the account on the second.
        world.Directory.Change(friend.Account with { Shard = "South", ShardId = "south" });
        await world.UntilAsync(() => Task.FromResult(viewer.Row(friend)?.Shard == "South"), 10);
        await world.UntilAsync(() => Task.FromResult(world.Directory.WaitingChanges == 0), 10);
    }

    private static async Task RestartedAsync(World world)
    {
        var (viewer, moved) = (world.Clients[0], world.Clients[1]);
        for (var round = 0; round < 3; round++)
        {
            var index = round % 2;
            world.Services[index].Kill();
            await world.UntilAsync(() => Task.FromResult(world.Clients.All(client => client.Home == 1 - index)), 15);
            await world.StartAsync(index);
            await viewer.SeesAsync(moved, "world", 10);
            await moved.SeesAsync(viewer, "world", 10);
        }
    }

    private static async Task<string?> RunAsync(string name, int instances, Func<World, Task> failure)
    {
        await using var world = await World.CreateAsync(instances);
        try
        {
            await failure(world);
            await world.FinishAsync();
            return null;
        }
        catch (Exception error)
        {
            return $"SITUATION {name}: {error.Message}{Environment.NewLine}{error.StackTrace}{Environment.NewLine}"
                + string.Join(Environment.NewLine, world.Services.Select(service => service.Log));
        }
    }

    private sealed class World : IAsyncDisposable
    {
        private readonly PostgresTestDatabaseLease lease;
        private readonly NpgsqlDataSource db;
        private readonly CancellationTokenSource stop = CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);
        private Task[] running = [];

        private World(PostgresTestDatabaseLease lease, DirectoryStandIn directory, int instances)
        {
            this.lease = lease;
            Directory = directory;
            db = NpgsqlDataSource.Create(lease.ConnectionString);
            var server = new NpgsqlConnectionStringBuilder(lease.ConnectionString);
            Database = [.. Enumerable.Range(0, instances).Select(_ => new TestLine(server.Host!, server.Port))];
            Directories = [.. Enumerable.Range(0, instances).Select(_ => new TestLine("127.0.0.1", directory.Address.Port))];
            Services = new SocialServiceProcess[instances];
        }

        public DirectoryStandIn Directory { get; }
        public TestLine[] Database { get; }
        public TestLine[] Directories { get; }
        public SocialServiceProcess[] Services { get; }
        public Client[] Clients { get; private set; } = [];
        public volatile bool Writing = true;

        // One client on each instance, all friends, and each writes to the next one once a second.
        public static async Task<World> CreateAsync(int instances)
        {
            var directory = await DirectoryStandIn.StartAsync(TestContext.Current.CancellationToken);
            directory.OnlineShards = ["north", "south"];
            var world = new World(await PostgresTestDatabase.LeaseAsync(PostgresTestTemplate.Empty), directory, instances);
            for (var i = 0; i < instances; i++)
            {
                await world.StartAsync(i);
            }

            var accounts = Enumerable.Range(0, instances).Select(i => new SocialAccount(Guid.NewGuid(), Guid.NewGuid(),
                [$"Hero{i}"], $"Hero{i}", "North", null, 1)
            { CharacterIds = [Guid.NewGuid()], ShardId = "north" }).ToArray();
            var store = new SocialStore(world.db);
            for (var i = 0; i < instances; i++)
            {
                for (var j = i + 1; j < instances; j++)
                {
                    await PrivateMessageTests.BefriendAsync(store, accounts[i].AccountId, accounts[j].AccountId);
                }
            }

            await using (var names = world.db.CreateCommand("""
                update contacts c set sender_name = a.name, recipient_name = b.name
                from unnest($1, $2) as a(id, name), unnest($1, $2) as b(id, name) where a.id = c.sender and b.id = c.recipient
                """))
            {
                names.Parameters.AddWithValue(accounts.Select(account => account.AccountId).ToArray());
                names.Parameters.AddWithValue(accounts.Select(account => account.Names[0]).ToArray());
                await names.ExecuteNonQueryAsync();
            }

            world.Clients = [.. accounts.Select((account, i) => new Client(world, account, i))];
            world.running = [.. world.Clients.Select(client => client.RunAsync(world.stop.Token))];
            foreach (var client in world.Clients)
            {
                foreach (var friend in world.Clients.Where(friend => friend != client))
                {
                    await client.SeesAsync(friend, "world", 15);
                }
            }

            world.running = [.. world.running, .. world.Clients.Select((client, i) => world.WriteAsync(client, world.Clients[(i + 1) % instances]))];
            return world;
        }

        public async Task StartAsync(int index)
        {
            Services[index]?.Dispose();
            var connection = new NpgsqlConnectionStringBuilder(lease.ConnectionString) { Host = "127.0.0.1", Port = Database[index].Port, MaxPoolSize = 2 };
            Services[index] = await SocialServiceProcess.StartAsync(connection.ConnectionString,
                new Uri($"http://127.0.0.1:{Directories[index].Port}/"), 0, 0, TestContext.Current.CancellationToken);
        }

        public async Task<Guid[]> InstancesAsync()
        {
            await using var command = db.CreateCommand("select coalesce(array_agg(id), '{}') from instances where not dead");
            return (Guid[])(await command.ExecuteScalarAsync())!;
        }

        public async Task UntilAsync(Func<Task<bool>> reached, int seconds,
            [System.Runtime.CompilerServices.CallerArgumentExpression(nameof(reached))] string what = "")
        {
            for (var waited = Stopwatch.StartNew(); !await reached(); await Task.Delay(50, stop.Token))
            {
                Assert.True(waited.Elapsed.TotalSeconds < seconds, $"Not within {seconds} seconds: {what}. " + string.Join("; ", Clients.Select(client => client.ToString())));
            }
        }

        // Every message that a client wrote is stored once and has arrived, and no instance or
        // connection is left that nobody has.
        public async Task FinishAsync()
        {
            // The writing goes on after the failure too.
            var before = Clients.Select(client => client.Written.Count).ToArray();
            await UntilAsync(() => Task.FromResult(Clients.Index().All(client => client.Item.Written.Count >= before[client.Index] + 5)), 40);
            Writing = false;
            await UntilAsync(() => Task.FromResult(Clients.All(client => client.Unanswered == 0)), 40);
            var written = Clients.SelectMany(client => client.Written).ToArray();
            await UntilAsync(() => Task.FromResult(written.All(message => Clients.Any(client => client.Received.ContainsKey(message)))), 15);
            await using var stored = db.CreateCommand("select count(*), count(distinct body) from private_messages");
            await using var row = await stored.ExecuteReaderAsync();
            Assert.True(await row.ReadAsync());
            Assert.Equal((written.Length, written.Length), (row.GetInt64(0), row.GetInt64(1)));
            foreach (var client in Clients)
            {
                foreach (var friend in Clients.Where(friend => friend != client))
                {
                    await client.SeesAsync(friend, "world", 15);
                }
            }

            await UntilAsync(async () =>
            {
                await using var left = db.CreateCommand("select (select count(*) from connections) = $1 and (select count(*) from notes) < 5");
                left.Parameters.AddWithValue(Clients.Length);
                return (bool)(await left.ExecuteScalarAsync())!;
            }, 25);
        }

        private async Task WriteAsync(Client client, Client friend)
        {
            for (var n = 0; !stop.IsCancellationRequested; n++)
            {
                if (Writing)
                {
                    await client.WriteAsync(friend, $"{client.Account.Names[0]} line {n}", stop.Token);
                }

                await Task.Delay(1_000, stop.Token);
            }
        }

        public async ValueTask DisposeAsync()
        {
            await stop.CancelAsync();
            await Task.WhenAll(running.Select(task => task.ContinueWith(_ => { }, TaskScheduler.Default)));
            foreach (var service in Services)
            {
                service?.Dispose();
            }

            foreach (var line in Database.Concat(Directories))
            {
                line.Dispose();
            }

            await Directory.DisposeAsync();
            await db.DisposeAsync();
            await lease.DisposeAsync();
            stop.Dispose();
        }
    }

    // Connects to its instance, and to the next one when that does not work, as behind the proxy.
    private sealed class Client(World world, SocialAccount account, int home)
    {
        private readonly ConcurrentDictionary<Guid, Row> rows = new();
        private readonly ConcurrentDictionary<Guid, TaskCompletionSource<JsonElement>> answers = new();
        private readonly SemaphoreSlim sending = new(1);
        private volatile ClientWebSocket? current;
        private int next = home;
        private int unanswered;

        public SocialAccount Account => account;
        public int Home { get; private set; } = -1;
        public int Connections { get; private set; }
        public volatile bool Returns = true;
        public int Unanswered => unanswered;
        public ConcurrentBag<Guid> Written { get; } = [];
        public ConcurrentDictionary<Guid, bool> Received { get; } = new();

        public Row? Row(Client friend) => rows.Values.FirstOrDefault(row => row.Name == friend.Account.Names[0]);

        public Task SeesAsync(Client friend, string status, int seconds) =>
            world.UntilAsync(() => Task.FromResult(Home >= 0 && Row(friend)?.Status == status), seconds, $"{this} sees {friend.Account.Names[0]} {status}");

        public void MoveTo(int instance)
        {
            next = instance;
            current?.Abort();
        }

        public async Task RunAsync(CancellationToken ct)
        {
            while (!ct.IsCancellationRequested)
            {
                if (Returns)
                {
                    try
                    {
                        await StayAsync(next, ct);
                    }
                    catch (Exception end) when (end is WebSocketException or OperationCanceledException or IOException or JsonException)
                    {
                        if (Home < 0)
                        {
                            next = (next + 1) % world.Services.Length;
                        }
                    }

                    Home = -1;
                    foreach (var answer in answers.Values)
                    {
                        answer.TrySetCanceled(CancellationToken.None);
                    }
                }

                await Task.Delay(300, ct);
            }
        }

        private async Task StayAsync(int instance, CancellationToken ct)
        {
            using var socket = new ClientWebSocket();
            var buffer = new byte[SocialPeer.MaximumBytes];
            using (var handshake = CancellationTokenSource.CreateLinkedTokenSource(ct))
            {
                handshake.CancelAfter(TimeSpan.FromSeconds(4));
                await socket.ConnectAsync(world.Services[instance].Endpoints[0], handshake.Token);
                await SendAsync(socket, new("hello", world.Directory.Issue(account), Version: 3), handshake.Token);
                rows.Clear();
                Take(await ReceiveAsync(socket, buffer, handshake.Token));
            }

            current = socket;
            Home = instance;
            Connections++;
            await SendAsync(socket, new("inbox"), ct);
            while (true)
            {
                var frame = await ReceiveAsync(socket, buffer, ct);
                switch (frame.GetProperty("type").GetString())
                {
                    case "sent":
                        if (answers.TryGetValue(frame.GetProperty("sendId").GetGuid(), out var answer))
                        {
                            answer.TrySetResult(frame);
                        }

                        break;
                    case "inbox":
                        var letters = frame.GetProperty("inbox").GetProperty("delivery").EnumerateArray().Select(l => l.GetProperty("id").GetGuid()).ToArray();
                        foreach (var letter in letters)
                        {
                            Received[letter] = true;
                        }

                        if (letters.Length > 0)
                        {
                            await SendAsync(socket, new("delivered", Ids: letters), ct);
                        }

                        break;
                    default:
                        if (Take(frame))
                        {
                            await SendAsync(socket, new("inbox"), ct);
                        }

                        break;
                }
            }
        }

        // Repeats the same send until it is answered, also on the next connection.
        public async Task WriteAsync(Client friend, string body, CancellationToken ct)
        {
            Interlocked.Increment(ref unanswered);
            var id = Guid.NewGuid();
            while (true)
            {
                var answer = answers[id] = new(TaskCreationOptions.RunContinuationsAsynchronously);
                try
                {
                    if (Home >= 0 && current is { } socket && Row(friend) is { } edge)
                    {
                        await SendAsync(socket, new("send", body, edge.Id, SendId: id, AsName: account.Names[0]), ct);
                        var reply = await answer.Task.WaitAsync(TimeSpan.FromSeconds(5), ct);
                        if (reply.GetProperty("result") is { ValueKind: JsonValueKind.Object } result)
                        {
                            Written.Add(result.GetProperty("message").GetGuid());
                            answers.TryRemove(id, out _);
                            Interlocked.Decrement(ref unanswered);
                            return;
                        }
                    }
                }
                catch (Exception failure) when (!ct.IsCancellationRequested && failure is WebSocketException or TimeoutException
                    or OperationCanceledException or ObjectDisposedException or InvalidOperationException)
                {
                    // The answer was lost with its connection.
                }

                await Task.Delay(300, ct);
            }
        }

        private bool Take(JsonElement frame)
        {
            var update = frame.Deserialize<Update>(JsonSerializerOptions.Web)!;
            foreach (var row in update.Rows)
            {
                rows[row.Id] = row;
            }

            foreach (var id in update.Removed)
            {
                rows.TryRemove(id, out _);
            }

            return update.InboxChanged;
        }

        private async Task SendAsync(ClientWebSocket socket, Intent intent, CancellationToken ct)
        {
            await sending.WaitAsync(ct);
            try
            {
                await socket.SendAsync(JsonSerializer.SerializeToUtf8Bytes(intent, JsonSerializerOptions.Web), WebSocketMessageType.Text, true, ct);
            }
            finally
            {
                sending.Release();
            }
        }

        private static async Task<JsonElement> ReceiveAsync(ClientWebSocket socket, byte[] buffer, CancellationToken ct)
        {
            var used = 0;
            while (true)
            {
                var part = await socket.ReceiveAsync(buffer.AsMemory(used), ct);
                if (part.MessageType == WebSocketMessageType.Close)
                {
                    throw new WebSocketException("The service closed the connection.");
                }

                used += part.Count;
                if (part.EndOfMessage)
                {
                    return JsonSerializer.Deserialize<JsonElement>(buffer.AsSpan(0, used));
                }
            }
        }

        public override string ToString() => $"{account.Names[0]} on {Home}, {Connections} connections, {unanswered} unanswered, sees "
            + string.Join(", ", rows.Values.Select(row => $"{row.Name} {row.Status}"));
    }
}
