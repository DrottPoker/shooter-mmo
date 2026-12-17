using Dapper;
using Npgsql;

namespace Mmorpg.SocialService;

internal sealed record Destination(Guid Other, string Name, Guid? Actor = null, Guid? Target = null);
internal sealed record Confirmation(Guid Id, Guid Message);
internal sealed record Summary(Guid Id, string Name, string? Own, bool Muted, int Unread, Guid Cursor);
internal sealed record Letter(Guid Id, Guid Conversation, string Author, string Body, DateTime Sent, bool Mine, int Receipt);
internal sealed record Inbox(Summary[] Threads, bool More, int Unread, int Alerts, Letter[] Delivery);
internal sealed record History(Summary Thread, Letter[] Messages, bool More);

internal sealed partial class SocialStore
{
    internal const int Page = 8;
    private const string Recent = "now() - interval '30 days'";

    public async Task SetAudienceAsync(Guid owner, bool everyone, CancellationToken ct)
    {
        await using var dbConnection = await db.OpenConnectionAsync(ct);
        await dbConnection.ExecuteAsync(new CommandDefinition("""
            insert into preferences (account_id, everyone) values (@owner, @everyone)
            on conflict (account_id) do update set everyone = excluded.everyone
            """, new { owner, everyone }, cancellationToken: ct));
    }

    public async Task<bool> MuteAsync(Guid owner, Guid id, bool mute, CancellationToken ct)
    {
        await using var connection = await db.OpenConnectionAsync(ct);
        return await connection.ExecuteAsync(new CommandDefinition("""
            update conversations set muted_a = case when a = @owner then @mute else muted_a end,
                                     muted_b = case when b = @owner then @mute else muted_b end
            where id = @id and @owner in (a, b)
            """, new { owner, id, mute }, cancellationToken: ct)) == 1;
    }

    public async Task<Destination?> ResolveAsync(Guid owner, Guid id, CancellationToken ct)
    {
        await using var connection = await db.OpenConnectionAsync(ct);
        return await connection.QuerySingleOrDefaultAsync<Destination>(new CommandDefinition($"""
            select other, name, actor, target from mailboxes
            where owner = @owner and id = @id and updated > {Recent}
            """, new { owner, id }, cancellationToken: ct));
    }

    public async Task<(bool Found, Confirmation? Result)> RetryAsync(
        Guid owner, Guid sendId, string address, string body, CancellationToken ct)
    {
        await using var connection = await db.OpenConnectionAsync(ct);
        var previous = await connection.QuerySingleOrDefaultAsync<(Guid Thread, Guid Message, bool Same)>(
            new CommandDefinition($"""
                select conversation, id, address = @address and body = @body from private_messages
                where sender = @owner and send_id = @sendId and sent > {Recent}
                """, new { owner, sendId, address, body }, cancellationToken: ct));
        return (previous.Message != Guid.Empty, previous.Same ? new(previous.Thread, previous.Message) : null);
    }

    // The hub holds both account locks. One statement checks policy, spends a token and
    // stores the letter atomically without holding the locks across multiple round trips.
    public async Task<(Confirmation? Result, string? Error)> PostAsync(Guid owner, string author,
        Destination to, Guid sendId, string address, string body, CancellationToken ct)
    {
        await using var connection = await db.OpenConnectionAsync(ct);
        var args = new { owner, author, to.Other, to.Name, to.Actor, to.Target, sendId, address, body };
        var result = await connection.QuerySingleAsync<(bool Allowed, Guid? Thread, Guid? Message)>(new CommandDefinition("""
            with allowed as (
                select @owner as sender where @owner <> @Other and not exists (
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
                    where m.sender = @owner and m.sent > now() - interval '1 hour' and c.actor_a is not null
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
                returning conversation, id
            )
            select exists (select from allowed), (select conversation from posted), (select id from posted)
            """, args, cancellationToken: ct));
        return result is { Thread: { } thread, Message: { } message }
            ? (new Confirmation(thread, message), null)
            : (null, result.Allowed ? "limited" : "unavailable");
    }

    private const string SummaryColumns = """
        select t.id, t.name, case when t.actor is not null then t.own end as own, t.muted,
               (select count(*)::int from private_messages u where u.recipient = @owner and u.conversation = t.id
                   and u.receipt < 2 and u.sent > now() - interval '30 days') as unread, last.id as cursor
        from mailboxes t join private_messages last on last.position = t.latest
        where t.owner = @owner and last.sent > now() - interval '30 days'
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
                and (@before = @empty or t.latest < (select position from private_messages
                    where id = @before and @owner in (sender, recipient)))
                order by t.latest desc limit {Page + 1};
            select count(*)::int, count(*) filter (where not t.muted)::int
                from private_messages m join mailboxes t on t.id = m.conversation and t.owner = m.recipient
                where m.recipient = @owner and m.receipt < 2 and m.sent > {Recent};
            {MessageColumns}
                where recipient = @owner and receipt = 0 and sent > {Recent} order by position limit {Page};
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
            where owner = @owner and other = @other and actor is null and updated > {Recent}
            """, new { owner, other }, cancellationToken: ct));
    }

    public async Task<History?> HistoryAsync(Guid owner, Guid id, Guid before, CancellationToken ct)
    {
        await using var connection = await db.OpenConnectionAsync(ct);
        using var rows = await connection.QueryMultipleAsync(new CommandDefinition($"""
            {SummaryColumns} and t.id = @id;
            {MessageColumns}
                where conversation = @id and @owner in (sender, recipient) and sent > {Recent}
                and (@before = @empty or position < (select position from private_messages
                    where id = @before and conversation = @id))
                order by position desc limit {Page + 1};
            """, new { owner, id, before, empty = Guid.Empty }, cancellationToken: ct));
        var thread = await rows.ReadSingleOrDefaultAsync<Summary>();
        var page = (await rows.ReadAsync<Letter>()).ToArray();
        return thread is null ? null : new History(thread, page.Take(Page).ToArray(), page.Length > Page);
    }

    public async Task<Guid[]> AcknowledgeMessagesAsync(Guid owner, Guid[] ids, bool read, CancellationToken ct)
    {
        await using var connection = await db.OpenConnectionAsync(ct);
        return (await connection.QueryAsync<Guid>(new CommandDefinition($"""
            with changed as (
                update private_messages m set receipt = @state,
                    published = case when not exists (
                        select from preferences where account_id = @owner and visibility = 'invisible'
                    ) and not exists (
                        select from blocks where (owner = @owner and target = m.sender) or (owner = m.sender and target = @owner)
                    ) then @state else published end
                where m.id = any(@ids) and m.recipient = @owner and m.receipt < @state and m.sent > {Recent}
                returning sender, published
            )
            select distinct sender from changed where published = @state
            """,
            new { owner, ids, state = read ? 2 : 1 }, cancellationToken: ct))).ToArray();
    }

    public async Task PurgeMailAsync(CancellationToken ct)
    {
        await using var connection = await db.OpenConnectionAsync(ct);
        await connection.ExecuteAsync(new CommandDefinition($"""
            delete from private_messages where id in (
                select id from private_messages where sent <= {Recent} order by sent limit 10000
            );
            delete from conversations where id in (
                select id from conversations c where updated <= {Recent}
                    and not exists (select from private_messages m where m.conversation = c.id)
                    order by updated limit 1000
            ) and updated <= {Recent};
            """, cancellationToken: ct));
    }
}
