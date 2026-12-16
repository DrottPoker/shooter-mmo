using System.Security.Claims;
using Dapper;
using Mmorpg.GameService.Accounts.Contracts;
using Mmorpg.GameService.Characters.Contracts;
using Mmorpg.GameService.Placement.Integration;
using Mmorpg.GameService.Platform.Http;
using Mmorpg.GameService.Platform.Security;
using Mmorpg.Server.Common.Social;
using Npgsql;

namespace Mmorpg.GameService.Placement;

internal static class SocialEndpoints
{
    public static void MapSocialEndpoints(this IEndpointRouteBuilder endpoints)
    {
        var secret = endpoints.ServiceProvider.GetRequiredService<IConfiguration>()["Social:ServiceKey"];
        endpoints.MapPost("/api/social/tickets", async (ClaimsPrincipal principal, NpgsqlDataSource db, CancellationToken ct) =>
        {
            if (secret is not { Length: >= 32 })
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
        SocialTicket request, NpgsqlDataSource db, PlacementModuleOptions options, CancellationToken ct)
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
            """, new { Hash = TokenGenerator.HashToken(request.Ticket), Timeout = options.WorkerHeartbeatTimeout.TotalSeconds },
            cancellationToken: ct));
        return account is null ? Results.Unauthorized() : Results.Ok(account);
    }

    internal static async Task<IResult> Validate(
        SocialSessions request, NpgsqlDataSource db, PlacementModuleOptions options, CancellationToken ct)
    {
        if (request.Sessions is not { Length: > 0 and <= 250 })
        {
            return Results.BadRequest();
        }

        await using var connection = await db.OpenConnectionAsync(ct);
        return Results.Ok(await connection.QueryAsync<SocialAccount>(new CommandDefinition($"""
            {SessionQuery("0::bigint")}
            where active.id = any(@Sessions);
            """, new { request.Sessions, Timeout = options.WorkerHeartbeatTimeout.TotalSeconds }, cancellationToken: ct)));
    }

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
            join simulation_workers worker on worker.id = lease.simulation_worker_id
                and worker.runtime_id = lease.worker_runtime_id
            where lease.account_session_id = active.id and lease.account_id = active.account_id
              and lease.released_at is null and lease.expires_at > now()
              and worker.is_online and worker.last_heartbeat_at + make_interval(secs => @Timeout) > now()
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

    internal static async Task<IResult> Project(BlockFilter filter, NpgsqlDataSource db, CancellationToken ct)
    {
        if (filter.AccountId == Guid.Empty || filter.Revision <= 0 || filter.Accounts is not { Length: <= 200 }
            || filter.Accounts.Contains(filter.AccountId) || filter.Accounts.Contains(Guid.Empty))
        {
            return Results.BadRequest();
        }

        await using var connection = await db.OpenConnectionAsync(ct);
        var revision = await connection.ExecuteScalarAsync<long>(new CommandDefinition("""
            insert into social_block_filters (account_id, revision, blocked)
            values (@AccountId, @Revision, @Accounts)
            on conflict (account_id) do update set revision = excluded.revision, blocked = excluded.blocked
            where social_block_filters.revision < excluded.revision
            returning revision;
            """, filter, cancellationToken: ct));
        if (revision == 0)
        {
            revision = await connection.ExecuteScalarAsync<long>(new CommandDefinition("""
                select revision from social_block_filters
                where account_id = @AccountId and revision = @Revision and blocked = @Accounts;
                """, filter, cancellationToken: ct));
        }

        return revision == filter.Revision ? Results.Ok() : Results.Conflict();
    }
}
