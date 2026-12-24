using System.Text.Encodings.Web;
using Microsoft.AspNetCore.Authentication;
using Microsoft.Extensions.Options;
using Mmorpg.GameService.Accounts.Contracts;

namespace Mmorpg.GameService.Placement;

// The login of a request that a client sends straight to the group.
internal sealed class GroupLoginAuthenticationHandler(
    IOptionsMonitor<AuthenticationSchemeOptions> options,
    ILoggerFactory logger,
    UrlEncoder encoder,
    GroupLogins logins)
    : AuthenticationHandler<AuthenticationSchemeOptions>(options, logger, encoder)
{
    private string? errorCode;

    protected override async Task<AuthenticateResult> HandleAuthenticateAsync()
    {
        if (AccountSessionAuthentication.ReadToken(Request) is not { } token)
        {
            return AuthenticateResult.NoResult();
        }

        // Nobody is logged out because the directory does not answer: the request fails with its
        // code and may be repeated.
        var answer = await logins.CheckAsync(token, HttpMethods.IsGet(Request.Method), Context.RequestAborted);
        if (answer.Login is not { } login)
        {
            errorCode = answer.ErrorCode ?? AccountSessionErrorCode.InvalidToken;
            return AuthenticateResult.Fail(errorCode);
        }

        return AccountSessionAuthentication.Accept(Scheme.Name, login);
    }

    protected override Task HandleChallengeAsync(AuthenticationProperties properties)
    {
        return AccountSessionAuthentication.RefuseAsync(Context, errorCode);
    }
}
