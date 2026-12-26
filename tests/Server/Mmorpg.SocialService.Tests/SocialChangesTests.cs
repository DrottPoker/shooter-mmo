using System.Collections.Concurrent;
using System.Net.Http.Json;
using Microsoft.Extensions.Logging.Abstractions;
using Mmorpg.Server.Common.Social;
using Mmorpg.Testing;
using Npgsql;

namespace Mmorpg.SocialService.Tests;

// SocialService learns from DirectoryService which accounts changed instead of asking for every one. Any
// exchange and any check may be lost, so a change waits until a check answered it, its confirmation is
// repeated until an exchange succeeded, and a connection that nobody vouches for is not trusted long.
public sealed class SocialChangesTests
{
    // Within this time every new connection makes its first check.
    private const long FirstCheck = 2_000;

    // The change asks for one check, however often DirectoryService repeats it, and nobody else is checked
    // for it. The check answers what is true now, and only then is the change confirmed.
    [PostgresIntegrationFact]
    public async Task ANamedChangeMakesOnlyThatAccountsCheckDueAtOnce()
    {
        await using var social = await ConnectedAsync(3);
        var (hub, now) = (social.Hub, social.Now + 4_000);
        var changed = social.Peers[1];
        Assert.Empty(hub.Due(now, 250));

        hub.Learn(new([new(changed.Id, 5)], []), [], now);
        var due = hub.Due(now, 250);
        hub.Learn(new([new(changed.Id, 5)], []), [], now + 100);

        Assert.Equal([changed], due);
        Assert.Empty(hub.Due(now + 100, 250));
        Assert.Empty(hub.Confirmations());
        hub.Apply(due, [changed.Answered with { Character = "Alt" }], now);
        Assert.Equal("Alt", changed.Answered.Character);
        Assert.Equal([new SocialAccountChange(changed.Id, 5)], hub.Confirmations());
        Assert.Empty(hub.Due(now + FirstCheck, 250));
    }

    // An account session that ended is such a change: its check no longer knows the session, which
    // closes the connection. A change of an account without a connection is confirmed as it is, since a
    // connection that comes later makes a check of its own.
    [PostgresIntegrationFact]
    public async Task ACheckThatNoLongerKnowsTheSessionClosesTheConnection()
    {
        await using var social = await ConnectedAsync(2);
        var (hub, now) = (social.Hub, social.Now + 4_000);
        var ended = social.Peers[0];
        var change = new SocialAccountChange(ended.Id, 5);

        hub.Learn(new([change], []), [], now);
        hub.Apply(hub.Due(now, 250), [], now);
        Assert.True(ended.Closed);
        Assert.False(social.Peers[1].Closed);

        hub.Detach(ended);
        hub.Learn(new([change], []), [], now + FirstCheck);
        Assert.Equal([change], hub.Confirmations());
    }

    // The exchange that carried the confirmation may be lost on its way there or back, so the
    // confirmation goes again until an exchange succeeded.
    [Fact]
    public void AConfirmationIsRepeatedUntilAnExchangeSucceeded()
    {
        using var http = new HttpClient();
        var hub = new SocialHub(null!, new DirectoryGateway(http));
        var change = new SocialAccountChange(Guid.NewGuid(), 5);
        var now = Environment.TickCount64;
        hub.Learn(new([change], []), [], now);

        var lost = hub.Confirmations();
        var delivered = hub.Confirmations();
        Assert.Equal([change], lost);
        Assert.Equal([change], delivered);

        // A newer change whose confirmation the exchange did not carry waits for the next one.
        var newer = change with { Revision = 6 };
        hub.Learn(new([newer], []), delivered, now + 2_000);
        Assert.Equal([newer], hub.Confirmations());
        hub.Learn(new([], []), hub.Confirmations(), now + 4_000);
        Assert.Empty(hub.Confirmations());
    }

    // The check that was on its way may have been answered before the second change happened, so its
    // answer confirms only the first one, and the second gets a check of its own.
    [PostgresIntegrationFact]
    public async Task AChangeThatComesWhileACheckIsOnItsWayIsNotConfirmedByItsAnswer()
    {
        await using var social = await ConnectedAsync(1);
        var (hub, now, peer) = (social.Hub, social.Now + 4_000, social.Peers[0]);
        hub.Learn(new([new(peer.Id, 5)], []), [], now);
        var first = hub.Due(now, 250);

        hub.Learn(new([new(peer.Id, 6)], []), [], now + 100);
        hub.Apply(first, [peer.Answered], now);

        Assert.Equal([new SocialAccountChange(peer.Id, 5)], hub.Confirmations());
        var second = hub.Due(now + 200, 250);
        Assert.Equal([peer], second);
        hub.Apply(second, [peer.Answered], now + 200);
        Assert.Equal([new SocialAccountChange(peer.Id, 6)], hub.Confirmations());
        Assert.Empty(hub.Due(now + 300, 250));
    }

    // A lost check confirms nothing and goes again two seconds later. Successful exchanges do not
    // vouch for the connection meanwhile, since they say that its account changed: it is hidden and
    // closed like one that nobody vouches for, while the other connection is unaffected.
    [PostgresIntegrationFact]
    public async Task AChangeWhoseCheckKeepsFailingWaitsForItAndIsNotTrustedForLong()
    {
        await using var social = await ConnectedAsync(2);
        var (hub, start) = (social.Hub, social.Now + 4_000);
        var (changed, other) = (social.Peers[0], social.Peers[1]);
        hub.Learn(new([], []), [], start);

        for (long at = 0; at <= 44_000; at += 2_000)
        {
            hub.Learn(new([new(changed.Id, 5)], ["north"]), [], start + at);
            var due = hub.Due(start + at, 250);
            Assert.Equal([changed], due);
            Assert.Equal(at < 15_000, Shown(changed));
            hub.Apply(due, null, start + at);
            Assert.Empty(hub.Due(start + at + 1_999, 250));
            Assert.Empty(hub.Confirmations());
        }

        hub.Due(start + 45_000, 0);
        Assert.True(changed.Closed);
        Assert.False(other.Closed);
        Assert.True(Shown(other));
    }

    // One exchange that left no change behind vouches for every connection. Without one, the places
    // are unknown after 15 seconds, and the next one shows them again without a check. After 45 seconds
    // the connections close, since an account session may have ended without a word.
    [PostgresIntegrationFact]
    public async Task ExchangesThatFailHideThePlaceAndCloseTheConnectionsUnlessOneSucceedsInTime()
    {
        await using var social = await ConnectedAsync(2);
        var (hub, start) = (social.Hub, social.Now + 4_000);
        hub.Learn(new([], ["north"]), [], start);

        hub.Due(start + 14_999, 0);
        Assert.All(social.Peers, peer => Assert.True(Shown(peer)));
        hub.Due(start + 15_000, 0);
        Assert.All(social.Peers, peer => Assert.False(Shown(peer)));
        hub.Due(start + 44_000, 0);
        Assert.All(social.Peers, peer => Assert.False(peer.Closed));

        hub.Learn(new([], ["north"]), [], start + 44_000);
        Assert.All(social.Peers, peer => Assert.True(Shown(peer)));
        Assert.Empty(hub.Due(start + 45_000, 250));
        Assert.All(social.Peers, peer => Assert.True(Shown(peer)));

        hub.Due(start + 44_000 + 44_999, 0);
        Assert.All(social.Peers, peer => Assert.False(peer.Closed));
        hub.Due(start + 44_000 + 45_000, 0);
        Assert.All(social.Peers, peer => Assert.True(peer.Closed));
    }

    // An answer with as many changes as one may hold may have left others behind, so it vouches for
    // nobody, and the next exchange goes at once.
    [PostgresIntegrationFact]
    public async Task AnExchangeWithoutRoomForAllChangesVouchesForNobody()
    {
        await using var social = await ConnectedAsync(1);
        var (hub, start, peer) = (social.Hub, social.Now + 4_000, social.Peers[0]);
        hub.Learn(new([], ["north"]), [], start);
        var full = Changes(SocialChanges.MaximumChanges);

        Assert.True(hub.Learn(new(full, ["north"]), [], start + 14_000));
        hub.Due(start + 15_000, 0);
        Assert.False(Shown(peer));

        Assert.False(hub.Learn(new([], ["north"]), hub.Confirmations(), start + 15_100));
        Assert.True(Shown(peer));
    }

    // The worker of the Shard stopped answering, so nobody is in its World as far as DirectoryService knows.
    // One exchange says so for everyone there, and the next one that names the Shard brings the places
    // back. A connection that comes meanwhile is treated alike.
    [PostgresIntegrationFact]
    public async Task AShardThatGoesOfflineHidesItsPlacesWithoutACheck()
    {
        await using var social = await ConnectedAsync(3, i => i < 2 ? "north" : "south");
        var (hub, now) = (social.Hub, social.Now + 4_000);
        hub.Learn(new([], ["north", "south"]), [], now);
        Assert.All(social.Peers, peer => Assert.Equal("world", peer.Project(Edge).Status));

        hub.Learn(new([], ["south"]), [], now + 2_000);
        var late = await social.AttachAsync("north");
        Assert.All([social.Peers[0], social.Peers[1], late], peer =>
        {
            Assert.Equal("select", peer.Project(Edge).Status);
            Assert.False(Shown(peer));
        });
        Assert.True(Shown(social.Peers[2]));

        hub.Learn(new([], ["north", "south"]), [], now + 4_000);
        Assert.All([.. social.Peers, late], peer => Assert.True(Shown(peer)));
        Assert.DoesNotContain(hub.Due(now + 4_000, 250), social.Peers.Contains);
    }

    // The point of the exchange: a crowd that nothing happens to costs one small request every two
    // seconds. The regular check, for what no change named, comes after about ten minutes, and
    // connections that came at different times share its requests.
    [PostgresIntegrationFact]
    public async Task WithoutChangesAThousandConnectionsAreCheckedAgainOnlyAfterTenMinutesAndInFewRequests()
    {
        const int Count = 1_000;
        await using var social = await ConnectedAsync(Count);
        var hub = social.Hub;
        var start = social.Now + 4_000;
        var rounds = new List<SocialPeer[]>();

        // Twenty groups are checked at different times within ten seconds.
        foreach (var group in social.Peers.Chunk(Count / 20))
        {
            hub.Learn(new([.. group.Select(peer => new SocialAccountChange(peer.Id, 1))], ["north"]), hub.Confirmations(), start);
            hub.Apply(hub.Due(start, Count), [.. group.Select(peer => peer.Answered)], start);
            start += 500;
        }

        for (var now = start; now < start + 615_000; now += 2_000)
        {
            hub.Learn(new([], ["north"]), [], now);
            if (hub.Due(now, Count) is { Length: > 0 } due)
            {
                Assert.True(now >= start + 60_000, "A connection was checked again within its first minute.");
                hub.Apply(due, [.. due.Select(peer => peer.Answered)], now);
                rounds.Add(due);
            }
        }

        // Every connection once, all of them in at most two of the ten second slots.
        Assert.InRange(rounds.Count, 1, 2);
        Assert.Equal(Count, rounds.Sum(due => due.Length));
        Assert.Equal(Count, rounds.SelectMany(due => due).Distinct().Count());
        Assert.All(social.Peers, peer => Assert.True(Shown(peer)));
    }

    // The loop that exchanges: an answer that was full is followed at once by the next exchange, which
    // confirms it, and one that got lost by another with the same confirmations two seconds later.
    [PostgresIntegrationFact]
    public async Task TheExchangeGoesOnAtOnceWhileMoreChangesWaitAndRepeatsWhatGotLost()
    {
        var changes = Changes(SocialChanges.MaximumChanges);
        var directoryService = new ExchangeHandler(exchange => exchange switch
        {
            1 => new SocialChanges(changes, []),
            2 => null,
            _ => new SocialChanges([], [])
        });
        using var http = new HttpClient(directoryService) { BaseAddress = new Uri("http://directory-service.test/") };
        // Nobody confirms a change without the database, which knows whose connection it concerns.
        await using var lease = await PostgresTestDatabase.LeaseAsync(PrivateMessageTests.Template);
        await using var db = NpgsqlDataSource.Create(SocialStore.Connect(lease.ConnectionString));
        var store = new SocialStore(db);
        var directory = new DirectoryGateway(http);
        using var maintenance = new SocialMaintenance(
            new SocialHub(store, directory), store, directory, NullLogger<SocialMaintenance>.Instance);

        await maintenance.StartAsync(TestContext.Current.CancellationToken);
        await directoryService.WaitForExchangesAsync(4);
        await maintenance.StopAsync(TestContext.Current.CancellationToken);

        var exchanges = directoryService.Exchanges.ToArray();
        Assert.Empty(exchanges[0].Confirmed);
        Assert.Equal(changes.ToHashSet(), exchanges[1].Confirmed.ToHashSet());
        Assert.Equal(changes.ToHashSet(), exchanges[2].Confirmed.ToHashSet());
        Assert.Empty(exchanges[3].Confirmed);
        Assert.InRange(exchanges[1].At - exchanges[0].At, 0, 1_500);
    }

    // The restart of a whole region changes every connected account at once, more than an answer
    // holds. After a full answer the next exchange goes as soon as the checks confirmed some and not
    // at the next interval, or the places would turn unknown and the connections close before their
    // turn came. After an answer that had room left nothing waits, so that one takes the interval.
    [PostgresIntegrationFact]
    public async Task ManyChangedConnectionsAreCheckedWithoutWaitingForTheNextInterval()
    {
        const int Count = 3 * SocialChanges.MaximumChanges;
        await using var social = await ConnectedAsync(Count);
        var directoryService = new ChangedAccountsHandler(social.Peers);
        using var http = new HttpClient(directoryService) { BaseAddress = new Uri("http://directory-service.test/") };
        using var maintenance = new SocialMaintenance(
            social.Hub, social.Store, new DirectoryGateway(http), NullLogger<SocialMaintenance>.Instance);

        await maintenance.StartAsync(TestContext.Current.CancellationToken);
        await directoryService.WaitUntilConfirmedAsync();
        await maintenance.StopAsync(TestContext.Current.CancellationToken);

        var exchanges = directoryService.Exchanges.ToArray();
        Assert.InRange(exchanges.Length, 4, int.MaxValue);
        var waits = exchanges.Zip(exchanges.Skip(1))
            .Where(pair => pair.First.Full)
            .Select(pair => pair.Second.At - pair.First.At)
            .ToArray();
        // The average, so that one stall of a busy computer does not look like the interval.
        Assert.InRange(waits.Average(), 0, 1_000);
        Assert.All(social.Peers, peer => Assert.False(peer.Closed));
    }

    private static readonly Contact Edge = new(Guid.NewGuid(), Guid.NewGuid(), "Hero", "friend", null);

    // Whether a friend sees where the account plays.
    private static bool Shown(SocialPeer peer) => peer.Project(Edge).Shard is not null;

    private static SocialAccountChange[] Changes(int count) =>
        [.. Enumerable.Range(1, count).Select(revision => new SocialAccountChange(Guid.NewGuid(), revision))];

    // A hub with connections that all made their first check, at Now + FirstCheck.
    private static async Task<Social> ConnectedAsync(int count, Func<int, string>? shardOf = null)
    {
        var social = new Social(await PostgresTestDatabase.LeaseAsync(PrivateMessageTests.Template));
        var peers = new SocialPeer[count];
        await Parallel.ForEachAsync(
            Enumerable.Range(0, count),
            new ParallelOptions { MaxDegreeOfParallelism = 16, CancellationToken = TestContext.Current.CancellationToken },
            async (i, _) => peers[i] = await social.AttachAsync(shardOf?.Invoke(i) ?? "north"));
        social.Peers = peers;
        social.Now = Environment.TickCount64;
        var sent = social.Now + FirstCheck;
        social.Hub.Learn(new([], ["north", "south"]), [], sent);
        var due = social.Hub.Due(sent, count);
        Assert.Equal(count, due.Length);
        social.Hub.Apply(due, [.. due.Select(peer => peer.Answered)], sent);
        return social;
    }

    private sealed class Social : IAsyncDisposable
    {
        private readonly PostgresTestDatabaseLease lease;
        private readonly NpgsqlDataSource db;
        private readonly HttpClient http = new();
        private readonly ConcurrentBag<CancellationTokenSource> lifetimes = [];

        public Social(PostgresTestDatabaseLease lease)
        {
            this.lease = lease;
            db = NpgsqlDataSource.Create(lease.ConnectionString);
            Store = new SocialStore(db);
            Hub = new SocialHub(Store, new DirectoryGateway(http));
        }

        public SocialStore Store { get; }

        public SocialHub Hub { get; }

        public SocialPeer[] Peers { get; set; } = [];

        // When the last connection was made. The tests go on from here without waiting.
        public long Now { get; set; }

        public async Task<SocialPeer> AttachAsync(string shard)
        {
            var account = new SocialAccount(Guid.NewGuid(), Guid.NewGuid(), ["Hero"], "Hero", shard, null, 1) { ShardId = shard };
            var lifetime = new CancellationTokenSource();
            lifetimes.Add(lifetime);
            return (await Hub.AttachAsync(account, Environment.TickCount64, lifetime))!;
        }

        public async ValueTask DisposeAsync()
        {
            foreach (var lifetime in lifetimes)
            {
                lifetime.Dispose();
            }

            http.Dispose();
            await db.DisposeAsync();
            await lease.DisposeAsync();
        }
    }

    // A DirectoryService that knows of one change for every peer's account, names as many as an answer
    // holds until each is confirmed, and answers the checks one after the other, as under load, so
    // an exchange confirms a part of the last answer.
    private sealed class ChangedAccountsHandler(SocialPeer[] peers) : HttpMessageHandler
    {
        private readonly Lock gate = new();
        private readonly Dictionary<Guid, SocialAccount> sessions =
            peers.ToDictionary(peer => peer.Answered.SessionId, peer => peer.Answered);
        private readonly HashSet<SocialAccountChange> open =
            [.. peers.Select((peer, index) => new SocialAccountChange(peer.Id, index + 1))];
        private readonly TaskCompletionSource confirmed = new(TaskCreationOptions.RunContinuationsAsynchronously);
        private int checks;

        // When each exchange came, and whether its answer was full.
        public ConcurrentQueue<(long At, bool Full)> Exchanges { get; } = [];

        public Task WaitUntilConfirmedAsync() =>
            confirmed.Task.WaitAsync(TimeSpan.FromSeconds(30), TestContext.Current.CancellationToken);

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            if (request.RequestUri!.AbsolutePath == "/sessions")
            {
                var check = (await request.Content!.ReadFromJsonAsync<SocialSessions>(ct))!;
                await Task.Delay(100 * (Interlocked.Increment(ref checks) % 4), ct);
                return Json(check.Sessions.Select(id => sessions[id]).ToArray());
            }

            var at = Environment.TickCount64;
            var exchange = (await request.Content!.ReadFromJsonAsync<SocialChangesRequest>(ct))!;
            lock (gate)
            {
                open.ExceptWith(exchange.Confirmed);
                Exchanges.Enqueue((at, open.Count >= SocialChanges.MaximumChanges));
                if (open.Count == 0)
                {
                    confirmed.TrySetResult();
                }

                return Json(new SocialChanges([.. open.Take(SocialChanges.MaximumChanges)], ["north"]));
            }
        }

        private static HttpResponseMessage Json<T>(T value) => new() { Content = JsonContent.Create(value) };
    }

    // Answers the exchange of the given number, the first being 1, or loses it for null.
    private sealed class ExchangeHandler(Func<int, SocialChanges?> answer) : HttpMessageHandler
    {
        public ConcurrentQueue<(long At, SocialAccountChange[] Confirmed)> Exchanges { get; } = [];

        public async Task WaitForExchangesAsync(int count)
        {
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);
            timeout.CancelAfter(TimeSpan.FromSeconds(15));
            while (Exchanges.Count < count)
            {
                await Task.Delay(10, timeout.Token);
            }
        }

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            var exchange = (await request.Content!.ReadFromJsonAsync<SocialChangesRequest>(ct))!;
            Assert.Equal("/changes", request.RequestUri!.AbsolutePath);
            Exchanges.Enqueue((Environment.TickCount64, exchange.Confirmed));
            return new HttpResponseMessage
            {
                Content = JsonContent.Create(answer(Exchanges.Count)
                    ?? throw new HttpRequestException("DirectoryService cannot be reached."))
            };
        }
    }
}
