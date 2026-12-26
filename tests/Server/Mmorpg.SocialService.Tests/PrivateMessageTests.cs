using Mmorpg.Server.Common.Social;
using Mmorpg.Testing;
using Npgsql;

namespace Mmorpg.SocialService.Tests;

public sealed class PrivateMessageTests
{
    internal static readonly PostgresTestTemplate Template = new("privatemail", async connectionString =>
    {
        await using var db = NpgsqlDataSource.Create(connectionString);
        await using var command = db.CreateCommand(string.Concat(SocialSchema.All.Select(migration => migration.Sql)));
        await command.ExecuteNonQueryAsync();
    });

    internal static async Task<Guid> BefriendAsync(SocialStore store, Guid a, Guid b)
    {
        Assert.True(await store.ChangeAsync(a, "request", default, new(b, "Bee"), "Ash", default));
        var edge = (await store.LoadAsync(b, default)).Contacts.Single(c => c.Other == a);
        Assert.True(await store.ChangeAsync(b, "accept", edge.Id, new(a, "Ash"), null, default));
        return edge.Id;
    }

    [PostgresIntegrationFact]
    public async Task PrivateHistoryRequiresMembershipAndReceiptsAdvanceOnlyForAcknowledgedMessages()
    {
        await using var lease = await PostgresTestDatabase.LeaseAsync(Template);
        await using var db = NpgsqlDataSource.Create(SocialStore.Connect(lease.ConnectionString));
        var store = new SocialStore(db);
        var a = Guid.NewGuid();
        var b = Guid.NewGuid();
        var outsider = Guid.NewGuid();
        var key = Guid.NewGuid();
        var to = new Destination(b, "Bee");
        Assert.Null((await store.PostAsync(a, "Ash", to, key, "AB", "First", default)).Result);
        await BefriendAsync(store, a, b);
        var sent = (await store.PostAsync(a, "Ash", to, key, "AB", "First", default)).Result!;
        var second = (await store.PostAsync(a, "Alt", to, Guid.NewGuid(), "AB", "Second", default)).Result!;
        Assert.Equal(sent.Id, second.Id);
        Assert.Equal(sent.Id, await store.FriendConversationAsync(b, a, default));
        Assert.Equal(Guid.Empty, await store.FriendConversationAsync(outsider, a, default));
        Assert.Equal(sent, (await store.RetryAsync(a, key, "AB", "First", default)).Result);
        Assert.Null((await store.RetryAsync(a, key, "AB", "Other", default)).Result);
        Assert.Null((await store.RetryAsync(a, key, "AC", "First", default)).Result);
        Assert.Null(await store.HistoryAsync(outsider, sent.Id, default, default));
        Assert.False(await store.MuteAsync(outsider, sent.Id, true, default));
        Assert.True(await store.MuteAsync(b, sent.Id, true, default));
        var inbox = await store.InboxAsync(b, default, default);
        Assert.Equal(0, inbox.Alerts);
        Assert.Equal(2, inbox.Unread);
        Assert.Equal(2, Assert.Single(inbox.Threads).Unread);
        Assert.Equal(2, inbox.Delivery.Length);
        Task<Guid[]> Ack(Guid recipient, bool read) => store.AcknowledgeMessagesAsync(recipient, [second.Message], read, default);
        Task<History?> History() => store.HistoryAsync(a, sent.Id, default, default);
        Assert.Empty(await Ack(a, true));
        Assert.Empty(await Ack(outsider, true));
        Assert.Equal(a, Assert.Single(await Ack(b, false)));
        Assert.Equal(1, (await History())!.Messages.First().Receipt);
        Assert.Equal(2, (await store.InboxAsync(b, default, default)).Unread);
        Assert.Equal(a, Assert.Single(await Ack(b, true)));
        Assert.Empty(await Ack(b, false));
        var messages = (await History())!.Messages;
        Assert.Equal(2, messages.First().Receipt);
        Assert.Equal(0, messages.Last().Receipt);
        Assert.Equal(1, (await store.InboxAsync(b, default, default)).Unread);
        await store.SetVisibilityAsync(b, "invisible", default);
        Assert.Empty(await store.AcknowledgeMessagesAsync(b, [sent.Message], true, default));
        await store.SetVisibilityAsync(b, "visible", default);
        Assert.Empty(await store.AcknowledgeMessagesAsync(b, [sent.Message], true, default));
        Assert.Equal(0, (await History())!.Messages.Last().Receipt);
        Assert.Equal(0, (await store.InboxAsync(b, default, default)).Unread);
    }

    [PostgresIntegrationFact]
    public async Task AReceiptReadsOnlyTheAccountsThatItConcerns()
    {
        await using var lease = await PostgresTestDatabase.LeaseAsync(Template);

        // One session, which reports what it read itself.
        await using var db = NpgsqlDataSource.Create(
            SocialStore.Connect(lease.ConnectionString, 1));
        async Task<long> ReadAsync(string sql)
        {
            await using var command = db.CreateCommand(sql);
            return Convert.ToInt64(await command.ExecuteScalarAsync(), System.Globalization.CultureInfo.InvariantCulture);
        }

        async Task<long> RowsReadAsync()
        {
            await ReadAsync("select 1 from pg_stat_force_next_flush()");
            return await ReadAsync("select seq_tup_read from pg_stat_user_tables where relname = 'preferences'");
        }

        var store = new SocialStore(db);
        var a = Guid.NewGuid();
        var b = Guid.NewGuid();
        await BefriendAsync(store, a, b);
        var sent = (await store.PostAsync(a, "Ash", new Destination(b, "Bee"), Guid.NewGuid(), "AB", "First", default)).Result!;
        await using (var crowd = db.CreateCommand("""
            insert into preferences (account_id) select gen_random_uuid() from generate_series(1, 20000);
            analyze preferences;
            """))
        {
            await crowd.ExecuteNonQueryAsync();
        }

        var before = await RowsReadAsync();
        Assert.Equal(a, Assert.Single(await store.AcknowledgeMessagesAsync(b, [sent.Message], true, default)));
        Assert.Equal(before, await RowsReadAsync());
    }

    // A plan that PostgreSQL made while the tables were nearly empty stays while they grow. It once read
    // every message for each inbox, until the next analyze.
    [PostgresIntegrationFact]
    public async Task APlanFromNearlyEmptyTablesReadsOnlyThePlayersOwnRowsWhenTheyHaveGrown()
    {
        await GrowAsync(0, analyzed: false);
        await GrowAsync(60, analyzed: true);
        await GrowAsync(500, analyzed: true);
    }

    private static async Task GrowAsync(int players, bool analyzed)
    {
        await using var lease = await PostgresTestDatabase.LeaseAsync(Template);
        await using var db = NpgsqlDataSource.Create(SocialStore.Connect(lease.ConnectionString, 1));
        async Task FillAsync(int from, int to)
        {
            await using var fill = db.CreateCommand($$"""
                insert into preferences (account_id) select md5('player' || i)::uuid from generate_series({{from}}, {{to}}) i;
                insert into contacts (id, sender, recipient, sender_name, recipient_name, friends_since, expires_at)
                select gen_random_uuid(), md5('player' || i)::uuid, md5('player' || i + 1)::uuid, 'x', 'y', now(), null
                from generate_series({{from}}, {{to}}) i;
                insert into connections (account_id, id, instance, session, generation, version)
                select md5('player' || i)::uuid, gen_random_uuid(), gen_random_uuid(), gen_random_uuid(), 1, 3 from generate_series({{from}}, {{to}}) i;
                with threads as (
                    insert into conversations (a, b, name_a, name_b, latest)
                    select least(one, two), greatest(one, two), 'x', 'y', nextval('mail_order')
                    from (select md5('player' || i)::uuid as one, md5('player' || i + 1)::uuid as two from generate_series({{from}}, {{to}}) i) pairs
                    returning *
                )
                insert into private_messages (position, conversation, sender, recipient, send_id, address, author, body)
                select latest, id, a, b, gen_random_uuid(), 'AB', 'x', 'Hello' from threads;
                """);
            await fill.ExecuteNonQueryAsync();
        }

        async Task<long> RowsReadAsync()
        {
            await using var flush = db.CreateCommand("select pg_stat_force_next_flush()");
            await flush.ExecuteNonQueryAsync();
            await using var read = db.CreateCommand("""
                select ((select sum(seq_tup_read) from pg_stat_user_tables) + (select sum(idx_tup_read) from pg_stat_user_indexes))::bigint
                """);
            return (long)(await read.ExecuteScalarAsync())!;
        }

        await using (var settle = db.CreateCommand(string.Concat(
            new[] { "preferences", "contacts", "connections", "conversations", "private_messages" }
                .Select(table => $"alter table {table} set (autovacuum_enabled = off);"))))
        {
            await settle.ExecuteNonQueryAsync();
        }

        await FillAsync(1, players);
        await using (var analyze = db.CreateCommand(analyzed ? "analyze" : "select 1"))
        {
            await analyze.ExecuteNonQueryAsync();
        }

        var store = new SocialStore(db);
        var a = Guid.NewGuid();
        var b = Guid.NewGuid();
        var stranger = Guid.NewGuid();
        await BefriendAsync(store, a, b);
        await store.SetAudienceAsync(stranger, true, default);
        async Task UseAsync()
        {
            await using (var refill = db.CreateCommand("update preferences set next_send = null where account_id = $1"))
            {
                refill.Parameters.AddWithValue(a);
                await refill.ExecuteNonQueryAsync();
            }

            var key = Guid.NewGuid();
            var sent = (await store.PostAsync(a, "Ash", new(b, "Bee"), key, "AB", "Hello", default)).Result!;
            Assert.NotNull((await store.PostAsync(a, "Ash", new(stranger, "Cat", a, b), Guid.NewGuid(), "AC", "Hello", default)).Result);
            Assert.Equal(sent, (await store.RetryAsync(a, key, "AB", "Hello", default)).Result);
            Assert.Equal(sent.Id, await store.FriendConversationAsync(b, a, default));
            Assert.NotNull(await store.ResolveAsync(a, sent.Id, default));
            Assert.Single((await store.InboxAsync(b, default, default)).Delivery);
            Assert.Empty((await store.InboxAsync(a, sent.Message, default)).Threads);
            Assert.NotNull(await store.HistoryAsync(b, sent.Id, default, default));
            Assert.Equal(a, Assert.Single(await store.AcknowledgeMessagesAsync(b, [sent.Message], true, default)));
            Assert.Single((await store.LoadAsync(b, default)).Contacts);
        }

        // Enough for every statement to be prepared.
        for (var i = 0; i < 8; i++)
        {
            await UseAsync();
        }

        await FillAsync(1_001, 11_000);
        var before = await RowsReadAsync();
        await UseAsync();
        Assert.InRange(await RowsReadAsync() - before, 1, 1_000);
    }

    [PostgresIntegrationFact]
    public async Task CharacterPairsNeverMergeWithFriendHistoryAndBlocksStopBothDirections()
    {
        await using var lease = await PostgresTestDatabase.LeaseAsync(Template);
        await using var db = NpgsqlDataSource.Create(SocialStore.Connect(lease.ConnectionString));
        var store = new SocialStore(db);
        var a = Guid.NewGuid();
        var b = Guid.NewGuid();
        var pair = new Destination(b, "Bee", Guid.NewGuid(), Guid.NewGuid());
        async Task<Confirmation?> Post(Destination to) =>
            (await store.PostAsync(a, "Ash", to, Guid.NewGuid(), "pair", "Hello", default)).Result;
        Assert.Null(await Post(pair));
        await store.SetAudienceAsync(b, true, default);
        var first = (await Post(pair))!;
        var second = (await Post(pair with { Actor = Guid.NewGuid() }))!;
        Assert.NotEqual(first.Id, second.Id);
        var route = await store.ResolveAsync(a, first.Id, default);
        Assert.Equal(pair.Actor, route!.Actor);
        Assert.Equal(pair.Target, route.Target);
        Assert.Null(await store.ResolveAsync(Guid.NewGuid(), first.Id, default));
        await store.SetVisibilityAsync(b, "invisible", default);
        Assert.Null(await Post(pair));
        await BefriendAsync(store, a, b);
        var friend = (await Post(new Destination(b, "Bee")))!;
        Assert.NotEqual(first.Id, friend.Id);
        Assert.Equal(3, (await store.InboxAsync(b, default, default)).Threads.Length);
        await store.SetVisibilityAsync(b, "visible", default);
        await store.SetAudienceAsync(a, true, default);
        Assert.True(await store.ChangeAsync(b, "block", default, new(a, "Ash"), null, default));
        Assert.Null(await Post(pair));
        Assert.Null((await store.PostAsync(b, "Bee", new(a, "Ash", pair.Target, pair.Actor),
            Guid.NewGuid(), "other", "Reply", default)).Result);
        Assert.Empty(await store.AcknowledgeMessagesAsync(b, [first.Message], true, default));
    }

    [PostgresIntegrationFact]
    public async Task DeniedOrFailedPostDoesNotSpendQuotaOrCreateAThread()
    {
        await using var lease = await PostgresTestDatabase.LeaseAsync(Template);
        await using var db = NpgsqlDataSource.Create(SocialStore.Connect(lease.ConnectionString));
        var store = new SocialStore(db);
        var owner = Guid.NewGuid();
        var friend = Guid.NewGuid();
        var ct = TestContext.Current.CancellationToken;
        await BefriendAsync(store, owner, friend);
        Task<(Confirmation? Result, string? Error)> Post(Guid recipient, string body) =>
            store.PostAsync(owner, "Ash", new(recipient, "Bee"), Guid.NewGuid(), "AB", body, ct);

        Assert.Equal("unavailable", (await Post(Guid.NewGuid(), "Hello")).Error);
        var error = await Assert.ThrowsAsync<PostgresException>(() => Post(friend, ""));
        Assert.Equal(PostgresErrorCodes.CheckViolation, error.SqlState);
        await using var check = db.CreateCommand("""
            select not exists (select from preferences where next_send is not null)
                and not exists (select from conversations)
                and not exists (select from private_messages)
            """);
        Assert.Equal(true, await check.ExecuteScalarAsync(ct));
    }

    [PostgresIntegrationFact]
    public async Task BurstIsBoundedAndPagingAndRetentionNeverMarkUnseenMessagesRead()
    {
        await using var lease = await PostgresTestDatabase.LeaseAsync(Template);
        await using var db = NpgsqlDataSource.Create(SocialStore.Connect(lease.ConnectionString));
        var store = new SocialStore(db);
        var a = Guid.NewGuid();
        var b = Guid.NewGuid();
        await BefriendAsync(store, a, b);
        for (var i = 0; i < 10; i++)
        {
            if (i == 5)
            {
                await using var command = db.CreateCommand("update preferences set next_send = now() + interval '10 seconds'");
                await command.ExecuteNonQueryAsync();
                Assert.Equal("limited", (await store.PostAsync(a, "Ash", new(b, "Bee"),
                    Guid.NewGuid(), "AB", "Limit", default)).Error);
                command.CommandText = "update preferences set next_send = null";
                await command.ExecuteNonQueryAsync();
            }

            Assert.Null((await store.PostAsync(a, "Ash", new(b, "Bee"), Guid.NewGuid(), "AB", $"Line {i}", default)).Error);
        }

        var thread = Assert.Single((await store.InboxAsync(b, default, default)).Threads);
        var latest = await store.HistoryAsync(b, thread.Id, default, default);
        Assert.True(latest!.More);
        Assert.Equal("Line 9", latest.Messages[0].Body);
        await store.AcknowledgeMessagesAsync(b, latest.Messages.Select(m => m.Id).ToArray(), true, default);
        var older = await store.HistoryAsync(b, thread.Id, latest.Messages.Last().Id, default);
        Assert.False(older!.More);
        Assert.Equal(2, older.Thread.Unread);
        Assert.Equal("Line 0", older.Messages.Last().Body);
        await using var expire = db.CreateCommand("""
            update private_messages set sent = now() - interval '31 days';
            update conversations set updated = now() - interval '31 days';
            """);
        await expire.ExecuteNonQueryAsync();
        Assert.Null(await store.HistoryAsync(b, thread.Id, default, default));
        Assert.Equal(0, (await store.InboxAsync(b, default, default)).Unread);
        await store.PurgeMailAsync(default);
        expire.CommandText = "select count(*)::int from private_messages";
        Assert.Equal(0, await expire.ExecuteScalarAsync());
    }

    [PostgresIntegrationFact]
    public async Task OnlyTenDifferentStrangersPerHourAndTheInboxCanPagePastEight()
    {
        await using var lease = await PostgresTestDatabase.LeaseAsync(Template);
        await using var db = NpgsqlDataSource.Create(SocialStore.Connect(lease.ConnectionString));
        var store = new SocialStore(db);
        var owner = Guid.NewGuid();
        var actor = Guid.NewGuid();
        for (var i = 1; i <= 11; i++)
        {
            var account = Guid.NewGuid();
            await store.SetAudienceAsync(account, true, default);
            await using var refill = db.CreateCommand("update preferences set next_send = null");
            await refill.ExecuteNonQueryAsync();
            var sent = await store.PostAsync(owner, "Ash", new(account, $"Other{i}", actor, Guid.NewGuid()),
                Guid.NewGuid(), "Test", "Hi", default);
            Assert.Equal(i > 10 ? "limited" : null, sent.Error);
        }

        var newest = await store.InboxAsync(owner, default, default);
        Assert.True(newest.More);
        var older = await store.InboxAsync(owner, newest.Threads.Last().Cursor, default);
        Assert.False(older.More);
        Assert.Equal(2, older.Threads.Length);
        Assert.Equal(10, newest.Threads.Concat(older.Threads).Select(t => t.Id).Distinct().Count());
    }

    [PostgresIntegrationFact]
    public async Task HubRejectsImpersonationMuteAndControlCharactersButFriendsCanSendDuringMissedCheck()
    {
        await using var lease = await PostgresTestDatabase.LeaseAsync(Template);
        await using var db = NpgsqlDataSource.Create(SocialStore.Connect(lease.ConnectionString));
        var store = new SocialStore(db);
        var account = new SocialAccount(Guid.NewGuid(), Guid.NewGuid(), ["Ash", "Reed"], "Ash", "Shard",
            DateTime.UtcNow.AddMinutes(10), 1)
        { CharacterIds = [Guid.NewGuid(), Guid.NewGuid()] };
        var other = Guid.NewGuid();
        var friend = await BefriendAsync(store, account.AccountId, other);
        using var http = new HttpClient();
        var hub = new SocialHub(store, new DirectoryGateway(http));
        using var life = new CancellationTokenSource();
        var now = Environment.TickCount64;
        var peer = (await hub.AttachAsync(account, now, life, 2))!;
        Task Send(string name, string body) => hub.HandleAsync(peer,
            new Intent("send", body, friend, SendId: Guid.NewGuid(), AsName: name), default);
        await Send("Ash", "Muted");
        hub.Apply([peer], [account with { ChatMutedUntil = null }], now);
        await Send("Reed", "Inactive alt");
        await Send("Other", "Unknown");
        await Send("Ash", "bad\nline");
        await Send("Ash", new string('x', 501));
        Assert.Empty((await store.InboxAsync(other, default, default)).Threads);
        hub.Apply([peer], null, now);
        var body = "e\u0301" + new string('x', 499);
        await Send("Ash", " " + body + " ");
        Assert.Equal(body.Normalize(), Assert.Single((await store.InboxAsync(other, default, default)).Delivery).Body);
    }
}
