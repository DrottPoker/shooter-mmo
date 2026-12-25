using Dapper;
using Mmorpg.Server.Common.Social;
using Npgsql;

namespace Mmorpg.SocialService;

internal sealed record Contact(Guid Id, Guid Other, string Name, string Kind, DateTime? LastVisible);
internal sealed record Profile(string Visibility, bool Pending, Contact[] Contacts, bool Everyone = false);

internal sealed partial class SocialStore(NpgsqlDataSource db)
{
    // A filter that DirectoryService confirmed and no longer has, because its database went back in time,
    // is pending again. A confirmation that is under way at this moment only sends it once more.
    public async Task<Profile> LoadAsync(Guid account, CancellationToken ct, long? blockRevision = null)
    {
        await using var connection = await db.OpenConnectionAsync(ct);
        using var rows = await connection.QueryMultipleAsync(new CommandDefinition("""
            update preferences set acknowledged = @blockRevision
            where account_id = @account and acknowledged > @blockRevision;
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

    public async Task SetVisibilityAsync(Guid account, string visibility, CancellationToken ct)
    {
        await using var connection = await db.OpenConnectionAsync(ct);
        await connection.ExecuteAsync(new CommandDefinition("""
            insert into preferences (account_id, visibility, last_visible) values (@account, @visibility, clock_timestamp())
            on conflict (account_id) do update set visibility = excluded.visibility,
                last_visible = case when preferences.visibility = 'invisible'
                                    then preferences.last_visible else now() end;
            """, new { account, visibility }, cancellationToken: ct));
    }

    public async Task SeenAsync(Guid account, CancellationToken ct)
    {
        await using var connection = await db.OpenConnectionAsync(ct);
        await connection.ExecuteAsync(new CommandDefinition("""
            insert into preferences (account_id, last_visible) values (@account, now())
            on conflict (account_id) do update set last_visible = now() where preferences.visibility <> 'invisible';
            """, new { account }, cancellationToken: ct));
    }

    public async Task<bool> ChangeAsync(Guid account, string action, Guid id, SocialCharacter target, string? sender, CancellationToken ct)
    {
        if (account == target.AccountId)
        {
            return false;
        }

        await using var connection = await db.OpenConnectionAsync(ct);
        await using var tx = await connection.BeginTransactionAsync(ct);
        var args = new { me = account, other = target.AccountId, id, target.Name, sender };
        CommandDefinition Sql(string text) => new(text, args, tx, cancellationToken: ct);

        // Lock both endpoints in one order before testing limits or the opposite direction.
        await connection.ExecuteAsync(Sql("""
            insert into preferences (account_id)
            select unnest(array[@me, @other]) as key order by key on conflict do nothing;
            select account_id from preferences where account_id in (@me, @other) order by account_id for update;
            """));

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
            await connection.ExecuteAsync(Sql(deletePair + " and expires_at <= now()"));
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
        if (command is null || await connection.ExecuteAsync(Sql(command)) != 1)
        {
            return false;
        }

        if (action == "block")
        {
            await connection.ExecuteAsync(Sql(deletePair));
        }

        if (action is "block" or "unblock")
        {
            await connection.ExecuteAsync(Sql("update preferences set revision = revision + 1 where account_id = @me"));
        }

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
        await connection.ExecuteAsync(new CommandDefinition("""
            update preferences set acknowledged = @Revision where account_id = @AccountId and revision = @Revision
            """, filter, cancellationToken: ct));
    }

    public async Task<Guid[]> ExpireAsync(CancellationToken ct)
    {
        await using var connection = await db.OpenConnectionAsync(ct);
        return (await connection.QueryAsync<Guid>(new CommandDefinition("""
            with expired as (
                delete from contacts where id in (select id from contacts where expires_at <= now() limit 500)
                    and expires_at <= now() returning sender, recipient
            )
            select sender from expired union select recipient from expired;
            """, cancellationToken: ct))).ToArray();
    }
}
