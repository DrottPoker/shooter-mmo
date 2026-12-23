using Dapper;
using Mmorpg.GameService.Placement.Contracts;
using Mmorpg.GameService.Platform.Database;

namespace Mmorpg.GameService.Placement;

internal sealed class SimulationPresence : ISimulationPresence
{
    public Task<Guid?> FindActiveCharacterAsync(
        PostgresTransactionScope scope,
        IReadOnlyCollection<Guid> characterIds,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(scope);
        ArgumentNullException.ThrowIfNull(characterIds);

        return scope.Connection.QuerySingleOrDefaultAsync<Guid?>(
            new CommandDefinition(
                $"""
                select simulation_session.character_id
                from character_simulation_sessions simulation_session
                where simulation_session.character_id = any(@CharacterIds)
                  and {SimulationSessionLeaseSql.IsLive("simulation_session")}
                order by simulation_session.character_id
                limit 1;
                """,
                new { CharacterIds = characterIds.ToArray() },
                scope.Transaction,
                cancellationToken: cancellationToken));
    }
}
