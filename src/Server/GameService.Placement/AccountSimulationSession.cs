using Dapper;
using Npgsql;

namespace Mmorpg.GameService.Placement;

// The simulation session of an account that nothing released yet.
internal sealed record AccountSimulationSession(
    Guid Id,
    Guid CharacterId,
    Guid? AccountSessionId,
    Guid? PlayId,
    string ShardId,
    string SimulationWorkerId,
    string WorkerRuntimeId,
    DateTime ExpiresAt,
    long Generation,
    long LeaseEpoch,
    bool IsLive)
{
    // Locks the account's live simulation session, and releases one that is not live any more. The
    // worker row is locked before that, which waits for a renewal under way, and the statement
    // after the lock decides, so a session whose lease was just renewed is never released.
    public static async Task<AccountSimulationSession?> LockLiveAsync(
        NpgsqlConnection connection,
        NpgsqlTransaction transaction,
        Guid accountId,
        CancellationToken cancellationToken)
    {
        var session = await connection.QuerySingleOrDefaultAsync<AccountSimulationSession>(
            new CommandDefinition(
                $"""
                select simulation_session.id as "Id",
                       simulation_session.character_id as "CharacterId",
                       simulation_session.account_session_id as "AccountSessionId",
                       simulation_session.play_id as "PlayId",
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
        return released == 0 ? session : null;
    }
}
