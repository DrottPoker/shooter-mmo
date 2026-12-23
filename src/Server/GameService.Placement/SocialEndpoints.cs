using System.Security.Claims;
using Dapper;
using Mmorpg.GameService.Accounts.Contracts;
using Mmorpg.GameService.Characters.Contracts;
using Mmorpg.GameService.Placement.Integration;
using Mmorpg.GameService.Platform.Database;
using Mmorpg.GameService.Platform.Http;
using Mmorpg.GameService.Platform.Security;
using Mmorpg.Server.Common.Social;
using Npgsql;

namespace Mmorpg.GameService.Placement;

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

    internal static async Task<IResult> Consume(SocialTicket request, NpgsqlDataSource db, CancellationToken ct)
    {
        if (request.Ticket is not { Length: 43 })
        {
            return Results.Unauthorized();
        }

        await using var connection = await db.OpenConnectionAsync(ct);
        var account = await connection.QuerySingleOrDefaultAsync<SocialAccount>(new CommandDefinition($"""
            with consumed as (
                delete from social_tickets where ticket_hash = @Hash and expires_at > clock_timestamp()
                returning account_id, session_id, generation
            )
            {SessionQuery("consumed.generation")}
            join consumed on consumed.session_id = active.id and consumed.account_id = active.account_id;
            """, new { Hash = TokenGenerator.HashToken(request.Ticket) }, cancellationToken: ct));
        return account is null ? Results.Unauthorized() : Results.Ok(account);
    }

    internal static async Task<IResult> Validate(SocialSessions request, NpgsqlDataSource db, CancellationToken ct)
    {
        if (request.Sessions is not { Length: > 0 and <= 250 })
        {
            return Results.BadRequest();
        }

        await using var connection = await db.OpenConnectionAsync(ct);
        return Results.Ok(await connection.QueryAsync<SocialAccount>(new CommandDefinition($"""
            {SessionQuery("0::bigint")}
            where active.id = any(@Sessions);
            """, new { request.Sessions }, cancellationToken: ct)));
    }

    // Forgets the changes that SocialService confirms and names the ones that remain. A change that
    // a producer holds is getting a new revision, so the confirmation of the old one skips it.
    internal static async Task<IResult> Changes(
        SocialChangesRequest request, NpgsqlDataSource db, PlacementModuleOptions options, CancellationToken ct)
    {
        if (request.Confirmed is not { Length: <= SocialChanges.MaximumChanges } || request.Confirmed.Any(change => change is null))
        {
            return Results.BadRequest();
        }

        await using var connection = await db.OpenConnectionAsync(ct);
        await using var answer = await connection.QueryMultipleAsync(new CommandDefinition("""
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

            select distinct assignment.shard_id
            from simulation_assignments assignment
            join simulation_workers worker on worker.id = assignment.worker_id
            where assignment.released_at is null
              and worker.is_online
              and worker.last_heartbeat_at + make_interval(secs => @Timeout) > now()
            order by assignment.shard_id;
            """, new
        {
            Accounts = request.Confirmed.Select(change => change.AccountId).ToArray(),
            Revisions = request.Confirmed.Select(change => change.Revision).ToArray(),
            Maximum = SocialChanges.MaximumChanges,
            Timeout = options.WorkerHeartbeatTimeout.TotalSeconds
        }, cancellationToken: ct));
        var changes = (await answer.ReadAsync<SocialAccountChange>()).ToArray();
        return Results.Ok(new SocialChanges(changes, (await answer.ReadAsync<string>()).ToArray()));
    }

    // The place is where the character's session lives, also while its worker does not answer.
    // SocialService shows it only while the Shard is among the online ones of Changes.
    private static string SessionQuery(string generation) => $"""
        select active.id as "SessionId", active.account_id as "AccountId",
               array(select name from {CharactersSql.ActiveCharacters} owned
                     where owned.account_id = active.account_id order by name, id) as "Names",
               array(select id from {CharactersSql.ActiveCharacters} owned
                     where owned.account_id = active.account_id order by name, id) as "CharacterIds",
               place.name as "Character", place.shard as "Shard", place.shard_id as "ShardId",
               policy.chat_muted_until as "ChatMutedUntil", {generation} as "Generation"
        from {AccountsSql.ActiveSessions(SimulationAccountSessionReferences.Held)} active
        join {AccountsSql.ChatPolicy} policy on policy.id = active.account_id
        left join lateral (
            select character.name, shard.display_name as shard, shard.id as shard_id
            from character_simulation_sessions lease
            join {CharactersSql.ActiveCharacters} character on character.id = lease.character_id
            join shards shard on shard.id = lease.shard_id
            where lease.account_session_id = active.id and lease.account_id = active.account_id
              and {SimulationSessionLeaseSql.IsLive("lease")}
            limit 1
        ) place on true
        """;

    internal static async Task<IResult> Lookup(CharacterLookup request, NpgsqlDataSource db, CancellationToken ct)
    {
        if (request.Name is not { Length: > 0 and <= 48 })
        {
            return Results.BadRequest();
        }

        await using var connection = await db.OpenConnectionAsync(ct);
        var target = await connection.QuerySingleOrDefaultAsync<SocialCharacter>(new CommandDefinition($"""
            select account_id as "AccountId", name as "Name" from {CharactersSql.ActiveCharactersByName} target
            where normalized_name = @Name;
            """, new { Name = request.Name.ToUpperInvariant() }, cancellationToken: ct));
        return target is null ? Results.NotFound() : Results.Ok(target);
    }

    // Under the account's lock, as a chat mute is: a join of the account that is on its way either
    // reads this filter or has committed the session that the note is for.
    internal static async Task<IResult> Project(
        BlockFilter filter, IAccountLocks accountLocks, NpgsqlDataSource db, CancellationToken ct)
    {
        if (filter.AccountId == Guid.Empty || filter.Revision <= 0 || filter.Accounts is not { Length: <= 200 }
            || filter.Accounts.Contains(filter.AccountId) || filter.Accounts.Contains(Guid.Empty))
        {
            return Results.BadRequest();
        }

        await using var connection = await db.OpenConnectionAsync(ct);
        await using var transaction = await connection.BeginTransactionAsync(ct);
        await accountLocks.LockAsync(new PostgresTransactionScope(connection, transaction), filter.AccountId, ct);
        var revision = await connection.ExecuteScalarAsync<long>(new CommandDefinition($"""
            with stored as (
                insert into social_block_filters (account_id, revision, blocked)
                values (@AccountId, @Revision, @Accounts)
                on conflict (account_id) do update set revision = excluded.revision, blocked = excluded.blocked
                where social_block_filters.revision < excluded.revision
                returning account_id, revision
            ), noted as (
                {SimulationSessionNotes.NoteSql("""
                    select simulation_session.id
                    from character_simulation_sessions simulation_session
                    join stored on stored.account_id = simulation_session.account_id
                    where simulation_session.released_at is null
                    """)}
            )
            select revision from stored;
            """, filter, transaction, cancellationToken: ct));
        if (revision == 0)
        {
            revision = await connection.ExecuteScalarAsync<long>(new CommandDefinition("""
                select revision from social_block_filters
                where account_id = @AccountId and revision = @Revision and blocked = @Accounts;
                """, filter, transaction, cancellationToken: ct));
        }

        await transaction.CommitAsync(ct);
        return revision == filter.Revision ? Results.Ok() : Results.Conflict();
    }
}
