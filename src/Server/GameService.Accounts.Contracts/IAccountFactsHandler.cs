using Mmorpg.GameService.Platform.Database;

namespace Mmorpg.GameService.Accounts.Contracts;

// Tells the group that a mute or a block filter of an account changed, inside the transaction that
// changed it and under the account's lock, so whoever enforces it hears about it. A note replaces
// it in step 4 of docs/SCALING_DESIGN.md. Exactly one implementation is registered.
public interface IAccountFactsHandler
{
    Task OnAccountFactsChangedAsync(
        PostgresTransactionScope scope,
        AccountFacts facts,
        CancellationToken cancellationToken);
}
