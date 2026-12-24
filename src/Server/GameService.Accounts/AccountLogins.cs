using Mmorpg.GameService.Accounts.Contracts;
using Mmorpg.GameService.Accounts.Opening;

namespace Mmorpg.GameService.Accounts;

// The login check for the groups. A directory that is closed answers none, so nobody is logged out
// by one that may have forgotten the login.
internal sealed class AccountLogins(ClosedDatabases databases, SessionService sessions) : IAccountLogins
{
    public async Task<LoginAnswer> CheckAsync(string tokenHash, CancellationToken cancellationToken)
    {
        await databases.EnsureDirectoryOpenAsync(cancellationToken);
        var result = await sessions.ResolveTokenHashAsync(tokenHash, cancellationToken);
        return result.Account is { } account
            ? new LoginAnswer(new ActiveLogin(account.AccountId, account.SessionId))
            : new LoginAnswer(null, result.ErrorCode);
    }
}
