using Dapper;
using Mmorpg.Server.Common.Social;
using Npgsql;

namespace Mmorpg.SocialService;

// The numbers are stored. An instance treats one that it does not know as every kind.
internal enum NoteKind : short
{
    Presence = 1,
    Contacts = 2,
    Inbox = 3,
    Receipts = 4,
    Check = 5,
    Offer = 6
}

internal sealed class Note
{
    public long Id { get; init; }
    public short Kind { get; init; }
    public Guid[] Accounts { get; init; } = [];
    public long[]? Revisions { get; init; }
    public Guid? About { get; init; }
}

internal sealed class Neighbor
{
    public Guid Id { get; init; }
    public long Beat { get; init; }
    public bool Dead { get; init; }

    // It has not heard from DirectoryService, so the places of its players are unknown.
    public bool Lost { get; init; }
}

// An account as the database has it. Connection is null when it is offline for its friends.
internal sealed class Remote
{
    public Guid Account { get; init; }
    public Guid? Connection { get; init; }
    public Guid Instance { get; init; }
    public Guid Session { get; init; }
    public short Version { get; init; }
    public bool Away { get; init; }
    public bool Known { get; init; }
    public string Visibility { get; init; } = "visible";
    public string? Character { get; init; }
    public string? Shard { get; init; }
    public string? ShardId { get; init; }
    public DateTime? LastVisible { get; init; }

    // The connection that the account has, also when it is invisible. Never shown to anyone.
    public Guid? Current { get; init; }
}

// Several instances meet only here. preferences is always locked before connections, by account id and in
// a statement of its own, so that the next statement sees what it waited for.
internal sealed partial class SocialStore
{
    // Locks the accounts in @locked until the transaction ends, which is the end of the statements
    // unless there is one, and returns the rows of the one result of the statements after it.
    private static async Task<T[]> LockedAsync<T>(NpgsqlConnection connection, string sql, object args,
        CancellationToken ct, NpgsqlTransaction? tx = null)
    {
        using var rows = await connection.QueryMultipleAsync(new CommandDefinition("""
            insert into preferences (account_id) select key from unnest(@locked) as key order by key on conflict do nothing;
            select 1 from preferences where account_id = any(@locked) order by account_id for no key update;

            """ + sql, args, tx, cancellationToken: ct));
        await rows.ReadAsync<int>();
        return (await rows.ReadAsync<T>()).ToArray();
    }

    // Whether a command still comes from the current connection of its account.
    private static string From(string account, string connection = "@connection") =>
        $"({connection}::uuid is null or exists (select from connections where account_id = {account} and id = {connection}))";

    // A part of a statement: one note to each other instance that has any of the accounts.
    private static string Tell(NoteKind kind, string accounts) => $"""
        insert into notes (instance, kind, accounts)
        select instance, {(short)kind}, array_agg(account_id) from connections
        where account_id in ({accounts}) and instance <> @Instance group by instance
        """;

    private readonly SemaphoreSlim joining = new(1);
    private long beat = -1;

    public Guid Instance { get; private set; } = Guid.NewGuid();

    private async Task JoinedAsync(Func<Task> work, CancellationToken ct)
    {
        await joining.WaitAsync(ct);
        try
        {
            if (beat < 0)
            {
                await using var connection = await live.OpenConnectionAsync(ct);
                await connection.ExecuteAsync(new CommandDefinition(
                    "insert into instances (id) values (@Instance) on conflict do nothing", new { Instance }, cancellationToken: ct));
                beat = 0;
            }

            await work();
        }
        finally
        {
            joining.Release();
        }
    }

    // Raises the counter that the others watch. False when the row was marked dead, removed or set
    // back: whoever did it has given the accounts away, so this instance goes on under a new id.
    public async Task<bool> BeatAsync(bool lost, CancellationToken ct)
    {
        var counted = false;
        await JoinedAsync(async () =>
        {
            await using var connection = await live.OpenConnectionAsync(ct);

            // A beat whose answer was lost may have been counted.
            counted = await connection.ExecuteAsync(new CommandDefinition("""
                update instances set beat = @next, seen = now(), lost = @lost
                where id = @Instance and not dead and beat in (@beat, @next)
                """, new { Instance, beat, next = beat + 1, lost }, cancellationToken: ct)) == 1;
            if (counted)
            {
                beat++;
            }
            else
            {
                Instance = Guid.NewGuid();
                beat = -1;
            }
        }, ct);
        return counted;
    }

    // Nobody has to wait until the counter of an instance that left in good order stands still.
    public async Task QuitAsync(CancellationToken ct)
    {
        await using var connection = await live.OpenConnectionAsync(ct);
        await connection.ExecuteAsync(new CommandDefinition("""
            update instances set dead = true where id = @Instance;
            delete from notes where instance = @Instance;
            delete from instances where id = @Instance and not exists (select from connections where instance = @Instance);
            """, new { Instance }, cancellationToken: ct));
    }

    // Replaces an older connection of the account on any instance. False when a newer one exists, or
    // when the others count this instance as dead.
    public async Task<bool> RegisterAsync(Guid id, SocialAccount account, int version, CancellationToken ct)
    {
        await JoinedAsync(() => Task.CompletedTask, ct);
        await using var connection = await db.OpenConnectionAsync(ct);
        return (await LockedAsync<bool>(connection, """
            with registered as (
                insert into connections (account_id, id, instance, session, generation, version, character, shard, shard_id)
                select @AccountId, @id, @Instance, @SessionId, @Generation, @version, @Character, @Shard, @ShardId
                where exists (select from instances where id = @Instance and not dead)
                on conflict (account_id) do update set id = excluded.id, instance = excluded.instance,
                    session = excluded.session, generation = excluded.generation, version = excluded.version,
                    away = false, known = true,
                    character = excluded.character, shard = excluded.shard, shard_id = excluded.shard_id
                where connections.generation < excluded.generation
                    or not exists (select from instances where id = connections.instance and not dead)
                returning account_id
            )
            select exists (select from registered);
            """,
            new
            {
                locked = new[] { account.AccountId },
                id,
                Instance,
                version = (short)version,
                account.AccountId,
                account.SessionId,
                account.Generation,
                account.Character,
                account.Shard,
                account.ShardId
            }, ct))[0];
    }

    // The accounts whose given connection was still the current one, and which are offline now.
    public async Task<Guid[]> LeaveAsync(Guid[] accounts, Guid[] ids, CancellationToken ct)
    {
        await using var connection = await db.OpenConnectionAsync(ct);
        return await LockedAsync<Guid>(connection, """
            with gone as (
                delete from connections where account_id = any(@locked) and id = any(@ids) returning account_id
            ), seen as (
                update preferences p set last_visible = now() from gone
                where p.account_id = gone.account_id and p.visibility <> 'invisible'
            )
            select account_id from gone;
            """, new { locked = accounts, ids }, ct);
    }

    // Saved first and told second, in two transactions: a friend that registers in between reads it.
    public async Task SavePresenceAsync(SocialPeer.Presence[] changed, CancellationToken ct)
    {
        await using var connection = await db.OpenConnectionAsync(ct);
        await connection.ExecuteAsync(new CommandDefinition("""
            update connections c set away = n.away, known = n.known, character = n.character, shard = n.shard, shard_id = n.shard_id
            from unnest(@accounts, @ids, @away, @known, @characters, @shards, @shardIds)
                as n(account_id, id, away, known, character, shard, shard_id)
            where c.account_id = n.account_id and c.id = n.id;
            """,
            new
            {
                accounts = changed.Select(p => p.Account).ToArray(),
                ids = changed.Select(p => p.Connection).ToArray(),
                away = changed.Select(p => p.Away).ToArray(),
                known = changed.Select(p => p.Known).ToArray(),
                characters = changed.Select(p => p.Character).ToArray(),
                shards = changed.Select(p => p.Shard).ToArray(),
                shardIds = changed.Select(p => p.ShardId).ToArray()
            }, cancellationToken: ct));
    }

    public async Task TellPresenceAsync(Guid[] accounts, CancellationToken ct)
    {
        await using var connection = await db.OpenConnectionAsync(ct);
        await connection.ExecuteAsync(new CommandDefinition($"""
            insert into notes (instance, kind, accounts)
            select id, {(short)NoteKind.Presence}, @accounts from instances where id <> @Instance and not dead
            """, new { accounts, Instance }, cancellationToken: ct));
    }

    // Deletes the notes that were handled, and reads the next ones and who else runs.
    public async Task<(Neighbor[] Instances, Note[] Notes)> NotesAsync(long[] handled, int limit, CancellationToken ct)
    {
        await JoinedAsync(() => Task.CompletedTask, ct);
        await using var connection = await live.OpenConnectionAsync(ct);
        using var rows = await connection.QueryMultipleAsync(new CommandDefinition($"""
            delete from notes where instance = @Instance and id = any(@handled);
            select id, beat, dead, lost from instances;
            select id, kind, accounts, about from notes
            where instance = @Instance and kind <> {(short)NoteKind.Check} order by id limit @limit;
            """, new { handled, Instance, limit }, cancellationToken: ct));
        return ((await rows.ReadAsync<Neighbor>()).ToArray(), (await rows.ReadAsync<Note>()).ToArray());
    }

    // What is true now about the accounts and the two friends of each offer, then the offers, and last
    // which accounts changed their contacts meanwhile: a block that came before the first read is always
    // in the last one.
    public async Task<(Remote[] Accounts, StoredOffer[] Offers, Note[] Contacts)> LookUpAsync(
        Guid[] accounts, Guid[] offers, CancellationToken ct)
    {
        await using var connection = await live.OpenConnectionAsync(ct);
        using var rows = await connection.QueryMultipleAsync(new CommandDefinition($"""
            select a.id as account, case when p.visibility <> 'invisible' then c.id end as connection,
                   coalesce(c.instance, @nobody) as instance, coalesce(c.session, @nobody) as session, coalesce(c.version, 0::smallint) as version, coalesce(c.away, false) as away,
                   coalesce(c.known, false) as known, coalesce(p.visibility, 'visible') as visibility,
                   c.character, c.shard, c.shard_id as "ShardId", p.last_visible as "LastVisible", c.id as current
            from (select unnest(@accounts) union select unnest(array[source, target]) from shard_offers where id = any(@offers)) as a(id)
            left join preferences p on p.account_id = a.id
            left join (connections c join instances i on i.id = c.instance and not i.dead) on c.account_id = a.id;
            {OfferColumns} where id = any(@offers) and open and created > now() - interval '1 minute';
            select id, kind, accounts from notes where instance = @Instance and kind = {(short)NoteKind.Contacts};
            """, new { accounts, offers, Instance, nobody = Guid.Empty }, cancellationToken: ct));
        return ((await rows.ReadAsync<Remote>()).ToArray(), (await rows.ReadAsync<StoredOffer>()).ToArray(),
            (await rows.ReadAsync<Note>()).ToArray());
    }

    // Which connection each account has right now, wherever it is.
    public async Task<Dictionary<Guid, Guid>> ConnectionsAsync(Guid[] accounts, CancellationToken ct)
    {
        await using var connection = await live.OpenConnectionAsync(ct);
        return (await connection.QueryAsync<(Guid Account, Guid Id)>(new CommandDefinition(
            "select account_id, id from connections where account_id = any(@accounts)", new { accounts },
            cancellationToken: ct))).ToDictionary(row => row.Account, row => row.Id);
    }

    // Hands changes that DirectoryService named to the instances of their accounts.
    public async Task PassOnAsync(SocialAccountChange[] changes, CancellationToken ct)
    {
        await using var connection = await live.OpenConnectionAsync(ct);
        await connection.ExecuteAsync(new CommandDefinition($"""
            insert into notes (instance, kind, accounts, revisions)
            select c.instance, {(short)NoteKind.Check}, array_agg(n.account order by n.account), array_agg(n.revision order by n.account)
            from unnest(@accounts, @revisions) as n(account, revision)
            join connections c on c.account_id = n.account and c.instance <> @Instance
            group by c.instance;
            """,
            new { accounts = changes.Select(c => c.AccountId).ToArray(), revisions = changes.Select(c => c.Revision).ToArray(), Instance },
            cancellationToken: ct));
    }

    // Read apart from the other notes, so that nothing delays the word that vouches for connections.
    public async Task<Note[]> CheckNotesAsync(long[] handled, CancellationToken ct)
    {
        await using var connection = await live.OpenConnectionAsync(ct);
        using var rows = await connection.QueryMultipleAsync(new CommandDefinition($"""
            delete from notes where instance = @Instance and id = any(@handled);
            select id, kind, accounts, revisions from notes
            where instance = @Instance and kind = {(short)NoteKind.Check} order by id;
            """, new { handled, Instance }, cancellationToken: ct));
        return (await rows.ReadAsync<Note>()).ToArray();
    }

    public async Task MarkDeadAsync(Guid instance, long seenBeat, CancellationToken ct)
    {
        await using var connection = await live.OpenConnectionAsync(ct);
        await connection.ExecuteAsync(new CommandDefinition(
            "update instances set dead = true where id = @instance and beat = @seenBeat",
            new { instance, seenBeat }, cancellationToken: ct));
    }

    // Removes connections of instances that are dead or unknown, some at a time. Two instances may do
    // it at once. The accounts that it returns are offline.
    public async Task<Guid[]> RemoveAbandonedAsync(int limit, CancellationToken ct)
    {
        await using var connection = await db.OpenConnectionAsync(ct);
        await using var tx = await connection.BeginTransactionAsync(ct);
        var locked = (await connection.QueryAsync<Guid>(new CommandDefinition("""
            select c.account_id from connections c left join instances i on i.id = c.instance
            where i.id is null or i.dead order by c.account_id limit @limit
            """, new { limit }, tx, cancellationToken: ct))).ToArray();
        if (locked.Length == 0)
        {
            return [];
        }

        var gone = await LockedAsync<Guid>(connection, """
            with gone as (
                delete from connections c where account_id = any(@locked)
                    and not exists (select from instances i where i.id = c.instance and not i.dead)
                returning account_id, instance
            ), seen as (
                update preferences p set last_visible = coalesce(i.seen, now())
                from gone left join instances i on i.id = gone.instance
                where p.account_id = gone.account_id and p.visibility <> 'invisible'
            )
            select account_id from gone;
            """, new { locked }, ct, tx);
        await tx.CommitAsync(ct);
        return gone;
    }

    // Last, once no connection names it any more.
    public async Task RemoveDeadInstancesAsync(CancellationToken ct)
    {
        await using var connection = await db.OpenConnectionAsync(ct);
        await connection.ExecuteAsync(new CommandDefinition("""
            delete from instances i where dead and not exists (select from connections c where c.instance = i.id);
            delete from notes n where not exists (select from instances i where i.id = n.instance);
            """, cancellationToken: ct));
    }
}
