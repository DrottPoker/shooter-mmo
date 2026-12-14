using Dapper;
using Mmorpg.GameService.Characters.Contracts;
using Mmorpg.GameService.Placement.Contracts;
using Mmorpg.GameService.Platform.Database;
using Mmorpg.GameService.Platform.Http;
using Mmorpg.GameService.Platform.Security;
using Npgsql;

namespace Mmorpg.GameService.Placement;

// What storing a bar of a character returned: the stored bar, or why Characters refused it.
internal readonly record struct StoredCharacterBar<TBar>(TBar? Bar, string? ErrorCode, string? ErrorMessage)
    where TBar : class;

// Stores a whole bar of the character of a live simulation session for the worker that holds the
// session, which checked every slot against its catalogs. The ability bar and the action bar share
// it. It locks the character before the session, as a change of the look does, and checks the
// session's token under both locks, so a reconnect that rotates the token either commits first and
// refuses the change, or waits for it and loads the changed bar.
internal static class SimulationCharacterBarChange
{
    public delegate Task<StoredCharacterBar<TBar>> SaveBar<TBar>(
        PostgresTransactionScope scope,
        Guid characterId,
        CancellationToken cancellationToken)
        where TBar : class;

    public static async Task<ServiceResult<TBar>> ChangeAsync<TBar>(
        NpgsqlDataSource dataSource,
        ICharacterLocks characterLocks,
        Guid simulationSessionId,
        string workerId,
        string? workerRuntimeId,
        string? sessionToken,
        SaveBar<TBar> save,
        CancellationToken cancellationToken)
        where TBar : class
    {
        ArgumentNullException.ThrowIfNull(save);
        if (simulationSessionId == Guid.Empty
            || string.IsNullOrWhiteSpace(workerId)
            || string.IsNullOrWhiteSpace(workerRuntimeId)
            || string.IsNullOrWhiteSpace(sessionToken))
        {
            return ServiceResult<TBar>.BadRequest(
                "invalid_simulation_session_request",
                "Simulation session id, worker id, worker runtime id, and session token are required.");
        }

        await using var connection = await dataSource.OpenConnectionAsync(cancellationToken);
        await using var transaction = await connection.BeginTransactionAsync(cancellationToken);
        var scope = new PostgresTransactionScope(connection, transaction);
        var characterId = await connection.QuerySingleOrDefaultAsync<Guid?>(new CommandDefinition(
            """
            select character_id
            from character_simulation_sessions
            where id = @SimulationSessionId;
            """,
            new { SimulationSessionId = simulationSessionId },
            transaction,
            cancellationToken: cancellationToken));
        var session = characterId is null
            || await characterLocks.LockActiveForItemMutationAsync(scope, characterId.Value, cancellationToken) is null
                ? null
                : await LockLiveSessionAsync(
                    scope,
                    simulationSessionId,
                    characterId.Value,
                    workerId,
                    workerRuntimeId,
                    sessionToken,
                    cancellationToken);
        if (session is null)
        {
            await transaction.RollbackAsync(cancellationToken);
            return ServiceResult<TBar>.Unauthorized(
                "invalid_simulation_session",
                "Simulation session is invalid, released, expired, or owned by another worker runtime.");
        }

        // A change of a bar is what a client asks for, so none runs once the account session
        // ended, even while the character's body stays in the world.
        if (session.AccountSessionEnd is { } end)
        {
            await transaction.RollbackAsync(cancellationToken);
            return ServiceResult<TBar>.Unauthorized(
                SimulationAccountSessionEndCodes.Of(end),
                SimulationAccountSessionEndCodes.MessageOf(end));
        }

        var stored = await save(scope, characterId!.Value, cancellationToken);
        if (stored.Bar is null)
        {
            await transaction.RollbackAsync(cancellationToken);
            return ServiceResult<TBar>.BadRequest(stored.ErrorCode!, stored.ErrorMessage!);
        }

        await transaction.CommitAsync(cancellationToken);
        return ServiceResult<TBar>.Ok(stored.Bar);
    }

    // Locks the session FOR UPDATE when it is live, still the character's, and held by this
    // worker runtime with this session token, and returns how its account session ended, if it
    // did; null when no such session exists.
    private static async Task<LockedSessionRow?> LockLiveSessionAsync(
        PostgresTransactionScope scope,
        Guid simulationSessionId,
        Guid characterId,
        string workerId,
        string workerRuntimeId,
        string sessionToken,
        CancellationToken cancellationToken)
    {
        return await scope.Connection.QuerySingleOrDefaultAsync<LockedSessionRow>(new CommandDefinition(
            $"""
            select simulation_session.id as "Id",
                   {SimulationAccountSessionEndSql.Of("simulation_session")} as "AccountSessionEnd"
            from character_simulation_sessions simulation_session
            where simulation_session.id = @SimulationSessionId
              and simulation_session.character_id = @CharacterId
              and simulation_session.simulation_worker_id = @WorkerId
              and simulation_session.worker_runtime_id = @WorkerRuntimeId
              and simulation_session.session_token_hash = @SessionTokenHash
              and simulation_session.released_at is null
              and simulation_session.expires_at > now()
            for update of simulation_session;
            """,
            new
            {
                SimulationSessionId = simulationSessionId,
                CharacterId = characterId,
                WorkerId = workerId.Trim(),
                WorkerRuntimeId = workerRuntimeId.Trim(),
                SessionTokenHash = TokenGenerator.HashToken(sessionToken.Trim())
            },
            scope.Transaction,
            cancellationToken: cancellationToken));
    }

    private sealed record LockedSessionRow(Guid Id, SimulationAccountSessionEnd? AccountSessionEnd);
}
