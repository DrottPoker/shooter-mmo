namespace Mmorpg.GameService.Accounts.Contracts;

// The answers to a request whose login ended, the same from its authentication and from a join
// that finds the login ended.
public static class AccountSessionErrorCode
{
    public const string SessionReplaced = "account_session_replaced";
    public const string SessionReplacedMessage = "This account logged in from another client.";
    public const string InvalidToken = "invalid_session_token";
    public const string InvalidTokenMessage = "Session token is invalid, revoked, or expired.";
}
