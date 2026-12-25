using Dapper;
using Mmorpg.GameService.Characters.Contracts;
using Mmorpg.GameService.Platform.Database;

namespace Mmorpg.GameService.Placement.Integration;

// A session belongs to a play, but one that is over by the clock stays until somebody releases it,
// and only then has its last state been saved. A place that was kept for a character that never came
// holds nobody once its time is out.
internal sealed class CharacterPresence : ICharacterPresence
{
    public Task<bool> IsInPlayAsync(
        PostgresTransactionScope scope,
        Guid characterId,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(scope);
        return scope.Connection.ExecuteScalarAsync<bool>(new CommandDefinition(
            """
            select exists (
                    select 1 from simulation_plays
                    where character_id = @CharacterId
                      and ended_at is null
                      and (reserved_until is null or reserved_until > now()))
                or exists (
                    select 1 from character_simulation_sessions
                    where character_id = @CharacterId and released_at is null);
            """,
            new { CharacterId = characterId },
            scope.Transaction,
            cancellationToken: cancellationToken));
    }
}
