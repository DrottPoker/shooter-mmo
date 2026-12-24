using System.Diagnostics;
using System.Text.Json;
using Mmorpg.Testing;
using Npgsql;

namespace Mmorpg.SocialService.Tests;

public sealed class SocialSocketBenchmarkTests(ITestOutputHelper output)
{
    private sealed record Phase(string Name, int Samples, double Seconds, double PerSecond,
        double P50Ms, double P95Ms, double P99Ms, long AllocatedBytesPerSample);

    private sealed class Measurement
    {
        private readonly long allocated = GC.GetTotalAllocatedBytes();
        private readonly long start = Stopwatch.GetTimestamp();

        public Phase Finish(string name, double[] latencies)
        {
            var seconds = Stopwatch.GetElapsedTime(start).TotalSeconds;
            var bytes = GC.GetTotalAllocatedBytes() - allocated;
            Array.Sort(latencies);
            double Percentile(double p) => latencies[(int)Math.Ceiling(p * latencies.Length) - 1];
            return new(name, latencies.Length, seconds, latencies.Length / seconds,
                Percentile(.50), Percentile(.95), Percentile(.99), bytes / latencies.Length);
        }
    }

    [PostgresIntegrationFact]
    public async Task FriendsReceivePresenceLettersAndReceiptsOverWebSockets() =>
        await RunAsync(20, 10, 2);

    public static bool Enabled => !string.IsNullOrEmpty(Environment.GetEnvironmentVariable("MMORPG_SOCIAL_RESULT"));

    [Fact(Skip = "Run tools/Measure-Social.ps1", SkipUnless = nameof(Enabled))]
    [Trait(TestCategories.Category, TestCategories.Benchmark)]
    public async Task MeasureSocialSockets()
    {
        var players = int.Parse(Environment.GetEnvironmentVariable("MMORPG_SOCIAL_PLAYERS")!);
        var group = int.Parse(Environment.GetEnvironmentVariable("MMORPG_SOCIAL_GROUP")!);
        Assert.InRange(players, 20, 5000);
        Assert.InRange(group, 2, 200);
        Assert.Equal(0, group % 2);
        Assert.Equal(0, players % group);
        await RunAsync(200, 50, 2);
        var phases = await RunAsync(players, group, 12);
        var result = new { players, friends = group - 1, phases, runtime = Environment.Version.ToString(), Environment.ProcessorCount };
        await File.WriteAllTextAsync(Environment.GetEnvironmentVariable("MMORPG_SOCIAL_RESULT")!,
            JsonSerializer.Serialize(result, new JsonSerializerOptions(JsonSerializerDefaults.Web) { WriteIndented = true }),
            TestContext.Current.CancellationToken);
    }

    private async Task<Phase[]> RunAsync(int players, int group, int waves)
    {
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);
        timeout.CancelAfter(TimeSpan.FromMinutes(3));
        var ct = timeout.Token;
        await using var lease = await PostgresTestDatabase.LeaseAsync(PrivateMessageTests.Template);
        var settings = new NpgsqlConnectionStringBuilder(lease.ConnectionString)
        {
            MaxPoolSize = 24,
            Timeout = 5,
            CommandTimeout = 5
        };
        await using var db = NpgsqlDataSource.Create(settings.ConnectionString);
        var accounts = await SocialSocketLoad.SeedAsync(db, players, group, ct);
        using var directory = new SocialSocketLoad(accounts);
        await using var app = directory.Host(db);
        await app.StartAsync(ct);
        var endpoint = new UriBuilder(app.Urls.Single()) { Scheme = "ws", Path = "/social" }.Uri;
        var clients = Enumerable.Range(0, players).Select(_ => new SocialLoadClient()).ToArray();
        var options = new ParallelOptions { CancellationToken = ct, MaxDegreeOfParallelism = 64 };
        var phases = new List<Phase>();
        try
        {
            var connect = new double[players];
            var timer = new Measurement();
            await Parallel.ForEachAsync(Enumerable.Range(0, players), options, async (i, token) =>
            {
                var start = Stopwatch.GetTimestamp();
                await clients[i].ConnectAsync(endpoint, accounts[i], group - 1, accounts[i ^ 1].Character!, token);
                connect[i] = Stopwatch.GetElapsedTime(start).TotalMilliseconds;
            });
            phases.Add(timer.Finish("connect", connect));

            // One source per complete friend group. Drain all login deltas before timing.
            var recipients = players - players / group;
            async Task WaveAsync(bool away, double[] samples, int offset)
            {
                var status = away ? "away" : "world";
                await Task.WhenAll(Enumerable.Range(0, players / group).Select(async index =>
                {
                    var first = index * group;
                    var name = accounts[first].Character;
                    var start = Stopwatch.GetTimestamp();
                    await clients[first].SendAsync(new("activity", away ? "away" : "active"), ct);
                    await Task.WhenAll(Enumerable.Range(1, group - 1).Select(async member =>
                    {
                        await clients[first + member].UntilAsync(frame =>
                            frame.GetProperty("rows").EnumerateArray().Any(row =>
                                row.GetProperty("name").GetString() == name &&
                                row.GetProperty("status").GetString() == status), ct);
                        samples[offset + index * (group - 1) + member - 1] = Stopwatch.GetElapsedTime(start).TotalMilliseconds;
                    }));
                }));
            }

            var presence = new double[recipients * waves];
            await WaveAsync(true, presence, 0);
            await WaveAsync(false, presence, 0);
            timer = new Measurement();
            for (var wave = 0; wave < waves; wave++)
            {
                await WaveAsync(wave % 2 == 0, presence, wave * recipients);
            }

            phases.Add(timer.Finish("presence", presence));

            var letters = new double[players / 2];
            timer = new Measurement();
            await Parallel.ForEachAsync(Enumerable.Range(0, players / 2), options, async (pair, token) =>
            {
                var i = pair * 2;
                var sender = clients[i];
                var recipient = clients[i + 1];
                var sendId = Guid.NewGuid();
                var start = Stopwatch.GetTimestamp();
                await sender.SendAsync(new("send", "Hello", sender.Friend, SendId: sendId, AsName: accounts[i].Character), token);
                var sent = await sender.UntilAsync(f => f.GetProperty("type").GetString() == "sent", token);
                Assert.Equal(sendId, sent.GetProperty("sendId").GetGuid());
                Assert.Equal(JsonValueKind.Null, sent.GetProperty("error").ValueKind);
                var id = sent.GetProperty("result").GetProperty("message").GetGuid();
                await recipient.UntilAsync(f => f.GetProperty("inboxChanged").GetBoolean(), token);
                await recipient.SendAsync(new("inbox"), token);
                var mail = await recipient.UntilAsync(f => f.GetProperty("type").GetString() == "inbox", token);
                var delivery = mail.GetProperty("inbox").GetProperty("delivery");
                Assert.Equal(1, delivery.GetArrayLength());
                Assert.Equal(id, delivery[0].GetProperty("id").GetGuid());
                await recipient.SendAsync(new("delivered", Ids: [id]), token);
                await sender.UntilAsync(f => f.GetProperty("receiptsChanged").GetBoolean(), token);
                letters[pair] = Stopwatch.GetElapsedTime(start).TotalMilliseconds;
            });
            phases.Add(timer.Finish("mail", letters));
            await using var check = db.CreateCommand("select count(*)::int from private_messages where receipt = 1 and published = 1");
            Assert.Equal(letters.Length, await check.ExecuteScalarAsync(ct));

            // Confirm the whole check path through the owner's new mail settings.
            var checks = new double[players];
            timer = new Measurement();
            var changed = Stopwatch.GetTimestamp();
            directory.MuteAll();
            await Task.WhenAll(clients.Select(async (client, i) =>
            {
                await client.SendAsync(new("hint"), ct);
                await client.UntilAsync(f => f.GetProperty("mail").ValueKind == JsonValueKind.Object
                    && f.GetProperty("mail").GetProperty("mutedUntil").ValueKind == JsonValueKind.String, ct);
                checks[i] = Stopwatch.GetElapsedTime(changed).TotalMilliseconds;
            }));
            phases.Add(timer.Finish("heartbeat", checks));
            return phases.ToArray();
        }
        finally
        {
            foreach (var phase in phases)
            {
                output.WriteLine(phase.ToString());
            }

            // Let the single listener close first. Client-initiated TCP shutdown leaves
            // thousands of ephemeral ports in TIME_WAIT across consecutive runs.
            try
            {
                await app.StopAsync(CancellationToken.None);
            }
            finally
            {
                foreach (var client in clients)
                {
                    client.Dispose();
                }
            }
        }
    }
}
