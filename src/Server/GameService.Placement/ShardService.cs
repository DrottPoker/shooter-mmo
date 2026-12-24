using Dapper;
using Mmorpg.GameProtocol;
using Mmorpg.GameService.Accounts.Contracts;
using Mmorpg.GameService.Characters.Contracts;
using Mmorpg.GameService.Placement.Contracts;
using Mmorpg.GameService.Placement.Development;
using Mmorpg.GameService.Platform.Database;
using Mmorpg.GameService.Platform.Http;
using Mmorpg.GameService.Platform.Security;
using Mmorpg.Server.Common.Identity;
using Npgsql;

namespace Mmorpg.GameService.Placement;

internal sealed class ShardService(
    NpgsqlDataSource dataSource,
    PlacementModuleOptions options,
    IDirectoryTransactions directoryTransactions,
    SimulationAccounts simulationAccounts,
    ICharacterLocks characterLocks,
    ISimulationCharacterStateProvider characterStateProvider,
    IItemCatalogRevisionProvider itemCatalogRevisionProvider,
    IQuestCatalogRevisionProvider questCatalogRevisionProvider,
    IServedContent content,
    ICharacterAppearances characterAppearances,
    ICharacterAbilityBars characterAbilityBars,
    ICharacterActionBars characterActionBars,
    ICharacterSimulationStates characterSimulationStates,
    ICharacterProgression characterProgression,
    PlacementMetrics metrics,
    DevelopmentSimulationBotAuthority? developmentBotAuthority = null)
{
    public async Task<ServiceResult<IReadOnlyCollection<ShardResponse>>> ListShardsAsync(
        CancellationToken cancellationToken)
    {
        const string sql = """
            select shard.id as "Id",
                   shard.display_name as "DisplayName",
                   shard.world_id as "WorldId",
                   fleet.id as "FleetId",
                   fleet.display_name as "FleetDisplayName",
                   fleet.region_code as "RegionCode",
                   shard.rule_set as "RuleSet",
                   coalesce(bool_or(
                       worker.is_online
                       and worker.last_heartbeat_at is not null
                       and worker.last_heartbeat_at
                           + make_interval(secs => @HeartbeatTimeoutSeconds) > now()
                       and greatest(
                               worker.active_connections,
                               coalesce(session_usage.active_players, 0))
                           + coalesce(ticket_usage.pending_tickets, 0)
                           < worker.max_connections), false) as "IsOnline",
                   coalesce(sum(greatest(
                       worker.active_connections,
                       coalesce(session_usage.active_players, 0))) filter (
                       where worker.is_online
                          and worker.last_heartbeat_at is not null
                          and worker.last_heartbeat_at
                              + make_interval(secs => @HeartbeatTimeoutSeconds) > now()), 0)::integer
                       as "ActivePlayers",
                   coalesce(sum(worker.max_connections) filter (
                       where worker.is_online
                         and worker.last_heartbeat_at is not null
                         and worker.last_heartbeat_at
                             + make_interval(secs => @HeartbeatTimeoutSeconds) > now()), 0)::integer
                       as "Capacity"
            from shards shard
            join fleets fleet on fleet.id = shard.fleet_id
            left join simulation_assignments assignment
              on assignment.shard_id = shard.id
             and assignment.released_at is null
            left join simulation_workers worker on worker.id = assignment.worker_id
            left join lateral (
                select count(*)::integer as active_players
                from character_simulation_sessions simulation_session
                where simulation_session.simulation_worker_id = worker.id
                  and simulation_session.worker_runtime_id = worker.runtime_id
                  and simulation_session.released_at is null
                  and worker.session_lease_expires_at > now()
            ) session_usage on true
            left join lateral (
                select count(*)::integer as pending_tickets
                from simulation_join_tickets pending_ticket
                where pending_ticket.simulation_worker_id = worker.id
                  and pending_ticket.worker_runtime_id = worker.runtime_id
                  and pending_ticket.consumed_at is null
                  and pending_ticket.simulation_session_id is null
                  and pending_ticket.expires_at > now()
            ) ticket_usage on true
            where shard.is_enabled
              and shard.world_id is not null
              and fleet.is_enabled
            group by shard.id, fleet.id
            order by fleet.id, shard.id;
            """;

        await using var connection = await dataSource.OpenConnectionAsync(cancellationToken);
        var shards = await connection.QueryAsync<ShardResponse>(new CommandDefinition(
            sql,
            new
            {
                HeartbeatTimeoutSeconds = (int)options.WorkerHeartbeatTimeout.TotalSeconds
            },
            cancellationToken: cancellationToken));

        return ServiceResult<IReadOnlyCollection<ShardResponse>>.Ok(shards.ToArray());
    }

    public async Task<ServiceResult<JoinShardResponse>> CreateJoinTicketAsync(
        AuthenticatedAccount account,
        string shardId,
        JoinShardRequest request,
        CancellationToken cancellationToken)
    {
        if (request.CharacterId == Guid.Empty)
        {
            return ServiceResult<JoinShardResponse>.BadRequest(
                "invalid_character_id",
                "Character id is required.");
        }

        if (!Identifiers.IsServiceIdentifier(shardId))
        {
            return ServiceResult<JoinShardResponse>.BadRequest(
                "invalid_shard_id",
                "Shard id is invalid.");
        }

        var normalizedShardId = shardId.Trim();
        var ticketLifetimeSeconds = options.JoinTicketLifetimeSeconds;
        var ticketId = Guid.NewGuid();
        var transportKey = RealtimeTransportKeys.CreateTransportKey();

        await using var connection = await dataSource.OpenConnectionAsync(cancellationToken);
        await using var transaction = await connection.BeginTransactionAsync(cancellationToken);

        // The directory decides whether the login may play, under its lock of the account. A login
        // or a logout that comes later waits for this ticket and uses it up, so the ticket's
        // consume never asks again.
        var scope = new PostgresTransactionScope(connection, transaction);
        var admission = await directoryTransactions.AdmitJoinAsync(
            scope,
            account.AccountId,
            account.SessionId,
            cancellationToken);
        if (admission is { Login: JoiningLogin.Replaced or JoiningLogin.Ended })
        {
            await transaction.RollbackAsync(cancellationToken);
            return RefuseLogin(admission.Login);
        }

        // The account's copy is locked before the character, as a ticket consume locks them.
        PostgresBatchResult<Guid?>? ownedCharacter = null;
        PostgresBatchResult<string?>? endedLogin = null;
        if (admission is not null)
        {
            var batch = new PostgresBatch(scope);
            SimulationAccounts.AddStoreForJoin(batch, admission.Facts);
            endedLogin = SimulationAccounts.AddReadEndedLogin(batch, account.SessionId);
            ownedCharacter = characterLocks.AddLockOwnedActiveForUpdate(batch, account.AccountId, request.CharacterId);
            await batch.ExecuteAsync(cancellationToken);
        }

        if (endedLogin?.Value is { } endReason)
        {
            await transaction.RollbackAsync(cancellationToken);
            return RefuseLogin(endReason == AccountSessionRevocationReason.SessionReplaced
                ? JoiningLogin.Replaced
                : JoiningLogin.Ended);
        }

        if (ownedCharacter?.Value is null)
        {
            await transaction.RollbackAsync(cancellationToken);
            return ServiceResult<JoinShardResponse>.NotFound(
                "character_not_found",
                "Character was not found.");
        }

        var shardExists = await LockEnabledShardAsync(
            connection,
            transaction,
            normalizedShardId,
            cancellationToken);
        if (!shardExists)
        {
            await transaction.RollbackAsync(cancellationToken);
            return ServiceResult<JoinShardResponse>.NotFound(
                "shard_not_found",
                "Shard was not found.");
        }

        var activeSession = await LockLiveSimulationSessionForAccountAsync(
            connection,
            transaction,
            account.AccountId,
            cancellationToken);

        // The clock does not end a login while its character is in the World, so a reconnect of it
        // still gets its ticket.
        if (admission!.Login == JoiningLogin.PastItsEnd && activeSession?.AccountSessionId != account.SessionId)
        {
            await transaction.RollbackAsync(cancellationToken);
            return RefuseLogin(admission.Login);
        }

        if (activeSession is not null && activeSession.CharacterId != request.CharacterId)
        {
            await transaction.RollbackAsync(cancellationToken);
            return ServiceResult<JoinShardResponse>.Conflict(
                "account_character_already_active",
                "Another character on this account already has an active simulation session.");
        }

        if (activeSession is not null
            && !string.Equals(activeSession.ShardId, normalizedShardId, StringComparison.Ordinal))
        {
            await transaction.RollbackAsync(cancellationToken);
            return ServiceResult<JoinShardResponse>.Conflict(
                "character_already_active",
                $"Character is already active on shard {activeSession.ShardId}.");
        }

        // The version question comes before anything is superseded or issued: a client that does
        // not fit the Shard's worker gets no ticket and costs no pending ticket, and the refusal
        // is counted.
        var shardWorker = await ReadShardWorkerVersionsAsync(
            connection,
            transaction,
            normalizedShardId,
            (int)options.WorkerHeartbeatTimeout.TotalSeconds,
            cancellationToken);
        if (shardWorker is { } versions
            && RefuseVersions(request, normalizedShardId, versions) is { } versionRefusal)
        {
            await transaction.RollbackAsync(cancellationToken);
            return versionRefusal;
        }

        // The account's own pending ticket is superseded by this request, so it must
        // not count against capacity when the placement is chosen.
        await connection.ExecuteAsync(new CommandDefinition(
            """
            update simulation_join_tickets
            set consumed_at = now(),
                transport_key = null
            where account_id = @AccountId
              and consumed_at is null;
            """,
            new { AccountId = account.AccountId },
            transaction,
            cancellationToken: cancellationToken));

        // Read before the placement locks the worker row, which every join of the Shard and
        // the worker's heartbeat wait for, so that lock is held for the ticket insert only.
        var itemCatalogRevision = await itemCatalogRevisionProvider.GetCurrentRevisionAsync(scope, cancellationToken);
        var questCatalogRevision = await questCatalogRevisionProvider.GetCurrentRevisionAsync(scope, cancellationToken);

        var placement = activeSession is null
            ? await SelectPlacementAsync(
                connection,
                transaction,
                normalizedShardId,
                (int)options.WorkerHeartbeatTimeout.TotalSeconds,
                developmentBotAuthority?.CaptureReservations() ?? [],
                cancellationToken)
            : await SelectReconnectPlacementAsync(
                connection,
                transaction,
                activeSession,
                (int)options.WorkerHeartbeatTimeout.TotalSeconds,
                cancellationToken);

        if (placement is null)
        {
            await transaction.RollbackAsync(cancellationToken);
            return ServiceResult<JoinShardResponse>.Conflict(
                activeSession is null
                    ? "shard_unavailable"
                    : "simulation_session_worker_unavailable",
                activeSession is null
                    ? "No healthy simulation worker currently has capacity for this shard."
                    : "The simulation worker that owns the active character session is unavailable.");
        }

        // The worker that the locked placement chose is the one that counts, so a worker that was
        // replaced since the read above is judged by its own versions.
        if (RefuseVersions(
                request,
                normalizedShardId,
                new WorkerVersions(
                    placement.ProtocolVersion,
                    placement.SimulationRevision,
                    placement.WorldId,
                    placement.CollisionRevision,
                    placement.CompatibleProtocolVersion)) is { } placementRefusal)
        {
            await transaction.RollbackAsync(cancellationToken);
            return placementRefusal;
        }

        // Combat data and loot come from the worker's catalog and custody from GameService's,
        // so a character only plays on a worker that runs the mirrored catalog.
        if (!string.Equals(placement.ItemCatalogRevision, itemCatalogRevision, StringComparison.Ordinal)
            || !string.Equals(content.ItemCatalogRevision, itemCatalogRevision, StringComparison.Ordinal))
        {
            await transaction.RollbackAsync(cancellationToken);
            return ServiceResult<JoinShardResponse>.Conflict(
                "simulation_worker_item_catalog_mismatch",
                "The simulation worker runs another item catalog revision than GameService.");
        }

        // Quest progress is counted by the worker and committed by GameService, so both run the
        // same quests.
        if (!string.Equals(placement.QuestCatalogRevision, questCatalogRevision, StringComparison.Ordinal)
            || !string.Equals(content.QuestCatalogRevision, questCatalogRevision, StringComparison.Ordinal))
        {
            await transaction.RollbackAsync(cancellationToken);
            return ServiceResult<JoinShardResponse>.Conflict(
                "simulation_worker_quest_catalog_mismatch",
                "The simulation worker runs another quest catalog revision than GameService.");
        }

        if (!string.Equals(placement.AbilityCatalogRevision, content.AbilityCatalogRevision, StringComparison.Ordinal))
        {
            await transaction.RollbackAsync(cancellationToken);
            return ServiceResult<JoinShardResponse>.Conflict(
                "simulation_worker_ability_catalog_mismatch",
                "The simulation worker runs another ability catalog revision than GameService.");
        }

        // A refusal rolls back supersession too. Only a client that knows how to refresh
        // sends a revision. The client never supplies rules to the worker.
        if (!string.Equals(request.ContentRevision, content.Revision, StringComparison.Ordinal))
        {
            await transaction.RollbackAsync(cancellationToken);
            return string.IsNullOrEmpty(request.ContentRevision)
                ? ServiceResult<JoinShardResponse>.Conflict("client_update_required", "Update the game to play.")
                : ServiceResult<JoinShardResponse>.Conflict("content_refresh_required", "Refresh game content and retry.");
        }

        const string insertTicketSql = """
            insert into simulation_join_tickets (
                id,
                transport_key,
                protocol_version,
                account_id,
                account_session_id,
                character_id,
                shard_id,
                simulation_worker_id,
                worker_runtime_id,
                expires_at,
                simulation_session_id,
                login_past_its_end)
            values (
                @Id,
                @TransportKey,
                @ProtocolVersion,
                @AccountId,
                @AccountSessionId,
                @CharacterId,
                @ShardId,
                @WorkerId,
                @WorkerRuntimeId,
                clock_timestamp() + make_interval(secs => @TicketLifetimeSeconds),
                @SimulationSessionId,
                @LoginPastItsEnd)
            returning expires_at;
            """;

        var expiresAt = await connection.ExecuteScalarAsync<DateTime>(new CommandDefinition(
            insertTicketSql,
            new
            {
                Id = ticketId,
                TransportKey = transportKey,
                request.ProtocolVersion,
                AccountId = account.AccountId,
                AccountSessionId = account.SessionId,
                request.CharacterId,
                ShardId = placement.ShardId,
                placement.WorkerId,
                WorkerRuntimeId = placement.RuntimeId,
                TicketLifetimeSeconds = ticketLifetimeSeconds,
                SimulationSessionId = activeSession?.Id,
                LoginPastItsEnd = admission.Login == JoiningLogin.PastItsEnd
            },
            transaction,
            cancellationToken: cancellationToken));

        await transaction.CommitAsync(cancellationToken);

        return ServiceResult<JoinShardResponse>.Ok(new JoinShardResponse(
            placement.ToShardResponse(),
            placement.ToEndpointResponse(request.ProtocolVersion!.Value),
            request.CharacterId,
            ticketId,
            transportKey,
            expiresAt,
            DateTimeOffset.UtcNow.ToUnixTimeMilliseconds(),
            activeSession is not null));
    }

    public async Task<ServiceResult<ConsumedSimulationJoinTicketResponse>> ConsumeJoinTicketAsync(
        ConsumeSimulationJoinTicketRequest request,
        CancellationToken cancellationToken)
    {
        var validationError = ValidateConsumeRequest(request);
        if (validationError is not null)
        {
            return validationError;
        }

        // A ticket that GameService from before the directory issued may be the first that the group
        // hears of its account. The copy is fetched outside the transaction, once.
        var (result, unknownAccountId) = await TryConsumeJoinTicketAsync(request, cancellationToken);
        if (unknownAccountId is { } accountId)
        {
            await simulationAccounts.EnsureAsync([accountId], cancellationToken);
            (result, _) = await TryConsumeJoinTicketAsync(request, cancellationToken);
        }

        return result;
    }

    // The result, and the account when the group has no copy of it, which changes nothing.
    private async Task<(ServiceResult<ConsumedSimulationJoinTicketResponse> Result, Guid? UnknownAccountId)>
        TryConsumeJoinTicketAsync(
            ConsumeSimulationJoinTicketRequest request,
            CancellationToken cancellationToken)
    {
        var sessionToken = TokenGenerator.CreateToken();
        var sessionTokenHash = TokenGenerator.HashToken(sessionToken);
        await using var connection = await dataSource.OpenConnectionAsync(cancellationToken);
        await using var transaction = await connection.BeginTransactionAsync(cancellationToken);

        // The proof comes first, before any lock or change: whoever only saw the ticket id over
        // UDP can neither burn the ticket nor use it, and learns no more than from an unknown id.
        var ticketOwner = await FindTicketOwnerAsync(
            connection,
            transaction,
            request.TicketId,
            cancellationToken);
        if (ticketOwner is null || !ProvesTransportKey(request, ticketOwner))
        {
            await transaction.RollbackAsync(cancellationToken);
            return (InvalidTicket(), null);
        }

        // The group's own row of the account stands for the directory's: two tickets of one account
        // follow each other here, and a mute or a filter is read or sees the session.
        var scope = new PostgresTransactionScope(connection, transaction);
        var simulationAccount = await SimulationAccounts.LockAsync(scope, ticketOwner.AccountId, cancellationToken);
        if (simulationAccount is null)
        {
            await transaction.RollbackAsync(cancellationToken);
            return (InvalidTicket(), ticketOwner.AccountId);
        }

        await characterLocks.LockForUpdateAsync(scope, ticketOwner.CharacterId, cancellationToken);

        var joinTicket = await GetValidJoinTicketAsync(
            connection,
            transaction,
            request.TicketId,
            cancellationToken);
        if (joinTicket is null)
        {
            await transaction.RollbackAsync(cancellationToken);
            return (InvalidTicket(), null);
        }

        if (!string.Equals(joinTicket.ShardId, request.ShardId!.Trim(), StringComparison.Ordinal)
            || !string.Equals(joinTicket.WorkerId, request.WorkerId!.Trim(), StringComparison.Ordinal)
            || !string.Equals(
                joinTicket.WorkerRuntimeId,
                request.RuntimeId!.Trim(),
                StringComparison.Ordinal))
        {
            await transaction.RollbackAsync(cancellationToken);
            return (ServiceResult<ConsumedSimulationJoinTicketResponse>.Conflict(
                "wrong_simulation_worker",
                "Join ticket is bound to another shard or simulation worker runtime."), null);
        }

        var carryState = await characterStateProvider.LockForSessionStartAsync(
            scope,
            joinTicket.CharacterId,
            cancellationToken);
        var appearance = await characterAppearances.ReadAsync(
            scope,
            joinTicket.CharacterId,
            cancellationToken);
        var abilityBar = await characterAbilityBars.ReadAsync(
            scope,
            joinTicket.CharacterId,
            cancellationToken);
        var actionBar = await characterActionBars.ReadAsync(
            scope,
            joinTicket.CharacterId,
            cancellationToken);
        var savedState = await characterSimulationStates.ReadAsync(
            scope,
            joinTicket.CharacterId,
            cancellationToken);
        var progression = await characterProgression.ReadAsync(
            scope,
            joinTicket.CharacterId,
            cancellationToken);

        var activeSession = await LockLiveSimulationSessionForAccountAsync(
            connection,
            transaction,
            joinTicket.AccountId,
            cancellationToken);

        // Only the session kept this login past its end, so the login ended with it.
        if (activeSession is null && joinTicket.LoginPastItsEnd)
        {
            await transaction.RollbackAsync(cancellationToken);
            return (InvalidTicket(), null);
        }

        if (activeSession is not null && activeSession.CharacterId != joinTicket.CharacterId)
        {
            await transaction.RollbackAsync(cancellationToken);
            return (ServiceResult<ConsumedSimulationJoinTicketResponse>.Conflict(
                "account_character_already_active",
                "Another character on this account already has an active simulation session."), null);
        }

        if (activeSession is not null
            && !string.Equals(activeSession.ShardId, joinTicket.ShardId, StringComparison.Ordinal))
        {
            await transaction.RollbackAsync(cancellationToken);
            return (ServiceResult<ConsumedSimulationJoinTicketResponse>.Conflict(
                "character_already_active",
                $"Character is already active on shard {activeSession.ShardId}."), null);
        }

        if (activeSession is not null && joinTicket.TargetSimulationSessionId is null)
        {
            await transaction.RollbackAsync(cancellationToken);
            return (ServiceResult<ConsumedSimulationJoinTicketResponse>.Conflict(
                "character_already_active",
                "Character became active after this join ticket was issued."), null);
        }

        if (activeSession is not null
            && joinTicket.TargetSimulationSessionId != activeSession.Id)
        {
            await transaction.RollbackAsync(cancellationToken);
            return (ServiceResult<ConsumedSimulationJoinTicketResponse>.Conflict(
                "simulation_session_changed",
                "The reconnect target changed after this join ticket was issued."), null);
        }

        // Null when the worker runtime holds no lease any more: it was cut off for longer than the
        // lease lasts, or another runtime took over, so nobody would keep the session alive.
        var isReconnect = activeSession is not null;
        var simulationSession = activeSession is null
            ? await CreateSimulationSessionAsync(
                connection,
                transaction,
                joinTicket,
                sessionTokenHash,
                cancellationToken)
            : await RefreshSimulationSessionAsync(
                connection,
                transaction,
                activeSession.Id,
                joinTicket,
                sessionTokenHash,
                cancellationToken);
        if (simulationSession is null)
        {
            await transaction.RollbackAsync(cancellationToken);
            return (ServiceResult<ConsumedSimulationJoinTicketResponse>.Conflict(
                "simulation_worker_lease_expired",
                "The simulation worker runtime holds no session lease."), null);
        }

        var consumedCount = await connection.ExecuteAsync(new CommandDefinition(
            """
            update simulation_join_tickets
            set consumed_at = now(),
                simulation_session_id = @SimulationSessionId,
                transport_key = null
            where id = @TicketId
              and consumed_at is null;
            """,
            new
            {
                SimulationSessionId = simulationSession.Id,
                joinTicket.TicketId
            },
            transaction,
            cancellationToken: cancellationToken));
        if (consumedCount != 1)
        {
            await transaction.RollbackAsync(cancellationToken);
            return (InvalidTicket(), null);
        }

        await directoryTransactions.NotePlacesChangedAsync(scope, [joinTicket.AccountId], cancellationToken);
        await transaction.CommitAsync(cancellationToken);

        return (ServiceResult<ConsumedSimulationJoinTicketResponse>.Ok(
            new ConsumedSimulationJoinTicketResponse(
                joinTicket.AccountId,
                joinTicket.CharacterId,
                joinTicket.CharacterName,
                joinTicket.ShardId,
                joinTicket.WorldId,
                joinTicket.WorkerId,
                joinTicket.WorkerRuntimeId,
                simulationSession.Id,
                sessionToken,
                simulationSession.ExpiresAt,
                carryState.ItemStateRevision,
                carryState.CarriedWeight,
                carryState.CarryCapacity,
                isReconnect)
            {
                SessionGeneration = simulationSession.Generation,
                SessionLeaseEpoch = simulationSession.LeaseEpoch,
                AccountCreatedAt = simulationAccount.AccountCreatedAt,
                BlockRevision = simulationAccount.BlockRevision,
                BlockedAccounts = simulationAccount.BlockedAccounts,
                ChatMutedUntil = simulationAccount.ChatMutedUntil,
                ChatMuteReason = simulationAccount.ChatMuteReason,
                Equipment = carryState.Equipment,
                Appearance = appearance is null ? null : SimulationAppearance.From(appearance),
                AbilityBar = abilityBar is null ? null : SimulationAbilityBar.From(abilityBar),
                ActionBar = actionBar is null ? null : SimulationActionBar.From(actionBar),
                SavedState = savedState is null ? null : SimulationSavedCharacterState.From(savedState),
                Progression = progression is null ? null : SimulationProgression.From(progression),
                TransportKey = joinTicket.TransportKey
            }), null);
    }

    // The answer of the authentication, which the login passed when its end was cached or not come.
    private static ServiceResult<JoinShardResponse> RefuseLogin(JoiningLogin login)
    {
        return login == JoiningLogin.Replaced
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

    // The versions that the Shard's fresh, online worker reported, whatever its capacity, or null
    // when the Shard has no such worker, which the placement answers with shard_unavailable. A
    // Shard has at most one worker.
    private static async Task<WorkerVersions?> ReadShardWorkerVersionsAsync(
        NpgsqlConnection connection,
        NpgsqlTransaction transaction,
        string shardId,
        int heartbeatTimeoutSeconds,
        CancellationToken cancellationToken)
    {
        var row = await connection.QuerySingleOrDefaultAsync<WorkerVersionsRow>(new CommandDefinition(
            """
            select worker.protocol_version as "ProtocolVersion",
                   worker.simulation_revision as "SimulationRevision",
                   shard.world_id as "WorldId",
                   worker.collision_revision as "CollisionRevision",
                   worker.compatible_protocol_version as "CompatibleProtocolVersion"
            from shards shard
            join simulation_assignments assignment
              on assignment.shard_id = shard.id
             and assignment.released_at is null
            join simulation_workers worker
              on worker.id = assignment.worker_id
             and worker.is_online
             and worker.last_heartbeat_at
                 + make_interval(secs => @HeartbeatTimeoutSeconds) > now()
            where shard.id = @ShardId;
            """,
            new { ShardId = shardId, HeartbeatTimeoutSeconds = heartbeatTimeoutSeconds },
            transaction,
            cancellationToken: cancellationToken));
        return row is null
            ? null
            : new WorkerVersions(
                row.ProtocolVersion,
                row.SimulationRevision,
                row.WorldId,
                row.CollisionRevision,
                row.CompatibleProtocolVersion);
    }

    // Whether the request's proof is the one that the ticket's transport key makes, compared in
    // constant time. A ticket without a key, as one issued before keys existed, proves nothing.
    private static bool ProvesTransportKey(
        ConsumeSimulationJoinTicketRequest request,
        SimulationTicketOwnerRow ticket)
    {
        if (ticket.TransportKey is not { Length: RealtimeTransportKeys.TransportKeySize })
        {
            return false;
        }

        var proofKey = RealtimeTransportKeys.DeriveProofKey(ticket.TransportKey);
        try
        {
            return ticket.ProtocolVersion == request.ProtocolVersion
                && RealtimeJoinProof.Verify(
                    proofKey,
                    (ushort)request.ProtocolVersion,
                    request.TicketId,
                    ticket.ShardId,
                    request.ClientNonce,
                    request.Proof);
        }
        finally
        {
            Array.Clear(proofKey);
            Array.Clear(ticket.TransportKey);
        }
    }

    // Development bot reservations exist only in GameService memory, so they are joined
    // in as parameters and count against capacity like database sessions and tickets. The
    // worker row lock serializes the joins of one worker from before they count until their
    // ticket is committed; FOR NO KEY UPDATE lets the foreign key insert of a redeemed session
    // through.
    private static async Task<PlacementRow?> SelectPlacementAsync(
        NpgsqlConnection connection,
        NpgsqlTransaction transaction,
        string shardId,
        int heartbeatTimeoutSeconds,
        IReadOnlyList<DevelopmentSimulationBotReservation> botReservations,
        CancellationToken cancellationToken)
    {
        // Lock first, count after. A statement counts what its snapshot shows, and waiting
        // for a row lock does not renew that snapshot, so a join that waited inside the
        // counting statement would count without the ticket of the join it waited for.
        await connection.ExecuteAsync(new CommandDefinition(
            """
            select worker.id
            from simulation_assignments assignment
            join simulation_workers worker on worker.id = assignment.worker_id
            where assignment.shard_id = @ShardId
              and assignment.released_at is null
            for no key update of worker;
            """,
            new { ShardId = shardId },
            transaction,
            cancellationToken: cancellationToken));

        const string sql = """
            select shard.id as "ShardId",
                   shard.display_name as "ShardDisplayName",
                   shard.world_id as "WorldId",
                   fleet.id as "FleetId",
                   fleet.display_name as "FleetDisplayName",
                   fleet.region_code as "RegionCode",
                   shard.rule_set as "RuleSet",
                   worker.id as "WorkerId",
                   worker.runtime_id as "RuntimeId",
                   worker.host as "Host",
                   worker.udp_port as "UdpPort",
                   worker.max_connections as "Capacity",
                   greatest(
                       worker.active_connections,
                       session_usage.active_players + bot_usage.active_sessions)
                       as "ActivePlayers",
                   worker.protocol_version as "ProtocolVersion",
                   worker.simulation_revision as "SimulationRevision",
                   worker.collision_revision as "CollisionRevision",
                   worker.item_catalog_revision as "ItemCatalogRevision",
                   worker.quest_catalog_revision as "QuestCatalogRevision",
                   worker.ability_catalog_revision as "AbilityCatalogRevision",
                   worker.compatible_protocol_version as "CompatibleProtocolVersion"
            from shards shard
            join fleets fleet on fleet.id = shard.fleet_id and fleet.is_enabled
            join simulation_assignments assignment
              on assignment.shard_id = shard.id
             and assignment.released_at is null
            join simulation_workers worker
              on worker.id = assignment.worker_id
             and worker.is_online
             and worker.last_heartbeat_at
                 + make_interval(secs => @HeartbeatTimeoutSeconds) > now()
            cross join lateral (
                select count(*)::integer as active_players
                from character_simulation_sessions simulation_session
                where simulation_session.simulation_worker_id = worker.id
                  and simulation_session.worker_runtime_id = worker.runtime_id
                  and simulation_session.released_at is null
                  and worker.session_lease_expires_at > now()
            ) session_usage
            cross join lateral (
                select count(*)::integer as pending_tickets
                from simulation_join_tickets pending_ticket
                where pending_ticket.simulation_worker_id = worker.id
                  and pending_ticket.worker_runtime_id = worker.runtime_id
                  and pending_ticket.consumed_at is null
                  and pending_ticket.simulation_session_id is null
                  and pending_ticket.expires_at > now()
            ) ticket_usage
            cross join lateral (
                select coalesce(sum(bot.active_sessions), 0)::integer as active_sessions,
                       coalesce(sum(bot.pending_tickets), 0)::integer as pending_tickets
                from unnest(
                    @BotWorkerIds::text[],
                    @BotRuntimeIds::text[],
                    @BotActiveSessions::integer[],
                    @BotPendingTickets::integer[])
                    as bot(worker_id, runtime_id, active_sessions, pending_tickets)
                where bot.worker_id = worker.id
                  and bot.runtime_id = worker.runtime_id
            ) bot_usage
            where shard.id = @ShardId
              and shard.is_enabled
              and greatest(
                      worker.active_connections,
                      session_usage.active_players + bot_usage.active_sessions)
                  + ticket_usage.pending_tickets
                  + bot_usage.pending_tickets
                  < worker.max_connections
            order by (
                worker.active_connections::numeric
                / greatest(worker.max_connections, 1)) asc,
                worker.id asc
            for no key update of worker
            limit 1;
            """;

        var placement = await connection.QuerySingleOrDefaultAsync<PlacementRow>(new CommandDefinition(
            sql,
            new
            {
                ShardId = shardId,
                HeartbeatTimeoutSeconds = heartbeatTimeoutSeconds,
                BotWorkerIds = botReservations.Select(value => value.WorkerId).ToArray(),
                BotRuntimeIds = botReservations.Select(value => value.WorkerRuntimeId).ToArray(),
                BotActiveSessions = botReservations.Select(value => value.ActiveSessions).ToArray(),
                BotPendingTickets = botReservations.Select(value => value.PendingTickets).ToArray()
            },
            transaction,
            cancellationToken: cancellationToken));
        if (placement is null)
        {
            return null;
        }

        // The lock re-reads the worker row but not the joined assignment row, so a worker
        // that moved to another Shard meanwhile is caught by a fresh read after the lock.
        var stillAssigned = await connection.ExecuteScalarAsync<bool>(new CommandDefinition(
            """
            select exists (
                select 1
                from simulation_assignments assignment
                join simulation_workers worker on worker.id = assignment.worker_id
                where assignment.worker_id = @WorkerId
                  and assignment.shard_id = @ShardId
                  and assignment.released_at is null
                  and worker.runtime_id = @RuntimeId);
            """,
            new { placement.WorkerId, placement.ShardId, placement.RuntimeId },
            transaction,
            cancellationToken: cancellationToken));
        return stillAssigned ? placement : null;
    }

    private static async Task<PlacementRow?> SelectReconnectPlacementAsync(
        NpgsqlConnection connection,
        NpgsqlTransaction transaction,
        ActiveSimulationSessionRow session,
        int heartbeatTimeoutSeconds,
        CancellationToken cancellationToken)
    {
        const string sql = """
            select shard.id as "ShardId",
                   shard.display_name as "ShardDisplayName",
                   shard.world_id as "WorldId",
                   fleet.id as "FleetId",
                   fleet.display_name as "FleetDisplayName",
                   fleet.region_code as "RegionCode",
                   shard.rule_set as "RuleSet",
                   worker.id as "WorkerId",
                   worker.runtime_id as "RuntimeId",
                   worker.host as "Host",
                   worker.udp_port as "UdpPort",
                   worker.max_connections as "Capacity",
                   worker.active_connections as "ActivePlayers",
                   worker.protocol_version as "ProtocolVersion",
                   worker.simulation_revision as "SimulationRevision",
                   worker.collision_revision as "CollisionRevision",
                   worker.item_catalog_revision as "ItemCatalogRevision",
                   worker.quest_catalog_revision as "QuestCatalogRevision",
                   worker.ability_catalog_revision as "AbilityCatalogRevision",
                   worker.compatible_protocol_version as "CompatibleProtocolVersion"
            from shards shard
            join fleets fleet on fleet.id = shard.fleet_id and fleet.is_enabled
            join simulation_workers worker
              on worker.id = @WorkerId
             and worker.runtime_id = @WorkerRuntimeId
             and worker.is_online
             and worker.last_heartbeat_at
                 + make_interval(secs => @HeartbeatTimeoutSeconds) > now()
            join simulation_assignments assignment
              on assignment.worker_id = worker.id
             and assignment.shard_id = shard.id
             and assignment.released_at is null
            where shard.id = @ShardId
              and shard.is_enabled
            for no key update of worker;
            """;

        return await connection.QuerySingleOrDefaultAsync<PlacementRow>(new CommandDefinition(
            sql,
            new
            {
                session.ShardId,
                WorkerId = session.SimulationWorkerId,
                session.WorkerRuntimeId,
                HeartbeatTimeoutSeconds = heartbeatTimeoutSeconds
            },
            transaction,
            cancellationToken: cancellationToken));
    }

    // Holds the enabled Shard FOR KEY SHARE, the lock that the ticket's foreign key takes
    // anyway: it lets other joins, ticket redeems, corpses, and the worker's heartbeat through
    // and waits only for a World rebind, which holds the row FOR UPDATE.
    private static async Task<bool> LockEnabledShardAsync(
        NpgsqlConnection connection,
        NpgsqlTransaction transaction,
        string shardId,
        CancellationToken cancellationToken)
    {
        var lockedShardId = await connection.QuerySingleOrDefaultAsync<string>(
            new CommandDefinition(
                """
                select shard.id
                from shards shard
                join fleets fleet on fleet.id = shard.fleet_id
                where shard.id = @ShardId
                  and shard.is_enabled
                  and shard.world_id is not null
                  and fleet.is_enabled
                for key share of shard;
                """,
                new { ShardId = shardId },
                transaction,
                cancellationToken: cancellationToken));

        return lockedShardId is not null;
    }

    private static async Task<SimulationTicketOwnerRow?> FindTicketOwnerAsync(
        NpgsqlConnection connection,
        NpgsqlTransaction transaction,
        Guid ticketId,
        CancellationToken cancellationToken)
    {
        return await connection.QuerySingleOrDefaultAsync<SimulationTicketOwnerRow>(new CommandDefinition(
            """
            select account_id as "AccountId",
                   character_id as "CharacterId",
                   shard_id as "ShardId",
                   protocol_version as "ProtocolVersion",
                   transport_key as "TransportKey"
            from simulation_join_tickets
            where id = @TicketId;
            """,
            new { TicketId = ticketId },
            transaction,
            cancellationToken: cancellationToken));
    }

    private static async Task<SimulationJoinTicketRow?> GetValidJoinTicketAsync(
        NpgsqlConnection connection,
        NpgsqlTransaction transaction,
        Guid ticketId,
        CancellationToken cancellationToken)
    {
        var sql = $"""
            select ticket.id as "TicketId",
                   ticket.account_id as "AccountId",
                   ticket.account_session_id as "AccountSessionId",
                   ticket.character_id as "CharacterId",
                   character.name as "CharacterName",
                   ticket.shard_id as "ShardId",
                   shard.world_id as "WorldId",
                   ticket.simulation_worker_id as "WorkerId",
                   ticket.worker_runtime_id as "WorkerRuntimeId",
                   ticket.simulation_session_id as "TargetSimulationSessionId",
                   ticket.login_past_its_end as "LoginPastItsEnd",
                   ticket.transport_key as "TransportKey"
            from simulation_join_tickets ticket
            join {CharactersSql.ActiveCharacters} character
              on character.id = ticket.character_id
            join shards shard on shard.id = ticket.shard_id
            where ticket.id = @TicketId
              and ticket.transport_key is not null
              and ticket.consumed_at is null
              and ticket.expires_at > clock_timestamp()
              and ticket.simulation_worker_id is not null
              and ticket.worker_runtime_id is not null
            for update of ticket;
            """;

        return await connection.QuerySingleOrDefaultAsync<SimulationJoinTicketRow>(
            new CommandDefinition(
                sql,
                new { TicketId = ticketId },
                transaction,
                cancellationToken: cancellationToken));
    }

    // Locks the account's live simulation session, and releases one that is not live any more. The
    // worker row is locked before that, which waits for a renewal under way, and the statement
    // after the lock decides, so a session whose lease was just renewed is never released.
    private async Task<ActiveSimulationSessionRow?> LockLiveSimulationSessionForAccountAsync(
        NpgsqlConnection connection,
        NpgsqlTransaction transaction,
        Guid accountId,
        CancellationToken cancellationToken)
    {
        var session = await connection.QuerySingleOrDefaultAsync<ActiveSimulationSessionRow>(
            new CommandDefinition(
                $"""
                select simulation_session.id as "Id",
                       simulation_session.character_id as "CharacterId",
                       simulation_session.account_session_id as "AccountSessionId",
                       simulation_session.shard_id as "ShardId",
                       simulation_session.simulation_worker_id as "SimulationWorkerId",
                       simulation_session.worker_runtime_id as "WorkerRuntimeId",
                       simulation_session.expires_at as "ExpiresAt",
                       simulation_session.session_generation as "Generation",
                       simulation_session.session_lease_epoch as "LeaseEpoch",
                       {SimulationSessionLeaseSql.IsLive("simulation_session")} as "IsLive"
                from character_simulation_sessions simulation_session
                where simulation_session.account_id = @AccountId
                  and simulation_session.released_at is null
                for update of simulation_session;
                """,
                new { AccountId = accountId },
                transaction,
                cancellationToken: cancellationToken));
        if (session is null or { IsLive: true })
        {
            return session;
        }

        await connection.ExecuteAsync(new CommandDefinition(
            "select 1 from simulation_workers where id = @WorkerId for no key update;",
            new { WorkerId = session.SimulationWorkerId },
            transaction,
            cancellationToken: cancellationToken));
        var released = await connection.ExecuteAsync(new CommandDefinition(
            $"""
            update character_simulation_sessions simulation_session
            set released_at = now()
            where simulation_session.id = @Id
              and not {SimulationSessionLeaseSql.IsLive("simulation_session")};
            """,
            new { session.Id },
            transaction,
            cancellationToken: cancellationToken));
        if (released == 0)
        {
            return session;
        }

        await directoryTransactions.NotePlacesChangedAsync(
            new PostgresTransactionScope(connection, transaction),
            [accountId],
            cancellationToken);
        return null;
    }

    // expires_at only reports when the worker's lease would end if nothing renewed it.
    private static async Task<ActiveSimulationSessionRow?> CreateSimulationSessionAsync(
        NpgsqlConnection connection,
        NpgsqlTransaction transaction,
        SimulationJoinTicketRow ticket,
        string sessionTokenHash,
        CancellationToken cancellationToken)
    {
        const string sql = """
            insert into character_simulation_sessions (
                id,
                session_token_hash,
                account_id,
                account_session_id,
                character_id,
                shard_id,
                simulation_worker_id,
                worker_runtime_id,
                session_lease_epoch,
                expires_at)
            select @Id,
                   @SessionTokenHash,
                   @AccountId,
                   @AccountSessionId,
                   @CharacterId,
                   @ShardId,
                   worker.id,
                   worker.runtime_id,
                   worker.session_lease_epoch,
                   worker.session_lease_expires_at
            from simulation_workers worker
            where worker.id = @WorkerId
              and worker.runtime_id = @WorkerRuntimeId
              and worker.session_lease_expires_at > clock_timestamp()
            returning id as "Id",
                      character_id as "CharacterId",
                      account_session_id as "AccountSessionId",
                      shard_id as "ShardId",
                      simulation_worker_id as "SimulationWorkerId",
                      worker_runtime_id as "WorkerRuntimeId",
                      expires_at as "ExpiresAt",
                      session_generation as "Generation",
                      session_lease_epoch as "LeaseEpoch",
                      true as "IsLive";
            """;

        return await connection.QuerySingleOrDefaultAsync<ActiveSimulationSessionRow>(new CommandDefinition(
            sql,
            new
            {
                Id = Guid.NewGuid(),
                SessionTokenHash = sessionTokenHash,
                ticket.AccountId,
                ticket.AccountSessionId,
                ticket.CharacterId,
                ticket.ShardId,
                ticket.WorkerId,
                ticket.WorkerRuntimeId
            },
            transaction,
            cancellationToken: cancellationToken));
    }

    private static async Task<ActiveSimulationSessionRow?> RefreshSimulationSessionAsync(
        NpgsqlConnection connection,
        NpgsqlTransaction transaction,
        Guid simulationSessionId,
        SimulationJoinTicketRow ticket,
        string sessionTokenHash,
        CancellationToken cancellationToken)
    {
        // The reconnect binds the session to the ticket's account session, which is valid, so a
        // session whose earlier account session ended is the new one's from now on.
        const string sql = """
            update character_simulation_sessions simulation_session
            set session_token_hash = @SessionTokenHash,
                account_session_id = @AccountSessionId,
                account_session_ended_at = null,
                account_session_end_reason = null,
                simulation_worker_id = worker.id,
                worker_runtime_id = worker.runtime_id,
                session_lease_epoch = worker.session_lease_epoch,
                missing_since = null,
                last_heartbeat_at = clock_timestamp(),
                session_generation = simulation_session.session_generation + 1,
                expires_at = worker.session_lease_expires_at
            from simulation_workers worker
            where simulation_session.id = @SimulationSessionId
              and simulation_session.released_at is null
              and worker.id = @WorkerId
              and worker.runtime_id = @WorkerRuntimeId
              and worker.session_lease_expires_at > clock_timestamp()
            returning simulation_session.id as "Id",
                      simulation_session.character_id as "CharacterId",
                      simulation_session.account_session_id as "AccountSessionId",
                      simulation_session.shard_id as "ShardId",
                      simulation_session.simulation_worker_id as "SimulationWorkerId",
                      simulation_session.worker_runtime_id as "WorkerRuntimeId",
                      simulation_session.expires_at as "ExpiresAt",
                      simulation_session.session_generation as "Generation",
                      simulation_session.session_lease_epoch as "LeaseEpoch",
                      true as "IsLive";
            """;

        return await connection.QuerySingleOrDefaultAsync<ActiveSimulationSessionRow>(new CommandDefinition(
            sql,
            new
            {
                SimulationSessionId = simulationSessionId,
                ticket.AccountSessionId,
                ticket.WorkerId,
                ticket.WorkerRuntimeId,
                SessionTokenHash = sessionTokenHash
            },
            transaction,
            cancellationToken: cancellationToken));
    }

    private static ServiceResult<ConsumedSimulationJoinTicketResponse>?
        ValidateConsumeRequest(ConsumeSimulationJoinTicketRequest request)
    {
        if (request.TicketId == Guid.Empty
            || request.ClientNonce is not { Length: RealtimeJoinProof.NonceSize }
            || request.Proof is not { Length: RealtimeJoinProof.ProofSize }
            || request.ProtocolVersion is < 1 or > ushort.MaxValue)
        {
            return ServiceResult<ConsumedSimulationJoinTicketResponse>.BadRequest(
                "invalid_ticket",
                "A join ticket id, a client nonce, a proof, and the protocol version are required.");
        }

        if (!Identifiers.IsServiceIdentifier(request.WorkerId)
            || !Identifiers.IsServiceIdentifier(request.RuntimeId)
            || !Identifiers.IsServiceIdentifier(request.ShardId))
        {
            return ServiceResult<ConsumedSimulationJoinTicketResponse>.BadRequest(
                "invalid_simulation_target",
                "Worker, runtime, and shard ids are required.");
        }

        return null;
    }

    private static ServiceResult<ConsumedSimulationJoinTicketResponse> InvalidTicket()
    {
        return ServiceResult<ConsumedSimulationJoinTicketResponse>.Unauthorized(
            "invalid_ticket",
            "Join ticket is invalid or expired.");
    }

    private sealed record SimulationJoinTicketRow(
        Guid TicketId,
        Guid AccountId,
        Guid? AccountSessionId,
        Guid CharacterId,
        string CharacterName,
        string ShardId,
        string WorldId,
        string WorkerId,
        string WorkerRuntimeId,
        Guid? TargetSimulationSessionId,
        bool LoginPastItsEnd,
        byte[] TransportKey);

    private sealed record WorkerVersionsRow(
        int ProtocolVersion,
        string SimulationRevision,
        string WorldId,
        string CollisionRevision,
        int? CompatibleProtocolVersion);

    private sealed record SimulationTicketOwnerRow(
        Guid AccountId,
        Guid CharacterId,
        string ShardId,
        int? ProtocolVersion,
        byte[]? TransportKey);

    private sealed record ActiveSimulationSessionRow(
        Guid Id,
        Guid CharacterId,
        Guid? AccountSessionId,
        string ShardId,
        string SimulationWorkerId,
        string WorkerRuntimeId,
        DateTime ExpiresAt,
        long Generation,
        long LeaseEpoch,
        bool IsLive);

    private sealed record PlacementRow(
        string ShardId,
        string ShardDisplayName,
        string WorldId,
        string FleetId,
        string FleetDisplayName,
        string RegionCode,
        string RuleSet,
        string WorkerId,
        string RuntimeId,
        string Host,
        int UdpPort,
        int Capacity,
        int ActivePlayers,
        int ProtocolVersion,
        string SimulationRevision,
        string CollisionRevision,
        string ItemCatalogRevision,
        string QuestCatalogRevision,
        string AbilityCatalogRevision,
        int? CompatibleProtocolVersion)
    {
        public ShardResponse ToShardResponse()
        {
            return new ShardResponse(
                ShardId,
                ShardDisplayName,
                WorldId,
                FleetId,
                FleetDisplayName,
                RegionCode,
                RuleSet,
                true,
                ActivePlayers,
                Capacity);
        }

        public SimulationEndpointResponse ToEndpointResponse(int wireVersion)
        {
            return new SimulationEndpointResponse(
                WorkerId,
                RuntimeId,
                Host,
                UdpPort,
                wireVersion,
                SimulationRevision,
                CollisionRevision);
        }
    }
}
