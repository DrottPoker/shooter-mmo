using Mmorpg.GameService.Characters.Contracts;
using Mmorpg.GameService.Platform.Http;
using Npgsql;

namespace Mmorpg.GameService.Placement;

// Stores the whole ability bar of the character of a live simulation session for the worker that
// holds the session, which checked every ability on it against its ability catalog, under the
// locks and session checks of SimulationCharacterBarChange.
internal sealed class SimulationAbilityBarService(
    NpgsqlDataSource dataSource,
    ICharacterLocks characterLocks,
    ICharacterAbilityBars characterAbilityBars)
{
    public Task<ServiceResult<SimulationAbilityBar>> ChangeAsync(
        Guid simulationSessionId,
        string workerId,
        SimulationAbilityBarChangeRequest request,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        return SimulationCharacterBarChange.ChangeAsync(
            dataSource,
            characterLocks,
            simulationSessionId,
            workerId,
            request.WorkerRuntimeId,
            request.SessionToken,
            async (scope, characterId, token) =>
            {
                var change = await characterAbilityBars.SaveAsync(scope, characterId, request.Slots ?? [], token);
                return new StoredCharacterBar<SimulationAbilityBar>(
                    change.AbilityBar is null ? null : SimulationAbilityBar.From(change.AbilityBar),
                    change.ErrorCode,
                    change.ErrorMessage);
            },
            cancellationToken);
    }
}
