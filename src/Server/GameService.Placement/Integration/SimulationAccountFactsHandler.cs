using Mmorpg.GameService.Accounts.Contracts;
using Mmorpg.GameService.Platform.Database;

namespace Mmorpg.GameService.Placement.Integration;

// Renews the group's copy of the account and tells the worker of its session, which refuses a
// muted account's chat and leaves out what the account blocks. The change holds the directory's
// account row and then the copy, as a join does, so a join in between has either read the new
// facts or its session is noted here.
internal sealed class SimulationAccountFactsHandler : IAccountFactsHandler
{
    public async Task OnAccountFactsChangedAsync(
        PostgresTransactionScope scope,
        AccountFacts facts,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(scope);
        ArgumentNullException.ThrowIfNull(facts);
        var batch = new PostgresBatch(scope);
        SimulationAccounts.AddStore(batch, facts);
        SimulationSessionNotes.AddNoteAccount(batch, facts.AccountId);
        await batch.ExecuteAsync(cancellationToken);
    }
}
