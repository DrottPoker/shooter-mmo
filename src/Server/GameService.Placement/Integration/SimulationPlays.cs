using System.Diagnostics;
using Dapper;
using Mmorpg.GameProtocol;
using Mmorpg.GameService.Accounts.Contracts;
using Mmorpg.GameService.Characters.Contracts;
using Mmorpg.GameService.Placement.Contracts;
using Mmorpg.GameService.Placement.Development;
using Mmorpg.GameService.Platform.Database;
using Mmorpg.GameService.Platform.Http;
using Npgsql;

namespace Mmorpg.GameService.Placement.Integration;

// The group's side of the plays, as docs/GAME_SERVICE_MODULES.md describes under Plays. Every
// transaction locks the group's copy of the account first, so what the directory asks about one
// account follows each other here, and a ticket consume of it comes before or after.
internal sealed class SimulationPlays(
    NpgsqlDataSource dataSource,
    PlacementModuleOptions options,
    ICharacterLocks characterLocks,
    IItemCatalogRevisionProvider itemCatalogRevisionProvider,
    IQuestCatalogRevisionProvider questCatalogRevisionProvider,
    IServedContent content,
    SimulationPlaySignal signal,
    PlacementMetrics metrics,
    ILogger<SimulationPlays> logger,
    DevelopmentSimulationBotAuthority? developmentBotAuthority = null) : IGroupPlays
{
    // How long a play that is settled alone waits for a row that something else holds. One among
    // many waits shorter, so it hardly delays the others.
    public static readonly TimeSpan SettleTime = TimeSpan.FromSeconds(5);
    public static readonly TimeSpan SettleTimeInBatch = TimeSpan.FromSeconds(1);

    // After this long no more plays of a batch begin, so the answer about the others still arrives.
    public static readonly TimeSpan SettleBatchTime = TimeSpan.FromSeconds(10);

    public async Task<JoinAnswer> JoinAsync(JoinOrder order, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(order);
        var play = order.Play;
        var request = order.Request;
        var ticketId = Guid.NewGuid();
        var transportKey = RealtimeTransportKeys.CreateTransportKey();

        await using var connection = await dataSource.OpenConnectionAsync(cancellationToken);
        await using var transaction = await connection.BeginTransactionAsync(cancellationToken);

        // The account's copy is locked before the character, as a ticket consume locks them.
        var scope = new PostgresTransactionScope(connection, transaction);
        var batch = new PostgresBatch(scope);
        SimulationAccounts.AddStoreForJoin(batch, order.Facts);
        var endedLogin = SimulationAccounts.AddReadEndedLogin(batch, order.AccountSessionId);
        var knownPlay = batch.QuerySingleOrDefault<KnownPlayRow>(KnownPlaySql, play);
        var ownedCharacter = characterLocks.AddLockOwnedActiveForUpdate(batch, play.AccountId, play.CharacterId);
        await batch.ExecuteAsync(cancellationToken);

        // The directory's note about the login can come before an order that is older than it. A
        // login or a logout that comes later waits for this ticket and uses it up, so the ticket's
        // consume never asks again.
        if (endedLogin.Value is { } endReason)
        {
            return JoinAnswer.Refused(LoginIsOver(endReason));
        }

        // Another join of the account ended the play while this order was on its way. That join may
        // have its ticket already, so only the tickets of the ended play go.
        if (knownPlay.Value is { Ended: true })
        {
            await connection.ExecuteAsync(new CommandDefinition(
                UseUpTicketsSql,
                play,
                transaction,
                cancellationToken: cancellationToken));
            await transaction.CommitAsync(cancellationToken);
            signal.Raise();
            return new JoinAnswer(JoinOutcome.PlayEnded);
        }

        if (ownedCharacter.Value is null && !order.Arriving)
        {
            return JoinAnswer.Refused(ServiceResult<JoinShardResponse>.NotFound(
                "character_not_found",
                "Character was not found."));
        }

        if (!await JoinPlacement.LockShardAsync(connection, transaction, play.ShardId, cancellationToken))
        {
            return JoinAnswer.Refused(ServiceResult<JoinShardResponse>.NotFound(
                "shard_not_found",
                "Shard was not found."));
        }

        // The new ticket takes the place of the account's pending ones, so they must not count
        // against the capacity when the placement is chosen. The tickets are locked before the
        // session, as everywhere, and every answer but a new ticket and an ended play gives them
        // back with the rollback.
        await connection.ExecuteAsync(new CommandDefinition(
            """
            update simulation_join_tickets
            set consumed_at = now(),
                transport_key = null
            where account_id = @AccountId
              and consumed_at is null;
            """,
            play,
            transaction,
            cancellationToken: cancellationToken));
        var activeSession = await AccountSimulationSession.LockLiveAsync(
            connection,
            transaction,
            play.AccountId,
            cancellationToken);
        if (activeSession is not null && activeSession.PlayId != play.PlayId)
        {
            return JoinAnswer.OtherPlay(await SimulationPlayReporter.ReadAsync(
                connection,
                transaction,
                activeSession.PlayId!.Value,
                cancellationToken));
        }

        // A play that began is over once its session is, also when that session was released here,
        // because its worker was gone for longer than its lease.
        if (knownPlay.Value is { Started: true } && activeSession is null)
        {
            await transaction.CommitAsync(cancellationToken);
            signal.Raise();
            return new JoinAnswer(JoinOutcome.PlayEnded);
        }

        if (knownPlay.Value?.Attempt >= order.Attempt)
        {
            return new JoinAnswer(JoinOutcome.Outdated);
        }

        // The clock does not end a login while its character is in the World, so a reconnect of it
        // still gets its ticket.
        if (order.LoginPastItsEnd && activeSession?.AccountSessionId != order.AccountSessionId)
        {
            return JoinAnswer.Refused(LoginIsOver(endReason: null));
        }

        // The version question comes before the placement locks its worker: a client that does not
        // fit the Shard's worker gets no ticket and costs no pending ticket, and the refusal is
        // counted.
        var shardWorker = await JoinPlacement.ReadWorkerVersionsAsync(
            connection,
            transaction,
            play.ShardId,
            (int)options.WorkerHeartbeatTimeout.TotalSeconds,
            cancellationToken);
        if (shardWorker is { } versions && RefuseVersions(request, play.ShardId, versions) is { } versionRefusal)
        {
            return JoinAnswer.Refused(versionRefusal);
        }

        // Read before the placement locks the worker row, which every join of the Shard and
        // the worker's heartbeat wait for, so that lock is held for the ticket insert only.
        var itemCatalogRevision = await itemCatalogRevisionProvider.GetCurrentRevisionAsync(scope, cancellationToken);
        var questCatalogRevision = await questCatalogRevisionProvider.GetCurrentRevisionAsync(scope, cancellationToken);

        var placement = activeSession is null
            ? await JoinPlacement.SelectAsync(
                connection,
                transaction,
                play.PlayId,
                play.ShardId,
                (int)options.WorkerHeartbeatTimeout.TotalSeconds,
                developmentBotAuthority?.CaptureReservations() ?? [],
                cancellationToken)
            : await JoinPlacement.SelectReconnectAsync(
                connection,
                transaction,
                activeSession,
                (int)options.WorkerHeartbeatTimeout.TotalSeconds,
                cancellationToken);
        if (placement is null)
        {
            return JoinAnswer.Refused(activeSession is null
                ? ServiceResult<JoinShardResponse>.Conflict(
                    "shard_unavailable",
                    "No healthy simulation worker currently has capacity for this shard.")
                : ServiceResult<JoinShardResponse>.Conflict(
                    "simulation_session_worker_unavailable",
                    "The simulation worker that owns the active character session is unavailable."));
        }

        if (RefusePlacement(request, play.ShardId, placement, itemCatalogRevision, questCatalogRevision) is { } refusal)
        {
            return JoinAnswer.Refused(refusal);
        }

        if (order.Arriving)
        {
            if (await connection.ExecuteAsync(new CommandDefinition(
                    ReserveSql,
                    new
                    {
                        play.PlayId,
                        play.AccountId,
                        play.CharacterId,
                        play.ShardId,
                        order.Attempt,
                        placement.WorkerId,
                        WorkerRuntimeId = placement.RuntimeId,
                        ReservationSeconds = PlayKey.UnfinishedJoinSeconds
                    },
                    transaction,
                    cancellationToken: cancellationToken)) == 0)
            {
                return new JoinAnswer(JoinOutcome.PlayEnded);
            }

            await transaction.CommitAsync(cancellationToken);
            return new JoinAnswer(JoinOutcome.Reserved);
        }

        var expiresAt = await connection.QuerySingleOrDefaultAsync<DateTime?>(new CommandDefinition(
            InsertTicketSql,
            new
            {
                play.PlayId,
                play.AccountId,
                play.CharacterId,
                play.ShardId,
                order.Attempt,
                TicketId = ticketId,
                TransportKey = transportKey,
                request.ProtocolVersion,
                order.AccountSessionId,
                order.LoginTokenHash,
                placement.WorkerId,
                WorkerRuntimeId = placement.RuntimeId,
                TicketLifetimeSeconds = options.JoinTicketLifetimeSeconds,
                SimulationSessionId = activeSession?.Id,
                order.LoginPastItsEnd
            },
            transaction,
            cancellationToken: cancellationToken));

        // Only the end of a play that the group had not heard of can come in between: nobody could
        // lock its account's copy, because there was none.
        if (expiresAt is null)
        {
            return new JoinAnswer(JoinOutcome.PlayEnded);
        }

        await transaction.CommitAsync(cancellationToken);
        return JoinAnswer.Issued(new JoinShardResponse(
            placement.ToShardResponse(),
            placement.ToEndpointResponse(request.ProtocolVersion!.Value),
            play.CharacterId,
            ticketId,
            transportKey,
            expiresAt.Value,
            DateTimeOffset.UtcNow.ToUnixTimeMilliseconds(),
            activeSession is not null));
    }

    public async Task<IReadOnlyList<PlayReport>> SettleAsync(
        IReadOnlyCollection<PlayAttempt> plays,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(plays);
        var reports = new List<PlayReport>(plays.Count);
        var began = Stopwatch.GetTimestamp();
        var asked = 0;
        foreach (var play in plays)
        {
            if (Stopwatch.GetElapsedTime(began) > SettleBatchTime)
            {
                logger.LogWarning(
                    "{PlayCount} plays could not be settled in time. The directory asks again.", plays.Count - asked);
                break;
            }

            asked++;
            try
            {
                using var limit = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
                limit.CancelAfter(plays.Count == 1 ? SettleTime : SettleTimeInBatch);
                reports.Add(await SettleAsync(play, limit.Token));
            }
            catch (Exception exception) when (!cancellationToken.IsCancellationRequested)
            {
                logger.LogWarning(exception, "Play {PlayId} could not be settled. The directory asks again.", play.Play.PlayId);
            }
        }

        signal.Raise();
        return reports;
    }

    public async Task<IReadOnlyList<PlayReport>> ReadOpenAsync(
        Guid afterPlayId,
        int maximum,
        CancellationToken cancellationToken)
    {
        await using var connection = await dataSource.OpenConnectionAsync(cancellationToken);
        return await SimulationPlayReporter.ReadOpenAsync(connection, afterPlayId, maximum, cancellationToken);
    }

    // The body stays in the World its full time on the worker, as after a login elsewhere.
    public async Task DisconnectAsync(PlayAttempt asked, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(asked);
        var play = asked.Play;
        await using var connection = await dataSource.OpenConnectionAsync(cancellationToken);
        await using var transaction = await connection.BeginTransactionAsync(cancellationToken);
        var scope = new PostgresTransactionScope(connection, transaction);
        if (await SimulationAccounts.LockAsync(scope, play.AccountId, cancellationToken) is null
            || await ReadAttemptAsync(scope, play.PlayId, cancellationToken) > asked.Attempt)
        {
            return;
        }

        var batch = new PostgresBatch(scope);
        batch.Execute(UseUpTicketsSql, play);
        batch.Execute(
            $"""
            update character_simulation_sessions
            set account_session_ended_at = coalesce(account_session_ended_at, greatest(now(), created_at)),
                account_session_end_reason = {SimulationAccountSessionEndSql.FirstReason("@Reason")}
            where account_id = @AccountId
              and play_id = @PlayId
              and released_at is null;
            """,
            new { play.AccountId, play.PlayId, Reason = AccountSessionRevocationReason.SessionReplaced });
        SimulationSessionNotes.AddNoteAccount(batch, play.AccountId);
        await batch.ExecuteAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);
    }

    // The ticket and the order that it answers, in one statement: no row when the play has ended.
    private const string InsertTicketSql = """
        with ordered as (
            insert into simulation_plays as stored (
                id, account_id, character_id, shard_id, attempt, account_session_id, login_token_hash)
            values (@PlayId, @AccountId, @CharacterId, @ShardId, @Attempt, @AccountSessionId, @LoginTokenHash)
            on conflict (id) do update
            set attempt = excluded.attempt,
                account_session_id = excluded.account_session_id,
                login_token_hash = excluded.login_token_hash,
                reserved_worker_id = null,
                reserved_runtime_id = null,
                reserved_until = null
            where stored.ended_at is null
            returning id
        )
        insert into simulation_join_tickets (
            id, transport_key, protocol_version, account_id, account_session_id, character_id, shard_id,
            simulation_worker_id, worker_runtime_id, expires_at, simulation_session_id, login_past_its_end,
            play_id)
        select @TicketId, @TransportKey, @ProtocolVersion, @AccountId, @AccountSessionId, @CharacterId, @ShardId,
               @WorkerId, @WorkerRuntimeId, clock_timestamp() + make_interval(secs => @TicketLifetimeSeconds),
               @SimulationSessionId, @LoginPastItsEnd, ordered.id
        from ordered
        returning expires_at;
        """;

    // Keeps a place until the same order comes again without Arriving, so it is stored as the order
    // before it. No row when the play has ended.
    private const string ReserveSql = """
        insert into simulation_plays as stored (
            id, account_id, character_id, shard_id, attempt, reserved_worker_id, reserved_runtime_id, reserved_until)
        values (
            @PlayId, @AccountId, @CharacterId, @ShardId, @Attempt - 1, @WorkerId, @WorkerRuntimeId,
            clock_timestamp() + make_interval(secs => @ReservationSeconds))
        on conflict (id) do update
        set attempt = excluded.attempt,
            reserved_worker_id = excluded.reserved_worker_id,
            reserved_runtime_id = excluded.reserved_runtime_id,
            reserved_until = excluded.reserved_until
        where stored.ended_at is null;
        """;

    private const string KnownPlaySql = """
        select attempt as "Attempt",
               started_at is not null as "Started",
               ended_at is not null as "Ended"
        from simulation_plays
        where id = @PlayId;
        """;

    private const string UseUpTicketsSql = """
        update simulation_join_tickets
        set consumed_at = now(),
            transport_key = null
        where account_id = @AccountId
          and play_id = @PlayId
          and consumed_at is null;
        """;

    // An ended play stays ended, and one that the group never heard of is stored as ended, so an
    // order that comes later finds it. The directory hears of it in the answer, and asks again
    // when that one is lost. No row when a later join renewed the play.
    private const string EndSql = """
        insert into simulation_plays as stored (id, account_id, character_id, shard_id, attempt, ended_at)
        values (@PlayId, @AccountId, @CharacterId, @ShardId, 0, clock_timestamp())
        on conflict (id) do update
        set ended_at = coalesce(stored.ended_at, excluded.ended_at)
        where stored.ended_at is not null or stored.attempt <= @AskedAttempt
        returning attempt;
        """;

    private static async Task<int?> ReadAttemptAsync(
        PostgresTransactionScope scope,
        Guid playId,
        CancellationToken cancellationToken)
    {
        return await scope.Connection.QuerySingleOrDefaultAsync<int?>(new CommandDefinition(
            "select attempt from simulation_plays where id = @PlayId;",
            new { PlayId = playId },
            scope.Transaction,
            cancellationToken: cancellationToken));
    }

    private async Task<PlayReport> SettleAsync(PlayAttempt asked, CancellationToken cancellationToken)
    {
        var play = asked.Play;
        await using var connection = await dataSource.OpenConnectionAsync(cancellationToken);
        await using var transaction = await connection.BeginTransactionAsync(cancellationToken);
        var scope = new PostgresTransactionScope(connection, transaction);
        if (await SimulationAccounts.LockAsync(scope, play.AccountId, cancellationToken) is null)
        {
            // Nobody ever played with this account here. An order that is on its way has brought
            // its copy but not committed it, so the play's own row decides which of the two comes
            // first: either that order finds the play ended, or this statement waits for it.
            if (await connection.ExecuteAsync(new CommandDefinition(
                    """
                    insert into simulation_plays (id, account_id, character_id, shard_id, attempt, ended_at)
                    values (@PlayId, @AccountId, @CharacterId, @ShardId, 0, clock_timestamp())
                    on conflict (id) do nothing;
                    """,
                    play,
                    transaction,
                    cancellationToken: cancellationToken)) == 1)
            {
                await transaction.CommitAsync(cancellationToken);
                return new PlayReport(play, PlayState.Ended);
            }

            await SimulationAccounts.LockAsync(scope, play.AccountId, cancellationToken);
        }

        await connection.ExecuteAsync(new CommandDefinition(
            UseUpTicketsSql,
            play,
            transaction,
            cancellationToken: cancellationToken));
        var session = await AccountSimulationSession.LockLiveAsync(
            connection,
            transaction,
            play.AccountId,
            cancellationToken);
        if (session?.PlayId == play.PlayId)
        {
            // The rollback also gives back the ticket of a reconnect.
            return await SimulationPlayReporter.ReadAsync(connection, transaction, play.PlayId, cancellationToken);
        }

        var attempt = await connection.QuerySingleOrDefaultAsync<int?>(new CommandDefinition(
            EndSql,
            new { play.PlayId, play.AccountId, play.CharacterId, play.ShardId, AskedAttempt = asked.Attempt },
            transaction,
            cancellationToken: cancellationToken));
        if (attempt is null)
        {
            // The rollback gives back the ticket of the later join.
            return new PlayReport(
                play,
                PlayState.OnItsWay,
                await ReadAttemptAsync(scope, play.PlayId, cancellationToken) ?? 0);
        }

        await transaction.CommitAsync(cancellationToken);
        return new PlayReport(play, PlayState.Ended, attempt.Value);
    }

    // The answer of the authentication, which the login passed when its end was cached or not come.
    private static ServiceResult<JoinShardResponse> LoginIsOver(string? endReason)
    {
        return endReason == AccountSessionRevocationReason.SessionReplaced
            ? ServiceResult<JoinShardResponse>.Unauthorized(
                AccountSessionErrorCode.SessionReplaced,
                AccountSessionErrorCode.SessionReplacedMessage)
            : ServiceResult<JoinShardResponse>.Unauthorized(
                AccountSessionErrorCode.InvalidToken,
                AccountSessionErrorCode.InvalidTokenMessage);
    }

    // The 409 that refuses a join whose client does not fit the worker, counted by Shard and
    // reason, or null when it fits.
    private ServiceResult<JoinShardResponse>? RefuseVersions(
        JoinShardRequest request,
        string shardId,
        WorkerVersions worker)
    {
        var refusal = JoinVersionCheck.Refusal(
            request.ProtocolVersion,
            request.SimulationRevision,
            request.WorldId,
            request.CollisionRevision,
            worker);
        if (refusal is null)
        {
            return null;
        }

        metrics.RecordJoinRefusal(shardId, refusal);
        return JoinVersionCheck.Conflict<JoinShardResponse>(refusal, worker);
    }

    // Whether the client, the worker, and GameService run the same rules, or null when they do.
    private ServiceResult<JoinShardResponse>? RefusePlacement(
        JoinShardRequest request,
        string shardId,
        JoinPlacement placement,
        string? itemCatalogRevision,
        string? questCatalogRevision)
    {
        // The worker that the locked placement chose is the one that counts, so a worker that was
        // replaced since its versions were read is judged by its own.
        if (RefuseVersions(
                request,
                shardId,
                new WorkerVersions(
                    placement.ProtocolVersion,
                    placement.SimulationRevision,
                    placement.WorldId,
                    placement.CollisionRevision,
                    placement.CompatibleProtocolVersion)) is { } versionRefusal)
        {
            return versionRefusal;
        }

        // Combat data and loot come from the worker's catalog and custody from GameService's,
        // so a character only plays on a worker that runs the mirrored catalog.
        if (!string.Equals(placement.ItemCatalogRevision, itemCatalogRevision, StringComparison.Ordinal)
            || !string.Equals(content.ItemCatalogRevision, itemCatalogRevision, StringComparison.Ordinal))
        {
            return ServiceResult<JoinShardResponse>.Conflict(
                "simulation_worker_item_catalog_mismatch",
                "The simulation worker runs another item catalog revision than GameService.");
        }

        // Quest progress is counted by the worker and committed by GameService, so both run the
        // same quests.
        if (!string.Equals(placement.QuestCatalogRevision, questCatalogRevision, StringComparison.Ordinal)
            || !string.Equals(content.QuestCatalogRevision, questCatalogRevision, StringComparison.Ordinal))
        {
            return ServiceResult<JoinShardResponse>.Conflict(
                "simulation_worker_quest_catalog_mismatch",
                "The simulation worker runs another quest catalog revision than GameService.");
        }

        if (!string.Equals(placement.AbilityCatalogRevision, content.AbilityCatalogRevision, StringComparison.Ordinal))
        {
            return ServiceResult<JoinShardResponse>.Conflict(
                "simulation_worker_ability_catalog_mismatch",
                "The simulation worker runs another ability catalog revision than GameService.");
        }

        // Only a client that knows how to refresh sends a revision. The client never supplies
        // rules to the worker.
        if (string.Equals(request.ContentRevision, content.Revision, StringComparison.Ordinal))
        {
            return null;
        }

        return string.IsNullOrEmpty(request.ContentRevision)
            ? ServiceResult<JoinShardResponse>.Conflict("client_update_required", "Update the game to play.")
            : ServiceResult<JoinShardResponse>.Conflict("content_refresh_required", "Refresh game content and retry.");
    }

    private sealed record KnownPlayRow(int Attempt, bool Started, bool Ended);
}
