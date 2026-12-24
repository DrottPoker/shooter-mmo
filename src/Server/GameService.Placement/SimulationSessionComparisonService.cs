using Dapper;
using Mmorpg.GameService.Accounts.Contracts;
using Mmorpg.GameService.Placement.Contracts;
using Mmorpg.GameService.Placement.Development;
using Mmorpg.GameService.Platform.Database;
using Mmorpg.GameService.Platform.Http;
using Mmorpg.GameService.Platform.Security;
using Mmorpg.Server.Common.Identity;
using Npgsql;

namespace Mmorpg.GameService.Placement;

// Compares the complete list of a worker runtime's sessions with the database about once a minute.
// The registry heartbeat keeps the sessions alive and carries what changes; this finds what a lost
// message left behind, between the worker and the group and between the group and the directory.
// The reads take no locks and only a difference writes, so a list that agrees costs a few reads
// whatever the number of players.
internal sealed class SimulationSessionComparisonService(
    NpgsqlDataSource dataSource,
    ISimulationCharacterStateProvider characterStateProvider,
    DevelopmentSimulationBotAuthority developmentBotAuthority,
    IAccountDirectory directory,
    OwnShardGroup group,
    SimulationPlaySignal playSignal,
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

        var live = await ReadLiveSessionsAsync(trimmedWorkerId, runtimeId, entries, cancellationToken);

        // Play in the World is activity of the account session, and the directory answers with what
        // it says about each of them now. No connection is held while it is asked.
        var told = await AskDirectoryAsync(live.Values, cancellationToken);

        await using var connection = await dataSource.OpenConnectionAsync(cancellationToken);
        var answers = (told ?? await AnswerFromCopiesAsync(connection, live.Values, cancellationToken))
            .ToDictionary(answer => (answer.AccountId, answer.AccountSessionId));
        await StoreAnswersAsync(connection, live.Values, answers, cancellationToken);
        var itemStates = await characterStateProvider.GetManyAsync(
            connection,
            live.Values.Select(row => row.CharacterId).ToArray(),
            cancellationToken);
        foreach (var entry in entries)
        {
            // A character without an account or an item state cannot play. Only the directory can say
            // that there is no account.
            var isLive = live.TryGetValue(entry.SimulationSessionId, out var row);
            if (told is null && isLive && !answers.ContainsKey(row!.Login))
            {
                continue;
            }

            if (!isLive
                || !answers.TryGetValue(row!.Login, out var answer)
                || !itemStates.TryGetValue(row.CharacterId, out var itemState))
            {
                differences.Add(new SimulationSessionDifference(entry.SimulationSessionId) { Error = InvalidSessionError });
            }
            else if (Difference(entry, row, answer, itemState) is { } difference)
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

    // Null when the directory does not answer. Whoever is in the World plays on.
    private async Task<IReadOnlyList<PlayingLoginAnswer>?> AskDirectoryAsync(
        IReadOnlyCollection<LiveSessionRow> sessions,
        CancellationToken cancellationToken)
    {
        try
        {
            return await directory.ReportPlayingLoginsAsync(
                group.Id,
                sessions.Select(row => row.ToPlayingLogin()).DistinctBy(login => login.AccountId).ToArray(),
                cancellationToken);
        }
        catch (ServiceUnavailableException exception)
        {
            logger.LogWarning(
                exception,
                "The directory did not answer about {SessionCount} players, so their sessions are compared with what the group knows.",
                sessions.Count);
            return null;
        }
    }

    // What the group itself knows of the same accounts. It ends no login: an end that the group
    // heard of is in the mark of the session.
    private static async Task<IReadOnlyList<PlayingLoginAnswer>> AnswerFromCopiesAsync(
        NpgsqlConnection connection,
        IReadOnlyCollection<LiveSessionRow> sessions,
        CancellationToken cancellationToken)
    {
        var facts = (await SimulationAccounts.ReadFactsAsync(
                connection,
                sessions.Select(row => row.AccountId).Distinct().ToArray(),
                cancellationToken))
            .ToDictionary(fact => fact.AccountId);
        return sessions
            .Where(row => facts.ContainsKey(row.AccountId))
            .Select(row => new PlayingLoginAnswer(row.AccountId, row.AccountSessionId, EndReason: null, facts[row.AccountId]))
            .DistinctBy(answer => answer.AccountId)
            .ToArray();
    }

    private async Task<Dictionary<Guid, LiveSessionRow>> ReadLiveSessionsAsync(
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
                   simulation_session.account_id as "AccountId",
                   simulation_session.account_session_id as "AccountSessionId",
                   simulation_session.account_session_ended_at is not null
                       and simulation_session.account_session_end_reason is not null as "EndIsMarked",
                   {SimulationAccountSessionEndSql.Of("simulation_session")} as "AccountSessionEnd",
                   requested.block_revision as "SentBlockRevision",
                   account.revision as "CopyRevision",
                   coalesce(account.facts_revision, 0) as "CopyFactsRevision",
                   account.chat_muted_until as "ChatMutedUntil",
                   account.chat_mute_reason as "ChatMuteReason",
                   coalesce(account.block_revision, 0) as "BlockRevision"
            from unnest(@SimulationSessionIds::uuid[], @SessionTokenHashes::text[], @BlockRevisions::bigint[])
                as requested(id, session_token_hash, block_revision)
            join character_simulation_sessions simulation_session
              on simulation_session.id = requested.id
             and simulation_session.session_token_hash = requested.session_token_hash
            left join simulation_accounts account on account.account_id = simulation_session.account_id
            where simulation_session.simulation_worker_id = @WorkerId
              and simulation_session.worker_runtime_id = @WorkerRuntimeId
              and {SimulationSessionLeaseSql.IsLive("simulation_session")};
            """;
        await using var connection = await dataSource.OpenConnectionAsync(cancellationToken);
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

    // Brings what the group keeps of the directory in line with the answers: a copy that differs or
    // is missing, and the mark of a login that ended without one. Each of them agrees unless
    // GameService from before the directory wrote the change.
    private static async Task StoreAnswersAsync(
        NpgsqlConnection connection,
        IReadOnlyCollection<LiveSessionRow> sessions,
        Dictionary<(Guid AccountId, Guid? AccountSessionId), PlayingLoginAnswer> answers,
        CancellationToken cancellationToken)
    {
        var answered = sessions
            .Where(row => answers.ContainsKey(row.Login))
            .Select(row => (Row: row, Answer: answers[row.Login]))
            .ToArray();
        await SimulationAccounts.InsertMissingAsync(
            connection,
            answered.Where(entry => entry.Row.CopyRevision is null).Select(entry => entry.Answer.Facts).ToArray(),
            cancellationToken);
        await SimulationAccounts.ReplaceAsync(
            connection,
            answered
                .Where(entry => entry.Row.CopyRevision is not null && entry.Row.CopyDiffersFrom(entry.Answer.Facts))
                .Select(entry => (entry.Answer.Facts, entry.Row.CopyRevision!.Value))
                .ToArray(),
            cancellationToken);
        await MarkEndedAccountSessionsAsync(
            connection,
            answered.Where(entry => entry.Answer.EndReason is not null && !entry.Row.EndIsMarked).ToArray(),
            cancellationToken);
    }

    // An account session that ended without marking its simulation session is marked here, as a
    // logout or a new login marks it. A reconnect may have given the session a new account session
    // since the read, so only the session of the login that was asked about is marked. The login is
    // stored first, as its note does it, so neither waits for the other.
    private static async Task MarkEndedAccountSessionsAsync(
        NpgsqlConnection connection,
        IReadOnlyCollection<(LiveSessionRow Row, PlayingLoginAnswer Answer)> ended,
        CancellationToken cancellationToken)
    {
        if (ended.Count == 0)
        {
            return;
        }

        await connection.ExecuteAsync(new CommandDefinition(
            $"""
            insert into simulation_ended_logins (account_session_id, account_id, end_reason)
            select distinct on (ended.account_session_id) ended.account_session_id, ended.account_id, ended.end_reason
            from unnest(@AccountSessionIds::uuid[], @AccountIds::uuid[], @EndReasons::text[])
                as ended(account_session_id, account_id, end_reason)
            order by ended.account_session_id
            on conflict (account_session_id) do nothing;

            with ended_session as materialized (
                select simulation_session.id, ended.end_reason
                from character_simulation_sessions simulation_session
                join unnest(@SimulationSessionIds::uuid[], @AccountSessionIds::uuid[], @EndReasons::text[])
                    as ended(id, account_session_id, end_reason)
                  on ended.id = simulation_session.id
                 and ended.account_session_id = simulation_session.account_session_id
                where simulation_session.released_at is null
                order by simulation_session.id
                for no key update of simulation_session skip locked
            )
            update character_simulation_sessions simulation_session
            set account_session_ended_at = coalesce(account_session_ended_at, clock_timestamp()),
                account_session_end_reason = {SimulationAccountSessionEndSql.FirstReason("ended_session.end_reason")}
            from ended_session
            where simulation_session.id = ended_session.id;
            """,
            new
            {
                SimulationSessionIds = ended.Select(entry => entry.Row.SimulationSessionId).ToArray(),
                AccountSessionIds = ended.Select(entry => entry.Row.AccountSessionId!.Value).ToArray(),
                AccountIds = ended.Select(entry => entry.Row.AccountId).ToArray(),
                EndReasons = ended.Select(entry => entry.Answer.EndReason!).ToArray()
            },
            cancellationToken: cancellationToken));
    }

    private static SimulationSessionDifference? Difference(
        SimulationSessionComparisonEntry entry,
        LiveSessionRow row,
        PlayingLoginAnswer answer,
        SimulationCharacterItemState itemState)
    {
        var accountSessionEnd = answer.EndReason is { } endReason
            ? SimulationAccountSessionEndSql.From(endReason)
            : row.AccountSessionEnd;
        var facts = answer.Facts;
        var factsDiffer = (accountSessionEnd is not null && !entry.AccountSessionEnded)
            || facts.BlockRevision > entry.BlockRevision
            || facts.ChatMutedUntil?.ToUniversalTime() != entry.ChatMutedUntil?.ToUniversalTime();
        var itemsDiffer = itemState.ItemStateRevision > entry.ItemStateRevision;
        return !factsDiffer && !itemsDiffer
            ? null
            : new SimulationSessionDifference(entry.SimulationSessionId)
            {
                Facts = factsDiffer
                    ? new SimulationSessionFacts(
                        accountSessionEnd is { } end ? SimulationAccountSessionEndCodes.Of(end) : null,
                        facts.ChatMutedUntil,
                        facts.ChatMuteReason,
                        facts.BlockRevision,
                        facts.BlockRevision > entry.BlockRevision ? facts.BlockedAccounts : null)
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
    private async Task<int> SettleMissingSessionsAsync(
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

        var released = await connection.ExecuteScalarAsync<int>(new CommandDefinition(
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
                returning simulation_session.released_at
            )
            select count(released_at)::integer from settled_session;
            """,
            new
            {
                Missing = unsettled[false].ToArray(),
                parameters.WorkerId,
                parameters.WorkerRuntimeId,
                parameters.MissingSeconds
            },
            cancellationToken: cancellationToken));
        if (released > 0)
        {
            playSignal.Raise();
        }

        return released;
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
        Guid AccountId,
        Guid? AccountSessionId,
        bool EndIsMarked,
        SimulationAccountSessionEnd? AccountSessionEnd,
        long SentBlockRevision,
        long? CopyRevision,
        long CopyFactsRevision,
        DateTime? ChatMutedUntil,
        string? ChatMuteReason,
        long BlockRevision)
    {
        public (Guid AccountId, Guid? AccountSessionId) Login => (AccountId, AccountSessionId);

        // The directory sends a filter that is newer than what the worker or the copy has.
        public PlayingLogin ToPlayingLogin()
        {
            return new PlayingLogin(AccountId, AccountSessionId, Math.Min(SentBlockRevision, BlockRevision));
        }

        public bool CopyDiffersFrom(AccountFacts facts)
        {
            return facts.ChatMutedUntil != ChatMutedUntil
                || facts.ChatMuteReason != ChatMuteReason
                || facts.BlockRevision > BlockRevision
                || facts.Revision != CopyFactsRevision;
        }
    }

    private sealed record UnsettledSessionRow(Guid SimulationSessionId, bool IsListed);
}
