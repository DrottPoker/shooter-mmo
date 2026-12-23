using Dapper;
using Mmorpg.GameService.Accounts.Contracts;
using Mmorpg.GameService.Placement.Contracts;
using Mmorpg.GameService.Placement.Development;
using Mmorpg.GameService.Placement.Integration;
using Mmorpg.GameService.Platform.Http;
using Mmorpg.GameService.Platform.Security;
using Mmorpg.Server.Common.Identity;
using Npgsql;

namespace Mmorpg.GameService.Placement;

// Compares the complete list of a worker runtime's sessions with the database about once a minute.
// The registry heartbeat keeps the sessions alive and carries what changes; this finds what a lost
// message left behind. The reads take no locks and only a difference writes, so a list that agrees
// costs a few reads whatever the number of players.
internal sealed class SimulationSessionComparisonService(
    NpgsqlDataSource dataSource,
    ISimulationCharacterStateProvider characterStateProvider,
    DevelopmentSimulationBotAuthority developmentBotAuthority,
    IAccountSessionActivity accountSessionActivity,
    ILogger<SimulationSessionComparisonService> logger)
{
    public const string InvalidComparisonCode = "invalid_simulation_session_comparison";

    // The most connections that a worker may have, and a request that holds as many sessions.
    public const int MaximumSessions = 10_000;
    public const int MaximumRequestBytes = MaximumSessions * 320;

    // How long a session is missing from the worker's lists before it is released: longer than a
    // worker waits for the answer to a join, which a list may cross, and shorter than the time
    // between two lists, so the second one releases it.
    public static readonly TimeSpan MissingTime = TimeSpan.FromSeconds(30);

    private static readonly ErrorResponse InvalidSessionError = new(
        "invalid_simulation_session",
        "Simulation session is invalid, released, expired, or owned by another worker runtime.");

    public async Task<ServiceResult<SimulationSessionComparisonResponse>> CompareAsync(
        string workerId,
        SimulationSessionComparisonRequest request,
        CancellationToken cancellationToken)
    {
        if (Validate(workerId, request) is { } validationError)
        {
            return validationError;
        }

        var trimmedWorkerId = workerId.Trim();
        var runtimeId = request.RuntimeId!.Trim();
        var bots = developmentBotAuthority.CompareSessions(trimmedWorkerId, runtimeId, request.Sessions!);
        var entries = request.Sessions!.Where(entry => !bots.ContainsKey(entry.SimulationSessionId)).ToArray();
        var differences = bots
            .Where(bot => bot.Value is not null)
            .Select(bot => new SimulationSessionDifference(bot.Key) { Error = bot.Value })
            .ToList();

        await using var connection = await dataSource.OpenConnectionAsync(cancellationToken);
        var live = await ReadLiveSessionsAsync(connection, trimmedWorkerId, runtimeId, entries, cancellationToken);
        await MarkEndedAccountSessionsAsync(connection, live.Values, cancellationToken);

        // Play in the World is activity of the account session. The extension holds no simulation
        // session lock, so it never waits for a login while it holds what the login takes next.
        await accountSessionActivity.ExtendAsync(
            connection,
            live.Values
                .Where(row => row.AccountSessionId is not null && row.AccountSessionEnd is null)
                .Select(row => row.AccountSessionId!.Value)
                .ToArray(),
            cancellationToken);
        var itemStates = await characterStateProvider.GetManyAsync(
            connection,
            live.Values.Select(row => row.CharacterId).ToArray(),
            cancellationToken);
        foreach (var entry in entries)
        {
            // A character without an item state cannot play.
            if (!live.TryGetValue(entry.SimulationSessionId, out var row)
                || !itemStates.TryGetValue(row.CharacterId, out var itemState))
            {
                differences.Add(new SimulationSessionDifference(entry.SimulationSessionId) { Error = InvalidSessionError });
            }
            else if (Difference(entry, row, itemState) is { } difference)
            {
                differences.Add(difference);
            }
        }

        var released = await SettleMissingSessionsAsync(
            connection,
            trimmedWorkerId,
            runtimeId,
            entries.Select(entry => entry.SimulationSessionId).ToArray(),
            cancellationToken);
        if (released > 0)
        {
            logger.LogWarning(
                "Released {ReleasedSessions} simulation sessions that worker {WorkerId} no longer holds and never released.",
                released,
                trimmedWorkerId);
        }

        return ServiceResult<SimulationSessionComparisonResponse>.Ok(
            new SimulationSessionComparisonResponse(differences.ToArray()));
    }

    private static async Task<Dictionary<Guid, LiveSessionRow>> ReadLiveSessionsAsync(
        NpgsqlConnection connection,
        string workerId,
        string runtimeId,
        IReadOnlyCollection<SimulationSessionComparisonEntry> entries,
        CancellationToken cancellationToken)
    {
        if (entries.Count == 0)
        {
            return [];
        }

        var sql = $"""
            select simulation_session.id as "SimulationSessionId",
                   simulation_session.character_id as "CharacterId",
                   simulation_session.account_session_id as "AccountSessionId",
                   simulation_session.account_session_ended_at is not null as "EndIsMarked",
                   {SimulationAccountSessionEndSql.Of("simulation_session")} as "AccountSessionEnd",
                   policy.chat_muted_until as "ChatMutedUntil",
                   policy.chat_mute_reason as "ChatMuteReason",
                   coalesce(filter.revision, 0) as "BlockRevision",
                   case when filter.revision > requested.block_revision then filter.blocked end as "BlockedAccounts"
            from unnest(@SimulationSessionIds::uuid[], @SessionTokenHashes::text[], @BlockRevisions::bigint[])
                as requested(id, session_token_hash, block_revision)
            join character_simulation_sessions simulation_session
              on simulation_session.id = requested.id
             and simulation_session.session_token_hash = requested.session_token_hash
            join {AccountsSql.ChatPolicy} policy on policy.id = simulation_session.account_id
            left join social_block_filters filter on filter.account_id = simulation_session.account_id
            where simulation_session.simulation_worker_id = @WorkerId
              and simulation_session.worker_runtime_id = @WorkerRuntimeId
              and {SimulationSessionLeaseSql.IsLive("simulation_session")};
            """;
        var rows = await connection.QueryAsync<LiveSessionRow>(new CommandDefinition(
            sql,
            new
            {
                SimulationSessionIds = entries.Select(entry => entry.SimulationSessionId).ToArray(),
                SessionTokenHashes = entries.Select(entry => TokenGenerator.HashToken(entry.SessionToken!.Trim())).ToArray(),
                BlockRevisions = entries.Select(entry => entry.BlockRevision).ToArray(),
                WorkerId = workerId,
                WorkerRuntimeId = runtimeId
            },
            cancellationToken: cancellationToken));
        return rows.ToDictionary(row => row.SimulationSessionId);
    }

    // An account session that ended without marking its simulation session is marked here, as a
    // logout or a new login marks it. A reconnect may have given the session a new account session
    // since the read, so the statement decides again.
    private static async Task MarkEndedAccountSessionsAsync(
        NpgsqlConnection connection,
        IEnumerable<LiveSessionRow> sessions,
        CancellationToken cancellationToken)
    {
        var unmarked = sessions
            .Where(row => row is { AccountSessionEnd: not null, EndIsMarked: false })
            .Select(row => row.SimulationSessionId)
            .ToArray();
        if (unmarked.Length == 0)
        {
            return;
        }

        await connection.ExecuteAsync(new CommandDefinition(
            $"""
            with ended_session as materialized (
                select simulation_session.id
                from character_simulation_sessions simulation_session
                where simulation_session.id = any(@SimulationSessionIds)
                  and simulation_session.released_at is null
                  and simulation_session.account_session_ended_at is null
                  and {SimulationAccountSessionEndSql.Of("simulation_session")} is not null
                order by simulation_session.id
                for no key update of simulation_session skip locked
            )
            update character_simulation_sessions simulation_session
            set account_session_ended_at = clock_timestamp()
            from ended_session
            where simulation_session.id = ended_session.id;
            """,
            new { SimulationSessionIds = unmarked },
            cancellationToken: cancellationToken));
    }

    private static SimulationSessionDifference? Difference(
        SimulationSessionComparisonEntry entry,
        LiveSessionRow row,
        SimulationCharacterItemState itemState)
    {
        var factsDiffer = (row.AccountSessionEnd is not null && !entry.AccountSessionEnded)
            || row.BlockRevision > entry.BlockRevision
            || row.ChatMutedUntil?.ToUniversalTime() != entry.ChatMutedUntil?.ToUniversalTime();
        var itemsDiffer = itemState.ItemStateRevision > entry.ItemStateRevision;
        return !factsDiffer && !itemsDiffer
            ? null
            : new SimulationSessionDifference(entry.SimulationSessionId)
            {
                Facts = factsDiffer
                    ? new SimulationSessionFacts(
                        row.AccountSessionEnd is { } end ? SimulationAccountSessionEndCodes.Of(end) : null,
                        row.ChatMutedUntil,
                        row.ChatMuteReason,
                        row.BlockRevision,
                        (Guid[]?)row.BlockedAccounts)
                    : null,
                ItemState = itemsDiffer
                    ? new SimulationSessionItemState(
                        itemState.ItemStateRevision,
                        itemState.CarriedWeight,
                        itemState.CarryCapacity,
                        itemState.Equipment)
                    : null
            };
    }

    // Releases the runtime's sessions that its lists have missed for MissingTime, and starts that
    // time for the ones that this list is the first to miss: a join may have created a session
    // that its answer has not brought to the worker yet. A session of the worker that is not live,
    // whatever its runtime, is one that a registration left behind. Returns how many it released.
    // No write of a comparison waits for a session while it holds others: the next one meets a
    // locked session again.
    private static async Task<int> SettleMissingSessionsAsync(
        NpgsqlConnection connection,
        string workerId,
        string runtimeId,
        Guid[] listed,
        CancellationToken cancellationToken)
    {
        var parameters = new
        {
            WorkerId = workerId,
            WorkerRuntimeId = runtimeId,
            Listed = listed,
            MissingSeconds = MissingTime.TotalSeconds
        };
        var unsettled = (await connection.QueryAsync<UnsettledSessionRow>(new CommandDefinition(
            $"""
            select simulation_session.id as "SimulationSessionId",
                   listed.id is not null as "IsListed"
            from character_simulation_sessions simulation_session
            left join unnest(@Listed::uuid[]) as listed(id) on listed.id = simulation_session.id
            where simulation_session.simulation_worker_id = @WorkerId
              and (simulation_session.worker_runtime_id = @WorkerRuntimeId
                  or not {SimulationSessionLeaseSql.IsLive("simulation_session")})
              and simulation_session.released_at is null
              and case
                  when listed.id is not null then simulation_session.missing_since is not null
                  else simulation_session.missing_since is null
                      or simulation_session.missing_since <= now() - make_interval(secs => @MissingSeconds)
              end;
            """,
            parameters,
            cancellationToken: cancellationToken))).ToLookup(row => row.IsListed, row => row.SimulationSessionId);
        if (unsettled[true].Any())
        {
            await connection.ExecuteAsync(new CommandDefinition(
                """
                with found_session as materialized (
                    select id
                    from character_simulation_sessions
                    where id = any(@Found)
                      and missing_since is not null
                    order by id
                    for no key update skip locked
                )
                update character_simulation_sessions simulation_session
                set missing_since = null
                from found_session
                where simulation_session.id = found_session.id;
                """,
                new { Found = unsettled[true].ToArray() },
                cancellationToken: cancellationToken));
        }

        if (!unsettled[false].Any())
        {
            return 0;
        }

        return await connection.ExecuteScalarAsync<int>(new CommandDefinition(
            $"""
            with missing_session as materialized (
                select simulation_session.id, simulation_session.missing_since
                from character_simulation_sessions simulation_session
                where simulation_session.id = any(@Missing)
                  and simulation_session.simulation_worker_id = @WorkerId
                  and (simulation_session.worker_runtime_id = @WorkerRuntimeId
                      or not {SimulationSessionLeaseSql.IsLive("simulation_session")})
                  and simulation_session.released_at is null
                order by simulation_session.id
                for no key update of simulation_session skip locked
            ), settled_session as (
                update character_simulation_sessions simulation_session
                set missing_since = coalesce(missing_session.missing_since, now()),
                    released_at = case
                        when missing_session.missing_since <= now() - make_interval(secs => @MissingSeconds)
                        then now()
                    end
                from missing_session
                where simulation_session.id = missing_session.id
                returning simulation_session.account_id, simulation_session.released_at
            ), noted_account as (
                {SocialAccountChanges.NoteSql("select account_id from settled_session where released_at is not null")}
                returning account_id
            )
            select count(*)::integer from noted_account;
            """,
            new
            {
                Missing = unsettled[false].ToArray(),
                parameters.WorkerId,
                parameters.WorkerRuntimeId,
                parameters.MissingSeconds
            },
            cancellationToken: cancellationToken));
    }

    private static ServiceResult<SimulationSessionComparisonResponse>? Validate(
        string workerId,
        SimulationSessionComparisonRequest request)
    {
        if (!Identifiers.IsServiceIdentifier(workerId) || !Identifiers.IsServiceIdentifier(request.RuntimeId))
        {
            return ServiceResult<SimulationSessionComparisonResponse>.BadRequest(
                "invalid_simulation_worker_identity",
                "Simulation worker id and runtime id are required.");
        }

        // An empty list is a worker without players, whose sessions in the database are missing.
        var entries = request.Sessions;
        if (entries is null || entries.Length > MaximumSessions)
        {
            return ServiceResult<SimulationSessionComparisonResponse>.BadRequest(
                InvalidComparisonCode,
                $"A session comparison lists 0 to {MaximumSessions} simulation sessions.");
        }

        var sessionIds = new HashSet<Guid>();
        for (var index = 0; index < entries.Length; index++)
        {
            var entry = entries[index];
            if (entry is null || entry.SimulationSessionId == Guid.Empty)
            {
                return ServiceResult<SimulationSessionComparisonResponse>.BadRequest(
                    "invalid_simulation_session_id",
                    $"Session {index + 1} of the comparison names no simulation session.");
            }

            if (string.IsNullOrWhiteSpace(entry.SessionToken))
            {
                return ServiceResult<SimulationSessionComparisonResponse>.BadRequest(
                    "invalid_simulation_session_token",
                    $"Session {index + 1} of the comparison has no simulation session token.");
            }

            if (!sessionIds.Add(entry.SimulationSessionId))
            {
                return ServiceResult<SimulationSessionComparisonResponse>.BadRequest(
                    InvalidComparisonCode,
                    $"The session comparison names simulation session {entry.SimulationSessionId} more than once.");
            }
        }

        return null;
    }

    private sealed record LiveSessionRow(
        Guid SimulationSessionId,
        Guid CharacterId,
        Guid? AccountSessionId,
        bool EndIsMarked,
        SimulationAccountSessionEnd? AccountSessionEnd,
        DateTime? ChatMutedUntil,
        string? ChatMuteReason,
        long BlockRevision,
        Array? BlockedAccounts);

    private sealed record UnsettledSessionRow(Guid SimulationSessionId, bool IsListed);
}
