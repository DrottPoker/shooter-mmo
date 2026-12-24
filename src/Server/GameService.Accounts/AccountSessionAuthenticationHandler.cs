using System.Text.Encodings.Web;
using Microsoft.AspNetCore.Authentication;
using Microsoft.Extensions.Options;
using Mmorpg.GameService.Accounts.Contracts;
using Mmorpg.GameService.Accounts.Opening;

namespace Mmorpg.GameService.Accounts;

// The login of a request to the directory.
internal sealed class AccountSessionAuthenticationHandler(
    IOptionsMonitor<AuthenticationSchemeOptions> options,
    ILoggerFactory logger,
    UrlEncoder encoder,
    SessionService sessionService,
    ClosedDatabases databases)
    : AuthenticationHandler<AuthenticationSchemeOptions>(options, logger, encoder)
{
    private string? errorCode;

    protected override async Task<AuthenticateResult> HandleAuthenticateAsync()
    {
        if (AccountSessionAuthentication.ReadToken(Request) is not { } token)
        {
            return AuthenticateResult.NoResult();
        }

        // Nobody is logged out because the directory cannot answer. The request fails and may be
        // repeated.
        await databases.EnsureDirectoryOpenAsync(Context.RequestAborted);
        var result = await sessionService.ResolveTokenAsync(token, Context.RequestAborted,
            extend: Context.GetEndpoint()?.Metadata.GetMetadata<PassiveSessionAttribute>() is null);
        if (result.Account is not { } account)
        {
            errorCode = result.ErrorCode;
            return AuthenticateResult.Fail(result.ErrorMessage ?? AccountSessionErrorCode.InvalidTokenMessage);
        }

        return AccountSessionAuthentication.Accept(
            Scheme.Name, new ActiveLogin(account.AccountId, account.SessionId), account.Username);
    }

    protected override Task HandleChallengeAsync(AuthenticationProperties properties)
    {
        return AccountSessionAuthentication.RefuseAsync(Context, errorCode);
    }
}
