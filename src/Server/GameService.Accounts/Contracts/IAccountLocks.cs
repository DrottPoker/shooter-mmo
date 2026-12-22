using Mmorpg.GameService.Platform.Database;

namespace Mmorpg.GameService.Accounts.Contracts;

// Row locks on accounts for other modules. Every cross-module transaction locks the
// account first, so all of them serialize per account in one order.
public interface IAccountLocks
{
    // Locks the account row FOR NO KEY UPDATE in the caller's transaction, so a row that only
    // refers to the account never waits for it. Returns false when the account does not exist.
    Task<bool> LockAsync(
        PostgresTransactionScope scope,
        Guid accountId,
        CancellationToken cancellationToken);
}
