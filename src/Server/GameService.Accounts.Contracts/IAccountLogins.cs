namespace Mmorpg.GameService.Accounts.Contracts;

// A login that counts now.
public sealed record ActiveLogin(Guid AccountId, Guid AccountSessionId);

// The login of a token, or the AccountSessionErrorCode that says why it has none.
public sealed record LoginAnswer(ActiveLogin? Login, string? ErrorCode = null);

// What a group asks about the login of a request that a client sends straight to it. Exactly one
// implementation is registered.
public interface IAccountLogins
{
    // Takes the hash of the token, so no token travels between services. The question counts as
    // activity of the login, which moves its end at most once an hour. May be repeated.
    Task<LoginAnswer> CheckAsync(string tokenHash, CancellationToken cancellationToken);
}
