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
    SimulationAccounts simulationAccounts,
    SimulationPlaySignal playSignal,
    ICharacterLocks characterLocks,
    ISimulationCharacterStateProvider characterStateProvider,
    ICharacterAppearances characterAppearances,
    ICharacterAbilityBars characterAbilityBars,
    ICharacterActionBars characterActionBars,
    ICharacterSimulationStates characterSimulationStates,
    ICharacterProgression characterProgression)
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
                           + coalesce(reservation_usage.reserved_places, 0)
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
            left join lateral (
                select count(*)::integer as reserved_places
                from simulation_plays reserved_play
                where reserved_play.reserved_worker_id = worker.id
                  and reserved_play.reserved_runtime_id = worker.runtime_id
                  and reserved_play.reserved_until > now()
                  and reserved_play.ended_at is null
            ) reservation_usage on true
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

        var activeSession = await AccountSimulationSession.LockLiveAsync(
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

        // A play begins once. The ticket of a reconnect whose play ended meanwhile is refused, and
        // the player's next join opens a new one.
        if (!isReconnect
            && joinTicket.PlayId is { } playId
            && !await StartPlayAsync(connection, transaction, playId, cancellationToken))
        {
            await transaction.RollbackAsync(cancellationToken);
            return (InvalidTicket(), null);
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

        await transaction.CommitAsync(cancellationToken);
        playSignal.Raise();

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
                   ticket.play_id as "PlayId",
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

    // False when the play has begun before, or has ended.
    private static async Task<bool> StartPlayAsync(
        NpgsqlConnection connection,
        NpgsqlTransaction transaction,
        Guid playId,
        CancellationToken cancellationToken)
    {
        return await connection.ExecuteAsync(new CommandDefinition(
            """
            update simulation_plays
            set started_at = clock_timestamp(),
                unreported = true,
                revision = nextval('simulation_play_revisions')
            where id = @PlayId
              and started_at is null
              and ended_at is null;
            """,
            new { PlayId = playId },
            transaction,
            cancellationToken: cancellationToken)) == 1;
    }

    // expires_at only reports when the worker's lease would end if nothing renewed it.
    private static async Task<AccountSimulationSession?> CreateSimulationSessionAsync(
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
                expires_at,
                play_id)
            select @Id,
                   @SessionTokenHash,
                   @AccountId,
                   @AccountSessionId,
                   @CharacterId,
                   @ShardId,
                   worker.id,
                   worker.runtime_id,
                   worker.session_lease_epoch,
                   worker.session_lease_expires_at,
                   @PlayId
            from simulation_workers worker
            where worker.id = @WorkerId
              and worker.runtime_id = @WorkerRuntimeId
              and worker.session_lease_expires_at > clock_timestamp()
            returning id as "Id",
                      character_id as "CharacterId",
                      account_session_id as "AccountSessionId",
                      play_id as "PlayId",
                      shard_id as "ShardId",
                      simulation_worker_id as "SimulationWorkerId",
                      worker_runtime_id as "WorkerRuntimeId",
                      expires_at as "ExpiresAt",
                      session_generation as "Generation",
                      session_lease_epoch as "LeaseEpoch",
                      true as "IsLive";
            """;

        return await connection.QuerySingleOrDefaultAsync<AccountSimulationSession>(new CommandDefinition(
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
                ticket.WorkerRuntimeId,
                ticket.PlayId
            },
            transaction,
            cancellationToken: cancellationToken));
    }

    private static async Task<AccountSimulationSession?> RefreshSimulationSessionAsync(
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
                      simulation_session.play_id as "PlayId",
                      simulation_session.shard_id as "ShardId",
                      simulation_session.simulation_worker_id as "SimulationWorkerId",
                      simulation_session.worker_runtime_id as "WorkerRuntimeId",
                      simulation_session.expires_at as "ExpiresAt",
                      simulation_session.session_generation as "Generation",
                      simulation_session.session_lease_epoch as "LeaseEpoch",
                      true as "IsLive";
            """;

        return await connection.QuerySingleOrDefaultAsync<AccountSimulationSession>(new CommandDefinition(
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
        // Null in a ticket that GameService from before the plays issued. A trigger gives its
        // session a play.
        Guid? PlayId,
        byte[] TransportKey);

    private sealed record SimulationTicketOwnerRow(
        Guid AccountId,
        Guid CharacterId,
        string ShardId,
        int? ProtocolVersion,
        byte[]? TransportKey);
}
