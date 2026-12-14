using Mmorpg.GameService.Characters.Contracts;
using Mmorpg.GameService.Platform.Http;
using Npgsql;

namespace Mmorpg.GameService.Placement;

// Stores the whole action bar of the character of a live simulation session for the worker that
// holds the session, which checked that every item on it is a consumable of its ability catalog,
// under the locks and session checks of SimulationCharacterBarChange.
internal sealed class SimulationActionBarService(
    NpgsqlDataSource dataSource,
    ICharacterLocks characterLocks,
    ICharacterActionBars characterActionBars)
{
    public Task<ServiceResult<SimulationActionBar>> ChangeAsync(
        Guid simulationSessionId,
        string workerId,
        SimulationActionBarChangeRequest request,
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
                var change = await characterActionBars.SaveAsync(scope, characterId, request.Slots ?? [], token);
                return new StoredCharacterBar<SimulationActionBar>(
                    change.ActionBar is null ? null : SimulationActionBar.From(change.ActionBar),
                    change.ErrorCode,
                    change.ErrorMessage);
            },
            cancellationToken);
    }
}
