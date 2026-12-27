using Dapper;
using Mmorpg.GameService.Platform.Configuration;
using Mmorpg.Server.Common.Social;
using Npgsql;

namespace Mmorpg.SocialService;

internal sealed record Contact(Guid Id, Guid Other, string Name, string Kind, DateTime? LastVisible);
internal sealed record Profile(string Visibility, bool Pending, Contact[] Contacts, bool Everyone = false);

// live is a small pool of its own, so that a rush of players cannot delay what keeps the instance alive.
internal sealed partial class SocialStore(NpgsqlDataSource db, NpgsqlDataSource? live = null)
{
    private readonly NpgsqlDataSource live = live ?? db;

    // How the statements of this store reach the database. Every one is prepared, and planned once for all
    // values: planning them anew took more of the database than running them. A plan stays while the tables
    // grow, so one that was made for a few rows must look up row by row too and never read a table or a
    // whole index to join it. What has no matching index is still read whole, and must not be compiled for
    // the cost that this pretends. No statement leaves a setting or a lock behind in its session, so a
    // connection goes back to the pool as it is.
    public static string Connect(string connectionString, int? connections = null)
    {
        var settings = new NpgsqlConnectionStringBuilder(connectionString)
        {
            MaxAutoPrepare = PlatformOptions.DefaultMaximumPreparedStatements,
            NoResetOnClose = true
        };
        settings.Options = $"{settings.Options} -c plan_cache_mode=force_generic_plan -c enable_seqscan=off"
            + " -c enable_hashjoin=off -c enable_mergejoin=off -c jit=off";
        settings.MaxPoolSize = connections ?? settings.MaxPoolSize;
        return settings.ConnectionString;
    }

    // A filter that DirectoryService confirmed and no longer has, because its database went back in time,
    // is pending again. One whose revision DirectoryService has passed, because this database went back,
    // moves past it, or the directory would refuse every change until it caught up. A confirmation that
    // is under way at this moment only sends the filter once more.
    public async Task<Profile> LoadAsync(Guid account, CancellationToken ct, long? blockRevision = null)
    {
        await using var connection = await db.OpenConnectionAsync(ct);
        using var rows = await connection.QueryMultipleAsync(new CommandDefinition("""
            update preferences set acknowledged = @blockRevision
            where account_id = @account and acknowledged > @blockRevision;
            update preferences set revision = @blockRevision + 1
            where account_id = @account
                and (revision < @blockRevision or (revision = @blockRevision and acknowledged < revision));
            select visibility, revision > acknowledged, everyone from preferences where account_id = @account;
            with edges as (
                select id, recipient as other, recipient_name as name,
                       case when friends_since is null then 'sent' else 'friend' end as kind
                from contacts where sender = @account and (expires_at is null or expires_at > now())
                union all
                select id, sender, sender_name,
                       case when friends_since is null then 'incoming' else 'friend' end
                from contacts where recipient = @account and (expires_at is null or expires_at > now())
                union all
                select id, target, name, 'block' from blocks where owner = @account
            )
            select e.id, e.other, e.name, e.kind, p.last_visible as "LastVisible"
            from edges e left join preferences p on p.account_id = e.other and e.kind = 'friend'
            order by e.id;
            """, new { account, blockRevision }, cancellationToken: ct));
        var settings = await rows.ReadSingleOrDefaultAsync<(string Visibility, bool Pending, bool Everyone)>();
        return new Profile(settings.Visibility ?? "visible", settings.Pending, (await rows.ReadAsync<Contact>()).ToArray(), settings.Everyone);
    }

    // False when the connection is no longer the account's current one.
    public async Task<bool> SetVisibilityAsync(Guid account, string visibility, CancellationToken ct, Guid? connection = null)
    {
        await using var link = await db.OpenConnectionAsync(ct);
        return (await LockedAsync<Guid>(link, $"""
            update preferences set visibility = @visibility,
                last_visible = case when visibility = 'invisible' then last_visible else now() end
            where account_id = @account and {From("@account")} returning account_id;
            """, new { locked = new[] { account }, account, visibility, connection }, ct)).Length == 1;
    }

    public async Task<bool> ChangeAsync(Guid account, string action, Guid id, SocialCharacter target, string? sender,
        CancellationToken ct, Guid? connection = null)
    {
        if (account == target.AccountId)
        {
            return false;
        }

        await using var link = await db.OpenConnectionAsync(ct);
        await using var tx = await link.BeginTransactionAsync(ct);
        var args = new { me = account, other = target.AccountId, id, target.Name, sender, connection, Instance };
        CommandDefinition Sql(string text) => new(text, args, tx, cancellationToken: ct);

        // Lock both endpoints in one order before testing limits or the opposite direction.
        if (!(await LockedAsync<bool>(link, $"select {From("@me")};",
            new { locked = new[] { account, target.AccountId }, me = account, connection }, ct, tx))[0])
        {
            return false;
        }

        const string available = """
            not exists (select from blocks where (owner = @me and target = @other)
                or (owner = @other and target = @me))
            """;
        const string space = """
            (select count(*) from contacts where (sender = @me or recipient = @me) and friends_since is not null) < 200
            and (select count(*) from contacts where (sender = @other or recipient = @other) and friends_since is not null) < 200
            """;
        const string deletePair = """
            delete from contacts where ((sender = @me and recipient = @other) or (sender = @other and recipient = @me))
            """;

        if (action == "request")
        {
            await link.ExecuteAsync(Sql(deletePair + " and expires_at <= now()"));
        }

        var command = action switch
        {
            "request" when sender is not null => $"""
                insert into contacts (id, sender, recipient, sender_name, recipient_name)
                select gen_random_uuid(), @me, @other, @sender, @Name
                where {available} and {space}
                  and (select count(*) from contacts where sender = @me and expires_at > now()) < 50
                  and (select count(*) from contacts where recipient = @other and expires_at > now()) < 200
                on conflict do nothing
                """,
            "accept" => $"""
                update contacts set friends_since = now(), expires_at = null
                where id = @id and sender = @other and recipient = @me and expires_at > now()
                  and {available} and {space}
                """,
            "remove" => """
                delete from contacts where id = @id and
                    ((sender = @me and recipient = @other) or (sender = @other and recipient = @me))
                """,
            "block" => """
                insert into blocks (id, owner, target, name)
                select gen_random_uuid(), @me, @other, @Name
                where (select count(*) from blocks where owner = @me) < 200
                on conflict do nothing
                """,
            "unblock" => "delete from blocks where id = @id and owner = @me and target = @other",
            _ => null
        };
        if (command is null || await link.ExecuteAsync(Sql(command)) != 1)
        {
            return false;
        }

        if (action == "block")
        {
            await link.ExecuteAsync(Sql(deletePair));
        }

        if (action is "block" or "unblock")
        {
            await link.ExecuteAsync(Sql("update preferences set revision = revision + 1 where account_id = @me"));
        }

        await link.ExecuteAsync(Sql(Tell(NoteKind.Contacts, "@me, @other")));
        await tx.CommitAsync(ct);
        return true;
    }

    public async Task<BlockFilter[]> PendingAsync(CancellationToken ct)
    {
        await using var connection = await db.OpenConnectionAsync(ct);
        return (await connection.QueryAsync<BlockFilter>(new CommandDefinition("""
            select p.account_id as "AccountId", p.revision,
                   array(select target from blocks where owner = p.account_id order by target) as "Accounts"
            from preferences p where revision > acknowledged order by account_id limit 64;
            """, cancellationToken: ct))).ToArray();
    }

    public async Task AcknowledgeAsync(BlockFilter filter, CancellationToken ct)
    {
        await using var connection = await db.OpenConnectionAsync(ct);
        await LockedAsync<Guid>(connection, $"""
            with acknowledged as (
                update preferences set acknowledged = @Revision
                where account_id = @AccountId and revision = @Revision returning account_id
            ), told as ({Tell(NoteKind.Contacts, "select account_id from acknowledged")})
            select account_id from acknowledged;
            """, new { locked = new[] { filter.AccountId }, filter.AccountId, filter.Revision, Instance }, ct);
    }

    // Loading leaves out a request that ran out, so an account that connects meanwhile misses nothing.
    public async Task<Guid[]> ExpireAsync(CancellationToken ct)
    {
        await using var connection = await db.OpenConnectionAsync(ct);
        return (await connection.QueryAsync<Guid>(new CommandDefinition($"""
            with expired as (
                delete from contacts where id in (
                    select id from contacts where expires_at <= now() limit 500 for update skip locked
                ) and expires_at <= now() returning sender, recipient
            ), accounts as (
                select sender as id from expired union select recipient from expired
            ), told as ({Tell(NoteKind.Contacts, "select id from accounts")})
            select id from accounts;
            """, new { Instance }, cancellationToken: ct))).ToArray();
    }
}
