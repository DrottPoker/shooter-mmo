using Dapper;
using Npgsql;

namespace Mmorpg.SocialService;

// A stranger is written to only while the given connection is the current one.
internal sealed record Destination(Guid Other, string Name, Guid? Actor = null, Guid? Target = null, Guid? Connection = null);
internal sealed record Confirmation(Guid Id, Guid Message);
internal sealed record Summary(Guid Id, string Name, string? Own, bool Muted, int Unread, Guid Cursor);
internal sealed record Letter(Guid Id, Guid Conversation, string Author, string Body, DateTime Sent, bool Mine, int Receipt);
internal sealed record Inbox(Summary[] Threads, bool More, int Unread, int Alerts, Letter[] Delivery);
internal sealed record History(Summary Thread, Letter[] Messages, bool More);

internal sealed partial class SocialStore
{
    internal const int Page = 8;

    // How long a letter is kept. A player's statement adds it to the letter's time, which no index of times
    // can answer: nearly every letter is that new, and PostgreSQL once read them all for each receipt.
    // The hour of the stranger limit is a subquery, because a quiet hour would make that index look cheap.
    private const string Kept = "interval '30 days'";

    public async Task SetAudienceAsync(Guid owner, bool everyone, CancellationToken ct, Guid? connection = null)
    {
        await using var link = await db.OpenConnectionAsync(ct);
        await LockedAsync<Guid>(link, $"""
            update preferences set everyone = @everyone
            where account_id = @owner and {From("@owner")} returning account_id;
            """, new { locked = new[] { owner }, owner, everyone, connection }, ct);
    }

    public async Task<bool> MuteAsync(Guid owner, Guid id, bool mute, CancellationToken ct, Guid? connection = null)
    {
        await using var link = await db.OpenConnectionAsync(ct);
        return (await LockedAsync<Guid>(link, $"""
            update conversations set muted_a = case when a = @owner then @mute else muted_a end,
                                     muted_b = case when b = @owner then @mute else muted_b end
            where id = @id and @owner in (a, b) and {From("@owner")} returning id;
            """, new { locked = new[] { owner }, owner, id, mute, connection }, ct)).Length == 1;
    }

    // The session of an online account that lets everyone write to it, on any instance.
    public async Task<(Guid Connection, Guid Session)?> FindOpenAsync(Guid account, CancellationToken ct)
    {
        await using var connection = await db.OpenConnectionAsync(ct);
        var found = await connection.QuerySingleOrDefaultAsync<(Guid Connection, Guid Session)>(new CommandDefinition("""
            select c.id, c.session from connections c
            join preferences p on p.account_id = c.account_id and p.everyone and p.visibility <> 'invisible'
            join instances i on i.id = c.instance and not i.dead
            where c.account_id = @account
            """, new { account }, cancellationToken: ct));
        return found.Connection == Guid.Empty ? null : found;
    }

    public async Task<Destination?> ResolveAsync(Guid owner, Guid id, CancellationToken ct)
    {
        await using var connection = await db.OpenConnectionAsync(ct);
        return await connection.QuerySingleOrDefaultAsync<Destination>(new CommandDefinition($"""
            select other, name, actor, target, null::uuid as connection from mailboxes
            where owner = @owner and id = @id and updated + {Kept} > now()
            """, new { owner, id }, cancellationToken: ct));
    }

    public async Task<(bool Found, Confirmation? Result)> RetryAsync(
        Guid owner, Guid sendId, string address, string body, CancellationToken ct)
    {
        await using var connection = await db.OpenConnectionAsync(ct);
        var previous = await connection.QuerySingleOrDefaultAsync<(Guid Thread, Guid Message, bool Same)>(
            new CommandDefinition($"""
                select conversation, id, address = @address and body = @body from private_messages
                where sender = @owner and send_id = @sendId and sent + {Kept} > now()
                """, new { owner, sendId, address, body }, cancellationToken: ct));
        return (previous.Message != Guid.Empty, previous.Same ? new(previous.Thread, previous.Message) : null);
    }

    // Under both account locks one statement looks for the same send, checks policy, spends a token,
    // stores the letter and leaves the recipient's instance a note, all in one round trip.
    // Stored is false for a second copy of a send, which gets the confirmation of the first.
    public async Task<(Confirmation? Result, string? Error, bool Stored)> PostAsync(Guid owner, string author,
        Destination to, Guid sendId, string address, string body, CancellationToken ct, Guid? connection = null)
    {
        await using var link = await db.OpenConnectionAsync(ct);
        var args = new
        {
            locked = new[] { owner, to.Other },
            owner,
            author,
            to.Other,
            to.Name,
            to.Actor,
            to.Target,
            reached = to.Connection,
            sendId,
            address,
            body,
            connection,
            Instance
        };
        var result = (await LockedAsync<(bool Allowed, Guid? Thread, Guid? Message, bool? Same, bool Stored)>(link, $"""
            with previous as (
                select conversation, id, address = @address and body = @body as same from private_messages
                where sender = @owner and send_id = @sendId and sent + {Kept} > now()
            ), allowed as (
                select @owner as sender where not exists (select from previous)
                and {From("@owner")} and {From("@Other", "@reached")} and @owner <> @Other and not exists (
                    select from blocks where (owner = @owner and target = @Other) or (owner = @Other and target = @owner)
                ) and case when @Actor::uuid is null then exists (
                    select from contacts where friends_since is not null
                        and least(sender, recipient) = least(@owner, @Other)
                        and greatest(sender, recipient) = greatest(@owner, @Other)
                ) else exists (
                    select from preferences where account_id = @Other and everyone and visibility <> 'invisible'
                ) end
            ), spent as (
                insert into preferences (account_id, next_send)
                select sender, now() + interval '1 second' from allowed
                where @Target::uuid is null or (
                    select count(distinct m.recipient) < 10 or bool_or(m.recipient = @Other)
                    from private_messages m join conversations c on c.id = m.conversation
                    where m.sender = @owner and m.sent > (select now() - interval '1 hour') and c.actor_a is not null
                )
                on conflict (account_id) do update
                set next_send = greatest(now(), preferences.next_send) + interval '1 second'
                where preferences.next_send is null or preferences.next_send <= now() + interval '4 seconds'
                returning account_id
            ), thread as (
                insert into conversations (a, b, actor_a, actor_b, name_a, name_b, latest)
                select least(@owner, @Other), greatest(@owner, @Other),
                       case when @owner < @Other then @Actor::uuid else @Target::uuid end,
                       case when @owner < @Other then @Target::uuid else @Actor::uuid end,
                       case when @owner < @Other then @author else @Name end,
                       case when @owner < @Other then @Name else @author end, nextval('mail_order')
                from spent
                on conflict (a, b, actor_a, actor_b) do update
                    set latest = excluded.latest, updated = now(),
                        name_a = case when excluded.a = @owner then excluded.name_a else conversations.name_a end,
                        name_b = case when excluded.b = @owner then excluded.name_b else conversations.name_b end
                returning id, latest
            ), posted as (
                insert into private_messages (position, conversation, sender, recipient, send_id, address, author, body)
                select latest, id, @owner, @Other, @sendId, @address, @author, @body from thread
                returning conversation, id, recipient
            ), told as ({Tell(NoteKind.Inbox, "select recipient from posted")})
            select exists (select from allowed), coalesce(posted.conversation, previous.conversation),
                   coalesce(posted.id, previous.id), previous.same, posted.id is not null
            from (select) one left join posted on true left join previous on true;
            """, args, ct))[0];
        if (result.Same == false)
        {
            return (null, "invalid", false);
        }

        return result is { Thread: { } thread, Message: { } message }
            ? (new Confirmation(thread, message), null, result.Stored)
            : (null, result.Allowed ? "limited" : "unavailable", false);
    }

    // Subqueries in place of joins, so that every plan follows an index from the owner's own rows. A thread
    // is updated in the transaction that sends its last letter, so both have the same time.
    private const string SummaryColumns = """
        select t.id, t.name, case when t.actor is not null then t.own end as own, t.muted,
               (select count(*)::int from private_messages u where u.recipient = @owner and u.conversation = t.id
                   and u.receipt < 2 and u.sent + interval '30 days' > now()) as unread,
               (select id from private_messages where position = t.latest) as cursor
        from mailboxes t where t.owner = @owner and t.updated + interval '30 days' > now()
        """;

    private const string MessageColumns = """
        select id, conversation, author, body, sent, sender = @owner as mine,
               (case when sender = @owner then published else receipt end)::int as receipt
        from private_messages
        """;

    public async Task<Inbox> InboxAsync(Guid owner, Guid before, CancellationToken ct)
    {
        await using var connection = await db.OpenConnectionAsync(ct);
        using var rows = await connection.QueryMultipleAsync(new CommandDefinition($"""
            {SummaryColumns}
                and t.latest < case when @before = @empty then {long.MaxValue} else (select position from private_messages
                    where id = @before and @owner in (sender, recipient)) end
                order by t.latest desc limit {Page + 1};
            select count(*)::int, count(*) filter (where not (
                    select case when c.a = @owner then c.muted_a else c.muted_b end from conversations c where c.id = m.conversation
                ))::int
                from private_messages m where m.recipient = @owner and m.receipt < 2 and m.sent + {Kept} > now();
            {MessageColumns}
                where recipient = @owner and receipt = 0 and sent + {Kept} > now() order by position limit {Page};
            """, new { owner, before, empty = Guid.Empty }, cancellationToken: ct));
        var threads = (await rows.ReadAsync<Summary>()).ToArray();
        var counts = await rows.ReadSingleAsync<(int Unread, int Alerts)>();
        var deliveries = (await rows.ReadAsync<Letter>()).ToArray();
        return new Inbox(threads.Take(Page).ToArray(), threads.Length > Page, counts.Unread, counts.Alerts, deliveries);
    }

    public async Task<Guid> FriendConversationAsync(Guid owner, Guid other, CancellationToken ct)
    {
        await using var connection = await db.OpenConnectionAsync(ct);
        return await connection.ExecuteScalarAsync<Guid>(new CommandDefinition($"""
            select id from mailboxes
            where owner = @owner and other = @other and actor is null and updated + {Kept} > now()
            """, new { owner, other }, cancellationToken: ct));
    }

    public async Task<History?> HistoryAsync(Guid owner, Guid id, Guid before, CancellationToken ct)
    {
        await using var connection = await db.OpenConnectionAsync(ct);
        using var rows = await connection.QueryMultipleAsync(new CommandDefinition($"""
            {SummaryColumns} and t.id = @id;
            {MessageColumns}
                where conversation = @id and @owner in (sender, recipient) and sent + {Kept} > now()
                and (@before = @empty or position < (select position from private_messages
                    where id = @before and conversation = @id))
                order by position desc limit {Page + 1};
            """, new { owner, id, before, empty = Guid.Empty }, cancellationToken: ct));
        var thread = await rows.ReadSingleOrDefaultAsync<Summary>();
        var page = (await rows.ReadAsync<Letter>()).ToArray();
        return thread is null ? null : new History(thread, page.Take(Page).ToArray(), page.Length > Page);
    }

    // The senders whose receipts changed. Theirs are the other accounts that it locks.
    public async Task<Guid[]> AcknowledgeMessagesAsync(Guid owner, Guid[] ids, bool read, CancellationToken ct, Guid? connection = null)
    {
        await using var link = await db.OpenConnectionAsync(ct);
        // One array of accounts, because "or" with a subquery reads the row of every player.
        using var rows = await link.QueryMultipleAsync(new CommandDefinition($"""
            select 1 from preferences where account_id = any(@owner || array(
                select sender from private_messages where id = any(@ids) and recipient = @owner
            )) order by account_id for no key update;
            with changed as (
                update private_messages m set receipt = @state,
                    published = case when not exists (
                        select from preferences where account_id = @owner and visibility = 'invisible'
                    ) and not exists (
                        select from blocks where (owner = @owner and target = m.sender) or (owner = m.sender and target = @owner)
                    ) then @state else published end
                where m.id = any(@ids) and m.recipient = @owner and m.receipt < @state and m.sent + {Kept} > now() and {From("@owner")}
                returning sender, published
            ), told as ({Tell(NoteKind.Receipts, "select sender from changed where published = @state")})
            select distinct sender from changed where published = @state;
            """,
            new { owner, ids, state = read ? 2 : 1, connection, Instance }, cancellationToken: ct));
        await rows.ReadAsync<int>();
        return (await rows.ReadAsync<Guid>()).ToArray();
    }

    // Deletes one batch and says whether it was full, so more may be due.
    public async Task<bool> PurgeMailAsync(CancellationToken ct, int messages = 10_000, int conversations = 1_000)
    {
        await using var connection = await db.OpenConnectionAsync(ct);
        using var rows = await connection.QueryMultipleAsync(new CommandDefinition($"""
            with gone as (
                delete from private_messages where id in (
                    select id from private_messages where sent <= now() - {Kept} order by sent limit @messages for update skip locked
                ) returning 1
            ) select count(*)::int from gone;
            with gone as (
                delete from conversations where id in (
                    select id from conversations c where updated <= now() - {Kept}
                        and not exists (select from private_messages m where m.conversation = c.id)
                        order by updated limit @conversations for update skip locked
                ) and updated <= now() - {Kept} returning 1
            ) select count(*)::int from gone;
            """, new { messages, conversations }, cancellationToken: ct));
        var deletedMessages = await rows.ReadSingleAsync<int>();
        var deletedConversations = await rows.ReadSingleAsync<int>();
        return deletedMessages == messages || deletedConversations == conversations;
    }
}
