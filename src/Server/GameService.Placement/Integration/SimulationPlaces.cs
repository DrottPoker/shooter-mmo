using Dapper;
using Mmorpg.GameService.Accounts.Contracts;
using Mmorpg.GameService.Characters.Contracts;
using Npgsql;

namespace Mmorpg.GameService.Placement.Integration;

// Answers the directory from the simulation sessions, the join tickets, and the workers. Every
// lookup of a login uses the account session indexes.
internal sealed class SimulationPlaces(
    NpgsqlDataSource dataSource,
    PlacementModuleOptions options) : IGroupPlaces
{
    // A player in the World, or the body of one who just left it, holds the login of its
    // simulation session while that session is live.
    public async Task<IReadOnlyList<CharacterPlace>> ReadPlacesAsync(
        IReadOnlyCollection<Guid> accountSessionIds,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(accountSessionIds);
        if (accountSessionIds.Count == 0)
        {
            return [];
        }

        await using var connection = await dataSource.OpenConnectionAsync(cancellationToken);
        return (await connection.QueryAsync<CharacterPlace>(new CommandDefinition(
            $"""
            select distinct on (simulation_session.account_session_id)
                   simulation_session.account_session_id as "AccountSessionId",
                   simulation_session.account_id as "AccountId",
                   character.name as "CharacterName",
                   shard.id as "ShardId",
                   shard.display_name as "ShardName"
            from character_simulation_sessions simulation_session
            join {CharactersSql.ActiveCharacters} character on character.id = simulation_session.character_id
            join shards shard on shard.id = simulation_session.shard_id
            where simulation_session.account_session_id = any(@AccountSessionIds)
              and {SimulationSessionLeaseSql.IsLive("simulation_session")}
            order by simulation_session.account_session_id, simulation_session.id;
            """,
            new { AccountSessionIds = accountSessionIds.Distinct().ToArray() },
            cancellationToken: cancellationToken))).ToArray();
    }

    public async Task<IReadOnlySet<Guid>> FindNamedLoginsAsync(
        IReadOnlyCollection<Guid> accountSessionIds,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(accountSessionIds);
        if (accountSessionIds.Count == 0)
        {
            return new HashSet<Guid>();
        }

        await using var connection = await dataSource.OpenConnectionAsync(cancellationToken);
        return (await connection.QueryAsync<Guid>(new CommandDefinition(
            """
            select login.id
            from unnest(@AccountSessionIds::uuid[]) as login(id)
            where exists (
                    select 1
                    from character_simulation_sessions simulation_session
                    where simulation_session.account_session_id = login.id)
               or exists (
                    select 1
                    from simulation_join_tickets ticket
                    where ticket.account_session_id = login.id);
            """,
            new { AccountSessionIds = accountSessionIds.Distinct().ToArray() },
            cancellationToken: cancellationToken))).ToHashSet();
    }

    public async Task<IReadOnlyList<string>> ReadOnlineShardIdsAsync(CancellationToken cancellationToken)
    {
        await using var connection = await dataSource.OpenConnectionAsync(cancellationToken);
        return (await connection.QueryAsync<string>(new CommandDefinition(
            """
            select distinct assignment.shard_id
            from simulation_assignments assignment
            join simulation_workers worker on worker.id = assignment.worker_id
            where assignment.released_at is null
              and worker.is_online
              and worker.last_heartbeat_at + make_interval(secs => @HeartbeatTimeoutSeconds) > now()
            order by assignment.shard_id;
            """,
            new { HeartbeatTimeoutSeconds = options.WorkerHeartbeatTimeout.TotalSeconds },
            cancellationToken: cancellationToken))).ToArray();
    }
}
