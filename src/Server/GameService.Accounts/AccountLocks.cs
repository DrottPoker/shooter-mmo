using Dapper;
using Mmorpg.GameService.Accounts.Contracts;
using Mmorpg.GameService.Platform.Database;

namespace Mmorpg.GameService.Accounts;

internal sealed class AccountLocks : IAccountLocks
{
    // An item operation holds its simulation session when its log row refers to the account.
    internal const string LockSql = "select id from accounts where id = @AccountId for no key update;";

    public async Task<bool> LockAsync(
        PostgresTransactionScope scope,
        Guid accountId,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(scope);

        var lockedAccountId = await scope.Connection.QuerySingleOrDefaultAsync<Guid?>(
            new CommandDefinition(
                LockSql,
                new { AccountId = accountId },
                scope.Transaction,
                cancellationToken: cancellationToken));
        return lockedAccountId is not null;
    }
}
