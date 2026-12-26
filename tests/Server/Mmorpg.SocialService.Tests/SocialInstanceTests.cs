using System.Collections.Concurrent;
using System.Net.Http.Json;
using System.Text.Json;
using Mmorpg.Server.Common.Social;
using Mmorpg.Testing;
using Npgsql;

namespace Mmorpg.SocialService.Tests;

// Accounts on different instances, which meet only in the database. The tests say when an instance writes
// and reads its notes, so every order of events is one that they chose.
public sealed class SocialInstanceTests
{
    [PostgresIntegrationFact]
    public async Task AFriendOnAnotherInstanceLooksExactlyLikeOneHere()
    {
        await using var game = await Game.StartAsync(2);
        var (ash, bee, cee) = (Game.Account("Ash"), Game.Account("Bee"), Game.Account("Cee"));
        await game.BefriendAsync(ash, bee);
        await game.BefriendAsync(ash, cee);
        var viewer = await game.ConnectAsync(ash, 0);
        Assert.Equal("offline", (await viewer.SeeAsync("Bee")).Status);

        var here = await game.ConnectAsync(cee, 0);
        var there = await game.ConnectAsync(bee, 1);
        async Task SameAsync(string status, string? shard)
        {
            await game.SettleAsync();
            var (near, far) = (await viewer.SeeAsync("Cee"), await viewer.SeeAsync("Bee"));
            Assert.Equal((status, shard), (near.Status, near.Shard));
            Assert.Equal((status, shard), (far.Status, far.Shard));
            Assert.Equal(near.LastVisible is null, far.LastVisible is null);
        }

        await SameAsync("world", "North");
        Assert.Equal("world", (await there.SeeAsync("Ash")).Status);
        foreach (var (action, value, status, shard) in new (string, string, string, string?)[]
        {
            ("activity", "away", "away", "North"), ("visibility", "dnd", "dnd", "North"),
            ("visibility", "invisible", "offline", null), ("activity", "active", "offline", null),
            ("visibility", "visible", "world", "North")
        })
        {
            await here.DoAsync(new(action, value));
            await there.DoAsync(new(action, value));
            await SameAsync(status, shard);
        }

        // The place moves, and then the player leaves.
        game.Move(here, "South");
        game.Move(there, "South");
        await SameAsync("world", "South");
        here.Leave();
        there.Leave();
        await SameAsync("offline", null);
        Assert.NotNull((await viewer.SeeAsync("Bee")).LastVisible);
    }

    // The answer of DirectoryService about the Shards reaches every instance, so nobody writes a row for it.
    [PostgresIntegrationFact]
    public async Task AShardThatStopsAnsweringHidesPlacesOnEveryInstanceWithoutAWrite()
    {
        await using var game = await Game.StartAsync(2);
        var (ash, bee) = (Game.Account("Ash"), Game.Account("Bee"));
        await game.BefriendAsync(ash, bee);
        var viewer = await game.ConnectAsync(ash, 0);
        await game.ConnectAsync(bee, 1);
        await game.SettleAsync();
        Assert.Equal("North", (await viewer.SeeAsync("Bee")).Shard);

        foreach (var hub in game.Hubs)
        {
            hub.Learn(new([], ["south"]), [], Environment.TickCount64);
        }

        Assert.Equal(("select", null), ((await viewer.SeeAsync("Bee")).Status, (await viewer.SeeAsync("Bee")).Shard));
        Assert.False(await game.Hubs[1].FlushAsync(default));
        Assert.Equal(0L, await game.CountAsync("notes"));
        foreach (var hub in game.Hubs)
        {
            hub.Learn(new([], ["north"]), [], Environment.TickCount64);
        }

        Assert.Equal("North", (await viewer.SeeAsync("Bee")).Shard);
    }

    [PostgresIntegrationFact]
    public async Task RequestsFriendshipsAndBlocksReachTheOtherInstance()
    {
        await using var game = await Game.StartAsync(2);
        var a = await game.ConnectAsync(Game.Account("Ash"), 0);
        var b = await game.ConnectAsync(Game.Account("Bee"), 1);
        await a.DoAsync(new("request", "Bee"));
        await game.SettleAsync();
        Assert.Equal("sent", (await a.SeeAsync("Bee")).Kind);
        var incoming = await b.SeeAsync("Ash");
        Assert.Equal("incoming", incoming.Kind);
        await b.DoAsync(new("accept", Id: incoming.Id));
        await game.SettleAsync();
        Assert.Equal(("friend", "world"), ((await a.SeeAsync("Bee")).Kind, (await a.SeeAsync("Bee")).Status));
        Assert.Equal(("friend", "world"), ((await b.SeeAsync("Ash")).Kind, (await b.SeeAsync("Ash")).Status));

        // What the blocker does next never reaches the blocked friend, also when its instance reads the
        // presence before it has read that the contacts changed.
        await a.DoAsync(new("block", Id: incoming.Id));
        await a.DoAsync(new("activity", "away"));
        await game.Hubs[0].FlushAsync(default);
        await game.ExecuteAsync($"""
            delete from notes;
            insert into notes (instance, kind, accounts)
            select '{game.Stores[1].Instance}', {(int)NoteKind.Presence}, array['{a.Peer.Id}'::uuid] from generate_series(1, 500);
            insert into notes (instance, kind, accounts)
            values ('{game.Stores[1].Instance}', {(int)NoteKind.Contacts}, array['{b.Peer.Id}'::uuid]);
            """);
        Assert.True(await game.Hubs[1].ReadAsync(default));
        await b.ReadAsync(waitForLoad: false);
        Assert.DoesNotContain(b.Shown, row => row.Name == "Ash" && row.Status == "away");
        await game.SettleAsync();
        Assert.False(await b.HasAsync("Ash"));
        Assert.Equal("block", (await a.SeeAsync("Bee")).Kind);

        await b.DoAsync(new("request", "Ash"));
        await game.SettleAsync();
        Assert.False(await b.HasAsync("Ash"));
        Assert.Contains("unavailable", b.Notices);
    }

    [PostgresIntegrationFact]
    public async Task MessagesAndReceiptsTravelAndASecondCopyOfASendChangesNothing()
    {
        await using var game = await Game.StartAsync(2);
        var (ash, bee) = (Game.Account("Ash"), Game.Account("Bee"));
        var friendship = await game.BefriendAsync(ash, bee);
        var a = await game.ConnectAsync(ash, 0);
        var b = await game.ConnectAsync(bee, 1);
        await game.SettleAsync();
        await b.ReadAsync();
        b.InboxChanged = a.ReceiptsChanged = false;

        var send = new Intent("send", "Hello", friendship, SendId: Guid.NewGuid(), AsName: "Ash");
        await a.DoAsync(send);
        await a.DoAsync(send);
        await a.ReadAsync();
        Assert.Equal(2, a.Sent.Count);
        Assert.Single(a.Sent.Distinct());
        await game.SettleAsync();
        await b.ReadAsync();
        Assert.True(b.InboxChanged);
        var letter = Assert.Single(await b.InboxAsync());

        await b.DoAsync(new("read", Ids: [letter]));
        await game.SettleAsync();
        await a.ReadAsync();
        Assert.True(a.ReceiptsChanged);

        // An invisible reader gives no receipt, on any instance.
        await b.DoAsync(new("visibility", "invisible"));
        await a.DoAsync(send with { SendId = Guid.NewGuid() });
        await game.SettleAsync();
        await a.ReadAsync();
        a.ReceiptsChanged = false;
        await b.DoAsync(new("read", Ids: await b.InboxAsync()));
        await game.SettleAsync();
        await a.ReadAsync();
        Assert.False(a.ReceiptsChanged);

        // A send whose confirmation got lost is confirmed also when a new one is no longer allowed.
        await b.DoAsync(new("block", Id: friendship));
        await game.SettleAsync();
        await a.DoAsync(send);
        await a.DoAsync(send with { Value = "Other" });
        await a.DoAsync(send with { SendId = Guid.NewGuid() });
        await a.ReadAsync();
        Assert.Equal([a.Sent[0], Guid.Empty, Guid.Empty], a.Sent[^3..]);
    }

    [PostgresIntegrationFact]
    public async Task ASecondCopyOfASendDoesNotWakeTheRecipientOnTheSameInstance()
    {
        await using var game = await Game.StartAsync(1);
        var (ash, bee) = (Game.Account("Ash"), Game.Account("Bee"));
        var friendship = await game.BefriendAsync(ash, bee);
        var a = await game.ConnectAsync(ash, 0);
        var b = await game.ConnectAsync(bee, 0);
        await game.SettleAsync();
        var send = new Intent("send", "Hello", friendship, SendId: Guid.NewGuid(), AsName: "Ash");
        await a.DoAsync(send);
        await b.ReadAsync();
        Assert.True(b.InboxChanged);

        b.InboxChanged = false;
        await a.DoAsync(send);
        await a.ReadAsync();
        await b.ReadAsync();
        Assert.Single(a.Sent.Distinct());
        Assert.False(b.InboxChanged);
    }

    [PostgresIntegrationFact]
    public async Task AStrangerOnAnotherInstanceIsReachedOnlyWhileItWantsTo()
    {
        await using var game = await Game.StartAsync(2);
        var a = await game.ConnectAsync(Game.Account("Ash"), 0);
        var b = await game.ConnectAsync(Game.Account("Bee"), 1);
        async Task<bool> WriteAsync()
        {
            await a.DoAsync(new("send", "Hello", To: "Bee", SendId: Guid.NewGuid(), AsName: "Ash"));
            await a.ReadAsync();
            await game.ExecuteAsync("update preferences set next_send = null");
            return a.Sent[^1] != Guid.Empty;
        }

        Assert.False(await WriteAsync());
        await b.DoAsync(new("audience", "everyone"));
        Assert.True(await WriteAsync());
        await b.DoAsync(new("visibility", "invisible"));
        Assert.False(await WriteAsync());
        await b.DoAsync(new("visibility", "visible"));
        Assert.True(await WriteAsync());
        b.Leave();
        await game.SettleAsync();
        Assert.False(await WriteAsync());
    }

    // The older connection may still have commands on their way when the account is somewhere else.
    [PostgresIntegrationFact]
    public async Task ALoginThatMovesClosesTheOldConnectionWhoseLateCommandsChangeNothing()
    {
        await using var game = await Game.StartAsync(3);
        var (ash, bee) = (Game.Account("Ash"), Game.Account("Bee"));
        var friendship = await game.BefriendAsync(ash, bee);
        var viewer = await game.ConnectAsync(bee, 2);
        var old = await game.ConnectAsync(ash, 0);
        await game.SettleAsync();
        await viewer.SeeAsync("Ash");
        viewer.Shown.Clear();

        var moved = await game.ConnectAsync(ash with { Generation = 2 }, 1);
        Assert.False(old.Peer.Closed);
        await old.DoAsync(new("send", "Late", friendship, SendId: Guid.NewGuid(), AsName: "Ash"));
        await old.DoAsync(new("audience", "everyone"));
        await old.DoAsync(new("remove", Id: friendship));
        await old.DoAsync(new("visibility", "invisible"));
        Assert.True(old.Peer.Closed);
        await game.SettleAsync();
        old.Leave();
        await game.SettleAsync();

        Assert.False(moved.Peer.Closed);
        Assert.Equal(0L, await game.CountAsync("private_messages"));
        Assert.Equal(1L, await game.CountAsync("contacts"));
        Assert.Equal(0L, await game.CountAsync("preferences where everyone or visibility <> 'visible'"));
        Assert.Equal(1L, await game.CountAsync($"connections where account_id = '{ash.AccountId}'"));

        // The friend never saw the account offline, and the old ticket is worth nothing any more.
        Assert.Equal("world", (await viewer.SeeAsync("Ash")).Status);
        Assert.DoesNotContain(viewer.Shown, row => row.Status == "offline");
        Assert.Null(await game.TryConnectAsync(ash, 2));
        Assert.False(moved.Peer.Closed);
    }

    // Without any command of its own, the old connection closes when its instance reads the note.
    [PostgresIntegrationFact]
    public async Task AReplacedConnectionClosesByTheNoteAlone()
    {
        await using var game = await Game.StartAsync(2);
        var ash = Game.Account("Ash");
        var old = await game.ConnectAsync(ash, 0);
        await game.SettleAsync();
        var moved = await game.ConnectAsync(ash with { Generation = 2 }, 1);
        await game.SettleAsync();
        Assert.True(old.Peer.Closed);
        var back = await game.ConnectAsync(ash with { Generation = 3 }, 0);
        await game.SettleAsync();
        await game.SettleAsync();
        Assert.True(moved.Peer.Closed);
        Assert.False(back.Peer.Closed);
    }

    [PostgresIntegrationFact]
    public async Task AChangeIsCheckedWhereTheAccountIsAndConfirmedOnlyWhenThatInstanceWasTold()
    {
        await using var game = await Game.StartAsync(2);
        var a = await game.ConnectAsync(Game.Account("Ash"), 0);
        var b = await game.ConnectAsync(Game.Account("Bee"), 1);
        await game.SettleAsync();
        var now = Environment.TickCount64 + 4_000;
        foreach (var (hub, peer) in new[] { (game.Hubs[0], a.Peer), (game.Hubs[1], b.Peer) })
        {
            hub.Apply(hub.Due(now, 250), [peer.Answered], now);
        }

        SocialAccountChange[] changes = [new(a.Peer.Id, 5), new(b.Peer.Id, 6), new(Guid.NewGuid(), 7)];
        await game.Hubs[0].ExchangeAsync(new(changes, ["north"]), [], now, default);
        Assert.Equal(changes[1..].ToHashSet(), game.Hubs[0].Confirmations().ToHashSet());
        Assert.Equal([a.Peer], game.Hubs[0].Due(now, 250));

        // The other instance hears of no change, because it is confirmed, and must not trust that.
        await game.Hubs[1].ExchangeAsync(new([], ["north"]), [], now + 14_000, default);
        Assert.Equal([b.Peer], game.Hubs[1].Due(now + 14_000, 250));
        game.Hubs[1].Due(now + 15_000, 0);
        Assert.False(b.Peer.Known);
        game.Hubs[1].Apply([b.Peer], [b.Peer.Answered], now + 15_000);
        Assert.True(b.Peer.Known);

        // The same change once more, from the third instance that heard of it, is nothing new.
        await game.Hubs[0].ExchangeAsync(new([changes[1]], ["north"]), [], now + 15_100, default);
        await game.Hubs[1].ExchangeAsync(new([], ["north"]), [], now + 15_200, default);
        Assert.Empty(game.Hubs[1].Due(now + 15_200, 250));
    }

    [PostgresIntegrationFact]
    public async Task AnInstanceThatIsGoneIsCleanedUpAndOneThatReturnsStartsOver()
    {
        await using var game = await Game.StartAsync(2);
        var (ash, bee, cee) = (Game.Account("Ash"), Game.Account("Bee"), Game.Account("Cee"));
        await game.BefriendAsync(ash, bee);
        await game.BefriendAsync(ash, cee);
        var viewer = await game.ConnectAsync(ash, 0);
        var b = await game.ConnectAsync(bee, 1);
        var hidden = await game.ConnectAsync(cee, 1);
        await hidden.DoAsync(new("visibility", "invisible"));
        await game.SettleAsync();
        await viewer.SeeAsync("Bee");
        var before = await viewer.SeeAsync("Cee");
        var gone = game.Stores[1].Instance;

        // A counter that moved since it was seen belongs to an instance that runs.
        await game.Stores[0].MarkDeadAsync(gone, 99, default);
        Assert.True(await game.Hubs[1].KeepAliveAsync(default));
        await game.Stores[0].MarkDeadAsync(gone, 2, default);
        await game.Hubs[0].ReadAsync(default);
        Assert.Equal(2, await game.Hubs[0].CleanAsync(default));
        await game.Hubs[0].ReadAsync(default);
        Assert.Equal("offline", (await viewer.SeeAsync("Bee")).Status);
        Assert.Equal(before, await viewer.SeeAsync("Cee"));
        Assert.Equal(1L, await game.CountAsync("instances"));

        // It wakes up: nothing that its connections still do counts, and it goes on under a new id.
        await b.DoAsync(new("visibility", "dnd"));
        Assert.Equal(0L, await game.CountAsync("preferences where visibility = 'dnd'"));
        Assert.False(await game.Hubs[1].KeepAliveAsync(default));
        Assert.True(b.Peer.Closed && hidden.Peer.Closed);
        Assert.NotEqual(gone, game.Stores[1].Instance);
        await game.ConnectAsync(bee with { Generation = 2 }, 1);
        await game.SettleAsync();
        Assert.Equal("world", (await viewer.SeeAsync("Bee")).Status);
    }

    // Notes are only hints: doubled, reordered and unknown ones change nothing that is true.
    [PostgresIntegrationFact]
    public async Task RepeatedReorderedAndUnknownNotesAreHarmless()
    {
        await using var game = await Game.StartAsync(2);
        var (ash, bee) = (Game.Account("Ash"), Game.Account("Bee"));
        await game.BefriendAsync(ash, bee);
        var viewer = await game.ConnectAsync(ash, 0);
        var b = await game.ConnectAsync(bee, 1);
        await b.DoAsync(new("activity", "away"));
        await game.Hubs[1].FlushAsync(default);
        await game.ExecuteAsync("insert into notes (instance, kind, accounts, revisions, about) select instance, kind, accounts, revisions, about from notes order by id desc");
        await game.ExecuteAsync("insert into notes (instance, kind, accounts) select instance, 77, accounts from notes limit 1");
        await game.SettleAsync();
        Assert.Equal("away", (await viewer.SeeAsync("Bee")).Status);
        Assert.False(viewer.Peer.Closed || b.Peer.Closed);
        Assert.Equal(0L, await game.CountAsync("notes"));
    }

    [PostgresIntegrationFact]
    public async Task AShardInvitationReachesAFriendOnAnotherInstanceAndIsAnsweredOnce()
    {
        await using var game = await Game.StartAsync(2);
        var (ash, bee) = (Game.Account("Ash"), Game.Account("Bee", "South"));
        var friendship = await game.BefriendAsync(ash, bee);
        var a = await game.ConnectAsync(ash, 0);
        var b = await game.ConnectAsync(bee, 1);
        await game.SettleAsync();
        await a.DoAsync(new("inviteShard", Id: friendship));
        await a.DoAsync(new("inviteShard", Id: friendship));
        await game.SettleAsync();
        await a.ReadAsync();
        Assert.Equal(["invited", "limited"], a.Notices);
        var offer = Assert.Single(b.Peer.Offers).Value;
        Assert.Equal(("north", "North", "Ash"), (offer.ShardId, offer.Shard, offer.Character));
        await b.DoAsync(new("acceptShard", Id: offer.Id));
        Assert.Equal(offer, b.Peer.Accepted);
        await b.DoAsync(new("acceptShard", Id: offer.Id));
        await b.ReadAsync();
        Assert.Contains("inviteExpired", b.Notices);
        Assert.Equal(0L, await game.CountAsync("shard_offers where open"));

        // A closed invitation still counts, and one whose sender logged in again is worth nothing.
        await game.ExecuteAsync("update shard_offers set created = now() - interval '2 minutes'");
        await a.DoAsync(new("inviteShard", Id: friendship));
        await game.SettleAsync();
        Assert.Single(b.Peer.Offers);
        await game.ConnectAsync(ash with { Generation = 2 }, 1);
        await game.SettleAsync();
        game.Hubs[1].Due(Environment.TickCount64, 0);
        Assert.Empty(b.Peer.Offers);
        await game.SettleAsync();
        Assert.Equal(0L, await game.CountAsync("shard_offers where open"));
    }

    // With many accounts to look up, the sender may still wait for its turn when the invitation is read.
    [PostgresIntegrationFact]
    public async Task AnInvitationBringsThePlaceOfItsSender()
    {
        await using var game = await Game.StartAsync(2);
        var (ash, bee) = (Game.Account("Ash"), Game.Account("Bee", "South"));
        var friendship = await game.BefriendAsync(ash, bee);
        var a = await game.ConnectAsync(ash, 0);
        var b = await game.ConnectAsync(bee, 1);
        await game.SettleAsync();
        game.Move(a, "East");
        await a.DoAsync(new("inviteShard", Id: friendship));
        await game.ExecuteAsync("update notes set accounts = '{}'");
        await game.Hubs[1].ReadAsync(default);
        game.Hubs[1].Due(Environment.TickCount64, 0);
        Assert.Equal("East", Assert.Single(b.Peer.Offers).Value.Shard);
    }

    // The answer of a load that began before the choice must not bring the player back.
    [PostgresIntegrationFact]
    public async Task ALoadOnItsWayNeverShowsAPlayerWhoTurnedInvisible()
    {
        await using var game = await Game.StartAsync(1);
        var (ash, bee) = (Game.Account("Ash"), Game.Account("Bee"));
        await game.BefriendAsync(ash, bee);
        var viewer = await game.ConnectAsync(ash, 0);
        var hider = await game.ConnectAsync(bee, 0);
        await viewer.SeeAsync("Bee");
        viewer.Shown.Clear();
        Task load;
        await using (await game.HoldAsync("contacts"))
        {
            load = game.Hubs[0].ReloadAsync(bee.AccountId);
            await game.WaitingAsync("contacts");
            await hider.DoAsync(new("visibility", "invisible"));
        }

        await load;
        game.Move(hider, "South");
        Assert.Equal("offline", (await viewer.SeeAsync("Bee")).Status);
        Assert.All(viewer.Shown, row => Assert.Equal("offline", row.Status));
    }

    // A friend moves while the look that reads the friend is on its way.
    [PostgresIntegrationFact]
    public async Task AChangeDuringALookIsLookedUpAgain()
    {
        await using var game = await Game.StartAsync(2);
        var (ash, bee) = (Game.Account("Ash"), Game.Account("Bee"));
        await game.BefriendAsync(ash, bee);
        var friend = await game.ConnectAsync(bee, 1);
        await game.SettleAsync();
        Task<Player> joining;
        Task<bool> read;
        await using (await game.HoldAsync("shard_offers"))
        {
            joining = game.ConnectAsync(ash, 0);
            await game.WaitingAsync("shard_offers");
            game.Move(friend, "South");
            await game.Hubs[1].FlushAsync(default);
            read = game.Hubs[0].ReadAsync(default);
            await game.UntilAsync(async () => await game.CountAsync("pg_stat_activity where query like '%from notes%' and state = 'active' and pid <> pg_backend_pid()") <= 1);
            await Task.Delay(100);
        }

        await read;
        Assert.Equal("South", (await (await joining).SeeAsync("Bee")).Shard);
    }

    // A note stays until the next read deletes it. The load that it asked for must not wait for that.
    [PostgresIntegrationFact]
    public async Task ALoadEndsWhileItsNoteIsStillThere()
    {
        await using var game = await Game.StartAsync(2);
        var (ash, bee) = (Game.Account("Ash"), Game.Account("Bee"));
        var a = await game.ConnectAsync(ash, 0);
        await game.ConnectAsync(bee, 1);
        await game.SettleAsync();
        await game.BefriendAsync(ash, bee);
        await game.ExecuteAsync($"insert into notes (instance, kind, accounts) values ('{game.Stores[0].Instance}', {(int)NoteKind.Contacts}, array['{ash.AccountId}'::uuid])");
        await game.Hubs[0].ReadAsync(default).WaitAsync(TimeSpan.FromSeconds(5));
        await (a.Peer.Loading ?? Task.CompletedTask).WaitAsync(TimeSpan.FromSeconds(5));
        Assert.NotEqual(0L, await game.CountAsync("notes"));
        Assert.InRange(a.Peer.Loads, 1, 4);
        Assert.Equal("world", (await a.SeeAsync("Bee")).Status);
    }

    [PostgresIntegrationFact]
    public async Task AnInvitationSurvivesAReloadButNotABlockThatIsNotKnownHereYet()
    {
        await using var game = await Game.StartAsync(2);
        var (ash, bee) = (Game.Account("Ash"), Game.Account("Bee", "South"));
        var friendship = await game.BefriendAsync(ash, bee);
        var a = await game.ConnectAsync(ash, 0);
        var b = await game.ConnectAsync(bee, 1);
        await game.SettleAsync();
        await a.DoAsync(new("inviteShard", Id: friendship));
        await game.SettleAsync();
        await using (await game.HoldAsync("shard_offers"))
        {
            // A look can not end now, so this shows what the instance knows without one.
            var load = game.Hubs[1].ReloadAsync(bee.AccountId);
            await load.WaitAsync(TimeSpan.FromSeconds(5));
            game.Hubs[1].Due(Environment.TickCount64, 0);
        }

        var offer = Assert.Single(b.Peer.Offers).Value;
        await a.DoAsync(new("block", Id: friendship));
        await b.DoAsync(new("acceptShard", Id: offer.Id));
        await b.ReadAsync();
        Assert.Null(b.Peer.Accepted);
        Assert.Contains("inviteExpired", b.Notices);
        Assert.DoesNotContain(offer.Id, b.AcceptedInvites);
    }

    // The newer connection registers while the older one still loads, and its note comes before the
    // older one is in.
    [PostgresIntegrationFact]
    public async Task AConnectionThatWasReplacedWhileItLoadedCloses()
    {
        await using var game = await Game.StartAsync(2);
        var ash = Game.Account("Ash");
        Task<Player?> older;
        Player newer;
        await using (await game.HoldAsync("blocks"))
        {
            older = game.TryConnectAsync(ash, 0);
            await game.WaitingAsync("blocks");
            await game.ExecuteAsync($"update connections set id = gen_random_uuid(), instance = '{game.Stores[1].Instance}', generation = 2 where account_id = '{ash.AccountId}'");
            await game.Stores[1].TellPresenceAsync([ash.AccountId], default);
            await game.Hubs[0].ReadAsync(default);
            await game.Hubs[0].ReadAsync(default);
        }

        var attached = await older;
        await game.Hubs[0].ReadAsync(default);
        Assert.True(attached!.Peer.Closed);
        newer = await game.ConnectAsync(ash with { Generation = 3 }, 1);
        await game.SettleAsync();
        Assert.False(newer.Peer.Closed);
    }

    // Everything at once, with the loops of the service: writers, readers, friends that come and go and
    // logins that move. In the end every stored message is there once, and everyone sees what is true.
    [PostgresIntegrationFact]
    public async Task ACrowdThatMovesBetweenInstancesLosesAndDoublesNothing()
    {
        const int Players = 40;
        const int Rounds = 12;
        await using var game = await Game.StartAsync(3);
        var ct = TestContext.Current.CancellationToken;
        var accounts = Enumerable.Range(0, Players).Select(i => Game.Account($"Hero{i}")).ToArray();
        var friendships = new Guid[Players];
        for (var i = 0; i < Players; i++)
        {
            friendships[i] = await game.BefriendAsync(accounts[i], accounts[(i + 1) % Players]);
        }

        using var stop = CancellationTokenSource.CreateLinkedTokenSource(ct);
        var loops = game.Hubs.SelectMany(hub => new[] { LoopAsync(hub.FlushAsync), LoopAsync(hub.ReadAsync) }).ToArray();
        async Task LoopAsync(Func<CancellationToken, Task<bool>> step)
        {
            while (!stop.IsCancellationRequested)
            {
                await step(CancellationToken.None);
                await Task.Delay(20, CancellationToken.None);
            }
        }

        var confirmed = new ConcurrentBag<Guid>();
        var players = new Player[Players];
        await Parallel.ForEachAsync(Enumerable.Range(0, Players), ct, async (i, _) =>
        {
            var random = new Random(i);
            for (var round = 0; round < Rounds; round++)
            {
                var player = players[i] = await game.ConnectAsync(accounts[i] with { Generation = round + 1 }, random.Next(3));
                for (var n = 0; n < 3; n++)
                {
                    await player.DoAsync(new("activity", random.Next(2) == 0 ? "away" : "active"));
                    var send = new Intent("send", $"Line {round}.{n}", friendships[i], SendId: Guid.NewGuid(), AsName: $"Hero{i}");
                    await Task.WhenAll(player.DoAsync(send), player.DoAsync(send));
                    await player.ReadAsync();
                    if (player.Sent.Where(id => id != Guid.Empty).Distinct().ToArray() is [.., var last])
                    {
                        confirmed.Add(last);
                    }
                }

                if (random.Next(2) == 0)
                {
                    player.Leave();
                }
            }
        });

        await Task.Delay(500, ct);
        await stop.CancelAsync();
        await Task.WhenAll(loops);
        await game.SettleAsync();

        Assert.NotEmpty(confirmed);
        Assert.Equal((long)confirmed.Distinct().Count(), await game.CountAsync("private_messages"));
        for (var i = 0; i < Players; i++)
        {
            var (player, next) = (players[i], players[(i + 1) % Players]);
            if (!player.Peer.Closed && !player.Left)
            {
                var shown = await player.SeeAsync($"Hero{(i + 1) % Players}");
                Assert.Equal(next.Left ? "offline" : next.Peer.Away ? "away" : "world", shown.Status);
            }
        }

        Assert.Equal((long)players.Count(player => !player.Left), await game.CountAsync("connections"));
        Assert.All(players, player => Assert.True(player.Left || !player.Peer.Closed));
    }

    private sealed class Game : IAsyncDisposable
    {
        private readonly PostgresTestDatabaseLease lease;
        private readonly NpgsqlDataSource db;
        private readonly Directory directory = new();
        private readonly HttpClient http;
        private readonly ConcurrentBag<CancellationTokenSource> lifetimes = [];

        private Game(PostgresTestDatabaseLease lease, int instances)
        {
            this.lease = lease;
            db = NpgsqlDataSource.Create(new NpgsqlConnectionStringBuilder(lease.ConnectionString) { MaxPoolSize = 16 }.ConnectionString);
            http = new HttpClient(directory) { BaseAddress = new Uri("http://directory-service.test/") };
            Stores = [.. Enumerable.Range(0, instances).Select(_ => new SocialStore(db))];
            Hubs = [.. Stores.Select(store => new SocialHub(store, new DirectoryGateway(http)))];
        }

        public SocialStore[] Stores { get; }
        public SocialHub[] Hubs { get; }

        public static async Task<Game> StartAsync(int instances)
        {
            var game = new Game(await PostgresTestDatabase.LeaseAsync(PrivateMessageTests.Template), instances);
            foreach (var hub in game.Hubs)
            {
                await hub.KeepAliveAsync(default);
                hub.Learn(new([], ["north", "south", "east"]), [], Environment.TickCount64);
            }

            return game;
        }

        public static SocialAccount Account(string name, string shard = "North") =>
            new(Guid.NewGuid(), Guid.NewGuid(), [name], name, shard, null, 1)
            { CharacterIds = [Guid.NewGuid()], ShardId = shard.ToLowerInvariant() };

        public async Task<Guid> BefriendAsync(SocialAccount a, SocialAccount b)
        {
            Assert.True(await Stores[0].ChangeAsync(a.AccountId, "request", default, new(b.AccountId, b.Names[0]), a.Names[0], default));
            var edge = (await Stores[0].LoadAsync(b.AccountId, default)).Contacts.Single(c => c.Other == a.AccountId);
            Assert.True(await Stores[0].ChangeAsync(b.AccountId, "accept", edge.Id, new(a.AccountId, a.Names[0]), null, default));
            return edge.Id;
        }

        public async Task<Player?> TryConnectAsync(SocialAccount account, int instance)
        {
            directory.Sessions[account.SessionId] = account;
            var lifetime = new CancellationTokenSource();
            lifetimes.Add(lifetime);
            var peer = await Hubs[instance].AttachAsync(account, Environment.TickCount64, lifetime, 3);
            return peer is null ? null : new Player(Hubs[instance], peer);
        }

        public async Task<Player> ConnectAsync(SocialAccount account, int instance) =>
            await TryConnectAsync(account, instance) ?? throw new InvalidOperationException("Not connected.");

        public void Move(Player player, string shard)
        {
            var account = player.Peer.Answered with { Shard = shard, ShardId = shard.ToLowerInvariant() };
            directory.Sessions[account.SessionId] = account;
            player.Hub.Apply([player.Peer], [account], Environment.TickCount64);
        }

        // Every instance tells what it knows, and then every instance reads it.
        public async Task SettleAsync()
        {
            for (var round = 0; round < 2; round++)
            {
                foreach (var hub in Hubs)
                {
                    while (await hub.FlushAsync(default))
                    {
                    }
                }

                foreach (var hub in Hubs)
                {
                    while (await hub.ReadAsync(default))
                    {
                    }
                }
            }
        }

        // Keeps everyone from reading the table until it is disposed.
        public async Task<IAsyncDisposable> HoldAsync(string table)
        {
            var connection = await db.OpenConnectionAsync();
            await using var command = new NpgsqlCommand($"begin; lock table {table} in access exclusive mode", connection);
            await command.ExecuteNonQueryAsync();
            return new Hold(connection);
        }

        public Task WaitingAsync(string table) =>
            UntilAsync(async () => await CountAsync($"pg_locks where not granted and relation = '{table}'::regclass") > 0);

        public async Task UntilAsync(Func<Task<bool>> reached)
        {
            for (var tries = 0; !await reached(); tries++)
            {
                Assert.True(tries < 500, "It did not happen within 5 seconds.");
                await Task.Delay(10);
            }
        }

        private sealed class Hold(NpgsqlConnection connection) : IAsyncDisposable
        {
            public async ValueTask DisposeAsync()
            {
                await using (var command = new NpgsqlCommand("rollback", connection))
                {
                    await command.ExecuteNonQueryAsync();
                }

                await connection.DisposeAsync();
            }
        }

        public async Task ExecuteAsync(string sql)
        {
            await using var command = db.CreateCommand(sql);
            await command.ExecuteNonQueryAsync();
        }

        public async Task<long> CountAsync(string from)
        {
            await using var command = db.CreateCommand("select count(*) from " + from);
            return (long)(await command.ExecuteScalarAsync())!;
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

        private sealed class Directory : HttpMessageHandler
        {
            public ConcurrentDictionary<Guid, SocialAccount> Sessions { get; } = [];

            protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
            {
                if (request.RequestUri!.AbsolutePath == "/sessions")
                {
                    var asked = (await request.Content!.ReadFromJsonAsync<SocialSessions>(ct))!;
                    return Json(asked.Sessions.Select(id => Sessions.GetValueOrDefault(id)).OfType<SocialAccount>().ToArray());
                }

                var name = (await request.Content!.ReadFromJsonAsync<CharacterLookup>(ct))!.Name;
                return Json(new SocialCharacter(Sessions.Values.First(account => account.Names.Contains(name)).AccountId, name));
            }

            private static HttpResponseMessage Json<T>(T value) => new() { Content = JsonContent.Create(value) };
        }
    }

    // A client: what its connection was sent, put together the way the game does it.
    private sealed class Player(SocialHub hub, SocialPeer peer)
    {
        private readonly Dictionary<Guid, Row> rows = [];
        private Guid[] delivery = [];

        public SocialHub Hub => hub;
        public SocialPeer Peer => peer;
        public bool Left { get; private set; }
        public bool InboxChanged { get; set; }
        public bool ReceiptsChanged { get; set; }

        // Every row that was ever sent, the notices, and the message id of each answered send.
        public List<Row> Shown { get; } = [];
        public List<string> Notices { get; } = [];
        public List<Guid> Sent { get; } = [];
        public List<Guid> AcceptedInvites { get; } = [];

        public Task DoAsync(Intent intent) => hub.HandleAsync(peer, intent, default);

        public void Leave()
        {
            Left = true;
            peer.Close();
            hub.Detach(peer);
        }

        public async Task<Row> SeeAsync(string name)
        {
            await ReadAsync();
            return rows.Values.Single(row => row.Name == name && row.Kind != "shardInvite");
        }

        public async Task<bool> HasAsync(string name)
        {
            await ReadAsync();
            return rows.Values.Any(row => row.Name == name && row.Kind != "shardInvite");
        }

        public async Task<Guid[]> InboxAsync()
        {
            await DoAsync(new("inbox"));
            await ReadAsync();
            return delivery;
        }

        public async Task ReadAsync(bool waitForLoad = true)
        {
            if (waitForLoad && peer.Loading is { } loading)
            {
                await loading;
            }

            using var reader = new SocialFrameReader();
            while (hub.Send(peer, reader, default) is { } send)
            {
                await send;
                var frame = reader.Last;
                switch (frame.GetProperty("type").GetString())
                {
                    case "sent":
                        Sent.Add(frame.GetProperty("result") is { ValueKind: JsonValueKind.Object } result
                            ? result.GetProperty("message").GetGuid() : Guid.Empty);
                        break;
                    case "inbox":
                        delivery = [.. frame.GetProperty("inbox").GetProperty("delivery").EnumerateArray().Select(l => l.GetProperty("id").GetGuid())];
                        break;
                    default:
                        Take(frame.Deserialize<Update>(JsonSerializerOptions.Web)!);
                        break;
                }
            }
        }

        private void Take(Update update)
        {
            foreach (var row in update.Rows)
            {
                rows[row.Id] = row;
                Shown.Add(row);
            }

            foreach (var id in update.Removed)
            {
                rows.Remove(id);
            }

            Notices.AddRange(update.Notices);
            AcceptedInvites.AddRange(update.AcceptedInvite is { } invite ? [invite] : []);
            InboxChanged |= update.InboxChanged;
            ReceiptsChanged |= update.ReceiptsChanged;
        }
    }
}
