using System.Text.Json;
using Mmorpg.Server.Common.Social;
using Mmorpg.Testing;
using Npgsql;

namespace Mmorpg.SocialService.Tests;

public sealed class SocialTests
{
    private static readonly PostgresTestTemplate Template = new("social", async connectionString =>
    {
        await using var db = NpgsqlDataSource.Create(connectionString);
        await using var command = db.CreateCommand(string.Concat(SocialSchema.All.Select(migration => migration.Sql)));
        await command.ExecuteNonQueryAsync();
    });

    [PostgresIntegrationFact]
    public async Task AccountBlockRemovesFriendsRejectsBothDirectionsAndRetriesUntilAcknowledged()
    {
        await using var lease = await PostgresTestDatabase.LeaseAsync(Template);
        await using var db = NpgsqlDataSource.Create(SocialStore.Connect(lease.ConnectionString));
        var store = new SocialStore(db);
        var first = new SocialCharacter(Guid.NewGuid(), "First");
        var second = new SocialCharacter(Guid.NewGuid(), "Second");
        var a = first.AccountId;
        var b = second.AccountId;
        Assert.False(await store.ChangeAsync(a, "request", default, first, first.Name, default));
        Assert.True(await store.ChangeAsync(a, "request", default, second, first.Name, default));
        var incoming = Assert.Single((await store.LoadAsync(b, default)).Contacts);
        Assert.Equal("incoming", incoming.Kind);
        Assert.False(await store.ChangeAsync(a, "accept", incoming.Id, second, null, default));
        Assert.True(await store.ChangeAsync(b, "accept", incoming.Id, first, null, default));
        Assert.Equal("friend", Assert.Single((await store.LoadAsync(a, default)).Contacts).Kind);
        Assert.True(await store.ChangeAsync(a, "block", default, second, null, default));
        Assert.Empty((await store.LoadAsync(b, default)).Contacts);
        Assert.False(await store.ChangeAsync(a, "request", default, second, first.Name, default));
        Assert.False(await store.ChangeAsync(b, "request", default, first, "Alternate", default));

        var pending = Assert.Single(await new SocialStore(db).PendingAsync(default));
        Assert.Equal(b, Assert.Single(pending.Accounts));
        var block = Assert.Single((await store.LoadAsync(a, default)).Contacts);
        Assert.Equal("block", block.Kind);
        Assert.True(await store.ChangeAsync(a, "unblock", block.Id, second, null, default));
        await store.AcknowledgeAsync(pending, default);
        Assert.True((await store.LoadAsync(a, default)).Pending);
        var empty = Assert.Single(await store.PendingAsync(default));
        Assert.Empty(empty.Accounts);
        Assert.Equal(2, empty.Revision);
        await store.AcknowledgeAsync(empty, default);
        Assert.Empty(await store.PendingAsync(default));
        Assert.False((await store.LoadAsync(a, default)).Pending);

        // DirectoryService's database went back to before the filter, so the player's next connection
        // sends it again. One that has it, or does not say, changes nothing.
        Assert.False((await store.LoadAsync(a, default, blockRevision: 2)).Pending);
        Assert.True((await store.LoadAsync(a, default, blockRevision: 1)).Pending);
        var again = Assert.Single(await store.PendingAsync(default));
        Assert.Equal(2, again.Revision);
        await store.AcknowledgeAsync(again, default);
        Assert.False((await store.LoadAsync(a, default)).Pending);

        // This database went back instead, to before revisions that the directory has. The next
        // connection sends the filter with a revision that the directory takes.
        Assert.True((await store.LoadAsync(a, default, blockRevision: 5)).Pending);
        var ahead = Assert.Single(await store.PendingAsync(default));
        Assert.Equal(6, ahead.Revision);
        await store.AcknowledgeAsync(ahead, default);

        // So does one that was changed after it went back, up to the revision of another list.
        Assert.True(await store.ChangeAsync(a, "block", default, second, null, default));
        Assert.True((await store.LoadAsync(a, default, blockRevision: 7)).Pending);
        Assert.Equal(8, Assert.Single(await store.PendingAsync(default)).Revision);
    }

    [PostgresIntegrationFact]
    public async Task ReciprocalRequestsExpireAndNeverDuplicate()
    {
        await using var lease = await PostgresTestDatabase.LeaseAsync(Template);
        await using var db = NpgsqlDataSource.Create(SocialStore.Connect(lease.ConnectionString));
        var store = new SocialStore(db);
        var a = new SocialCharacter(Guid.NewGuid(), "First");
        var b = new SocialCharacter(Guid.NewGuid(), "Second");
        var results = await Task.WhenAll(
            store.ChangeAsync(a.AccountId, "request", default, b, a.Name, default),
            store.ChangeAsync(b.AccountId, "request", default, a, b.Name, default));
        Assert.Single(results, success => success);
        await using var expire = db.CreateCommand("update contacts set expires_at = now()");
        await expire.ExecuteNonQueryAsync();
        Assert.Empty((await store.LoadAsync(a.AccountId, default)).Contacts);
        Assert.Equal(2, (await store.ExpireAsync(default)).Length);
    }

    [PostgresIntegrationFact]
    public async Task HiddenReconnectAndOldRepliesCannotRevealLocationOrResetTheDeadline()
    {
        await using var lease = await PostgresTestDatabase.LeaseAsync(Template);
        await using var db = NpgsqlDataSource.Create(SocialStore.Connect(lease.ConnectionString));
        var store = new SocialStore(db);
        using var http = new HttpClient();
        var hub = new SocialHub(store, new DirectoryGateway(http));
        var account = new SocialAccount(Guid.NewGuid(), Guid.NewGuid(), ["Alt"], "Alt", "Shard", null, 1);
        var edge = new Contact(Guid.NewGuid(), account.AccountId, "Hero", "friend", DateTime.UtcNow.AddDays(-1));
        var now = Environment.TickCount64;
        using var old = new CancellationTokenSource();
        using var current = new CancellationTokenSource();
        var first = (await hub.AttachAsync(account, now, old))!;
        await hub.HandleAsync(first, new Intent("visibility", "invisible"), default);
        var peer = (await hub.AttachAsync(account with { Generation = 2 }, now, current))!;
        Assert.True(first.Closed);
        Assert.Equal(SocialPeer.Offline(edge), peer.Project(edge));
        Assert.Null(await hub.AttachAsync(account, now, current));
        hub.Apply([first], [], now);
        Assert.False(peer.Closed);
        await hub.HandleAsync(peer, new Intent("visibility", "dnd"), default);
        Assert.Equal("dnd", peer.Project(edge).Status);
        Assert.Equal("Shard", peer.Project(edge).Shard);
        await hub.HandleAsync(peer, new Intent("visibility", "visible"), default);
        await hub.HandleAsync(peer, new Intent("activity", "away"), default);
        Assert.Equal("away", peer.Project(edge).Status);
        await hub.HandleAsync(peer, new Intent("activity", "active"), default);
        Assert.Equal("world", peer.Project(edge).Status);
        Assert.Empty(hub.Due(now + 15_000, 0));
        var unknown = peer.Project(edge);
        Assert.Equal("online", unknown.Status);
        Assert.Null(unknown.Character);
        Assert.Null(unknown.Shard);
        Assert.DoesNotContain(account.AccountId.ToString(), JsonSerializer.Serialize(unknown));
        Assert.Single(hub.Due(now + 44_999, 250));
        hub.Due(now + 45_000, 0);
        Assert.True(peer.Closed);
    }

    [Fact]
    public void SlowReaderCoalescesPresenceButCannotAccumulateUnboundedNotices()
    {
        using var lifetime = new CancellationTokenSource();
        var peer = new SocialPeer(new(Guid.NewGuid(), Guid.NewGuid(), [], null, null, null, 1),
            new("visible", false, []), 0, lifetime);
        for (var i = 0; i < 10_000; i++)
        {
            peer.Wake();
        }
        Assert.False(peer.Closed);
        for (var i = 0; i <= 32; i++)
        {
            peer.Notify("limited");
        }
        Assert.True(peer.Closed);
    }

    [PostgresIntegrationFact]
    public async Task QueuedPresenceUsesTheLatestVisibilityAndNeverRestoresARemovedFriend()
    {
        await using var lease = await PostgresTestDatabase.LeaseAsync(Template);
        await using var db = NpgsqlDataSource.Create(SocialStore.Connect(lease.ConnectionString));
        var store = new SocialStore(db);
        using var http = new HttpClient();
        var hub = new SocialHub(store, new DirectoryGateway(http));
        using var reader = new SocialFrameReader();
        using var owner = new CancellationTokenSource();
        using var first = new CancellationTokenSource();
        using var second = new CancellationTokenSource();
        var ct = TestContext.Current.CancellationToken;
        static SocialAccount Account(string name) =>
            new(Guid.NewGuid(), Guid.NewGuid(), [name], name, "North", null, 1);
        var a = Account("Ash");
        var b = Account("Bee");
        var c = Account("Cee");
        var ab = await PrivateMessageTests.BefriendAsync(store, a.AccountId, b.AccountId);
        var ac = await PrivateMessageTests.BefriendAsync(store, a.AccountId, c.AccountId);
        var now = Environment.TickCount64;
        var viewer = (await hub.AttachAsync(a, now, owner))!;
        await hub.Send(viewer, reader, ct)!;
        var bee = (await hub.AttachAsync(b, now, first))!;
        var cee = (await hub.AttachAsync(c, now, second))!;
        await hub.HandleAsync(bee, new("activity", "away"), ct);
        await hub.HandleAsync(cee, new("activity", "away"), ct);
        await hub.Send(viewer, reader, ct)!;
        var rows = reader.Last.GetProperty("rows");
        Assert.Equal(2, rows.GetArrayLength());
        Assert.All(rows.EnumerateArray(), row => Assert.Equal("away", row.GetProperty("status").GetString()));

        await hub.HandleAsync(bee, new("activity", "active"), ct);
        await hub.HandleAsync(bee, new("visibility", "invisible"), ct);
        await hub.Send(viewer, reader, ct)!;
        var hidden = Assert.Single(reader.Last.GetProperty("rows").EnumerateArray());
        Assert.Equal(ab, hidden.GetProperty("id").GetGuid());
        Assert.Equal("offline", hidden.GetProperty("status").GetString());
        Assert.Equal(JsonValueKind.Null, hidden.GetProperty("shard").ValueKind);
        Assert.Equal(JsonValueKind.String, hidden.GetProperty("lastVisible").ValueKind);

        await hub.HandleAsync(cee, new("activity", "active"), ct);
        await hub.HandleAsync(viewer, new("remove", Id: ac), ct);
        await hub.Send(viewer, reader, ct)!;
        Assert.Equal(ac, Assert.Single(reader.Last.GetProperty("removed").EnumerateArray()).GetGuid());
        Assert.All(reader.Last.GetProperty("rows").EnumerateArray(), row =>
        {
            Assert.Equal(ab, row.GetProperty("id").GetGuid());
            Assert.Equal("offline", row.GetProperty("status").GetString());
        });
        Assert.Null(hub.Send(viewer, reader, ct));
    }
}
