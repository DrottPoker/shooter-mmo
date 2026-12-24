using Dapper;
using Mmorpg.GameService.Accounts.Contracts;
using Mmorpg.GameService.Characters.Contracts;
using Mmorpg.GameService.Placement.Contracts;
using Mmorpg.GameService.Platform.Database;
using Mmorpg.GameService.Platform.Http;
using Mmorpg.GameService.Platform.Security;
using Mmorpg.Server.Common.Identity;
using Npgsql;

namespace Mmorpg.GameService.Placement;

internal sealed class SimulationSessionService(
    NpgsqlDataSource dataSource,
    PlacementModuleOptions options,
    ISimulationCharacterStateProvider characterStateProvider,
    ICharacterSimulationStates simulationStates,
    SimulationPlaySignal playSignal,
    PlacementMetrics metrics)
{
    // Releases the exact session generation, idempotently. A final state is saved in the same
    // transaction, but only when this release ended the session, so a repeated release or the
    // release of a session that something else ended never writes.
    public async Task<ServiceResult<SimulationSessionLeaseResponse>> ReleaseAsync(
        Guid simulationSessionId,
        string workerId,
        SimulationSessionReleaseRequest request,
        CancellationToken cancellationToken)
    {
        var validationError = ValidateRequest(simulationSessionId, workerId, request.Credentials);
        if (validationError is not null)
        {
            return validationError;
        }

        if (request.FinalState is not null
            && SimulationCharacterStateRules.Validate(request.FinalState, "The final character state") is { } stateError)
        {
            return SimulationCharacterStateRules.Invalid<SimulationSessionLeaseResponse>(stateError);
        }

        var sessionTokenHash = TokenGenerator.HashToken(request.SessionToken!.Trim());
        var workerRuntimeId = request.WorkerRuntimeId!.Trim();
        if (request.FinalState is not null)
        {
            return await ReleaseWithFinalStateAsync(
                simulationSessionId,
                workerId.Trim(),
                workerRuntimeId,
                sessionTokenHash,
                request.FinalState,
                cancellationToken);
        }

        const string sql = """
            update character_simulation_sessions
            set released_at = coalesce(released_at, now())
            where id = @SimulationSessionId
              and simulation_worker_id = @WorkerId
              and worker_runtime_id = @WorkerRuntimeId
              and session_token_hash = @SessionTokenHash
            returning id as "SimulationSessionId",
                      character_id as "CharacterId",
                      shard_id as "ShardId",
                      simulation_worker_id as "WorkerId",
                      worker_runtime_id as "WorkerRuntimeId",
                      expires_at as "ExpiresAt",
                      account_id as "AccountId";
            """;

        await using var connection = await dataSource.OpenConnectionAsync(cancellationToken);
        SessionLeaseRow? released;
        await using (var transaction = await connection.BeginTransactionAsync(cancellationToken))
        {
            released = await connection.QuerySingleOrDefaultAsync<SessionLeaseRow>(
                new CommandDefinition(
                    sql,
                    new
                    {
                        SimulationSessionId = simulationSessionId,
                        WorkerId = workerId.Trim(),
                        WorkerRuntimeId = workerRuntimeId,
                        SessionTokenHash = sessionTokenHash
                    },
                    transaction,
                    cancellationToken: cancellationToken));
            await transaction.CommitAsync(cancellationToken);
        }

        if (released is not null)
        {
            playSignal.Raise();
        }

        return await ReleasedResponseAsync(connection, released, finalStateSaved: false, cancellationToken);
    }

    // Releases the sessions of workers whose lease ended, so their plays end also when neither the
    // worker nor its players come back. Returns how many. A worker or a session that something
    // else holds waits for the next round. The worker row is locked before the statement that
    // decides, so a lease that was just renewed counts.
    public async Task<int> ReleaseExpiredAsync(CancellationToken cancellationToken)
    {
        await using var connection = await dataSource.OpenConnectionAsync(cancellationToken);
        await using var transaction = await connection.BeginTransactionAsync(cancellationToken);
        var workerIds = (await connection.QueryAsync<string>(new CommandDefinition(
            $"""
            select worker.id
            from simulation_workers worker
            where exists (
                select 1
                from character_simulation_sessions simulation_session
                where simulation_session.simulation_worker_id = worker.id
                  and simulation_session.released_at is null
                  and not {SimulationSessionLeaseSql.IsLive("simulation_session")})
            order by worker.id
            for no key update of worker skip locked;
            """,
            transaction: transaction,
            cancellationToken: cancellationToken))).ToArray();
        if (workerIds.Length == 0)
        {
            return 0;
        }

        var released = await connection.ExecuteAsync(new CommandDefinition(
            $"""
            with expired as materialized (
                select simulation_session.id
                from character_simulation_sessions simulation_session
                where simulation_session.simulation_worker_id = any(@WorkerIds)
                  and simulation_session.released_at is null
                  and not {SimulationSessionLeaseSql.IsLive("simulation_session")}
                order by simulation_session.id
                for no key update of simulation_session skip locked
            )
            update character_simulation_sessions simulation_session
            set released_at = greatest(now(), simulation_session.created_at)
            from expired
            where simulation_session.id = expired.id;
            """,
            new { WorkerIds = workerIds },
            transaction,
            cancellationToken: cancellationToken));
        await transaction.CommitAsync(cancellationToken);
        return released;
    }

    // How many sessions nothing released although they ended, on a worker runtime that still
    // answers: their lease ran out, or the worker's lists have missed them for longer than two
    // comparisons take. The heartbeat and the comparison release both, so each one is a session
    // that they failed to let go of. Sessions of a worker that stopped answering are not counted;
    // their worker's absence says why.
    public async Task<int> CountExpiredUnreleasedAsync(CancellationToken cancellationToken)
    {
        await using var connection = await dataSource.OpenConnectionAsync(cancellationToken);
        return await connection.ExecuteScalarAsync<int>(new CommandDefinition(
            $"""
            select count(*)::integer
            from character_simulation_sessions simulation_session
            join simulation_workers worker
              on worker.id = simulation_session.simulation_worker_id
             and worker.runtime_id = simulation_session.worker_runtime_id
            where simulation_session.released_at is null
              and (simulation_session.missing_since < now() - interval '3 minutes'
                   or not {SimulationSessionLeaseSql.IsLive("simulation_session")})
              and worker.is_online
              and worker.last_heartbeat_at + make_interval(secs => @HeartbeatTimeoutSeconds) > now();
            """,
            new { HeartbeatTimeoutSeconds = (int)options.WorkerHeartbeatTimeout.TotalSeconds },
            cancellationToken: cancellationToken));
    }

    // Saves the character states of a worker runtime's sessions in one batch. A state is saved
    // only for a session that is its character's active, unreleased session on that worker and
    // runtime, and only when it is newer than the stored state of the same session; any other
    // entry is skipped, so a late checkpoint never overwrites a newer state and a released
    // session never writes.
    public async Task<ServiceResult<SimulationCharacterCheckpointResponse>> CheckpointAsync(
        string workerId,
        SimulationCharacterCheckpointRequest request,
        CancellationToken cancellationToken)
    {
        if (!Identifiers.IsServiceIdentifier(workerId) || !Identifiers.IsServiceIdentifier(request.RuntimeId))
        {
            return ServiceResult<SimulationCharacterCheckpointResponse>.BadRequest(
                "invalid_simulation_worker_identity",
                "Simulation worker id and runtime id are required.");
        }

        var entries = request.States;
        if (entries is null || entries.Length is 0 or > SimulationCharacterStateRules.MaximumCheckpointStates)
        {
            return ServiceResult<SimulationCharacterCheckpointResponse>.BadRequest(
                SimulationCharacterStateRules.InvalidCheckpointCode,
                $"A checkpoint names 1 to {SimulationCharacterStateRules.MaximumCheckpointStates} character states.");
        }

        var sessionIds = new HashSet<Guid>();
        for (var index = 0; index < entries.Length; index++)
        {
            var entry = entries[index];
            if (entry is null || entry.SimulationSessionId == Guid.Empty)
            {
                return ServiceResult<SimulationCharacterCheckpointResponse>.BadRequest(
                    SimulationCharacterStateRules.InvalidCheckpointCode,
                    $"Character state {index + 1} of the checkpoint names no simulation session.");
            }

            if (!sessionIds.Add(entry.SimulationSessionId))
            {
                return ServiceResult<SimulationCharacterCheckpointResponse>.BadRequest(
                    SimulationCharacterStateRules.InvalidCheckpointCode,
                    $"The checkpoint names simulation session {entry.SimulationSessionId} more than once.");
            }

            if (SimulationCharacterStateRules.Validate(entry.State, $"Character state {index + 1} of the checkpoint") is { } stateError)
            {
                return SimulationCharacterStateRules.Invalid<SimulationCharacterCheckpointResponse>(stateError);
            }
        }

        var trimmedWorkerId = workerId.Trim();
        var runtimeId = request.RuntimeId.Trim();
        var entriesBySession = entries.ToDictionary(entry => entry.SimulationSessionId);
        await using var connection = await dataSource.OpenConnectionAsync(cancellationToken);

        // The free players are saved together. Then the checkpoint waits for one that something
        // else holds and tries the rest together again, so it never holds a player while it waits
        // for another one. Every state is tried, because the worker counts the states of an
        // answered checkpoint as confirmed. The characters are locked before their sessions, as
        // the lock order requires, so the sessions are read without a lock first.
        var remaining = sessionIds;
        var written = 0;
        var saved = 0;
        while (remaining.Count > 0)
        {
            var active = (await connection.QueryAsync<ActiveSessionRow>(new CommandDefinition(
                CheckpointSessionsSql + ";",
                CheckpointSessions(trimmedWorkerId, runtimeId, remaining),
                cancellationToken: cancellationToken))).ToArray();
            if (active.Length == 0)
            {
                break;
            }

            var free = await SaveCheckpointAsync(connection, trimmedWorkerId, runtimeId, active, entriesBySession, waits: false, cancellationToken);
            written += free.Written.Count;
            saved += free.Saved;
            var held = active.Where(session => !free.Written.Contains(session.SimulationSessionId)).ToArray();
            if (held.Length == 0)
            {
                break;
            }

            var waited = await SaveCheckpointAsync(connection, trimmedWorkerId, runtimeId, held[..1], entriesBySession, waits: true, cancellationToken);
            written += waited.Written.Count;
            saved += waited.Saved;
            remaining = held[1..].Select(session => session.SimulationSessionId).ToHashSet();
        }

        metrics.RecordCharacterStates(
            PlacementMetrics.CheckpointSource,
            PlacementMetrics.SessionNotActiveOutcome,
            entries.Length - written);
        return ServiceResult<SimulationCharacterCheckpointResponse>.Ok(
            new SimulationCharacterCheckpointResponse(saved, entries.Length - saved));
    }

    private const string CheckpointSessionsSql = """
        select simulation_session.id as "SimulationSessionId",
               simulation_session.character_id as "CharacterId",
               shard.world_id as "WorldId",
               worker.collision_revision as "CollisionRevision"
        from character_simulation_sessions simulation_session
        join shards shard on shard.id = simulation_session.shard_id
        join simulation_workers worker
          on worker.id = simulation_session.simulation_worker_id
         and worker.runtime_id = simulation_session.worker_runtime_id
        where simulation_session.id = any(@SimulationSessionIds)
          and simulation_session.simulation_worker_id = @WorkerId
          and simulation_session.worker_runtime_id = @WorkerRuntimeId
          and simulation_session.released_at is null
          and worker.session_lease_epoch = simulation_session.session_lease_epoch
          and worker.session_lease_expires_at > now()
          and shard.world_id is not null
          and worker.collision_revision is not null
        """;

    private static object CheckpointSessions(string workerId, string runtimeId, IEnumerable<Guid> simulationSessionIds)
    {
        return new
        {
            SimulationSessionIds = simulationSessionIds.ToArray(),
            WorkerId = workerId,
            WorkerRuntimeId = runtimeId
        };
    }

    // Saves the states of the candidates in one transaction and counts them once it committed.
    // Returns the sessions it locked and how many of their states were newer. Without waits it
    // leaves out every candidate whose character or session something else holds. With waits it
    // takes one candidate.
    private async Task<(HashSet<Guid> Written, int Saved)> SaveCheckpointAsync(
        NpgsqlConnection connection,
        string workerId,
        string runtimeId,
        IReadOnlyCollection<ActiveSessionRow> candidates,
        Dictionary<Guid, SimulationCharacterCheckpointEntry> entriesBySession,
        bool waits,
        CancellationToken cancellationToken)
    {
        await using var transaction = await connection.BeginTransactionAsync(cancellationToken);
        var scope = new PostgresTransactionScope(connection, transaction);
        var characterIds = candidates.Select(candidate => candidate.CharacterId).ToArray();
        var available = candidates;
        if (waits)
        {
            await simulationStates.LockForSaveAsync(scope, characterIds, cancellationToken);
        }
        else
        {
            var lockedCharacters = await simulationStates.LockAvailableForSaveAsync(scope, characterIds, cancellationToken);
            available = candidates.Where(candidate => lockedCharacters.Contains(candidate.CharacterId)).ToArray();
        }

        var activeSessions = (await connection.QueryAsync<ActiveSessionRow>(new CommandDefinition(
            CheckpointSessionsSql + "\nfor share of simulation_session" + (waits ? ";" : " skip locked;"),
            CheckpointSessions(workerId, runtimeId, available.Select(candidate => candidate.SimulationSessionId)),
            transaction,
            cancellationToken: cancellationToken))).ToArray();
        var saved = await simulationStates.SaveManyAsync(
            scope,
            activeSessions
                .Select(session => session.ToWrite(entriesBySession[session.SimulationSessionId].State))
                .ToArray(),
            cancellationToken);
        await transaction.CommitAsync(cancellationToken);
        metrics.RecordCharacterStates(PlacementMetrics.CheckpointSource, PlacementMetrics.SavedOutcome, saved.Count);
        metrics.RecordCharacterStates(
            PlacementMetrics.CheckpointSource,
            PlacementMetrics.NotNewerOutcome,
            activeSessions.Length - saved.Count);
        return (activeSessions.Select(session => session.SimulationSessionId).ToHashSet(), saved.Count);
    }

    private async Task<ServiceResult<SimulationSessionLeaseResponse>> ReleaseWithFinalStateAsync(
        Guid simulationSessionId,
        string workerId,
        string workerRuntimeId,
        string sessionTokenHash,
        SimulationCharacterStateRequest finalState,
        CancellationToken cancellationToken)
    {
        var parameters = new
        {
            SimulationSessionId = simulationSessionId,
            WorkerId = workerId,
            WorkerRuntimeId = workerRuntimeId,
            SessionTokenHash = sessionTokenHash
        };
        await using var connection = await dataSource.OpenConnectionAsync(cancellationToken);
        SessionLeaseRow? released;
        var finalStateSaved = false;
        await using (var transaction = await connection.BeginTransactionAsync(cancellationToken))
        {
            var scope = new PostgresTransactionScope(connection, transaction);

            // The character is locked before its session, as the lock order requires.
            var characterId = await connection.QuerySingleOrDefaultAsync<Guid?>(new CommandDefinition(
                """
                select character_id
                from character_simulation_sessions
                where id = @SimulationSessionId
                  and simulation_worker_id = @WorkerId
                  and worker_runtime_id = @WorkerRuntimeId
                  and session_token_hash = @SessionTokenHash;
                """,
                parameters,
                transaction,
                cancellationToken: cancellationToken));
            if (characterId is null)
            {
                await transaction.RollbackAsync(cancellationToken);
                return await ReleasedResponseAsync(connection, null, finalStateSaved: false, cancellationToken);
            }

            await simulationStates.LockForSaveAsync(scope, [characterId.Value], cancellationToken);
            var row = await connection.QuerySingleOrDefaultAsync<ReleasedSessionRow>(new CommandDefinition(
                """
                update character_simulation_sessions simulation_session
                set released_at = coalesce(simulation_session.released_at, now())
                from (
                    select id, released_at
                    from character_simulation_sessions
                    where id = @SimulationSessionId
                      and simulation_worker_id = @WorkerId
                      and worker_runtime_id = @WorkerRuntimeId
                      and session_token_hash = @SessionTokenHash
                    for no key update
                ) previous
                where simulation_session.id = previous.id
                returning simulation_session.id as "SimulationSessionId",
                          simulation_session.account_id as "AccountId",
                          simulation_session.character_id as "CharacterId",
                          simulation_session.shard_id as "ShardId",
                          simulation_session.simulation_worker_id as "WorkerId",
                          simulation_session.worker_runtime_id as "WorkerRuntimeId",
                          simulation_session.expires_at as "ExpiresAt",
                          previous.released_at is null as "EndedByThisRelease",
                          (select shard.world_id
                           from shards shard
                           where shard.id = simulation_session.shard_id) as "WorldId",
                          (select worker.collision_revision
                           from simulation_workers worker
                           where worker.id = simulation_session.simulation_worker_id
                             and worker.runtime_id = simulation_session.worker_runtime_id) as "CollisionRevision";
                """,
                parameters,
                transaction,
                cancellationToken: cancellationToken));
            released = row?.Lease;
            var finalStateOutcome = PlacementMetrics.AlreadyReleasedOutcome;
            if (row is { EndedByThisRelease: true, WorldId: not null, CollisionRevision: not null })
            {
                var saved = await simulationStates.SaveManyAsync(
                    scope,
                    [row.ToWrite(finalState)],
                    cancellationToken);
                finalStateSaved = saved.Contains(row.CharacterId);
                finalStateOutcome = finalStateSaved ? PlacementMetrics.SavedOutcome : PlacementMetrics.NotNewerOutcome;
            }
            else if (row is { EndedByThisRelease: true })
            {
                finalStateOutcome = PlacementMetrics.SessionNotActiveOutcome;
            }

            await transaction.CommitAsync(cancellationToken);
            if (row is { EndedByThisRelease: true })
            {
                playSignal.Raise();
            }

            if (row is not null)
            {
                metrics.RecordCharacterStates(PlacementMetrics.ReleaseSource, finalStateOutcome, 1);
            }
        }

        return await ReleasedResponseAsync(connection, released, finalStateSaved, cancellationToken);
    }

    // The carry state is read after the release committed, as for a release without a state.
    private async Task<ServiceResult<SimulationSessionLeaseResponse>> ReleasedResponseAsync(
        NpgsqlConnection connection,
        SessionLeaseRow? released,
        bool finalStateSaved,
        CancellationToken cancellationToken)
    {
        var carryState = released is null
            ? null
            : await characterStateProvider.GetAsync(
                connection,
                released.CharacterId,
                cancellationToken);

        return released is null || carryState is null
            ? ServiceResult<SimulationSessionLeaseResponse>.Unauthorized(
                "invalid_simulation_session",
                "Simulation session credentials are invalid.")
            : ServiceResult<SimulationSessionLeaseResponse>.Ok(
                released.ToResponse(carryState, released: true) with
                {
                    FinalStateSaved = finalStateSaved
                });
    }

    private static CharacterSimulationStateWrite Write(
        Guid characterId,
        Guid simulationSessionId,
        string worldId,
        string collisionRevision,
        SimulationCharacterStateRequest state)
    {
        return new CharacterSimulationStateWrite(
            characterId,
            simulationSessionId,
            state.Sequence,
            new CharacterSimulationState(
                worldId,
                collisionRevision,
                state.PositionX,
                state.PositionY,
                state.PositionZ,
                state.YawDegrees,
                state.Health,
                state.Mana));
    }

    private static ServiceResult<SimulationSessionLeaseResponse>? ValidateRequest(
        Guid simulationSessionId,
        string workerId,
        SimulationSessionCredentialRequest request)
    {
        if (simulationSessionId == Guid.Empty)
        {
            return ServiceResult<SimulationSessionLeaseResponse>.BadRequest(
                "invalid_simulation_session_id",
                "Simulation session id is required.");
        }

        if (!Identifiers.IsServiceIdentifier(workerId) || !Identifiers.IsServiceIdentifier(request.WorkerRuntimeId))
        {
            return ServiceResult<SimulationSessionLeaseResponse>.BadRequest(
                "invalid_simulation_worker_identity",
                "Simulation worker id and runtime id are required.");
        }

        if (string.IsNullOrWhiteSpace(request.SessionToken))
        {
            return ServiceResult<SimulationSessionLeaseResponse>.BadRequest(
                "invalid_simulation_session_token",
                "Simulation session token is required.");
        }

        return null;
    }

    private sealed record SessionLeaseRow(
        Guid SimulationSessionId,
        Guid CharacterId,
        string ShardId,
        string WorkerId,
        string WorkerRuntimeId,
        DateTime ExpiresAt,
        Guid AccountId)
    {
        public SimulationSessionLeaseResponse ToResponse(
            SimulationCharacterItemState carryState,
            bool released)
        {
            return new SimulationSessionLeaseResponse(
                SimulationSessionId,
                CharacterId,
                ShardId,
                WorkerId,
                WorkerRuntimeId,
                ExpiresAt,
                carryState.ItemStateRevision,
                carryState.CarriedWeight,
                carryState.CarryCapacity,
                released)
            {
                Equipment = carryState.Equipment
            };
        }
    }

    // A released session, whether this release ended it, and the World and collision revision
    // its worker runtime simulated.
    private sealed record ReleasedSessionRow(
        Guid SimulationSessionId,
        Guid AccountId,
        Guid CharacterId,
        string ShardId,
        string WorkerId,
        string WorkerRuntimeId,
        DateTime ExpiresAt,
        bool EndedByThisRelease,
        string? WorldId,
        string? CollisionRevision)
    {
        public SessionLeaseRow Lease => new(
            SimulationSessionId,
            CharacterId,
            ShardId,
            WorkerId,
            WorkerRuntimeId,
            ExpiresAt,
            AccountId);

        public CharacterSimulationStateWrite ToWrite(SimulationCharacterStateRequest state)
        {
            return Write(CharacterId, SimulationSessionId, WorldId!, CollisionRevision!, state);
        }
    }

    // An active session of the checkpointing worker runtime with the World and collision
    // revision it simulates.
    private sealed record ActiveSessionRow(
        Guid SimulationSessionId,
        Guid CharacterId,
        string WorldId,
        string CollisionRevision)
    {
        public CharacterSimulationStateWrite ToWrite(SimulationCharacterStateRequest state)
        {
            return Write(CharacterId, SimulationSessionId, WorldId, CollisionRevision, state);
        }
    }
}
