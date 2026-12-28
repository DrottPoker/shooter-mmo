namespace Mmorpg.GameService.Placement.Contracts;

// Read-only SQL fragments over Placement tables for other modules' statements. Each
// argument is a trusted SQL expression from the caller's own statement, never a user
// value. The fragments use their own aliases so they never collide with the caller's.
public static class PlacementSql
{
    public static string ShardExists(string shardIdExpression)
    {
        return $"""
            exists (
                select 1
                from shards placement_sql_shard
                where placement_sql_shard.id = {shardIdExpression})
            """;
    }

    // True while the character has a live simulation session.
    public static string HasActiveSimulationSession(string characterIdExpression)
    {
        return $"""
            exists (
                select 1
                from character_simulation_sessions placement_sql_session
                where placement_sql_session.character_id = {characterIdExpression}
                  and {SimulationSessionLeaseSql.IsLive("placement_sql_session")})
            """;
    }

    // A derived table of the sessions that the worker simulates on this lease and whose account
    // session goes on: their id and character. The caller read the epoch from the live lease.
    public static string SessionsOfWorker(string workerIdExpression, string sessionLeaseEpochExpression)
    {
        return $"""
            (select placement_sql_session.id, placement_sql_session.character_id
             from character_simulation_sessions placement_sql_session
             where placement_sql_session.simulation_worker_id = {workerIdExpression}
               and placement_sql_session.session_lease_epoch = {sessionLeaseEpochExpression}
               and placement_sql_session.released_at is null
               and placement_sql_session.account_session_ended_at is null)
            """;
    }
}
