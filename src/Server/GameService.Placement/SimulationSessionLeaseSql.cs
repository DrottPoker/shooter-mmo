namespace Mmorpg.GameService.Placement;

// Whether a simulation session is live, as a SQL expression over the session row with the given
// alias. A session has no lease of its own: it lives on the lease of its worker runtime, which one
// row renews for the whole Shard. A lease that expired or was replaced is followed by one of a new
// epoch, so the sessions of the old epoch never come alive again.
internal static class SimulationSessionLeaseSql
{
    public static string IsLive(string sessionAlias)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(sessionAlias);
        return $"""
            ({sessionAlias}.released_at is null
             and exists (
                 select 1
                 from simulation_workers session_lease_worker
                 where session_lease_worker.id = {sessionAlias}.simulation_worker_id
                   and session_lease_worker.session_lease_epoch = {sessionAlias}.session_lease_epoch
                   and session_lease_worker.session_lease_expires_at > now()))
            """;
    }
}
