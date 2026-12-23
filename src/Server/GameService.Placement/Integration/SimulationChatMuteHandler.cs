using Mmorpg.GameService.Accounts.Contracts;
using Mmorpg.GameService.Platform.Database;

namespace Mmorpg.GameService.Placement.Integration;

// Tells the worker of the account's session and SocialService, which both refuse a muted
// account's chat. The change holds the account row, as a join does, so a join in between has
// either read the new mute or its session is noted here.
internal sealed class SimulationChatMuteHandler : IChatMuteHandler
{
    public async Task OnChatMuteChangedAsync(
        PostgresTransactionScope scope,
        Guid accountId,
        CancellationToken cancellationToken)
    {
        await SimulationSessionNotes.NoteAccountAsync(scope, accountId, cancellationToken);
        await SocialAccountChanges.NoteAsync(scope, accountId, cancellationToken);
    }
}
