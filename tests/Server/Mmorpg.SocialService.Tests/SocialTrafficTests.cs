using System.Diagnostics;
using System.Net.WebSockets;
using System.Text.Json;
using Mmorpg.Server.Common.Social;
using Mmorpg.Testing;
using Npgsql;

namespace Mmorpg.SocialService.Tests;

// Exercise the actual hub, JSON projections and database. Sessions and transports
// are deterministic here so this does not depend on other running services.
public sealed class SocialTrafficTests(ITestOutputHelper output)
{
    [PostgresIntegrationFact]
    public async Task AcrossShardsWithRetriesSlowReadersAndReconnections()
    {
        var count = int.TryParse(Environment.GetEnvironmentVariable("MMORPG_SOCIAL_PLAYERS"), out var players)
            ? players : 20;
        Assert.InRange(count, 20, 5000);
        Assert.Equal(0, count % 2);
        var ct = TestContext.Current.CancellationToken;
        await using var lease = await PostgresTestDatabase.LeaseAsync(PrivateMessageTests.Template);
        var settings = new NpgsqlConnectionStringBuilder(lease.ConnectionString) { MaxPoolSize = 24 };
        await using var db = NpgsqlDataSource.Create(settings.ConnectionString);
        var store = new SocialStore(db);
        using var http = new HttpClient();
        var hub = new SocialHub(store, new GameGateway(http));
        var accounts = Enumerable.Range(0, count).Select(i =>
            new SocialAccount(Guid.NewGuid(), Guid.NewGuid(), [$"Hero{i}"], $"Hero{i}", $"Shard{i % 10}", null, 1)
            { CharacterIds = [Guid.NewGuid()] }).ToArray();
        var width = Math.Min(25, count / 2 - 1);
        await using (var seed = db.CreateCommand("""
            insert into contacts(id, sender, recipient, sender_name, recipient_name, friends_since, expires_at)
            select gen_random_uuid(), (@ids)[i + 1], (@ids)[1 + ((i + j) % @count)],
                   'Hero' || i, 'Hero' || ((i + j) % @count), now(), null
            from generate_series(0, @count - 1) i cross join generate_series(1, @width) j;
            """))
        {
            seed.Parameters.AddWithValue("ids", accounts.Select(a => a.AccountId).ToArray());
            seed.Parameters.AddWithValue("count", count);
            seed.Parameters.AddWithValue("width", width);
            await seed.ExecuteNonQueryAsync(ct);
        }

        var sessions = new SocialPeer[count];
        var sources = new CancellationTokenSource[count];
        var options = new ParallelOptions { CancellationToken = ct, MaxDegreeOfParallelism = 32 };
        async ValueTask Connect(int i, CancellationToken token)
        {
            var next = new CancellationTokenSource();
            var old = sources[i];
            sources[i] = next;
            var account = accounts[i] with { Generation = old == null ? 1 : 2 };
            var peer = await hub.AttachAsync(account, Environment.TickCount64, next, 2);
            Assert.NotNull(peer);
            Assert.Equal(2 * width, peer.Friends.Count());
            sessions[i] = peer;
            old?.Dispose();
            using var sink = new Reader();
            await hub.Send(peer, sink, token)!;
            Assert.Equal("snapshot", sink.Last.GetProperty("type").GetString());
        }

        try
        {
            await Parallel.ForEachAsync(Enumerable.Range(0, count), options, Connect);
            var delays = new double[count / 2];
            var queueBytes = new int[count / 2];
            var elapsed = Stopwatch.StartNew();
            await Parallel.ForEachAsync(Enumerable.Range(0, count / 2), options, async (pair, token) =>
            {
                var sender = sessions[pair * 2];
                var recipient = sessions[pair * 2 + 1];
                var edge = sender.Friends.Single(c => c.Other == recipient.Id);
                var intent = new Intent("send", "Across Shards", edge.Id, SendId: Guid.NewGuid(), AsName: sender.Account.Character);
                var start = Stopwatch.GetTimestamp();
                await hub.HandleAsync(sender, intent, token);
                await hub.HandleAsync(sender, intent, token);
                queueBytes[pair] = sender.QueuedBytes;
                using var sink = new Reader();
                await hub.Send(sender, sink, token)!;
                var first = sink.Last.GetProperty("result").GetProperty("message").GetGuid();
                await hub.Send(sender, sink, token)!;
                Assert.Equal(first, sink.Last.GetProperty("result").GetProperty("message").GetGuid());
                await hub.HandleAsync(recipient, new Intent("inbox"), token);
                await hub.Send(recipient, sink, token)!;
                var delivery = sink.Last.GetProperty("inbox").GetProperty("delivery");
                Assert.Equal(1, delivery.GetArrayLength());
                Assert.Equal(first, delivery[0].GetProperty("id").GetGuid());
                delays[pair] = Stopwatch.GetElapsedTime(start).TotalMilliseconds;
                await hub.HandleAsync(recipient, new Intent("delivered", Ids: [first]), token);
            });

            var duration = elapsed.Elapsed.TotalSeconds;
            var slow = sessions[0];
            for (var i = 0; i < 17 && !slow.Closed; i++)
            {
                await hub.HandleAsync(slow, new Intent("inbox"), ct);
            }

            Assert.True(slow.Closed);
            Assert.InRange(slow.QueuedBytes, 1, SocialPeer.MaximumBytes);
            var oldPeers = sessions.ToArray();
            await Parallel.ForEachAsync(Enumerable.Range(0, count), options, Connect);
            Assert.All(oldPeers, peer => Assert.True(peer.Closed));
            var now = Environment.TickCount64;
            var heartbeat = Stopwatch.StartNew();
            var checkedCount = 0;
            foreach (var batch in hub.Due(now + 15_000, count).Chunk(250))
            {
                checkedCount += batch.Length;
                hub.Apply(batch, batch.Select(p => p.Account).ToArray(), now);
            }

            Assert.Equal(count, checkedCount);
            var heartbeatMs = heartbeat.Elapsed.TotalMilliseconds;
            foreach (var batch in hub.Due(now + 30_000, count).Chunk(250))
            {
                hub.Apply(batch, null, now + 30_000);
            }

            Assert.All(sessions, p => Assert.False(p.Known || p.Closed));
            hub.Due(now + 45_000, 0);
            Assert.All(sessions, p => Assert.True(p.Closed));
            await using var totals = db.CreateCommand("select count(*)::int from private_messages where receipt = 1");
            Assert.Equal(count / 2, await totals.ExecuteScalarAsync(ct));
            await using var size = db.CreateCommand("select pg_total_relation_size('private_messages')");
            var disk = await size.ExecuteScalarAsync(ct);
            Array.Sort(delays);
            output.WriteLine($"Social load players={count} friends={2 * width} sends={count / 2} " +
                $"seconds={duration:F2} deliveryP95Ms={delays[(int)(delays.Length * .95)]:F1} " +
                $"heartbeatSweepMs={heartbeatMs:F1} queueBytes={queueBytes.Max()} slowBytes={slow.QueuedBytes} " +
                $"managedMiB={GC.GetTotalMemory(false) / 1048576} messageTableBytes={disk}");
        }
        finally
        {
            foreach (var lifetime in sources)
            {
                lifetime?.Dispose();
            }
        }
    }

    private sealed class Reader : WebSocket
    {
        public JsonElement Last { get; private set; }

        public override Task SendAsync(ArraySegment<byte> buffer, WebSocketMessageType messageType,
            bool endOfMessage, CancellationToken cancellationToken)
        {
            Last = JsonSerializer.Deserialize<JsonElement>(buffer);
            return Task.CompletedTask;
        }

        public override WebSocketCloseStatus? CloseStatus => null;
        public override string? CloseStatusDescription => null;
        public override WebSocketState State => WebSocketState.Open;
        public override string? SubProtocol => null;
        public override void Abort() => throw new NotSupportedException();
        public override Task CloseAsync(WebSocketCloseStatus status, string? description, CancellationToken ct) =>
            throw new NotSupportedException();
        public override Task CloseOutputAsync(WebSocketCloseStatus status, string? description, CancellationToken ct) =>
            throw new NotSupportedException();
        public override Task<WebSocketReceiveResult> ReceiveAsync(ArraySegment<byte> buffer, CancellationToken ct) =>
            throw new NotSupportedException();
        public override void Dispose() { }
    }
}
