using Mmorpg.GameService.Platform.Database;

namespace Mmorpg.GameService.Accounts.Contracts;

// How a login stands when its account asks to join. PastItsEnd is a login that nobody ended and
// whose time ran out, which counts only while a character of it is in the World.
public enum JoiningLogin
{
    Active,
    PastItsEnd,
    Replaced,
    Ended
}

public sealed record JoinAdmission(JoiningLogin Login, AccountFacts Facts);

// What the directory still does in a transaction of the group. Two databases cannot do that, so
// step 4 of docs/SCALING_DESIGN.md removes this interface with everything on it, and
// DirectorySeamTests names every method with what replaces it. Add nothing here. Exactly one
// implementation is registered.
public interface IDirectoryTransactions
{
    // Locks the account FOR NO KEY UPDATE and reads its login and its facts in the statement after
    // the lock, so a login, a logout, a mute or a filter either came before, and is seen, or waits
    // for the join. Null when the account does not exist. The first lock of a join.
    Task<JoinAdmission?> AdmitJoinAsync(
        PostgresTransactionScope scope,
        Guid accountId,
        Guid accountSessionId,
        CancellationToken cancellationToken);

    // Names the accounts whose place in the World changed, for SocialService. The last lock of the
    // caller's transaction, taken in ascending account id order.
    Task NotePlacesChangedAsync(
        PostgresTransactionScope scope,
        IReadOnlyCollection<Guid> accountIds,
        CancellationToken cancellationToken);
}
