namespace Mmorpg.GameService.Accounts;

// Every transaction that changes who uses an account locks the account first, so a login, a
// logout, a new character, a mute, and a join of one account follow each other.
internal static class AccountLocks
{
    // Returns the account id, or no row when the account does not exist. A row that only refers to
    // the account never waits for it.
    public const string LockSql = "select id from accounts where id = @AccountId for no key update;";
}
