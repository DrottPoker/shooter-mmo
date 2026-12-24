using System.Security.Claims;
using Dapper;
using Mmorpg.GameService.Accounts.Contracts;
using Mmorpg.GameService.Platform.Database;
using Mmorpg.GameService.Platform.Http;
using Mmorpg.GameService.Platform.Security;
using Mmorpg.Server.Common.Social;
using Npgsql;

namespace Mmorpg.GameService.Accounts.Social;

internal static class SocialEndpoints
{
    public static void MapSocialEndpoints(this IEndpointRouteBuilder endpoints)
    {
        endpoints.MapPost("/api/social/tickets", async (
            ClaimsPrincipal principal, SocialServiceKey serviceKey, NpgsqlDataSource db, CancellationToken ct) =>
        {
            if (serviceKey.Get() is null)
            {
                return Results.StatusCode(StatusCodes.Status503ServiceUnavailable);
            }

            return Results.Ok(await IssueAsync(principal.GetAccountId(), principal.GetSessionId(), db, ct));
        }).RequireAuthorization(AuthenticationConstants.AccountSessionPolicy)
            .RequireRateLimiting(AccountRateLimitPolicies.Action)
            .WithMetadata(new SensitiveResponseAttribute(), new PassiveSessionAttribute());

        var group = endpoints.MapGroup("/internal/social")
            .RequireAuthorization(SocialAuthenticationHandler.Policy)
            .WithMetadata(new SensitiveResponseAttribute());
        group.MapPost("/consume", Consume);
        group.MapPost("/sessions", Validate);
        group.MapPost("/changes", Changes);
        group.MapPost("/lookup", Lookup);
        group.MapPost("/filters", Project);
    }

    internal static async Task<SocialTicket> IssueAsync(Guid account, Guid session, NpgsqlDataSource db, CancellationToken ct)
    {
        var ticket = TokenGenerator.CreateToken();
        await using var connection = await db.OpenConnectionAsync(ct);
        await connection.ExecuteAsync(new CommandDefinition("""
            delete from social_tickets where account_id in (
                select account_id from social_tickets where expires_at <= now()
                order by expires_at limit 64 for update skip locked
            );
            insert into social_tickets (account_id, session_id, ticket_hash, expires_at)
            values (@Account, @Session, @Hash, now() + interval '30 seconds')
            on conflict (account_id) do update set session_id = excluded.session_id,
                ticket_hash = excluded.ticket_hash, generation = default, expires_at = excluded.expires_at;
            """, new
        {
            Account = account,
            Session = session,
            Hash = TokenGenerator.HashToken(ticket)
        }, cancellationToken: ct));
        return new SocialTicket(ticket);
    }

    internal static async Task<IResult> Consume(
        SocialTicket request, NpgsqlDataSource db, CancellationToken ct)
    {
        if (request.Ticket is not { Length: 43 })
        {
            return Results.Unauthorized();
        }

        var accounts = await ReadAccountsAsync($"""
            with consumed as (
                delete from social_tickets where ticket_hash = @Hash and expires_at > clock_timestamp()
                returning account_id, session_id, generation
            )
            {SessionQuery("consumed.generation")}
            join consumed on consumed.session_id = session.id and consumed.account_id = session.account_id
            where session.revoked_at is null;
            """, new { Hash = TokenGenerator.HashToken(request.Ticket) }, db, ct);
        return accounts.Count == 0 ? Results.Unauthorized() : Results.Ok(accounts.Single());
    }

    internal static async Task<IResult> Validate(
        SocialSessions request, NpgsqlDataSource db, CancellationToken ct)
    {
        if (request.Sessions is not { Length: > 0 and <= 250 })
        {
            return Results.BadRequest();
        }

        return Results.Ok(await ReadAccountsAsync($"""
            {SessionQuery("0::bigint")}
            where session.id = any(@Sessions) and session.revoked_at is null;
            """, new { request.Sessions }, db, ct));
    }

    // Forgets the changes that SocialService confirms and names the ones that remain. A change that
    // a producer holds is getting a new revision, so the confirmation of the old one skips it.
    internal static async Task<IResult> Changes(
        SocialChangesRequest request, NpgsqlDataSource db, ShardGroups groups, CancellationToken ct)
    {
        if (request.Confirmed is not { Length: <= SocialChanges.MaximumChanges } || request.Confirmed.Any(change => change is null))
        {
            return Results.BadRequest();
        }

        SocialAccountChange[] changes;
        await using (var connection = await db.OpenConnectionAsync(ct))
        {
            changes = (await connection.QueryAsync<SocialAccountChange>(new CommandDefinition("""
                with forgotten as materialized (
                    select change.account_id
                    from social_account_changes change
                    join unnest(@Accounts::uuid[], @Revisions::bigint[]) as confirmed(account_id, revision)
                      on confirmed.account_id = change.account_id and confirmed.revision = change.revision
                    for update of change skip locked
                )
                delete from social_account_changes change
                using forgotten
                where change.account_id = forgotten.account_id;

                select account_id as "AccountId", revision as "Revision"
                from social_account_changes
                order by revision
                limit @Maximum;
                """, new
            {
                Accounts = request.Confirmed.Select(change => change.AccountId).ToArray(),
                Revisions = request.Confirmed.Select(change => change.Revision).ToArray(),
                Maximum = SocialChanges.MaximumChanges
            }, cancellationToken: ct))).ToArray();
        }

        return Results.Ok(new SocialChanges(changes, await ReadOnlineShardIdsAsync(groups, ct)));
    }

    // The Shards of a group that does not answer are not online: nobody can reach them.
    private static async Task<string[]> ReadOnlineShardIdsAsync(ShardGroups groups, CancellationToken ct)
    {
        var ofGroups = await Task.WhenAll(groups.All.Select(async group =>
        {
            try
            {
                return await group.Shards.ReadOnlineIdsAsync(ct);
            }
            catch (ShardGroupUnavailableException)
            {
                return [];
            }
        }));
        return ofGroups.SelectMany(ids => ids).Order(StringComparer.Ordinal).ToArray();
    }

    // A session, over the alias session: its account with the characters that it has, and where
    // its character is in the World, or its body when the player just left it. Lasts says whether
    // its end has not passed.
    private static string SessionQuery(string generation) => $"""
        select session.id as "SessionId", session.account_id as "AccountId",
               array(select name from account_characters owned
                     where owned.account_id = session.account_id and owned.deleted_at is null
                     order by name, id) as "Names",
               array(select id from account_characters owned
                     where owned.account_id = session.account_id and owned.deleted_at is null
                     order by name, id) as "CharacterIds",
               account.chat_muted_until as "ChatMutedUntil", {generation} as "Generation",
               session.expires_at > now() as "Lasts",
               coalesce((
                   select filter.revision from social_block_filters filter
                   where filter.account_id = session.account_id), 0) as "BlockRevision",
               place.name as "CharacterName", place.shard_id as "ShardId", place.shard_name as "ShardName"
        from account_sessions session
        join accounts account on account.id = session.account_id
        left join lateral (
            select character.name, play.shard_id, play.shard_name
            from account_plays play
            join account_characters character on character.id = play.character_id and character.deleted_at is null
            where play.account_id = session.account_id
              and play.account_session_id = session.id
              and play.ended_at is null
              and play.started_at is not null
            order by play.left_behind_at is not null, play.started_at desc
            limit 1
        ) place on true
        """;

    // A session past its end is active only while it has a place. The place counts also while the
    // Shard's worker does not answer: SocialService shows it only while the Shard is among the
    // online ones of Changes.
    private static async Task<IReadOnlyList<SocialAccount>> ReadAccountsAsync(
        string sql, object parameters, NpgsqlDataSource db, CancellationToken ct)
    {
        await using var connection = await db.OpenConnectionAsync(ct);
        return (await connection.QueryAsync<SessionRow>(new CommandDefinition(sql, parameters, cancellationToken: ct)))
            .Where(session => session.Lasts || session.ShardId is not null)
            .Select(session => session.ToAccount())
            .ToArray();
    }

    internal static async Task<IResult> Lookup(CharacterLookup request, NpgsqlDataSource db, CancellationToken ct)
    {
        if (request.Name is not { Length: > 0 and <= 48 })
        {
            return Results.BadRequest();
        }

        await using var connection = await db.OpenConnectionAsync(ct);
        var target = await connection.QuerySingleOrDefaultAsync<SocialCharacter>(new CommandDefinition("""
            select account_id as "AccountId", name as "Name"
            from account_characters
            where normalized_name = @Name and deleted_at is null;
            """, new { Name = request.Name.ToUpperInvariant() }, cancellationToken: ct));
        return target is null ? Results.NotFound() : Results.Ok(target);
    }

    // Under the account's lock, as a chat mute is: a join of the account that is on its way either
    // reads this filter or has committed before the note about it goes out.
    internal static async Task<IResult> Project(
        BlockFilter filter, AccountNotes notes, NpgsqlDataSource db, CancellationToken ct)
    {
        if (filter.AccountId == Guid.Empty || filter.Revision <= 0 || filter.Accounts is not { Length: <= 200 }
            || filter.Accounts.Contains(filter.AccountId) || filter.Accounts.Contains(Guid.Empty))
        {
            return Results.BadRequest();
        }

        var (accepted, pendingNotes) = await StoreFilterAsync(filter, notes, db, ct);
        await notes.SendAsync(pendingNotes);
        return accepted ? Results.Ok() : Results.Conflict();
    }

    private static async Task<(bool Accepted, IReadOnlyList<PendingNotes> Notes)> StoreFilterAsync(
        BlockFilter filter, AccountNotes notes, NpgsqlDataSource db, CancellationToken ct)
    {
        await using var connection = await db.OpenConnectionAsync(ct);
        await using var transaction = await connection.BeginTransactionAsync(ct);
        var scope = new PostgresTransactionScope(connection, transaction);
        var batch = new PostgresBatch(scope);
        var account = batch.QuerySingleOrDefault<Guid?>(AccountLocks.LockSql, filter);
        var stored = batch.QuerySingleOrDefault<long?>("""
            insert into social_block_filters (account_id, revision, blocked)
            values (@AccountId, @Revision, @Accounts)
            on conflict (account_id) do update set revision = excluded.revision, blocked = excluded.blocked
            where social_block_filters.revision < excluded.revision
            returning revision;
            """, filter);
        var repeated = batch.QuerySingleOrDefault<long?>("""
            select revision from social_block_filters
            where account_id = @AccountId and revision = @Revision and blocked = @Accounts;
            """, filter);
        await batch.ExecuteAsync(ct);
        IReadOnlyList<PendingNotes> pendingNotes = [];
        if (stored.Value is not null && account.Value is not null)
        {
            await connection.ExecuteAsync(new CommandDefinition(
                AccountFactsSql.AdvanceSql, new { filter.AccountId }, transaction, cancellationToken: ct));
            pendingNotes = await notes.AddAsync(scope, filter.AccountId, [], ct);
        }

        await transaction.CommitAsync(ct);
        return (repeated.Value is not null, pendingNotes);
    }

    // Npgsql describes array columns as System.Array. Let Dapper set the typed properties.
    private sealed class SessionRow
    {
        public Guid SessionId { get; init; }

        public Guid AccountId { get; init; }

        public string[] Names { get; init; } = [];

        public Guid[] CharacterIds { get; init; } = [];

        public DateTime? ChatMutedUntil { get; init; }

        public long Generation { get; init; }

        public bool Lasts { get; init; }

        public long BlockRevision { get; init; }

        public string? CharacterName { get; init; }

        public string? ShardId { get; init; }

        public string? ShardName { get; init; }

        public SocialAccount ToAccount()
        {
            return new SocialAccount(
                SessionId, AccountId, Names, CharacterName, ShardName, ChatMutedUntil, Generation)
            {
                ShardId = ShardId,
                CharacterIds = CharacterIds,
                BlockRevision = BlockRevision
            };
        }
    }
}
